# Cập nhật Flow Test cho Thiết bị Chuông Đèn (Bell Device)

## Tóm tắt thay đổi

Đã sửa lại toàn bộ flow test cho thiết bị chuông đèn theo yêu cầu mới:

### Flow test mới:

1. **Power On + LED Test**
   - PC gửi lệnh Power On (0x01) tới G6T
   - Camera detect LED tại ROI2 và ROI3
   - PASS nếu detect được hết các LED (ROI3=Green+Orange, ROI2=Blue+Red)

2. **Button Test** (Test nút nhấn thường)
   - PC gửi lệnh TestButton (0x02, DATA=0x00) tới G6T
   - Chờ ACK từ G6T trong 15 giây
   - Retry 1 lần nếu fail

### Các thay đổi chính:

#### 1. BellDeviceTestService.cs
- **Loại bỏ**: Không còn sử dụng DT COM (RS485) để giao tiếp với GL302A
- **Loại bỏ**: LED Self Test (0x10) qua RS485
- **Loại bỏ**: Buzzer Self Test (0x11) qua RS485
- **Thêm mới**: LED Test chỉ dựa vào Camera detection
- **Thêm mới**: Button Test với timeout 15s và retry 1 lần
- **Giữ lại**: Interface methods `ConnectDetectorAsync` và `DisconnectDetectorAsync` nhưng không làm gì (return Task.CompletedTask)

#### 2. Mainform.cs
- **Cập nhật**: Bell device không yêu cầu chọn DT COM
- **Validation**: Chỉ kiểm tra DT COM cho smoke, heat, button devices

#### 3. bell-test-cases.json
- **Cập nhật**: Test case "LED Test" - chỉ Power On + Camera detect
- **Cập nhật**: Test case "Button Test" (thay thế "Buzzer Test") - TestButton 0x02 với timeout 15s

## Chi tiết kỹ thuật

### Lệnh giao tiếp

| STT | Lệnh | Target | Command ID | Data | Timeout | Retry | Mục đích |
|-----|------|--------|------------|------|---------|-------|----------|
| 1 | Power On | G6T | 0x01 | 0x01 | 3s | 0 | Cấp nguồn |
| 2 | TestButton | G6T | 0x02 | 0x00 | 15s | 1 | Test nút nhấn |

### Camera Detection

- **ROI2**: Blue + Red
- **ROI3**: Green + Orange
- **Timeout**: Theo cấu hình `_ledDetectTimeout`
- **Poll delay**: Theo cấu hình `_ledDetectPollDelay`

## Test Flow Diagram

```
START
  │
  ├─> [1] Connect G6T COM
  │
  ├─> [2] Start Camera Preview
  │
  ├─> [3] Power On + LED Detection
  │     ├─> Send Power On (0x01) to G6T
  │     ├─> Wait ACK from G6T (3s)
  │     └─> Camera detect ROI2 & ROI3
  │           ├─> PASS: All LEDs detected
  │           └─> FAIL: Missing LEDs → STOP
  │
  ├─> [4] Button Test
  │     ├─> Send TestButton (0x02) to G6T
  │     ├─> Wait ACK from G6T (15s)
  │     ├─> FAIL → Retry once (delay 2s)
  │     └─> PASS/FAIL
  │
  └─> END
```

## Kết quả

- ✅ Build thành công
- ✅ Loại bỏ dependency vào DT COM cho Bell device
- ✅ Đơn giản hóa flow test
- ✅ Tăng timeout cho Button Test lên 15s
- ✅ Giữ nguyên interface compatibility

## Files đã thay đổi

1. `HardwareTestApp/src/Application/Services/BellDeviceTestService.cs`
2. `HardwareTestApp/src/Presentation/Forms/Mainform.cs`
3. `HardwareTestApp/config/bell-test-cases.json`

## Lưu ý

- Bell device không cần DT COM nữa, chỉ cần G6T COM
- LED Test hoàn toàn dựa vào camera detection, không gửi lệnh qua RS485
- Button Test timeout tăng từ 3s lên 15s theo yêu cầu
