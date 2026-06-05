# Luồng Hoạt Động Thiết Bị Chuông (Bell Device)

## Tổng Quan
Tài liệu này mô tả chi tiết luồng hoạt động kiểm tra thiết bị chuông trong hệ thống FCT-G6T.

## Kiến Trúc Service

### BellDeviceTestService
- **Namespace**: `FCT.G6T.Application.Services`
- **Interface**: `IBellDeviceTestService`
- **Dependencies**:
  - `TestOrchestrator`: Điều phối các lệnh test
  - `IG6TAdapter`: Giao tiếp với thiết bị G6T qua COM port
  - `IDetectorAdapter`: Giao tiếp với thiết bị Detector qua COM port (UART)
  - `ICameraPreviewAppService`: Quản lý camera preview
  - `ILedDetectionService`: Phát hiện LED qua camera

### Cấu Hình Timeout
- **G6T Baud Rate**: Tốc độ truyền dữ liệu với G6T
- **Detector Baud Rate**: Tốc độ truyền dữ liệu với Detector (UART)
- **ACK Timeout**: 3 giây (chờ phản hồi từ G6T)
- **Detector ACK Timeout**: 2 giây (chờ phản hồi từ Detector)
- **LED Detect Timeout**: Thời gian chờ phát hiện LED
- **LED Detect Poll Delay**: Độ trễ giữa các lần kiểm tra LED

---

## Luồng Hoạt Động Chính

### 1. RunStartSequenceAsync - Quy Trình Khởi Động Đầy Đủ

Đây là quy trình test đầy đủ từ đầu, bao gồm tất cả các bước kiểm tra.

#### **Bước 1: Kết Nối G6T COM Port**
```
Input: g6tComPort (ví dụ: "COM3")
Action: 
  - Kiểm tra g6tComPort không rỗng
  - Nếu chưa kết nối, gọi _g6tAdapter.ConnectAsync()
  - Sử dụng _g6tBaudRate
Output: Kết nối thành công hoặc throw exception
```

#### **Bước 2: Kết Nối DT COM Port (UART)**
```
Input: detectorComPort (ví dụ: "COM5")
Action:
  - Kiểm tra detectorComPort không rỗng
  - Kiểm tra detectorComPort không trùng với g6tComPort
  - Nếu chưa kết nối, gọi _detectorAdapter.ConnectAsync()
  - Sử dụng _detectorBaudRate
Exception Handling:
  - InvalidOperationException
  - HardwareException
  - UnauthorizedAccessException
  - IOException
Result: FAIL → Dừng flow
Note: Bell device kết nối DT COM TRƯỚC khi bật camera
```

#### **Bước 3: Khởi Động Camera Preview**
```
Action:
  - Kiểm tra _cameraPreview.IsRunning
  - Nếu chưa chạy, gọi _cameraPreview.StartPreview()
Purpose: Cần camera để detect LED trong ROI2 và ROI3
```

#### **Bước 4: G6T Power On**
```
Command: _testOrchestrator.PowerOnAsync()
Expected: G6TCommandId.PowerControl
Timeout: _ackTimeout (3s)
Retry: KHÔNG có retry
Result: FAIL → Dừng flow
```

#### **Bước 5: Camera Detect LED ROI (ROI2 và ROI3)**
```
Method: _ledDetectionService.DetectBellLedColorsAsync()
Input:
  - roi1: Vùng ROI chính
  - buttonRois: Danh sách các ROI (ROI2, ROI3)
  - _ledDetectTimeout: Thời gian chờ tối đa
  - _ledDetectPollDelay: Độ trễ giữa các lần kiểm tra
Expected: 
  - ROI3: Green + Orange
  - ROI2: Blue + Red
Result: 
  - FAIL → Report ngay, Dừng flow
  - PASS → Delay 1s, Report PASS
```

**Delay 1 giây sau LED Test PASS**

#### **Bước 6: Button Test (Test Nút Bấm Thường)**
```
Command: _testOrchestrator.TestButtonBuzzerAsync()
Expected: G6TCommandId.TestButton (0x02)
Timeout: 15 giây
Retry: Có (tối đa 2 lần, KHÔNG có delay giữa các lần)
Result: FAIL → Dừng flow
```

#### **Bước 7: Device Test (LoRa, Battery, 5V)**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.EmergencyButton (0x07), 
  Data = [0x00] 
}
Frame: 1F 2F 3F FF 00 07 00 E8
Expected Response: 1F 2F 3F FF 01 07 <ErrorCode> <BCC>
Timeout: _detectorAckTimeout (2s)
Retry: Có (tối đa 5 lần, delay 3s giữa các lần)

Error Code Format:
  - 0x00: ALL OK (LoRa OK, Battery OK, 5V OK)
  - 0x01: LoRa FAIL
  - 0x02: Battery FAIL
  - 0x04: 5V FAIL
  - 0x03: LoRa FAIL + Battery FAIL
  - 0x05: LoRa FAIL + 5V FAIL
  - 0x06: Battery FAIL + 5V FAIL
  - 0x07: LoRa FAIL + Battery FAIL + 5V FAIL

Pass Condition: 
  - Chi FAIL khi co loi LoRa (bit 0x01 = 1)
  - Battery FAIL va 5V FAIL duoc ignore (chi log warning)

Result: 
  - PASS: LoRa OK (Battery/5V errors ignored)
  - FAIL: LoRa FAIL → Kết thúc
```

---

### 2. RunAfterFlashAsync - Không Hỗ Trợ

```csharp
public Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(...)
{
    throw new NotSupportedException("Bell device does not use RunAfterFlashAsync.");
}
```

**Lý do**: Bell device không sử dụng RFP flash automation workflow.

---

### 3. SendResetAsync - Reset Thiết Bị

Gửi lệnh reset để đưa thiết bị về trạng thái ban đầu.

#### **Lệnh Reset (Có ACK):**

**Reset: Power Off**
```
Command: _testOrchestrator.PowerOffAsync()
Expected: G6TCommandId.PowerControl
Timeout: 2 giây
Retry: KHÔNG có retry
```

**Lưu ý**: Bell device chỉ reset Power Off, không reset Calib Pin và UART.

---

### 4. PrepareOnConnectAsync - Chuẩn Bị Khi Kết Nối

Gửi các lệnh reset không chờ ACK (no-ack) để chuẩn bị thiết bị.

#### **Các Lệnh Reset (No ACK):**

**1. Power Off (No ACK)**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.PowerControl, 
  Data = [(byte)G6TPowerState.Off] 
}
Action: _g6tAdapter.SendCommandNoAckAsync()
```

**2. Set Calib Pin OFF (No ACK)**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.SetCalibPin, 
  Data = [(byte)G6TCalibPinState.Unset] 
}
Action: _g6tAdapter.SendCommandNoAckAsync()
```

**3. UART OFF (No ACK)**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x00] 
}
Action: _g6tAdapter.SendCommandNoAckAsync()
```

---

## Cơ Chế Retry

### Button Test Retry
```
Max Attempts: 2 (initial + 1 retry)
Delay Between Retries: KHÔNG có delay (retry ngay lập tức)
Logic:
  - Thực hiện lần 1
  - Nếu PASS → Dừng
  - Nếu FAIL → Thực hiện lần 2 ngay lập tức
  - Nếu vẫn FAIL → Dừng flow
```

### Device Test Retry
```
Max Attempts: 5 (initial + 4 retries)
Delay Between Retries: 3 giây
Logic:
  - Thực hiện lần 1
  - Nếu PASS → Dừng
  - Nếu FAIL → Delay 3s → Thực hiện lần 2
  - Lặp lại cho đến lần 5
  - Nếu vẫn FAIL → Kết thúc với FAIL
```

---

## Xử Lý Exception

### G6T Command Exceptions
```
OperationCanceledException:
  - User canceled: "[ACK][FAIL] {stepName} - canceled"
  - Timeout: "[ACK][FAIL] {stepName} - timeout"

TimeoutException:
  - Message: "[ACK][FAIL] {stepName} - {ex.Message}"

InvalidDataException:
  - Message: "[ACK][FAIL] {stepName} - Frame không hợp lệ"

HardwareException:
  - Message: "[ACK][FAIL] {stepName} - hardware error: {ex.Message}"

InvalidOperationException:
  - Message: "[ACK][FAIL] {stepName} - {ex.Message}"
```

### Detector Connection Exceptions
```
InvalidOperationException / HardwareException / 
UnauthorizedAccessException / IOException:
  - Message: "[ACK][FAIL] DT COM (UART) - Khong mo duoc {port}: {ex.Message}"
  - Dừng flow
```

---

## Format Log Message

### G6T Command Log
```
[PORT][{ComPort}] IsOpen={IsOpen}
[TX][{ComPort}] {HexBytes}
[RX][{ComPort}] {HexBytes}
[ACK][PASS/FAIL] {StepName} - Command={CommandId}, Status={Status}
```

### LED Detection Log
```
[ROI3][GREEN] Detected / Not Detected
[ROI3][ORANGE] Detected / Not Detected
[ROI2][BLUE] Detected / Not Detected
[ROI2][RED] Detected / Not Detected
[ACK][PASS/FAIL] LED Test - Camera ROI PASS/FAIL (ROI3=Green+Orange, ROI2=Blue+Red)
```

### Device Test Log
```
[DEBUG] Device Test TX Frame: {HexBytes}
[DEBUG] Device Test RX Frame: {HexBytes}
[ACK][PASS] Device Test - LoRa OK, Battery OK, 5V OK (Error=0x00)
[ACK][PASS] Device Test - LoRa OK (Error=0x{code}: Battery FAIL - ignored)
[ACK][FAIL] Device Test - Error=0x{code}: LoRa FAIL, Battery FAIL
```

---

## Kết Quả Test (TestStepResult)

### Cấu Trúc
```csharp
public class TestStepResult
{
    public string StepName { get; set; }
    public bool IsPassed { get; set; }
    public string Message { get; set; }
}
```

### Danh Sách Các Step
1. **DT COM (UART)**: Kết nối Detector COM
2. **Cap nguon**: Power On ACK
3. **LED Test**: Phát hiện LED trong ROI2 và ROI3
4. **Button Test**: Kiểm tra nút bấm thường (0x02)
5. **Device Test**: Kiểm tra LoRa, Battery, 5V (0x07)

---

## Sơ Đồ Luồng

### RunStartSequenceAsync Flow
```
START
  ↓
[1] Connect G6T COM
  ↓
[2] Connect DT COM (UART)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[3] Start Camera Preview
  ↓
[4] G6T Power On (ACK, No Retry)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[5] Camera Detect LED ROI
    (ROI3: Green + Orange, ROI2: Blue + Red)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
  Delay 1s
  ↓
[6] Button Test (Retry x2, No Delay)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[7] Device Test (Retry x5, Delay 3s)
    Command 0x07: Check LoRa, Battery, 5V
    PASS if LoRa OK (ignore Battery/5V errors)
  ↓
END (Return all results)
```

---

## So Sánh Với Các Device Khác

### Điểm Khác Biệt Chính

| Aspect | Smoke/Heat Device | Button Device | Bell Device |
|--------|-------------------|---------------|-------------|
| **DT COM Connection** | Sau LED Test | Sau LED Test | TRƯỚC Camera Preview |
| **LED Detection** | ROI1: Red + Green | ROI1: Red + Green + Yellow + Blink | ROI2: Blue + Red<br>ROI3: Green + Orange |
| **Button Test Retry** | 2 lần, delay 150ms | 2 lần, delay 150ms | 2 lần, KHÔNG delay |
| **Device Test** | Không có | Không có | Có (0x07, retry 5 lần, delay 3s) |
| **UART/Calib Control** | Có | Có | Không có |
| **Write Serial/QR** | Có | Có | Không có |
| **Lora Test** | Có | Có | Không có (thay bằng Device Test) |
| **Read Value** | Có | Không có | Không có |
| **RunAfterFlashAsync** | Có | Có | KHÔNG hỗ trợ |

---

## Lưu Ý Quan Trọng

### 1. Thứ Tự Kết Nối Đặc Biệt
- **Bell device**: Kết nối DT COM TRƯỚC khi bật camera
- **Smoke/Heat/Button**: Kết nối DT COM SAU LED Test
- **Lý do**: Bell device cần UART sẵn sàng trước khi test

### 2. LED Detection Đặc Biệt
- **ROI2**: Blue + Red
- **ROI3**: Green + Orange
- **Khác với các device khác**: Sử dụng 2 ROI riêng biệt

### 3. Device Test (0x07)
- **Chỉ có ở Bell device**
- **Kiểm tra**: LoRa, Battery, 5V
- **Pass condition**: LoRa OK (Battery/5V errors được ignore)
- **Retry**: 5 lần, delay 3s giữa các lần

### 4. Không Có UART/Calib Control
- Bell device không cần bật/tắt UART relay
- Bell device không cần set Calib Pin
- Đơn giản hơn Smoke/Heat device

### 5. Không Có Write Serial/QR
- Bell device không ghi serial number
- Bell device không ghi QR code
- Không cần detector communication phức tạp

### 6. Không Hỗ Trợ RunAfterFlashAsync
- Bell device không sử dụng RFP flash automation
- Chỉ có RunStartSequenceAsync workflow

### 7. Button Test Retry Không Delay
- Retry ngay lập tức khi fail
- Khác với Smoke/Heat (delay 150ms)

### 8. Camera Preview Bắt Buộc
- Camera phải được khởi động trước khi detect LED
- Kiểm tra `_cameraPreview.IsRunning` trước khi bắt đầu

### 9. COM Port Validation
- G6T COM và Detector COM không được trùng nhau
- Kiểm tra trước khi kết nối

### 10. Timeout Configuration
- G6T ACK timeout: 3 giây
- Detector ACK timeout: 2 giây
- Button Test timeout: 15 giây

### 11. Progress Reporting
- Sử dụng `IProgress<string>` để báo cáo tiến trình
- Format: `[STEP]`, `[SENDING]`, `[WAITING]`, `[ACK]`, `[INFO]`, `[DEBUG]`
- Có thể null nếu không cần báo cáo

### 12. Cancellation Support
- Tất cả các phương thức async hỗ trợ `CancellationToken`
- User có thể cancel bất kỳ lúc nào
- Timeout được implement bằng `CancellationTokenSource`

---

## Tích Hợp Với Mainform

### Khi Nào Sử Dụng Phương Thức Nào?

**RunStartSequenceAsync:**
- Test đầy đủ từ đầu
- Duy nhất workflow cho Bell device
- Bao gồm tất cả các bước test

**SendResetAsync:**
- Sau khi hoàn thành test
- Cần đưa thiết bị về trạng thái ban đầu
- Chỉ reset Power Off

**PrepareOnConnectAsync:**
- Khi mới kết nối G6T COM
- Cần reset nhanh không chờ ACK
- Chuẩn bị thiết bị cho test tiếp theo

---

## Ví Dụ Sử Dụng

### Ví Dụ 1: Test Đầy Đủ
```csharp
var results = await _bellDeviceTestService.RunStartSequenceAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: mainRoi,
    deviceType: "Bell",
    buttonRois: new[] { roi2, roi3 },
    progress: progressReporter,
    ct: cancellationToken,
    qrValue: null
);

foreach (var result in results)
{
    Console.WriteLine($"{result.StepName}: {(result.IsPassed ? "PASS" : "FAIL")}");
    Console.WriteLine(result.Message);
}
```

### Ví Dụ 2: Reset Thiết Bị
```csharp
var results = await _bellDeviceTestService.SendResetAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 3: Chuẩn Bị Khi Kết Nối
```csharp
await _bellDeviceTestService.PrepareOnConnectAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 4: Parse Device Test Error Code
```csharp
// Response: 1F 2F 3F FF 01 07 <ErrorCode> <BCC>
var errorCode = response.RxFrame[6];

var hasLoraError = (errorCode & 0x01) != 0;
var hasBatteryError = (errorCode & 0x02) != 0;
var has5VError = (errorCode & 0x04) != 0;

// Pass if LoRa OK (ignore Battery/5V errors)
var passed = !hasLoraError;

if (passed)
{
    if (errorCode == 0x00)
    {
        Console.WriteLine("ALL OK: LoRa OK, Battery OK, 5V OK");
    }
    else
    {
        Console.WriteLine($"LoRa OK (Error=0x{errorCode:X2})");
        if (hasBatteryError) Console.WriteLine("  - Battery FAIL (ignored)");
        if (has5VError) Console.WriteLine("  - 5V FAIL (ignored)");
    }
}
else
{
    Console.WriteLine($"FAIL: Error=0x{errorCode:X2}");
    if (hasLoraError) Console.WriteLine("  - LoRa FAIL");
    if (hasBatteryError) Console.WriteLine("  - Battery FAIL");
    if (has5VError) Console.WriteLine("  - 5V FAIL");
}
```

---

## Device Test Error Code Reference

### Error Code Format
```
Bit 0 (0x01): LoRa Status
Bit 1 (0x02): Battery Status
Bit 2 (0x04): 5V Status
```

### Error Code Table

| Error Code | Binary | LoRa | Battery | 5V | Result |
|------------|--------|------|---------|-------|--------|
| 0x00 | 000 | OK | OK | OK | **PASS** |
| 0x01 | 001 | FAIL | OK | OK | **FAIL** |
| 0x02 | 010 | OK | FAIL | OK | **PASS** (Battery ignored) |
| 0x03 | 011 | FAIL | FAIL | OK | **FAIL** |
| 0x04 | 100 | OK | OK | FAIL | **PASS** (5V ignored) |
| 0x05 | 101 | FAIL | OK | FAIL | **FAIL** |
| 0x06 | 110 | OK | FAIL | FAIL | **PASS** (Battery/5V ignored) |
| 0x07 | 111 | FAIL | FAIL | FAIL | **FAIL** |

### Pass/Fail Logic
```csharp
var hasLoraError = (errorCode & 0x01) != 0;
var passed = !hasLoraError; // Chi FAIL khi co loi LoRa
```

---

## Tổng Kết

BellDeviceTestService cung cấp một quy trình test đặc biệt cho thiết bị chuông:

✅ **Workflow đơn giản**: Chỉ có RunStartSequenceAsync
✅ **DT COM trước Camera**: Thứ tự kết nối đặc biệt
✅ **LED Detection đặc biệt**: ROI2 (Blue+Red) và ROI3 (Green+Orange)
✅ **Device Test độc đáo**: Kiểm tra LoRa, Battery, 5V với error code
✅ **Retry mechanism linh hoạt**: Button Test (2 lần, no delay), Device Test (5 lần, delay 3s)
✅ **Exception handling**: Xử lý đầy đủ các loại exception
✅ **Progress reporting**: Báo cáo chi tiết từng bước với DEBUG logs
✅ **Cancellation support**: Có thể cancel bất kỳ lúc nào
✅ **Detailed logging**: Log chi tiết TX/RX frames và error codes
✅ **Không cần UART/Calib**: Đơn giản hơn Smoke/Heat device
✅ **Không cần Write Serial/QR**: Không có detector communication phức tạp
