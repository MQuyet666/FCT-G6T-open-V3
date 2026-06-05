# Tổng Quan Luồng Hoạt Động Các Thiết Bị

## Giới Thiệu
Tài liệu này cung cấp cái nhìn tổng quan về luồng hoạt động kiểm tra của 4 loại thiết bị trong hệ thống FCT-G6T:
1. **Smoke Device** (Đầu báo khói)
2. **Heat Device** (Đầu báo nhiệt)
3. **Button Device** (Nút bấm)
4. **Bell Device** (Chuông)

---

## Tài Liệu Chi Tiết

Mỗi thiết bị có tài liệu workflow riêng:
- [SMOKE_DEVICE_WORKFLOW.md](./SMOKE_DEVICE_WORKFLOW.md) - Đầu báo khói
- [HEAT_DEVICE_WORKFLOW.md](./HEAT_DEVICE_WORKFLOW.md) - Đầu báo nhiệt
- [BUTTON_DEVICE_WORKFLOW.md](./BUTTON_DEVICE_WORKFLOW.md) - Nút bấm
- [BELL_DEVICE_WORKFLOW.md](./BELL_DEVICE_WORKFLOW.md) - Chuông

---

## So Sánh Tổng Quan

### Bảng So Sánh Chính

| Feature | Smoke | Heat | Button | Bell |
|---------|-------|------|--------|------|
| **Base Class** | - | SmokeDeviceTestService | - | - |
| **DT COM Connection** | Sau LED Test | Sau LED Test | Sau LED Test | TRƯỚC Camera |
| **LED Detection** | ROI1: Red + Green | ROI1: Red + Green | ROI1: Red + Green + Yellow + Blink | ROI2: Blue + Red<br>ROI3: Green + Orange |
| **UART Control** | ✅ Có | ✅ Có | ✅ Có | ❌ Không |
| **Calib Pin Control** | ✅ Có | ✅ Có | ✅ Có | ❌ Không |
| **Write Serial** | ✅ Có | ✅ Có | ✅ Có | ❌ Không |
| **Write QR** | ✅ Có (optional) | ✅ Có (optional) | ✅ Có (optional) | ❌ Không |
| **Lora Test** | ✅ Có | ✅ Có | ✅ Có | ❌ Không |
| **Read Value** | ✅ ReadSmokeAsync<br>"1.0.4(<value>)" | ✅ ReadTemperatureAsync<br>"1.0.3(<value>)" | ❌ Không | ❌ Không |
| **Button Test** | ✅ TestButton 0x02<br>Retry 2x, delay 150ms | ✅ TestButton 0x02<br>Retry 2x, delay 150ms | ✅ ActivateButton + ROI3<br>Retry 2x, delay 150ms | ✅ TestButton 0x02<br>Retry 2x, NO delay |
| **Device Test** | ❌ Không | ❌ Không | ❌ Không | ✅ Command 0x07<br>Retry 5x, delay 3s |
| **RunAfterFlashAsync** | ✅ Có | ✅ Có | ✅ Có (RunButtonAndLoraTestsAsync) | ❌ KHÔNG hỗ trợ |

---

## Luồng Hoạt Động Chi Tiết

### 1. Smoke Device (Đầu Báo Khói)

#### RunStartSequenceAsync
```
1. Connect G6T COM
2. Start Camera Preview
3. LED Test (Parallel: Power On + LED Detection ROI1: Red + Green)
4. UART On
5. Calib Set ON
6. Connect Detector COM
7. Write Serial
8. Write QR (if exists)
9. Lora Test
10. Read Smoke Value (1.0.4)
11. UART Off
12. Calib Set OFF
13. Button Test (0x02, retry 2x)
```

#### RunAfterFlashAsync
```
1. Connect G6T COM
2. Button Test (0x02, retry 2x)
3. UART On
4. Calib Set ON
5. Connect Detector COM
6. Lora Test
7. Read Smoke Value (1.0.4)
```

---

### 2. Heat Device (Đầu Báo Nhiệt)

**Kế thừa từ Smoke Device**, chỉ khác:
- **Read Value**: `ReadTemperatureAsync()` thay vì `ReadSmokeAsync()`
- **Validation**: "1.0.3(<value>)" thay vì "1.0.4(<value>)"

#### RunStartSequenceAsync
```
Giống Smoke Device, chỉ khác bước 10:
10. Read Temperature Value (1.0.3) ← Khác biệt
```

#### RunAfterFlashAsync
```
Giống Smoke Device, chỉ khác bước 7:
7. Read Temperature Value (1.0.3) ← Khác biệt
```

---

### 3. Button Device (Nút Bấm)

#### RunStartSequenceAsync
```
1. Connect G6T COM
2. Start Camera Preview
3. LED Test (Parallel: Power On + LED Detection ROI1: Red + Green + Yellow + Blink)
4. UART On
5. Calib Set ON
6. Connect Detector COM
7. Write Serial
8. Write QR (if exists)
9. Lora Test
10. UART Off
11. Calib Set OFF
12. Button Test (ActivateButton + ROI3 Red Blink Detection, retry 2x)
```

#### RunButtonAndLoraTestsAsync (Thay vì RunAfterFlashAsync)
```
1. Connect G6T COM
2. Button Test (ActivateButton + ROI3 Red Blink Detection, retry 2x)
3. Calib Set ON
4. UART On
5. Connect Detector COM
6. Lora Test
```

---

### 4. Bell Device (Chuông)

#### RunStartSequenceAsync (Duy nhất workflow)
```
1. Connect G6T COM
2. Connect DT COM (UART) ← Trước Camera
3. Start Camera Preview
4. G6T Power On (No retry)
5. Camera Detect LED ROI (ROI3: Green + Orange, ROI2: Blue + Red)
6. Button Test (0x02, retry 2x, NO delay)
7. Device Test (0x07, retry 5x, delay 3s)
```

#### RunAfterFlashAsync
```
KHÔNG hỗ trợ - throw NotSupportedException
```

---

## Điểm Khác Biệt Chính

### 1. Quan Hệ Kế Thừa

```
SmokeDeviceTestService
  └─ HeatDeviceTestService (kế thừa)

ButtonDeviceTestService (độc lập)

BellDeviceTestService (độc lập)
```

### 2. Thứ Tự Kết Nối

**Smoke/Heat/Button:**
```
G6T COM → Camera → LED Test → Detector COM
```

**Bell:**
```
G6T COM → Detector COM → Camera → LED Test
```

### 3. LED Detection

**Smoke/Heat:**
- ROI1: Red + Green

**Button:**
- ROI1: Red + Green + Yellow + Blink

**Bell:**
- ROI2: Blue + Red
- ROI3: Green + Orange

### 4. Detector Communication

**Smoke:**
- Write Serial
- Write QR (optional)
- Lora Test
- Read Smoke Value (1.0.4)

**Heat:**
- Write Serial
- Write QR (optional)
- Lora Test
- Read Temperature Value (1.0.3)

**Button:**
- Write Serial
- Write QR (optional)
- Lora Test
- KHÔNG có Read Value

**Bell:**
- KHÔNG có detector communication
- Chỉ kết nối UART để sẵn sàng

### 5. Button Test

**Smoke/Heat:**
- Command: TestButton 0x02
- Retry: 2 lần, delay 150ms
- Chỉ kiểm tra G6T ACK

**Button:**
- Command: ActivateButton
- Retry: 2 lần, delay 150ms
- Kiểm tra: G6T ACK + ROI3 Red Blink Detection

**Bell:**
- Command: TestButton 0x02
- Retry: 2 lần, KHÔNG delay
- Chỉ kiểm tra G6T ACK

### 6. Device Test (Chỉ Bell)

**Bell Device:**
- Command: 0x07 (EmergencyButton)
- Kiểm tra: LoRa, Battery, 5V
- Pass condition: LoRa OK (Battery/5V errors ignored)
- Retry: 5 lần, delay 3s

**Smoke/Heat/Button:**
- KHÔNG có Device Test

### 7. UART/Calib Control

**Smoke/Heat/Button:**
- UART On → Test → UART Off
- Calib Set ON → Test → Calib Set OFF

**Bell:**
- KHÔNG có UART/Calib control

### 8. RunAfterFlashAsync

**Smoke/Heat:**
- Có RunAfterFlashAsync
- Bỏ qua LED Test
- Bắt đầu từ Button Test

**Button:**
- Có RunButtonAndLoraTestsAsync (thay vì RunAfterFlashAsync)
- Bỏ qua LED Test
- Bắt đầu từ Button Test

**Bell:**
- KHÔNG hỗ trợ RunAfterFlashAsync
- Throw NotSupportedException

---

## Retry Mechanism

### Button Test Retry

| Device | Max Attempts | Delay Between Retries |
|--------|--------------|----------------------|
| Smoke | 2 | 150ms |
| Heat | 2 | 150ms |
| Button | 2 | 150ms |
| Bell | 2 | KHÔNG delay |

### Device Test Retry (Chỉ Bell)

| Device | Max Attempts | Delay Between Retries |
|--------|--------------|----------------------|
| Bell | 5 | 3 giây |

### G6T Command Retry (UART, Calib, etc.)

| Device | Max Attempts | Delay Between Retries |
|--------|--------------|----------------------|
| Smoke | 2 | 150ms |
| Heat | 2 | 150ms |
| Button | 2 | 150ms |
| Bell | KHÔNG có retry | N/A |

---

## Timeout Configuration

### Common Timeouts

| Timeout | Smoke | Heat | Button | Bell |
|---------|-------|------|--------|------|
| **G6T ACK** | 3s | 3s | 3s | 3s |
| **Detector ACK** | 2s | 2s | 2s | 2s |
| **Button Test** | 15s | 15s | 15s | 15s |
| **LED Detect** | Configurable | Configurable | Configurable | Configurable |

---

## Exception Handling

### Common Exceptions

Tất cả các device đều xử lý:
- `OperationCanceledException`: User cancel hoặc timeout
- `TimeoutException`: Timeout khi chờ response
- `InvalidDataException`: Frame không hợp lệ
- `HardwareException`: Lỗi hardware
- `InvalidOperationException`: Lỗi operation
- `UnauthorizedAccessException`: Không có quyền truy cập COM port
- `IOException`: Lỗi I/O khi kết nối COM port

---

## Progress Reporting

### Common Log Formats

Tất cả các device đều sử dụng:
```
[STEP] {description}
[SENDING] {stepName} -> {comPort}
[WAITING] {stepName} - chờ ACK {timeout}s
[ACK][PASS/FAIL] {stepName} - {details}
[INFO] {information}
[DEBUG] {debug details} (chỉ Bell)
[TRACE] {trace details} (chỉ Smoke/Heat)
```

### TX/RX Frame Logging

```
[PORT][{ComPort}] IsOpen={IsOpen}
[TX][{ComPort}] {HexBytes}
[RX][{ComPort}] {HexBytes}
```

---

## Khi Nào Sử Dụng Device Nào?

### Smoke Device
- Kiểm tra đầu báo khói
- Cần đọc giá trị khói từ detector
- Payload format: "1.0.4(<value>)"

### Heat Device
- Kiểm tra đầu báo nhiệt
- Cần đọc giá trị nhiệt độ từ detector
- Payload format: "1.0.3(<value>)"

### Button Device
- Kiểm tra nút bấm
- Cần kiểm tra LED blink và ROI3 detection
- Có workflow sau flash automation

### Bell Device
- Kiểm tra chuông
- Cần kiểm tra LoRa, Battery, 5V
- Không có detector communication phức tạp
- Không có workflow sau flash automation

---

## Best Practices

### 1. Chọn Device Service Đúng
```csharp
// Smoke
ISmokeDeviceTestService smokeService;

// Heat
IHeatDeviceTestService heatService;

// Button
IButtonDeviceTestService buttonService;

// Bell
IBellDeviceTestService bellService;
```

### 2. Xử Lý Kết Quả
```csharp
var results = await deviceService.RunStartSequenceAsync(...);

foreach (var result in results)
{
    if (!result.IsPassed)
    {
        // Log error
        _logger.LogError($"{result.StepName} FAIL: {result.Message}");
        
        // Stop on first failure
        break;
    }
}
```

### 3. Progress Reporting
```csharp
var progress = new Progress<string>(message =>
{
    // Update UI
    txtLog.AppendText(message + Environment.NewLine);
    
    // Log to file
    _logger.LogInformation(message);
});

await deviceService.RunStartSequenceAsync(..., progress, ct);
```

### 4. Cancellation Support
```csharp
using var cts = new CancellationTokenSource();

// Allow user to cancel
btnCancel.Click += (s, e) => cts.Cancel();

try
{
    await deviceService.RunStartSequenceAsync(..., ct: cts.Token);
}
catch (OperationCanceledException)
{
    // User canceled
    MessageBox.Show("Test canceled by user");
}
```

### 5. Reset Sau Test
```csharp
try
{
    // Run test
    var results = await deviceService.RunStartSequenceAsync(...);
    
    // Show results
    ShowResults(results);
}
finally
{
    // Always reset device
    await deviceService.SendResetAsync(g6tComPort, progress, ct);
}
```

### 6. Prepare On Connect
```csharp
// When connecting G6T COM
await deviceService.ConnectAsync(g6tComPort, ct);

// Immediately prepare device (no-ack reset)
await deviceService.PrepareOnConnectAsync(g6tComPort, progress, ct);
```

---

## Troubleshooting

### Common Issues

#### 1. COM Port Trùng Nhau
```
Error: "G6T COM trùng với DT COM"
Solution: Chọn 2 COM port khác nhau
```

#### 2. LED Detection Timeout
```
Error: "[ACK][FAIL] LED Test - timeout"
Solution: 
  - Kiểm tra camera đã bật chưa
  - Kiểm tra ROI settings
  - Kiểm tra thiết bị đã cấp nguồn chưa
```

#### 3. Detector Connection Failed
```
Error: "[ACK][FAIL] DT COM - Khong mo duoc COM5"
Solution:
  - Kiểm tra COM port có tồn tại không
  - Kiểm tra COM port có bị chiếm dụng không
  - Kiểm tra quyền truy cập
```

#### 4. Button Test Timeout
```
Error: "[ACK][FAIL] Button Test - timeout"
Solution:
  - Kiểm tra thiết bị đã sẵn sàng chưa
  - Kiểm tra UART/Calib đã tắt chưa (Smoke/Heat/Button)
  - Retry sẽ tự động thực hiện
```

#### 5. Device Test Failed (Bell)
```
Error: "[ACK][FAIL] Device Test - Error=0x01: LoRa FAIL"
Solution:
  - Kiểm tra LoRa module
  - Retry sẽ tự động thực hiện (5 lần)
  - Battery/5V errors được ignore
```

---

## Tổng Kết

### Smoke Device
✅ Đầy đủ detector communication
✅ Read Smoke Value (1.0.4)
✅ UART/Calib control
✅ RunAfterFlashAsync support

### Heat Device
✅ Kế thừa từ Smoke Device
✅ Read Temperature Value (1.0.3)
✅ Tất cả features của Smoke Device

### Button Device
✅ LED Detection đặc biệt (Blink + ROI3)
✅ ActivateButton + ROI3 Detection
✅ RunButtonAndLoraTestsAsync support
✅ UART/Calib control

### Bell Device
✅ Workflow đơn giản nhất
✅ Device Test độc đáo (LoRa, Battery, 5V)
✅ LED Detection đặc biệt (ROI2 + ROI3)
✅ Không cần UART/Calib control
✅ Không cần detector communication phức tạp
❌ Không hỗ trợ RunAfterFlashAsync

---

## Tài Liệu Liên Quan

- [SMOKE_DEVICE_WORKFLOW.md](./SMOKE_DEVICE_WORKFLOW.md) - Chi tiết Smoke Device
- [HEAT_DEVICE_WORKFLOW.md](./HEAT_DEVICE_WORKFLOW.md) - Chi tiết Heat Device
- [BUTTON_DEVICE_WORKFLOW.md](./BUTTON_DEVICE_WORKFLOW.md) - Chi tiết Button Device
- [BELL_DEVICE_WORKFLOW.md](./BELL_DEVICE_WORKFLOW.md) - Chi tiết Bell Device
- [CAMERA_AUTO_RECONNECT.md](./CAMERA_AUTO_RECONNECT.md) - Camera reconnection logic
