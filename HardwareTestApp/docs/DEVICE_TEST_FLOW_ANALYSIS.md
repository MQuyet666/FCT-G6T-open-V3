# Phân Tích Luồng Kiểm Tra Thiết Bị - Smoke/Heat vs Bell/Button

## Tổng Quan

Tài liệu này phân tích chi tiết luồng kiểm tra của các thiết bị để xác định xem **thiết bị khói (Smoke) và nhiệt (Heat)** có bị ảnh hưởng bởi các thiết bị khác (Chuông/Bell và Nút nhấn/Button) hay không.

## 1. Kiến Trúc Service

### 1.1 Cấu Trúc Kế Thừa

```
ISmokeDeviceTestService (Interface)
├── SmokeDeviceTestService (Base Implementation)
│   └── HeatDeviceTestService (Kế thừa từ Smoke)
├── ButtonDeviceTestService (Độc lập)
└── BellDeviceTestService (Độc lập)
```

**Kết luận 1:** Smoke và Heat **KHÔNG kế thừa** từ Button hoặc Bell. Chúng là các implementation độc lập.

### 1.2 Dependencies Chung

Tất cả 4 service đều sử dụng các dependencies giống nhau:
- `IG6TAdapter` - Giao tiếp với G6T board
- `IDetectorAdapter` - Giao tiếp với detector qua UART
- `ICameraPreviewAppService` - Xử lý camera preview
- `ILedDetectionService` - Phát hiện LED qua camera
- `TestOrchestrator` - Điều phối các lệnh test

**Kết luận 2:** Các service **chia sẻ cùng các adapter và orchestrator**, nhưng mỗi service có logic riêng biệt.

## 2. So Sánh Luồng Kiểm Tra

### 2.1 Smoke/Heat Device Test Flow

```
RunStartSequenceAsync():
1. Kết nối G6T COM
2. Bật Camera Preview
3. [PARALLEL] Power ON + LED Detection (ROI1: Red + Green)
   └─> LED Test = Power ACK + LED ROI Detection
4. Button Test (TestButton 0x02) - retry 2 lần
5. UART On (RelayOutput 0x05 0x01)
6. Calib Set ON
7. Kết nối DT COM (Detector UART)
8. Lora Test (đọc từ detector)
9. Read Value Test (Smoke: ReadSmokeAsync, Heat: ReadTemperatureAsync)
```

### 2.2 Button Device Test Flow

```
RunStartSequenceAsync():
1. Kết nối G6T COM
2. Bật Camera Preview
3. [PARALLEL] Power ON + LED Detection (ROI1: Red+Green+Yellow + Blink)
   └─> LED Test = Power ACK + LED ROI Detection
4. Button Test (ActivateTheButton 0x07) - retry 2 lần
   └─> Delay 2s
   └─> Detect ROI3 Red Blink (3 lần trong 5s)
5. Calib Set ON
6. UART On
7. Kết nối DT COM
8. Lora Test
```

### 2.3 Bell Device Test Flow

```
RunStartSequenceAsync():
1. Kết nối G6T COM
2. Kết nối DT COM (UART) - TRƯỚC khi Power ON
3. Bật Camera Preview
4. [PARALLEL] Power ON + LED Detection
   └─> ROI3: Green + Orange
   └─> ROI2: Blue + Red
   └─> Delay 1s sau khi PASS
5. Button Test (TestButton 0x02) - retry 2 lần
6. Device Test (EmergencyButton 0x07) - retry 5 lần, delay 3s
   └─> Kiểm tra LoRa, Battery, 5V
```

## 3. Điểm Khác Biệt Quan Trọng

### 3.1 LED Detection

| Device | ROI1 Colors | ROI2 Colors | ROI3 Colors | Blink Detection |
|--------|-------------|-------------|-------------|-----------------|
| **Smoke/Heat** | Red + Green | N/A | N/A | No |
| **Button** | Red + Green + Yellow | N/A | Red (3 blinks) | Yes (ROI3) |
| **Bell** | N/A | Blue + Red | Green + Orange | No |

**Kết luận 3:** Mỗi thiết bị có **pattern LED detection riêng biệt**, không overlap.

### 3.2 Button Test Command

| Device | Command | Command ID | Behavior |
|--------|---------|------------|----------|
| **Smoke/Heat** | TestButton | 0x02 | Kiểm tra nút nhấn thường |
| **Button** | ActivateTheButton | 0x07 | Kích hoạt nút + detect ROI3 |
| **Bell** | TestButton | 0x02 | Kiểm tra nút nhấn thường |

**Kết luận 4:** Smoke/Heat và Bell dùng **TestButton (0x02)**, Button dùng **ActivateTheButton (0x07)**.

### 3.3 Detector Communication

| Device | UART Connection Timing | Read Commands |
|--------|------------------------|---------------|
| **Smoke/Heat** | Sau Button Test | ReadLoraAsync + ReadSmokeAsync/ReadTemperatureAsync |
| **Button** | Sau Button Test | ReadLoraAsync only |
| **Bell** | TRƯỚC Power ON | Không dùng detector reads (chỉ G6T protocol) |

**Kết luận 5:** Bell **không đọc giá trị từ detector qua UART**, chỉ dùng G6T protocol.

## 4. Phân Tích Ảnh Hưởng Lẫn Nhau

### 4.1 Shared Resources

#### G6T Adapter
- **Trạng thái:** Singleton, được chia sẻ giữa tất cả services
- **Ảnh hưởng:** Nếu một service đang kết nối G6T COM, service khác không thể kết nối cùng port
- **Bảo vệ:** Có kiểm tra `IsConnected` và `ConnectedComPort`

#### Detector Adapter
- **Trạng thái:** Singleton, được chia sẻ giữa tất cả services
- **Ảnh hưởng:** Nếu một service đang kết nối DT COM, service khác không thể kết nối cùng port
- **Bảo vệ:** Có kiểm tra conflict giữa G6T COM và DT COM

#### Camera Preview
- **Trạng thái:** Singleton, được chia sẻ
- **Ảnh hưởng:** Tất cả services dùng chung camera stream
- **Bảo vệ:** Kiểm tra `IsRunning` trước khi start

#### LED Detection Service
- **Trạng thái:** Singleton, được chia sẻ
- **Ảnh hưởng:** Các service gọi các method khác nhau:
  - Smoke/Heat: `DetectSmokeLedColorsAsync()`
  - Button: `DetectButtonLedColorsAsync()` + `DetectButtonRoi3RedAsync()`
  - Bell: `DetectBellLedColorsAsync()`
- **Bảo vệ:** Mỗi method có logic riêng, không conflict

### 4.2 Test Sequence Independence

```csharp
// Mainform.cs - ActiveDeviceTestService
private ISmokeDeviceTestService ActiveDeviceTestService =>
    _currentDeviceType.Equals("heat", StringComparison.OrdinalIgnoreCase)
        ? _heatDeviceTestService
        : _currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase)
            ? _bellDeviceTestService
            : _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase)
                ? _buttonDeviceTestService
                : _smokeDeviceTestService;
```

**Kết luận 6:** Mainform chỉ sử dụng **MỘT service tại một thời điểm** dựa trên `_currentDeviceType`.

### 4.3 Command Isolation

Mỗi service gửi các command sequence riêng biệt:

**Smoke/Heat:**
```
PowerOn → TestButton(0x02) → UART On → Calib ON → Lora → ReadValue
```

**Button:**
```
PowerOn → ActivateTheButton(0x07) → Calib ON → UART On → Lora
```

**Bell:**
```
PowerOn → TestButton(0x02) → EmergencyButton(0x07)
```

**Kết luận 7:** Các command sequence **không overlap**, mỗi device có protocol riêng.

## 5. Kết Luận Tổng Thể

### ✅ Smoke/Heat KHÔNG bị ảnh hưởng bởi Bell/Button

**Lý do:**

1. **Kiến trúc độc lập:** Smoke/Heat service không kế thừa từ Bell/Button
2. **Logic riêng biệt:** Mỗi service có implementation hoàn toàn độc lập
3. **Command khác nhau:** Smoke/Heat dùng TestButton(0x02), Button dùng ActivateTheButton(0x07)
4. **LED pattern khác nhau:** Mỗi device có pattern LED detection riêng
5. **Detector reads khác nhau:** Smoke đọc khói, Heat đọc nhiệt, Button chỉ đọc Lora, Bell không đọc detector
6. **Execution isolation:** Mainform chỉ chạy một service tại một thời điểm

### ⚠️ Shared Resources Cần Lưu Ý

Mặc dù logic test độc lập, các service **chia sẻ hardware resources**:

1. **G6T COM Port:** Chỉ một service có thể kết nối tại một thời điểm
2. **Detector COM Port:** Chỉ một service có thể kết nối tại một thời điểm
3. **Camera Stream:** Tất cả services dùng chung camera, nhưng detect các ROI/pattern khác nhau
4. **G6T Board State:** Các lệnh Power/Calib/UART ảnh hưởng đến trạng thái board

### 📋 Khuyến Nghị

1. **Không chạy đồng thời:** Không nên chạy test cho nhiều device type cùng lúc
2. **Reset giữa các test:** Luôn gọi `SendResetAsync()` sau mỗi test để đưa board về trạng thái ban đầu
3. **Kiểm tra port conflict:** Đảm bảo G6T COM ≠ DT COM
4. **Camera cleanup:** Đảm bảo camera được release đúng cách giữa các test

## 6. Sơ Đồ Tương Tác

```
┌─────────────────────────────────────────────────────────────┐
│                         Mainform                             │
│  (_currentDeviceType: "smoke" | "heat" | "button" | "bell") │
└────────────────────────┬────────────────────────────────────┘
                         │
                         ├─> SmokeDeviceTestService (smoke)
                         ├─> HeatDeviceTestService (heat)
                         ├─> ButtonDeviceTestService (button)
                         └─> BellDeviceTestService (bell)
                         
                         ↓ (All services share)
                         
┌────────────────────────────────────────────────────────────┐
│              Shared Singleton Resources                     │
├────────────────────────────────────────────────────────────┤
│  • G6TAdapter (COM port exclusive)                         │
│  • DetectorAdapter (COM port exclusive)                    │
│  • CameraPreviewAppService (shared stream)                 │
│  • LedDetectionService (different methods per device)      │
│  • TestOrchestrator (command builder)                      │
└────────────────────────────────────────────────────────────┘
```

## 7. Test Flow Comparison Table

| Step | Smoke/Heat | Button | Bell |
|------|------------|--------|------|
| 1. Connect G6T | ✓ | ✓ | ✓ |
| 2. Connect DT | After Button Test | After Button Test | **BEFORE Power ON** |
| 3. Start Camera | ✓ | ✓ | ✓ |
| 4. Power ON | ✓ (parallel with LED) | ✓ (parallel with LED) | ✓ (parallel with LED) |
| 5. LED Detection | ROI1: R+G | ROI1: R+G+Y+Blink | ROI2: B+R, ROI3: G+O |
| 6. Button Test | TestButton(0x02) | ActivateTheButton(0x07) | TestButton(0x02) |
| 7. ROI3 Detection | ✗ | ✓ (Red blink 3x) | ✗ |
| 8. UART On | ✓ (after Button) | ✓ (after ROI3) | ✗ |
| 9. Calib ON | ✓ (after UART) | ✓ (before UART) | ✗ |
| 10. Lora Test | ✓ (via DT COM) | ✓ (via DT COM) | ✗ |
| 11. Read Value | ✓ (Smoke/Temp) | ✗ | ✗ |
| 12. Device Test | ✗ | ✗ | ✓ (0x07, retry 5x) |

---

**Tác giả:** Kiro AI Assistant  
**Ngày tạo:** 2026-05-26  
**Phiên bản:** 1.0
