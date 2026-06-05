# Luồng Hoạt Động Thiết Bị Đầu Báo Khói (Smoke Device)

## Tổng Quan
Tài liệu này mô tả chi tiết luồng hoạt động kiểm tra thiết bị đầu báo khói trong hệ thống FCT-G6T.

## Kiến Trúc Service

### SmokeDeviceTestService
- **Namespace**: `FCT.G6T.Application.Services`
- **Interface**: `ISmokeDeviceTestService`
- **Dependencies**:
  - `TestOrchestrator`: Điều phối các lệnh test
  - `IG6TAdapter`: Giao tiếp với thiết bị G6T qua COM port
  - `IDetectorAdapter`: Giao tiếp với thiết bị Detector qua COM port
  - `ICameraPreviewAppService`: Quản lý camera preview
  - `ILedDetectionService`: Phát hiện LED qua camera

### Cấu Hình Timeout
- **G6T Baud Rate**: Tốc độ truyền dữ liệu với G6T
- **Detector Baud Rate**: Tốc độ truyền dữ liệu với Detector
- **ACK Timeout**: 3 giây (chờ phản hồi từ G6T)
- **Detector ACK Timeout**: 2 giây (chờ phản hồi từ Detector)
- **LED Detect Timeout**: Thời gian chờ phát hiện LED
- **Button Test Timeout**: 15 giây (chờ test nút bấm)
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
  - Kiểm tra g6tComPort không trùng với detectorComPort
  - Nếu chưa kết nối, gọi _g6tAdapter.ConnectAsync()
  - Sử dụng _g6tBaudRate
Output: Kết nối thành công hoặc throw exception
```

#### **Bước 2: Khởi Động Camera Preview**
```
Action:
  - Kiểm tra _cameraPreview.IsRunning
  - Nếu chưa chạy, gọi _cameraPreview.StartPreview()
Purpose: Cần camera để detect LED trong ROI1
```

#### **Bước 3: LED Test (Song Song)**
Thực hiện 2 tác vụ song song:

**3a. Cấp Nguồn (Power On)**
```
Command: _testOrchestrator.PowerOnAsync()
Expected: G6TCommandId.PowerControl
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần, delay 150ms giữa các lần)
```

**3b. Phát Hiện LED (LED Detection)**
```
Method: _ledDetectionService.DetectSmokeLedColorsAsync()
Input:
  - roi1: Vùng ROI chính
  - deviceType: "smoke" hoặc "heat"
  - _ledDetectTimeout: Thời gian chờ tối đa
  - _ledDetectPollDelay: Độ trễ giữa các lần kiểm tra
Expected: Phát hiện đủ 2 màu (Đỏ, Xanh)
```

**Kết Quả LED Test:**
```
Pass: Cả Power ACK và LED Detection đều PASS
Fail: Một trong hai FAIL → Dừng flow, bỏ qua DT COM
```

**Delay 1 giây sau LED Test PASS**

#### **Bước 4: UART On**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x01] 
}
Expected: G6TCommandId.RelayOutput
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần, delay 150ms)
Result: FAIL → Log warning nhưng tiếp tục
```

#### **Bước 5: Calib Set ON**
```
Command: _testOrchestrator.SetCalibPinAsync(true)
Expected: G6TCommandId.SetCalibPin
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần, delay 150ms)
Result: FAIL → Log warning nhưng tiếp tục
```

#### **Bước 6: Kết Nối Detector COM Port**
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
```

**Delay 1 giây sau kết nối Detector**

#### **Bước 7: Write Serial**
```
Method: _detectorAdapter.WriteSerialAsync()
Timeout: _detectorAckTimeout (2s)
Frame: 01 57 31 02 31 2E 30 2E 31 28 31 31 31 31 31 31 31 31 31 31 31 31 29 03 56
Expected ACK: 0x06 = PASS, 0x15 = FAIL
Validation: response.RxFrame[0] == 0x06
Result: FAIL → Tắt UART/Calib, Dừng flow
```

#### **Bước 8: Write QR (Nếu có QR)**
```
Method: _detectorAdapter.WriteQrAsync(qrValue)
Timeout: _detectorAckTimeout (2s)
Condition: Chỉ thực hiện nếu qrValue không rỗng
Expected ACK: 0x06 = PASS, 0x15 = FAIL
Validation: response.RxFrame[0] == 0x06
Result: FAIL → Tắt UART/Calib, Dừng flow
```

#### **Bước 9: Lora Test**
```
Method: _detectorAdapter.ReadLoraAsync()
Timeout: _detectorAckTimeout (2s)
Validation: response.Payload == "1.0.H(\u0001)"
Expected Format:
  - TX Frame: Gửi đến Detector
  - RX Frame: Nhận từ Detector
  - Payload: "1.0.H(<SOH>)"
Result: FAIL → Tắt UART/Calib, Dừng flow
```

#### **Bước 10: Read Smoke Value**
```
Method: _detectorAdapter.ReadSmokeAsync()
Timeout: _detectorAckTimeout (2s)
Validation: 
  - response.Payload.StartsWith("1.0.4(")
  - response.Payload.EndsWith(")")
Expected Format: "1.0.4(<value>)"
Result: FAIL → Tắt UART/Calib, Dừng flow
```

#### **Bước 11: UART Off**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x00] 
}
Expected: G6TCommandId.RelayOutput
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần, delay 150ms)
Purpose: Tắt UART để chuẩn bị cho Button Test
```

#### **Bước 12: Calib Set OFF**
```
Command: _testOrchestrator.SetCalibPinAsync(false)
Expected: G6TCommandId.SetCalibPin
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần, delay 150ms)
Purpose: Tắt Calib Pin để chuẩn bị cho Button Test
```

**Delay 1 giây sau tắt UART/Calib**

#### **Bước 13: Button Test (Có Retry)**
```
Command: _testOrchestrator.TestButtonBuzzerAsync()
Expected: G6TCommandId.TestButton (0x02)
Timeout: _buttonTestTimeout (15s)
Retry: Có (tối đa 2 lần, delay 150ms)
Result: FAIL → Kết thúc với FAIL
```

---

### 2. RunAfterFlashAsync - Quy Trình Sau Flash

Quy trình này được sử dụng sau khi RFP flash automation đã hoàn thành LED Test.

**Khác biệt với RunStartSequenceAsync:**
- **Bỏ qua**: Bước 3 (LED Test)
- **Bắt đầu từ**: Bước Button Test
- **Lý do**: LED Test đã được thực hiện trong quá trình flash automation

**Các bước thực hiện:**

#### **Bước 1: Kết Nối G6T COM Port**
```
Input: g6tComPort
Action: Kết nối nếu chưa kết nối
```

#### **Bước 2: Button Test (Có Retry)**
```
Command: _testOrchestrator.TestButtonBuzzerAsync()
Timeout: 15 giây
Retry: Tối đa 2 lần, delay 150ms
Result: FAIL → Bỏ qua DT COM, Dừng flow
```

#### **Bước 3: UART On**
```
Command: RelayOutput [0x05, 0x01]
Timeout: 3 giây
Retry: Có (tối đa 2 lần)
Result: FAIL → Log warning nhưng tiếp tục
```

#### **Bước 4: Calib Set ON**
```
Command: SetCalibPinAsync(true)
Timeout: 3 giây
Retry: Có (tối đa 2 lần)
Result: FAIL → Log warning nhưng tiếp tục
```

#### **Bước 5: Kết Nối Detector COM**
```
Input: detectorComPort
Action: Kết nối nếu chưa kết nối
Result: FAIL → Dừng flow
```

#### **Bước 6: Lora Test**
```
Method: ReadLoraAsync()
Validation: Payload == "1.0.H(\u0001)"
Result: FAIL → Dừng flow
```

#### **Bước 7: Read Smoke Value**
```
Method: ReadSmokeAsync()
Validation: Payload starts with "1.0.4(" and ends with ")"
Result: Trả về kết quả (PASS hoặc FAIL)
```

---

### 3. SendResetAsync - Reset Thiết Bị

Gửi các lệnh reset để đưa thiết bị về trạng thái ban đầu.

#### **Các Lệnh Reset (Có ACK):**

**Reset 1: Power Off**
```
Command: _testOrchestrator.PowerOffAsync()
Expected: G6TCommandId.PowerControl
Timeout: 2 giây
Retry: Có (tối đa 2 lần, delay 150ms)
```

**Reset 2: Set Calib Pin OFF**
```
Command: _testOrchestrator.SetCalibPinAsync(false)
Expected: G6TCommandId.SetCalibPin
Timeout: 2 giây
Retry: Có (tối đa 2 lần, delay 150ms)
```

**Reset 3: UART OFF**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x00] 
}
Expected: G6TCommandId.RelayOutput
Timeout: 2 giây
Retry: Có (tối đa 2 lần, delay 150ms)
```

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

### ExecuteCommandStepWithRetryAsync
```
Max Attempts: 2 (initial + 1 retry)
Delay Between Retries: 150ms
Logic:
  - Thực hiện lần 1
  - Nếu PASS → Dừng
  - Nếu FAIL → Delay 150ms → Thực hiện lần 2
  - Nếu vẫn FAIL → Trả về kết quả FAIL
```

### Button Test Retry
```
Max Attempts: 2 (initial + 1 retry)
Delay Between Retries: 150ms
Logic:
  - Thực hiện TestButtonBuzzerAsync
  - Nếu PASS → Dừng
  - Nếu FAIL → Delay 150ms → Thực hiện lại
  - Nếu vẫn FAIL → Dừng flow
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
  - Parse TX/RX frames từ error message

HardwareException:
  - Message: "[ACK][FAIL] {stepName} - hardware error: {ex.Message}"
```

### Detector Command Exceptions
```
TimeoutException / InvalidDataException / 
InvalidOperationException / ArgumentException:
  - Message: "[ACK][FAIL] {stepName} - {ex.Message}"
  - Parse TX/RX frames từ error message
```

### Detector Connection Exceptions
```
InvalidOperationException / HardwareException / 
UnauthorizedAccessException / IOException:
  - Message: "[ACK][FAIL] DT COM - Khong mo duoc {port}: {ex.Message}"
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

### Detector Command Log
```
[PORT][{ComPort}] IsOpen={IsConnected}
[TX][{ComPort}] {HexBytes}
[RX][{ComPort}] {HexBytes}
[ACK][PASS/FAIL] {StepName} - Value={FormattedValue}
[TRACE] {TraceLine} (nếu có)
```

### LED Detection Log
```
[ROI1][RESET]
[ROI1][RED] Detected / Not Detected
[ROI1][GREEN] Detected / Not Detected
[ACK][PASS/FAIL] LED Test - ACK G6T={PASS/FAIL}, LED ROI={PASS/FAIL}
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
1. **LED Test**: Tổng hợp Power On + LED Detection
2. **Cấp nguồn**: Power On ACK
3. **LED ROI Detect**: Phát hiện LED trong ROI1
4. **UART On**: Bật UART relay
5. **Calib Set ON**: Bật Calib Pin
6. **DT COM**: Kết nối Detector COM
7. **Write Seri**: Ghi serial number vào thiết bị
8. **Write QR**: Ghi QR code vào thiết bị (nếu có)
9. **Lora Test**: Kiểm tra Lora communication
10. **Read Value Test**: Đọc giá trị khói từ detector
11. **UART Off**: Tắt UART relay
12. **Calib Set OFF**: Tắt Calib Pin
13. **Button Test**: Kiểm tra nút bấm

---

## Sơ Đồ Luồng

### RunStartSequenceAsync Flow
```
START
  ↓
[1] Connect G6T COM
  ↓
[2] Start Camera Preview
  ↓
[3] LED Test (Parallel)
  ├─ Power On (ACK, Retry x2)
  └─ LED Detection (ROI1: Red + Green)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
  Delay 1s
  ↓
[4] UART On (ACK, Retry x2)
  ↓
  FAIL → Log warning, Continue
  ↓
[5] Calib Set ON (ACK, Retry x2)
  ↓
  FAIL → Log warning, Continue
  ↓
[6] Connect Detector COM
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
  Delay 1s
  ↓
[7] Write Serial (ACK)
  ↓
  PASS? → NO → Turn Off UART/Calib → STOP
  ↓ YES
[8] Write QR (ACK) - if QR exists
  ↓
  PASS? → NO → Turn Off UART/Calib → STOP
  ↓ YES
[9] Lora Test
  ↓
  PASS? → NO → Turn Off UART/Calib → STOP
  ↓ YES
[10] Read Smoke Value
  ↓
  PASS? → NO → Turn Off UART/Calib → STOP
  ↓ YES
[11] UART Off (ACK, Retry x2)
  ↓
[12] Calib Set OFF (ACK, Retry x2)
  ↓
  Delay 1s
  ↓
[13] Button Test (Retry x2)
  ↓
END (Return all results)
```

### RunAfterFlashAsync Flow
```
START
  ↓
[1] Connect G6T COM
  ↓
[2] Button Test (Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[3] UART On (ACK, Retry x2)
  ↓
  FAIL → Log warning, Continue
  ↓
[4] Calib Set ON (ACK, Retry x2)
  ↓
  FAIL → Log warning, Continue
  ↓
[5] Connect Detector COM
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[6] Lora Test
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[7] Read Smoke Value
  ↓
END (Return all results)
```

---

## Lưu Ý Quan Trọng

### 1. Khác Biệt Với Button Device
- **Có Detector Communication**: Smoke device cần đọc giá trị từ detector
- **Read Smoke Value**: Sử dụng `ReadSmokeAsync()` để đọc giá trị khói
- **Validation Format**: "1.0.4(<value>)"

### 2. Camera Preview Bắt Buộc
- Camera phải được khởi động trước khi detect LED
- Kiểm tra `_cameraPreview.IsRunning` trước khi bắt đầu

### 3. COM Port Validation
- G6T COM và Detector COM không được trùng nhau
- Kiểm tra trước khi kết nối

### 4. Timeout Configuration
- G6T ACK timeout: 3 giây
- Detector ACK timeout: 2 giây
- Button Test timeout: 15 giây

### 5. Progress Reporting
- Sử dụng `IProgress<string>` để báo cáo tiến trình
- Format: `[STEP]`, `[SENDING]`, `[WAITING]`, `[ACK]`, `[INFO]`
- Có thể null nếu không cần báo cáo

### 6. Cancellation Support
- Tất cả các phương thức async hỗ trợ `CancellationToken`
- User có thể cancel bất kỳ lúc nào
- Timeout được implement bằng `CancellationTokenSource`

---

## Tích Hợp Với Mainform

### Khi Nào Sử Dụng Phương Thức Nào?

**RunStartSequenceAsync:**
- Test đầy đủ từ đầu
- Chưa thực hiện flash automation
- Cần kiểm tra LED Test

**RunAfterFlashAsync:**
- Sau khi flash automation hoàn thành
- LED Test đã được thực hiện trong flash automation
- Chỉ cần kiểm tra Button, Lora và Read Value

**SendResetAsync:**
- Sau khi hoàn thành test
- Cần đưa thiết bị về trạng thái ban đầu
- Có chờ ACK từ G6T

**PrepareOnConnectAsync:**
- Khi mới kết nối G6T COM
- Cần reset nhanh không chờ ACK
- Chuẩn bị thiết bị cho test tiếp theo

---

## Ví Dụ Sử Dụng

### Ví Dụ 1: Test Đầy Đủ
```csharp
var results = await _smokeDeviceTestService.RunStartSequenceAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: mainRoi,
    deviceType: "smoke",
    buttonRois: null,
    progress: progressReporter,
    ct: cancellationToken,
    qrValue: "QR123456"
);

foreach (var result in results)
{
    Console.WriteLine($"{result.StepName}: {(result.IsPassed ? "PASS" : "FAIL")}");
    Console.WriteLine(result.Message);
}
```

### Ví Dụ 2: Test Sau Flash
```csharp
var results = await _smokeDeviceTestService.RunAfterFlashAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    deviceType: "smoke",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 3: Reset Thiết Bị
```csharp
var results = await _smokeDeviceTestService.SendResetAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 4: Chuẩn Bị Khi Kết Nối
```csharp
await _smokeDeviceTestService.PrepareOnConnectAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

---

## Tổng Kết

SmokeDeviceTestService cung cấp một quy trình test hoàn chỉnh và linh hoạt cho thiết bị đầu báo khói:

✅ **Tự động hóa đầy đủ**: Từ kết nối đến test cuối cùng
✅ **Retry mechanism**: Tự động retry khi gặp lỗi tạm thời
✅ **Exception handling**: Xử lý đầy đủ các loại exception
✅ **Progress reporting**: Báo cáo chi tiết từng bước
✅ **Cancellation support**: Có thể cancel bất kỳ lúc nào
✅ **Flexible workflows**: Nhiều quy trình cho các tình huống khác nhau
✅ **Detailed logging**: Log chi tiết TX/RX frames và kết quả
✅ **Detector integration**: Đọc và ghi giá trị từ detector
