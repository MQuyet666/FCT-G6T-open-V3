# Firmware Flash Automation - Tính năng Nạp Code Tự động

## 1. OVERVIEW

Tính năng này tự động hóa việc nạp firmware cho thiết bị thông qua phần mềm **Renesas Flash Programmer (RFP)** bằng cách:
- Automation UI để bấm nút Start trên RFP
- Detect LED trên thiết bị để xác nhận nạp code thành công
- Tích hợp vào test flow hiện tại

## 2. REQUIREMENTS

### 2.1 Functional Requirements

#### FR-1: Tích hợp vào Test Flow
- **Mô tả**: Khi user bấm nút START, hệ thống sẽ thực hiện nạp code trước khi chạy các bài test
- **Áp dụng cho**: Button (Nút bấm), Smoke (Khói), Heat (Nhiệt)
- **Không áp dụng cho**: Bell (Chuông đèn)
- **Flow**:
  1. User bấm START button
  2. Hệ thống kiểm tra device type
  3. Nếu là Button/Smoke/Heat → Thực hiện nạp code
  4. Nếu là Bell → Bỏ qua nạp code, chạy test bình thường
  5. Sau khi nạp code thành công → Chạy các bài test hiện tại

#### FR-2: Automation UI - Bấm nút Start trên RFP
- **Mô tả**: Tự động tương tác với Renesas Flash Programmer để bắt đầu nạp code
- **Chi tiết**:
  - Tìm process "Renesas Flash Programmer" đang chạy
  - Focus vào window của RFP
  - Sử dụng keyboard automation (TAB + ENTER) để bấm nút Start
  - **Không cần** tìm file HEX (file đã được load sẵn trong RFP)
- **Timeout**: 10 giây cho quá trình nạp code

#### FR-3: Detect LED sau khi nạp code
- **Mô tả**: Sử dụng camera để detect LED blink trên thiết bị, xác nhận nạp code thành công
- **Timeout**: 3 giây
- **Chi tiết theo device type**:

| Device Type | LED Color | ROI Location | Blink Pattern |
|-------------|-----------|--------------|---------------|
| Button      | Tất cả màu | ROI1, ROI2, ROI3 (cả 3) | Blink |
| Smoke       | Xanh (Blue) | ROI1 | Blink |
| Heat        | Xanh (Blue) | ROI1 | Blink |

#### FR-4: Logging và Progress Report
- **Mô tả**: Hiển thị tiến trình nạp code trong txtLog
- **Log messages**:
  - `[FLASH] Bắt đầu nạp code cho {deviceType}...`
  - `[FLASH] Đang tìm Renesas Flash Programmer...`
  - `[FLASH] Đã tìm thấy RFP, đang bấm Start...`
  - `[FLASH] Đang chờ detect LED... (timeout 3s)`
  - `[FLASH][PASS] Nạp code thành công - LED detected`
  - `[FLASH][FAIL] Nạp code thất bại - {reason}`

#### FR-5: Error Handling
- **Mô tả**: Xử lý các lỗi có thể xảy ra
- **Các trường hợp lỗi**:
  1. **RFP không chạy**: Hiển thị lỗi "Renesas Flash Programmer chưa chạy. Vui lòng mở RFP trước."
  2. **Timeout nạp code**: Sau 10s không detect được LED → FAIL
  3. **Timeout detect LED**: Sau 3s không detect được LED blink → FAIL
  4. **User cancel**: Cho phép user hủy quá trình nạp code
- **Hành động khi FAIL**: Dừng test flow, hiển thị lỗi, cho phép user thử lại

### 2.2 Non-Functional Requirements

#### NFR-1: Performance
- Thời gian nạp code: Tối đa 10 giây
- Thời gian detect LED: Tối đa 3 giây
- Tổng thời gian overhead: ~13 giây

#### NFR-2: Usability
- User không cần thao tác gì thêm, chỉ cần bấm START
- RFP phải được mở sẵn và load file HEX trước khi bấm START
- Log messages rõ ràng, dễ hiểu

#### NFR-3: Reliability
- Retry logic: Nếu không tìm thấy RFP window ngay lập tức, retry 2-3 lần
- Graceful degradation: Nếu camera không hoạt động, báo lỗi rõ ràng

#### NFR-4: Maintainability
- Code tách biệt thành service riêng: `IFirmwareFlashAutomationService`
- Dễ dàng thay đổi timeout, số lần retry
- Dễ dàng thêm device type mới

## 3. USER STORIES

### US-1: Nạp code tự động cho Button Device
**As a** QA tester  
**I want to** tự động nạp code cho nút bấm khi bấm START  
**So that** tôi không phải thao tác thủ công với RFP

**Acceptance Criteria**:
- [ ] Khi chọn device type = Button và bấm START, hệ thống tự động nạp code
- [ ] Hệ thống detect LED blink ở cả 3 ROI (ROI1, ROI2, ROI3)
- [ ] Sau khi nạp code thành công, các bài test Button chạy bình thường
- [ ] Nếu nạp code thất bại, hiển thị lỗi và dừng test flow

### US-2: Nạp code tự động cho Smoke Device
**As a** QA tester  
**I want to** tự động nạp code cho đầu báo khói khi bấm START  
**So that** tôi tiết kiệm thời gian test

**Acceptance Criteria**:
- [ ] Khi chọn device type = Smoke và bấm START, hệ thống tự động nạp code
- [ ] Hệ thống detect LED xanh blink ở ROI1
- [ ] Sau khi nạp code thành công, các bài test Smoke chạy bình thường

### US-3: Nạp code tự động cho Heat Device
**As a** QA tester  
**I want to** tự động nạp code cho đầu báo nhiệt khi bấm START  
**So that** quy trình test được tự động hóa hoàn toàn

**Acceptance Criteria**:
- [ ] Khi chọn device type = Heat và bấm START, hệ thống tự động nạp code
- [ ] Hệ thống detect LED xanh blink ở ROI1
- [ ] Sau khi nạp code thành công, các bài test Heat chạy bình thường

### US-4: Bỏ qua nạp code cho Bell Device
**As a** QA tester  
**I want to** không nạp code khi test chuông đèn  
**So that** test flow cho Bell không bị ảnh hưởng

**Acceptance Criteria**:
- [ ] Khi chọn device type = Bell và bấm START, hệ thống bỏ qua bước nạp code
- [ ] Các bài test Bell chạy bình thường như hiện tại

### US-5: Xử lý lỗi khi RFP không chạy
**As a** QA tester  
**I want to** nhận được thông báo rõ ràng khi RFP chưa chạy  
**So that** tôi biết cần mở RFP trước khi test

**Acceptance Criteria**:
- [ ] Nếu RFP chưa chạy, hiển thị lỗi: "Renesas Flash Programmer chưa chạy. Vui lòng mở RFP trước."
- [ ] Test flow dừng lại, không chạy các bài test tiếp theo
- [ ] User có thể mở RFP và thử lại

## 4. TECHNICAL CONSTRAINTS

### 4.1 Dependencies
- **Renesas Flash Programmer**: Phải được cài đặt và có thể chạy trên máy test
- **Windows API**: Sử dụng `user32.dll` cho automation UI (SetForegroundWindow, keybd_event)
- **Camera Service**: Phải hoạt động để detect LED

### 4.2 Assumptions
- RFP đã được mở và load file HEX sẵn trước khi bấm START
- File HEX đúng cho device type đang test
- Camera đã được setup và ROI đã được cấu hình đúng
- Thiết bị đã được kết nối với RFP (COM port, programmer)

### 4.3 Out of Scope (Không làm trong phase này)
- Tự động mở RFP nếu chưa chạy
- Tự động load file HEX vào RFP
- Tự động chọn COM port cho RFP
- Verify firmware version sau khi nạp

## 5. ACCEPTANCE CRITERIA (Overall)

### 5.1 Must Have
- [x] Tích hợp vào test flow khi bấm START
- [x] Automation UI để bấm nút Start trên RFP
- [x] Detect LED blink sau khi nạp code (3s timeout)
- [x] Áp dụng cho Button, Smoke, Heat (không áp dụng cho Bell)
- [x] Logging rõ ràng trong txtLog
- [x] Error handling khi RFP không chạy hoặc timeout

### 5.2 Should Have
- [ ] Retry logic khi không tìm thấy RFP window
- [ ] Progress indicator trong UI (loading spinner)
- [ ] Cho phép user cancel quá trình nạp code

### 5.3 Could Have
- [ ] Cấu hình timeout qua config file
- [ ] Lưu log nạp code vào file riêng
- [ ] Thống kê thời gian nạp code trung bình

### 5.4 Won't Have (Phase này)
- Tự động mở RFP
- Tự động load file HEX
- Verify firmware version

## 6. RISKS & MITIGATION

| Risk | Impact | Probability | Mitigation |
|------|--------|-------------|------------|
| RFP UI thay đổi (số lần TAB khác) | High | Medium | Làm configurable, dễ dàng thay đổi |
| RFP không response (bị treo) | High | Low | Timeout 10s, cho phép user cancel |
| Camera không detect được LED | High | Medium | Tăng timeout lên 3s, improve detection algorithm |
| Conflict với test flow hiện tại | Medium | Low | Test kỹ integration với các device type |

## 7. NEXT STEPS

1. **Design Phase**: Thiết kế architecture và class diagram
2. **Implementation Phase**: 
   - Tạo `IFirmwareFlashAutomationService`
   - Tạo `RfpWindowAutomationService` (Windows API wrapper)
   - Tạo `FirmwareFlashLedDetectionService`
   - Tích hợp vào `ButtonDeviceTestService`, `SmokeDeviceTestService`, `HeatDeviceTestService`
3. **Testing Phase**: Test với từng device type
4. **Documentation**: Cập nhật user manual

---

## 8. DESIGN - ARCHITECTURE & FILE STRUCTURE

### 8.1 Layered Architecture Overview

Project sử dụng **Clean Architecture** với các layer:
```
Presentation Layer (UI)
    ↓
Application Layer (Business Logic)
    ↓
Domain Layer (Entities, Interfaces)
    ↓
Infrastructure Layer (External Services)
    ↓
HAL Layer (Hardware Abstraction)
```

### 8.2 Files to Create

> **Naming Convention**: 
> - Files có prefix **`Rfp`** = Dành cho Renesas Flash Programmer (Button, Smoke, Heat)
> - Files có prefix **`Bell`** = Dành cho Bell device (tương lai, chưa implement)
> - Files **không có prefix** = Dùng chung cho cả 2 loại

#### **Layer 1: Domain Layer** - Models & Interfaces
📁 `src/Domain/Models/`

**File 1: `FirmwareFlashResult.cs`** ✅ CHUNG
```
Location: HardwareTestApp/src/Domain/Models/FirmwareFlashResult.cs
Purpose: Model để lưu kết quả nạp code (dùng chung cho cả RFP và Bell)
```

**File 2: `RfpAutomationConfig.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Domain/Models/RfpAutomationConfig.cs
Purpose: Configuration cho RFP automation (Button, Smoke, Heat)
Note: Tương lai sẽ có BellAutomationConfig.cs riêng
```

📁 `src/Domain/Interfaces/`

**File 3: `IRfpWindowAutomation.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Domain/Interfaces/IRfpWindowAutomation.cs
Purpose: Interface cho RFP Windows UI automation
Note: Tương lai sẽ có IBellWindowAutomation.cs riêng
```

---

#### **Layer 2: Application Layer** - Business Logic

📁 `src/Application/Interfaces/`

**File 4: `IRfpFlashAutomationService.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Application/Interfaces/IRfpFlashAutomationService.cs
Purpose: Interface cho RFP flash automation (Button, Smoke, Heat)
Note: Tương lai sẽ có IBellFlashAutomationService.cs riêng
```

**File 5: `IRfpFlashLedDetectionService.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Application/Interfaces/IRfpFlashLedDetectionService.cs
Purpose: Interface cho LED detection sau khi nạp code RFP
Note: Tương lai sẽ có IBellFlashLedDetectionService.cs riêng
```

📁 `src/Application/Services/`

**File 6: `RfpFlashAutomationService.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Application/Services/RfpFlashAutomationService.cs
Purpose: Orchestrator cho RFP - điều phối RFP automation + LED detection
Applies to: Button, Smoke, Heat
```

**File 7: `RfpFlashLedDetectionService.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Application/Services/RfpFlashLedDetectionService.cs
Purpose: Service detect LED blink sau khi nạp code RFP (Button/Smoke/Heat)
```

---

#### **Layer 3: Infrastructure Layer** - External Services

📁 `src/Infrastructure/Automation/` (folder mới)

**File 8: `RfpWindowAutomation.cs`** 🔵 RFP ONLY
```
Location: HardwareTestApp/src/Infrastructure/Automation/RfpWindowAutomation.cs
Purpose: Implementation RFP Windows API automation
```

**File 9: `WindowsApiWrapper.cs`** ✅ CHUNG
```
Location: HardwareTestApp/src/Infrastructure/Automation/WindowsApiWrapper.cs
Purpose: Wrapper cho user32.dll P/Invoke calls (dùng chung cho RFP và Bell)
```

---

#### **Layer 4: Presentation Layer** - UI Updates

📁 `src/Presentation/Forms/`

**File 10: `Mainform.cs` (UPDATE existing file)** ✅ CHUNG
```
Location: HardwareTestApp/src/Presentation/Forms/Mainform.cs
Purpose: Tích hợp firmware flash vào btnStart_Click
Changes:
  - Inject IRfpFlashAutomationService (cho Button/Smoke/Heat)
  - Tương lai: Inject IBellFlashAutomationService (cho Bell)
  - Gọi flash automation tương ứng trước khi chạy test
  - Hiển thị progress trong txtLog
```

---

#### **Layer 5: Configuration**

📁 `config/` (root level)

**File 11: `rfp-automation-config.json`** 🔵 RFP ONLY
```
Location: HardwareTestApp/config/rfp-automation-config.json
Purpose: Configuration file cho RFP automation (Button, Smoke, Heat)
Note: Tương lai sẽ có bell-automation-config.json riêng
Content:
{
  "RfpProcessName": "Renesas Flash Programmer",
  "TabCountToStartButton": 1,
  "FlashTimeout": "00:00:10",
  "LedDetectTimeout": "00:00:03",
  "RetryAttempts": 2,
  "DelayBetweenKeyPress": 100
}
```

---

### 8.3 Naming Convention Summary

| Prefix | Meaning | Applies To | Future |
|--------|---------|------------|--------|
| **Rfp** | Renesas Flash Programmer | Button, Smoke, Heat | ✅ Implement now |
| **Bell** | Bell-specific automation | Bell only | ⏳ Reserved for future |
| **(no prefix)** | Shared/Common | All devices | ✅ Implement now |

**Examples:**
- ✅ `RfpFlashAutomationService` - RFP specific
- ⏳ `BellFlashAutomationService` - Bell specific (future)
- ✅ `FirmwareFlashResult` - Shared model
- ✅ `WindowsApiWrapper` - Shared infrastructure

---

### 8.3 Class Diagram

```
┌─────────────────────────────────────────────────────────────┐
│                    Presentation Layer                        │
├─────────────────────────────────────────────────────────────┤
│  Mainform                                                    │
│  - IFirmwareFlashAutomationService _flashService            │
│  + btnStart_Click()                                          │
└────────────────────────┬────────────────────────────────────┘
                         │ uses
                         ↓
┌─────────────────────────────────────────────────────────────┐
│                    Application Layer                         │
├─────────────────────────────────────────────────────────────┤
│  IFirmwareFlashAutomationService                            │
│  + FlashAndVerifyAsync(deviceType, ct): FirmwareFlashResult │
└────────────────────────┬────────────────────────────────────┘
                         │ implements
                         ↓
┌─────────────────────────────────────────────────────────────┐
│  FirmwareFlashAutomationService                             │
│  - IRfpWindowAutomation _rfpAutomation                      │
│  - IFirmwareFlashLedDetectionService _ledDetection          │
│  - ICameraPreviewAppService _camera                         │
│  + FlashAndVerifyAsync(deviceType, ct)                      │
└──────────────┬──────────────────────────┬───────────────────┘
               │ uses                     │ uses
               ↓                          ↓
┌──────────────────────────┐  ┌──────────────────────────────┐
│ IRfpWindowAutomation     │  │ IFirmwareFlashLedDetection   │
│ + FindRfpWindow()        │  │ + DetectFlashLedAsync()      │
│ + ClickStartButton()     │  │   - deviceType               │
└──────────────┬───────────┘  └──────────────┬───────────────┘
               │ implements                  │ implements
               ↓                             ↓
┌──────────────────────────┐  ┌──────────────────────────────┐
│ RfpWindowAutomation      │  │ FirmwareFlashLedDetection    │
│ - WindowsApiWrapper      │  │ - ILedDetectionService       │
│ + FindRfpWindow()        │  │ + DetectFlashLedAsync()      │
│ + ClickStartButton()     │  └──────────────────────────────┘
└──────────────┬───────────┘
               │ uses
               ↓
┌──────────────────────────┐
│ WindowsApiWrapper        │
│ + SetForegroundWindow()  │
│ + SendKeyPress()         │
│ + FindWindowByTitle()    │
└──────────────────────────┘
```

---

### 8.4 Sequence Diagram - Flash & Test Flow

```
User          Mainform          FlashAutomation       RfpWindow       LedDetection      TestService
 │               │                     │                   │                │               │
 │──Click START──>│                    │                   │                │               │
 │               │                     │                   │                │               │
 │               │──Check DeviceType───>│                  │                │               │
 │               │   (Button/Smoke/Heat)│                  │                │               │
 │               │                     │                   │                │               │
 │               │──FlashAndVerifyAsync()                  │                │               │
 │               │                     │                   │                │               │
 │               │                     │──FindRfpWindow()──>│               │               │
 │               │                     │<──Window Handle───│               │               │
 │               │                     │                   │                │               │
 │               │                     │──ClickStartButton()>               │               │
 │               │                     │   (TAB + ENTER)   │               │               │
 │               │                     │                   │                │               │
 │               │                     │──Wait 10s─────────────────────────>│               │
 │               │                     │                   │                │               │
 │               │                     │──DetectFlashLedAsync()             │               │
 │               │                     │   (3s timeout)    │                │               │
 │               │                     │<──LED Detected────────────────────│               │
 │               │                     │                   │                │               │
 │               │<──FlashResult(PASS)─│                   │                │               │
 │               │                     │                   │                │               │
 │               │──RunStartSequenceAsync()────────────────────────────────────────────────>│
 │               │                     │                   │                │               │
 │               │<──Test Results──────────────────────────────────────────────────────────│
 │               │                     │                   │                │               │
 │<──Show Result─│                     │                   │                │               │
```

---

### 8.5 Dependency Injection Setup

**File to UPDATE: `Program.cs` or `Startup.cs`**

```csharp
// ========================================
// RFP Flash Automation (Button, Smoke, Heat) - 🔵 Implement Now
// ========================================
services.AddSingleton<IRfpWindowAutomation, RfpWindowAutomation>();
services.AddSingleton<IRfpFlashLedDetectionService, RfpFlashLedDetectionService>();
services.AddSingleton<IRfpFlashAutomationService, RfpFlashAutomationService>();

// Load RFP configuration
services.Configure<RfpAutomationConfig>(
    configuration.GetSection("RfpAutomation"));

// ========================================
// Bell Flash Automation - ⏳ Reserved for Future
// ========================================
// services.AddSingleton<IBellWindowAutomation, BellWindowAutomation>();
// services.AddSingleton<IBellFlashLedDetectionService, BellFlashLedDetectionService>();
// services.AddSingleton<IBellFlashAutomationService, BellFlashAutomationService>();
// services.Configure<BellAutomationConfig>(
//     configuration.GetSection("BellAutomation"));

// ========================================
// Shared Services - ✅ Common
// ========================================
// WindowsApiWrapper is already registered or will be registered here
```

---

### 8.6 File Summary Table (Updated with Clear Naming)

| # | File Name | Layer | Type | Scope | Purpose |
|---|-----------|-------|------|-------|---------|
| 1 | `FirmwareFlashResult.cs` | Domain | Model | ✅ CHUNG | Kết quả nạp code |
| 2 | `RfpAutomationConfig.cs` | Domain | Model | 🔵 RFP | Config cho RFP |
| 3 | `IRfpWindowAutomation.cs` | Domain | Interface | 🔵 RFP | RFP automation interface |
| 4 | `IRfpFlashAutomationService.cs` | Application | Interface | 🔵 RFP | RFP service interface |
| 5 | `IRfpFlashLedDetectionService.cs` | Application | Interface | 🔵 RFP | RFP LED detection interface |
| 6 | `RfpFlashAutomationService.cs` | Application | Service | 🔵 RFP | RFP orchestrator |
| 7 | `RfpFlashLedDetectionService.cs` | Application | Service | 🔵 RFP | RFP LED detection logic |
| 8 | `RfpWindowAutomation.cs` | Infrastructure | Implementation | 🔵 RFP | RFP Windows automation |
| 9 | `WindowsApiWrapper.cs` | Infrastructure | Wrapper | ✅ CHUNG | user32.dll wrapper |
| 10 | `Mainform.cs` | Presentation | Form | ✅ CHUNG | UI integration (UPDATE) |
| 11 | `rfp-automation-config.json` | Config | JSON | 🔵 RFP | RFP configuration |

**Total: 11 files (10 new + 1 update)**

**Legend:**
- 🔵 **RFP** = Renesas Flash Programmer (Button, Smoke, Heat) - Implement now
- ⏳ **Bell** = Bell-specific (Reserved for future)
- ✅ **CHUNG** = Shared/Common (All devices)

---

### 8.7 Integration Points

#### 8.7.1 Mainform.cs Integration
```csharp
// Constructor injection
private readonly IRfpFlashAutomationService _rfpFlashService;        // 🔵 RFP
private readonly IBellFlashAutomationService _bellFlashService;      // ⏳ Future

// In btnStart_Click, BEFORE running tests:
if (_currentDeviceType is "button" or "smoke" or "heat")
{
    // 🔵 RFP Flash Automation (Button, Smoke, Heat)
    AppendLog($"[RFP-FLASH] Bắt đầu nạp code RFP cho {_currentDeviceType}...");
    
    var flashResult = await _rfpFlashService.FlashAndVerifyAsync(
        _currentDeviceType, 
        progress, 
        ct);
    
    if (!flashResult.IsSuccess)
    {
        AppendLog($"[RFP-FLASH][FAIL] {flashResult.ErrorMessage}");
        SetTestFlowStatus(TestFlowStatus.Fail);
        return;
    }
    
    AppendLog("[RFP-FLASH][PASS] Nạp code RFP thành công!");
}
else if (_currentDeviceType == "bell")
{
    // ⏳ Bell Flash Automation (Future)
    // TODO: Implement Bell flash automation
    // var flashResult = await _bellFlashService.FlashAndVerifyAsync(...);
    AppendLog("[INFO] Bell flash automation chưa được implement.");
}

// Continue with existing test flow...
```

#### 8.7.2 Device Test Services Integration
- **ButtonDeviceTestService**: Không cần thay đổi
- **SmokeDeviceTestService**: Không cần thay đổi
- **HeatDeviceTestService**: Không cần thay đổi
- Flash automation chạy TRƯỚC khi gọi `RunStartSequenceAsync()`

---

### 8.8 Error Handling Strategy

```
┌─────────────────────────────────────────────────────────┐
│ Error Type              │ Handling Strategy             │
├─────────────────────────────────────────────────────────┤
│ RFP Not Found           │ Return FlashResult.Fail       │
│                         │ Message: "RFP chưa chạy"      │
├─────────────────────────────────────────────────────────┤
│ Flash Timeout (10s)     │ Return FlashResult.Fail       │
│                         │ Message: "Timeout nạp code"   │
├─────────────────────────────────────────────────────────┤
│ LED Not Detected (3s)   │ Return FlashResult.Fail       │
│                         │ Message: "Không detect LED"   │
├─────────────────────────────────────────────────────────┤
│ Camera Not Running      │ Return FlashResult.Fail       │
│                         │ Message: "Camera chưa chạy"   │
├─────────────────────────────────────────────────────────┤
│ User Cancellation       │ Throw OperationCanceledException │
└─────────────────────────────────────────────────────────┘
```

---

### 8.9 Testing Strategy

#### Unit Tests (Optional)
- `RfpWindowAutomationTests.cs`: Test Windows API calls
- `FirmwareFlashLedDetectionServiceTests.cs`: Test LED detection logic

#### Integration Tests
- Test với RFP thật
- Test với từng device type (Button, Smoke, Heat)
- Test error scenarios (RFP not found, timeout, etc.)

#### Manual Testing Checklist
- [ ] Button device: Flash → Detect 3 ROI blink → Run tests
- [ ] Smoke device: Flash → Detect ROI1 blue blink → Run tests
- [ ] Heat device: Flash → Detect ROI1 blue blink → Run tests
- [ ] Bell device: Skip flash → Run tests directly
- [ ] Error: RFP not running
- [ ] Error: Flash timeout
- [ ] Error: LED not detected

---

**Document Version**: 1.0  
**Created**: 2026-05-18  
**Last Updated**: 2026-05-18  
**Status**: Draft - Pending Review
