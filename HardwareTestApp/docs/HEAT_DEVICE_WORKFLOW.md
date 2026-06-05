# Luồng Hoạt Động Thiết Bị Đầu Báo Nhiệt (Heat Device)

## Tổng Quan
Tài liệu này mô tả chi tiết luồng hoạt động kiểm tra thiết bị đầu báo nhiệt trong hệ thống FCT-G6T.

## Kiến Trúc Service

### HeatDeviceTestService
- **Namespace**: `FCT.G6T.Application.Services`
- **Interface**: `IHeatDeviceTestService`
- **Base Class**: `SmokeDeviceTestService`
- **Dependencies**: Kế thừa từ SmokeDeviceTestService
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

## Quan Hệ Kế Thừa

### HeatDeviceTestService extends SmokeDeviceTestService

HeatDeviceTestService kế thừa toàn bộ logic từ SmokeDeviceTestService và chỉ override 2 phương thức:

#### **1. ReadDetectorValueAsync()**
```csharp
protected override Task<DetectorResponse> ReadDetectorValueAsync(CancellationToken ct)
{
    return _detectorAdapter.ReadTemperatureAsync(ct);
}
```
- **Khác biệt**: Sử dụng `ReadTemperatureAsync()` thay vì `ReadSmokeAsync()`
- **Mục đích**: Đọc giá trị nhiệt độ từ detector

#### **2. ValidateDetectorValueResponse()**
```csharp
protected override bool ValidateDetectorValueResponse(DetectorResponse response)
{
    return response.Payload.StartsWith("1.0.3(", StringComparison.Ordinal) &&
           response.Payload.EndsWith(")", StringComparison.Ordinal);
}
```
- **Khác biệt**: Validate format "1.0.3(<value>)" thay vì "1.0.4(<value>)"
- **Mục đích**: Kiểm tra format response của detector nhiệt

---

## Luồng Hoạt Động Chính

### 1. RunStartSequenceAsync - Quy Trình Khởi Động Đầy Đủ

**Luồng hoạt động giống hệt SmokeDeviceTestService**, chỉ khác ở:

#### **Bước 10: Read Temperature Value (Thay vì Read Smoke Value)**
```
Method: _detectorAdapter.ReadTemperatureAsync()
Timeout: _detectorAckTimeout (2s)
Validation: 
  - response.Payload.StartsWith("1.0.3(")
  - response.Payload.EndsWith(")")
Expected Format: "1.0.3(<temperature_value>)"
Result: FAIL → Tắt UART/Calib, Dừng flow
```

**Các bước khác:**
1. Kết nối G6T COM Port
2. Khởi động Camera Preview
3. LED Test (Power On + LED Detection song song)
4. UART On
5. Calib Set ON
6. Kết nối Detector COM Port
7. Write Serial
8. Write QR (nếu có)
9. Lora Test
10. **Read Temperature Value** ← Khác biệt duy nhất
11. UART Off
12. Calib Set OFF
13. Button Test

---

### 2. RunAfterFlashAsync - Quy Trình Sau Flash

**Luồng hoạt động giống hệt SmokeDeviceTestService**, chỉ khác ở:

#### **Bước 7: Read Temperature Value (Thay vì Read Smoke Value)**
```
Method: _detectorAdapter.ReadTemperatureAsync()
Validation: Payload starts with "1.0.3(" and ends with ")"
Result: Trả về kết quả (PASS hoặc FAIL)
```

**Các bước khác:**
1. Kết nối G6T COM Port
2. Button Test (Có Retry)
3. UART On
4. Calib Set ON
5. Kết nối Detector COM
6. Lora Test
7. **Read Temperature Value** ← Khác biệt duy nhất

---

### 3. SendResetAsync - Reset Thiết Bị

**Giống hệt SmokeDeviceTestService**

#### **Các Lệnh Reset (Có ACK):**
1. Power Off (timeout 2s, retry x2)
2. Set Calib Pin OFF (timeout 2s, retry x2)
3. UART OFF (timeout 2s, retry x2)

---

### 4. PrepareOnConnectAsync - Chuẩn Bị Khi Kết Nối

**Giống hệt SmokeDeviceTestService**

#### **Các Lệnh Reset (No ACK):**
1. Power Off (No ACK)
2. Set Calib Pin OFF (No ACK)
3. UART OFF (No ACK)

---

## So Sánh Với Smoke Device

### Điểm Giống
- ✅ Toàn bộ luồng hoạt động
- ✅ Tất cả các bước test
- ✅ Retry mechanism
- ✅ Exception handling
- ✅ Progress reporting
- ✅ Timeout configuration
- ✅ COM port validation

### Điểm Khác

| Aspect | Smoke Device | Heat Device |
|--------|--------------|-------------|
| **Read Method** | `ReadSmokeAsync()` | `ReadTemperatureAsync()` |
| **Payload Format** | `"1.0.4(<value>)"` | `"1.0.3(<value>)"` |
| **Device Type** | "smoke" | "heat" |
| **Detector Label** | "đầu báo khói" | "đầu báo nhiệt" |

---

## Cơ Chế Retry

**Giống hệt SmokeDeviceTestService**

### ExecuteCommandStepWithRetryAsync
```
Max Attempts: 2 (initial + 1 retry)
Delay Between Retries: 150ms
```

### Button Test Retry
```
Max Attempts: 2 (initial + 1 retry)
Delay Between Retries: 150ms
```

---

## Xử Lý Exception

**Giống hệt SmokeDeviceTestService**

### G6T Command Exceptions
- OperationCanceledException
- TimeoutException
- InvalidDataException
- HardwareException

### Detector Command Exceptions
- TimeoutException
- InvalidDataException
- InvalidOperationException
- ArgumentException

### Detector Connection Exceptions
- InvalidOperationException
- HardwareException
- UnauthorizedAccessException
- IOException

---

## Format Log Message

**Giống hệt SmokeDeviceTestService**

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

**Giống hệt SmokeDeviceTestService**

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
10. **Read Value Test**: Đọc giá trị nhiệt độ từ detector ← Khác biệt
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
[10] Read Temperature Value ← Khác biệt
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
[7] Read Temperature Value ← Khác biệt
  ↓
END (Return all results)
```

---

## Lưu Ý Quan Trọng

### 1. Kế Thừa Từ SmokeDeviceTestService
- HeatDeviceTestService kế thừa toàn bộ logic từ SmokeDeviceTestService
- Chỉ override 2 phương thức: `ReadDetectorValueAsync()` và `ValidateDetectorValueResponse()`
- Tất cả các phương thức khác hoạt động giống hệt Smoke Device

### 2. Khác Biệt Chính
- **Read Method**: Sử dụng `ReadTemperatureAsync()` thay vì `ReadSmokeAsync()`
- **Payload Format**: "1.0.3(<value>)" thay vì "1.0.4(<value>)"
- **Device Type**: "heat" thay vì "smoke"

### 3. Camera Preview Bắt Buộc
- Camera phải được khởi động trước khi detect LED
- Kiểm tra `_cameraPreview.IsRunning` trước khi bắt đầu

### 4. COM Port Validation
- G6T COM và Detector COM không được trùng nhau
- Kiểm tra trước khi kết nối

### 5. Timeout Configuration
- G6T ACK timeout: 3 giây
- Detector ACK timeout: 2 giây
- Button Test timeout: 15 giây

### 6. Progress Reporting
- Sử dụng `IProgress<string>` để báo cáo tiến trình
- Format: `[STEP]`, `[SENDING]`, `[WAITING]`, `[ACK]`, `[INFO]`
- Có thể null nếu không cần báo cáo

### 7. Cancellation Support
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
- Chỉ cần kiểm tra Button, Lora và Read Temperature Value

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
var results = await _heatDeviceTestService.RunStartSequenceAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: mainRoi,
    deviceType: "heat",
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
var results = await _heatDeviceTestService.RunAfterFlashAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    deviceType: "heat",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 3: Reset Thiết Bị
```csharp
var results = await _heatDeviceTestService.SendResetAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

### Ví Dụ 4: Chuẩn Bị Khi Kết Nối
```csharp
await _heatDeviceTestService.PrepareOnConnectAsync(
    g6tComPort: "COM3",
    progress: progressReporter,
    ct: cancellationToken
);
```

---

## Code Implementation

### HeatDeviceTestService.cs
```csharp
public class HeatDeviceTestService : SmokeDeviceTestService, IHeatDeviceTestService
{
    public HeatDeviceTestService(
        TestOrchestrator testOrchestrator,
        IG6TAdapter g6tAdapter,
        IDetectorAdapter detectorAdapter,
        ICameraPreviewAppService cameraPreview,
        ILedDetectionService ledDetectionService,
        ILogger<SmokeDeviceTestService> logger,
        int g6tBaudRate,
        int detectorBaudRate,
        TimeSpan ackTimeout,
        TimeSpan detectorAckTimeout,
        TimeSpan ledDetectTimeout,
        TimeSpan buttonTestTimeout,
        TimeSpan ledDetectPollDelay)
        : base(
            testOrchestrator,
            g6tAdapter,
            detectorAdapter,
            cameraPreview,
            ledDetectionService,
            logger,
            g6tBaudRate,
            detectorBaudRate,
            ackTimeout,
            detectorAckTimeout,
            ledDetectTimeout,
            buttonTestTimeout,
            ledDetectPollDelay)
    {
    }

    // Override: Đọc giá trị nhiệt độ thay vì khói
    protected override Task<DetectorResponse> ReadDetectorValueAsync(CancellationToken ct)
    {
        return _detectorAdapter.ReadTemperatureAsync(ct);
    }

    // Override: Validate format "1.0.3(<value>)" thay vì "1.0.4(<value>)"
    protected override bool ValidateDetectorValueResponse(DetectorResponse response)
    {
        return response.Payload.StartsWith("1.0.3(", StringComparison.Ordinal) &&
               response.Payload.EndsWith(")", StringComparison.Ordinal);
    }
}
```

---

## Tổng Kết

HeatDeviceTestService cung cấp một quy trình test hoàn chỉnh và linh hoạt cho thiết bị đầu báo nhiệt:

✅ **Kế thừa từ Smoke Device**: Tái sử dụng toàn bộ logic đã được test
✅ **Override tối thiểu**: Chỉ thay đổi 2 phương thức cần thiết
✅ **Tự động hóa đầy đủ**: Từ kết nối đến test cuối cùng
✅ **Retry mechanism**: Tự động retry khi gặp lỗi tạm thời
✅ **Exception handling**: Xử lý đầy đủ các loại exception
✅ **Progress reporting**: Báo cáo chi tiết từng bước
✅ **Cancellation support**: Có thể cancel bất kỳ lúc nào
✅ **Flexible workflows**: Nhiều quy trình cho các tình huống khác nhau
✅ **Detailed logging**: Log chi tiết TX/RX frames và kết quả
✅ **Temperature reading**: Đọc giá trị nhiệt độ từ detector
