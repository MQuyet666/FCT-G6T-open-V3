# Luồng Hoạt Động Thiết Bị Nút Bấm (Button Device)

## Tổng Quan
Tài liệu này mô tả chi tiết luồng hoạt động kiểm tra thiết bị nút bấm trong hệ thống FCT-G6T.

## Kiến Trúc Service

### ButtonDeviceTestService
- **Namespace**: `FCT.G6T.Application.Services`
- **Interface**: `IButtonDeviceTestService`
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
- **Detector ACK Timeout**: Thời gian chờ phản hồi từ Detector
- **LED Detect Timeout**: Thời gian chờ phát hiện LED
- **Button Test Timeout**: Thời gian chờ test nút bấm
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
Retry: Có (tối đa 2 lần)
```

**3b. Phát Hiện LED (LED Detection)**
```
Method: _ledDetectionService.DetectButtonLedColorsAsync()
Input:
  - roi1: Vùng ROI chính
  - buttonRois: Danh sách các ROI nút bấm (optional)
  - _ledDetectTimeout: Thời gian chờ tối đa
  - _ledDetectPollDelay: Độ trễ giữa các lần kiểm tra
Expected: Phát hiện đủ 3 màu (Đỏ, Xanh, Vàng) và trạng thái blink
```

**Kết Quả LED Test:**
```
Pass: Cả Power ACK và LED Detection đều PASS
Fail: Một trong hai FAIL → Dừng flow
```

#### **Bước 4: UART On**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x01] 
}
Expected: G6TCommandId.RelayOutput
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần)
Result: FAIL → Dừng flow
```

#### **Bước 5: Calib Set ON**
```
Command: _testOrchestrator.SetCalibPinAsync(true)
Expected: G6TCommandId.SetCalibPin
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần)
Result: FAIL → Dừng flow
```

#### **Bước 6: Kết Nối Detector COM Port**
```
Input: detectorComPort (ví dụ: "COM5")
Action:
  - Kiểm tra detectorComPort không rỗng
  - Nếu chưa kết nối, gọi _detectorAdapter.ConnectAsync()
  - Sử dụng _detectorBaudRate
Exception Handling:
  - InvalidOperationException
  - HardwareException
  - UnauthorizedAccessException
  - IOException
Result: FAIL → Dừng flow
```

#### **BƯỚC 6: Write Serial**
```
Method: _detectorAdapter.WriteSerialAsync()
Timeout: _detectorAckTimeout
Frame: 01 57 31 02 31 2E 30 2E 31 28 31 31 31 31 31 31 31 31 31 31 31 31 29 03 56
Expected ACK: 0x06 = PASS, 0x15 = FAIL
Result: FAIL → Dừng flow
```

#### **Bước 8: Write QR (Nếu có QR)**
```
Method: _detectorAdapter.WriteQrAsync(qrValue)
Timeout: _detectorAckTimeout
Condition: Chỉ thực hiện nếu qrValue không rỗng
Expected ACK: 0x06 = PASS, 0x15 = FAIL
Result: FAIL → Dừng flow
```

#### **Bước 9: Lora Test**
```
Method: _detectorAdapter.ReadLoraAsync()
Timeout: _detectorAckTimeout
Validation: response.Payload == "1.0.H(\u0001)"
Expected Format:
  - TX Frame: Gửi đến Detector
  - RX Frame: Nhận từ Detector
  - Payload: "1.0.H(<SOH>)"
Result: FAIL → Dừng flow
```

#### **Bước 10: UART Off**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x00] 
}
Expected: G6TCommandId.RelayOutput
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần)
Result: FAIL → Dừng flow
Purpose: Tắt UART để chuẩn bị cho Button Test
```

#### **Bước 11: Calib Set OFF**
```
Command: _testOrchestrator.SetCalibPinAsync(false)
Expected: G6TCommandId.SetCalibPin
Timeout: _ackTimeout (3s)
Retry: Có (tối đa 2 lần)
Result: FAIL → Dừng flow
Purpose: Tắt Calib Pin để chuẩn bị cho Button Test
```

#### **Bước 12: Button Test (Có Retry)**
Thực hiện tối đa 2 lần (initial + 1 retry):

**12a. Activate Button**
```
Command: _testOrchestrator.ActivateTheButtonAsync()
Expected: G6TCommandId.ActivateTheButton
Timeout: _ackTimeout (3s)
```

**12b. Delay 2 Giây**
```
Action: await Task.Delay(TimeSpan.FromSeconds(2))
Purpose: Chờ thiết bị sẵn sàng
```

**12c. Phát Hiện ROI3 Red Blink**
```
Method: _ledDetectionService.DetectButtonRoi3RedAsync()
Input:
  - roi1: Vùng ROI chính
  - buttonRois: Danh sách các ROI nút bấm
  - Timeout: 5 giây
  - _ledDetectPollDelay: Độ trễ giữa các lần kiểm tra
Expected: Phát hiện LED đỏ blink 1 lần trong 5 giây
```

**Kết Quả Button Test:**
```
Pass: Cả Activate ACK và ROI3 Red Detection đều PASS → Tiếp tục WDI Test
Fail: Một trong hai FAIL → Retry (nếu còn lượt) hoặc Kết thúc
```

---

#### **Bước 13: WDI Test (Sau khi Button Test PASS)**

**13a. Delay 1 Giây**
```
Action: await Task.Delay(1000)
Purpose: Chờ ổn định sau Button Test
```

**13b. Send Close WDI ON**
```
Command: _testOrchestrator.SetWdiAsync(true)
Frame: 1F 2F 3F FF 00 04 01 EA
Expected: G6TCommandId.TestButton
Timeout: _ackTimeout (3s)
```

**13c. Detect 3 LED Blink 1 Lần**
```
Method: _ledDetectionService.DetectBellWdiBlinkAsync()
Input:
  - roi1: Vùng ROI chính
  - buttonRois: Danh sách các ROI nút bấm
  - expectedBlinkCount: 1 (expect exactly 1 blink)
  - Timeout: 5 giây
  - _ledDetectPollDelay: Độ trễ giữa các lần kiểm tra
Expected: Phát hiện 3 LED (Red, Green, Yellow) blink 1 lần
```

**13d. Close WDI OFF (Cleanup)**
```
Command: _testOrchestrator.SetWdiAsync(false)
Frame: 1F 2F 3F FF 00 04 00 EB
Purpose: Tắt WDI sau khi test (always executes)
```

**Kết Quả WDI Test:**
```
Pass: Close WDI ON ACK PASS + Detect 3 LED blink 1 lần → Kết thúc
Fail: Một trong hai FAIL → Kết thúc
Note: Close WDI OFF luôn được gọi trong finally block
```

---

### 2. RunButtonAndLoraTestsAsync - Quy Trình Sau Flash

Quy trình này được sử dụng sau khi RFP flash automation đã hoàn thành LED Test.

**Khác biệt với RunStartSequenceAsync:**
- **Bỏ qua**: Bước 3 (LED Test)
- **Bắt đầu từ**: Bước 4 (Button Test)
- **Lý do**: LED Test đã được thực hiện trong quá trình flash automation

**Các bước thực hiện:**
1. Kết nối G6T COM Port
2. Button Test (với retry)
3. Calib Set ON
4. UART On
5. Kết nối Detector COM Port
6. Lora Test

---

### 3. SendResetAsync - Reset Thiết Bị

Gửi các lệnh reset để đưa thiết bị về trạng thái ban đầu.

#### **Các Lệnh Reset (Có ACK):**

**Reset 1: Power Off**
```
Command: _testOrchestrator.PowerOffAsync()
Expected: G6TCommandId.PowerControl
Timeout: 2 giây
Retry: Có (tối đa 2 lần)
```

**Reset 2: Set Calib Pin OFF**
```
Command: _testOrchestrator.SetCalibPinAsync(false)
Expected: G6TCommandId.SetCalibPin
Timeout: 2 giây
Retry: Có (tối đa 2 lần)
```

**Reset 3: UART OFF**
```
Command: G6TCommand { 
  CommandId = G6TCommandId.RelayOutput, 
  Data = [0x05, 0x00] 
}
Expected: G6TCommandId.RelayOutput
Timeout: 2 giây
Retry: Có (tối đa 2 lần)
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
  - Thực hiện Activate + ROI3 Detection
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
OperationCanceledException:
  - User canceled: "[ACK][FAIL] {stepName} - canceled"
  - Timeout: "[ACK][FAIL] {stepName} - timeout"

TimeoutException / InvalidDataException / InvalidOperationException:
  - Message: "[ACK][FAIL] {stepName} - {ex.Message}"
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
[ACK][PASS/FAIL] {StepName} - Value={FormattedValue} (for Read commands)
[ACK][PASS/FAIL] {StepName} - ACK={0x06/0x15} (for Write commands)
[TRACE] {TraceLine} (nếu có)
```

### LED Detection Log
```
[ROI1][RESET]
[ROI1][RED] Detected / Not Detected
[ROI1][GREEN] Detected / Not Detected
[ROI1][YELLOW] Detected / Not Detected
[ROI1][BLINK] Detected / Not Detected
[ACK][PASS/FAIL] LED Test - ACK G6T={PASS/FAIL}, LED ROI={PASS/FAIL}
```

### Button ROI3 Detection Log
```
[ROI3][RED] Blink count: {count}/1
[ACK][PASS/FAIL] Button ROI3 Red Detect - {message}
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
7. **Write Serial**: Ghi serial number vào thiết bị
8. **Write QR**: Ghi QR code vào thiết bị (nếu có)
9. **Lora Test**: Kiểm tra Lora communication
10. **UART Off**: Tắt UART relay
11. **Calib Set OFF**: Tắt Calib Pin
12. **Button Test**: Tổng hợp Activate + ROI3 Detection
13. **Activate Button ACK**: Kích hoạt nút bấm
14. **Button ROI3 Red Detect**: Phát hiện LED đỏ blink trong ROI3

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
  ├─ Power On (ACK)
  └─ LED Detection (ROI1)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[4] UART On (ACK, Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[5] Calib Set ON (ACK, Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[6] Connect Detector COM
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[7] Write Serial (ACK)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
  Delay 1s
  ↓
[8] Write QR (ACK) - if QR exists
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
  Delay 1s
  ↓
[9] Lora Test
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[10] UART Off (ACK, Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[11] Calib Set OFF (ACK, Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[12] Button Test (Retry x2)
  ├─ Activate Button (ACK)
  ├─ Delay 2s
  └─ ROI3 Red Detection
  ↓
END (Return all results)
```

### RunButtonAndLoraTestsAsync Flow
```
START
  ↓
[1] Connect G6T COM
  ↓
[2] Button Test (Retry x2)
  ├─ Activate Button (ACK)
  ├─ Delay 2s
  └─ ROI3 Red Detection
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[3] Calib Set ON (ACK, Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[4] UART On (ACK, Retry x2)
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[5] Connect Detector COM
  ↓
  PASS? → NO → STOP (Return results)
  ↓ YES
[6] Lora Test
  ↓
END (Return all results)
```

---

## Lưu Ý Quan Trọng

### 1. Không Hỗ Trợ RunAfterFlashAsync
```csharp
public Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(...)
{
    throw new NotSupportedException(
        "Button device does not use RunAfterFlashAsync. " +
        "Use RunButtonAndLoraTestsAsync instead.");
}
```

### 2. Camera Preview Bắt Buộc
- Camera phải được khởi động trước khi detect LED
- Kiểm tra `_cameraPreview.IsRunning` trước khi bắt đầu

### 3. ROI Configuration
- **roi1**: Vùng ROI chính (bắt buộc)
- **buttonRois**: Danh sách các ROI nút bấm (optional)
- Được sử dụng trong LED Detection và ROI3 Detection

### 4. Timeout Configuration
- Tất cả timeout có thể cấu hình qua constructor
- ACK timeout mặc định: 3 giây
- Detector ACK timeout: Có thể khác với G6T ACK timeout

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

**RunButtonAndLoraTestsAsync:**
- Sau khi flash automation hoàn thành
- LED Test đã được thực hiện trong flash automation
- Chỉ cần kiểm tra Button và Lora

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
var results = await _buttonDeviceTestService.RunStartSequenceAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: mainRoi,
    deviceType: "Button",
    buttonRois: buttonRoiList,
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

### Ví Dụ 2: Test Sau Flash
```csharp
var results = await _buttonDeviceTestService.RunButtonAndLoraTestsAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: mainRoi,
    buttonRois: buttonRoiList,
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 3: Reset Thiết Bị
```csharp
var results = await _buttonDeviceTestService.SendResetAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 4: Chuẩn Bị Khi Kết Nối
```csharp
await _buttonDeviceTestService.PrepareOnConnectAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

---

## Tổng Kết

ButtonDeviceTestService cung cấp một quy trình test hoàn chỉnh và linh hoạt cho thiết bị nút bấm:

✅ **Tự động hóa đầy đủ**: Từ kết nối đến test cuối cùng
✅ **Retry mechanism**: Tự động retry khi gặp lỗi tạm thời
✅ **Exception handling**: Xử lý đầy đủ các loại exception
✅ **Progress reporting**: Báo cáo chi tiết từng bước
✅ **Cancellation support**: Có thể cancel bất kỳ lúc nào
✅ **Flexible workflows**: Nhiều quy trình cho các tình huống khác nhau
✅ **Detailed logging**: Log chi tiết TX/RX frames và kết quả

