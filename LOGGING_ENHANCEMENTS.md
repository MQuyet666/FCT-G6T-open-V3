# Logging Enhancements for Button Test Debugging

## Mục đích
Thêm logging chi tiết để debug vấn đề bản tin Button Test (0x02) trong Bell Device Test.

## Các thay đổi đã thực hiện

### 1. BellDeviceTestService.cs - Button Test Section
**Vị trí**: Step 5 - Button Test (dòng ~290-350)

**Logging đã thêm**:
- `[DEBUG]` Thông báo trước khi gửi command
- `[DEBUG]` Chi tiết response: Port, IsOpen status
- `[DEBUG]` TX Frame (hex format)
- `[DEBUG]` RX Frame (hex format)
- `[DEBUG]` Parsed response: CommandId, Status, IsSuccess
- `[DEBUG]` Exception details (type, message, inner exception)
- `[INFO]` Chi tiết khi retry (bao gồm TX/RX frames)

**Ví dụ output**:
```
[DEBUG] Button Test - attempt 1: Sending TestButton 0x02 command...
[DEBUG] Button Test RX - Port: COM3, IsOpen: True
[DEBUG] Button Test TX Frame: 1F 2F 3F FF 00 02 00 FD
[DEBUG] Button Test RX Frame: 1F 2F 3F FF 01 02 00 FC
[DEBUG] Button Test Response - CommandId: 0x02 (expected: 0x02), Status: 0x00, IsSuccess: True
[ACK][PASS] Button Test - G6T TestButton 0x02 ACK OK (CommandId=0x02, Status=0x00)
```

### 2. G6TAdapter.cs - SendCommandAsync Method
**Vị trí**: Receive loop (dòng ~140-180)

**Logging đã thêm**:
- `[WARNING]` Chi tiết khi response quá ngắn
- `[DEBUG]` Thông tin parse thành công
- `[WARNING]` Chi tiết khi parse failed
- `[WARNING]` Chi tiết khi command ID mismatch
- `[ERROR]` Chi tiết khi timeout (bao gồm số lần retry)
- `[ERROR]` Last exception message trước khi throw

**Ví dụ output khi có lỗi**:
```
[WARNING] G6T RX [COM3] attempt 1: Response quá ngắn: 5 bytes | [PORT][COM3] IsOpen=True | [TX][COM3] 1F 2F 3F FF 00 02 00 FD | [RX][COM3] 1F 2F 3F FF 01
[WARNING] G6T RX [COM3] attempt 1: ACK command mismatch — expected 0x02, got 0x07 | [PORT][COM3] IsOpen=True | [TX][COM3] 1F 2F 3F FF 00 02 00 FD | [RX][COM3] 1F 2F 3F FF 01 07 00 F8
[ERROR] G6T SendCommandAsync [COM3]: ACK timeout after 3 attempts | [PORT][COM3] IsOpen=True | [TX][COM3] 1F 2F 3F FF 00 02 00 FD | [RX][COM3] <empty>
```

### 3. G6TAdapter.cs - ParseResponse Method
**Vị trí**: ParseResponse method (dòng ~330-370)

**Logging đã thêm**:
- `[DEBUG]` Thông tin frame đang parse
- `[WARNING]` Chi tiết khi header không hợp lệ (hiển thị expected vs actual)
- `[WARNING]` Chi tiết khi BCC không khớp
- `[WARNING]` Chi tiết khi direction byte không hợp lệ
- `[DEBUG]` Thông tin parse thành công với CommandId và Status

**Ví dụ output**:
```
[DEBUG] G6T ParseResponse [COM3]: Parsing 8 bytes - 1F 2F 3F FF 01 02 00 FC
[DEBUG] G6T ParseResponse [COM3]: Success - CommandId=0x02, Status=0x00
```

## Cách sử dụng

### 1. Kiểm tra log khi test Bell Device
Khi chạy test Bell Device, bạn sẽ thấy các log chi tiết trong:
- **UI Progress**: Hiển thị `[DEBUG]`, `[INFO]`, `[ACK]` messages
- **Log file**: Tất cả log levels (DEBUG, INFO, WARNING, ERROR)

### 2. Phân tích vấn đề
Dựa vào log, bạn có thể xác định:

**a) Command ID mismatch**:
```
[WARNING] ACK command mismatch — expected 0x02, got 0x07
```
→ G6T trả về command khác (có thể là response của lệnh trước)

**b) Status không thành công**:
```
[DEBUG] Button Test Response - CommandId: 0x02, Status: 0x01, IsSuccess: False
```
→ G6T nhận được lệnh nhưng thực thi thất bại

**c) Timeout**:
```
[ERROR] ACK timeout after 3 attempts
```
→ Không nhận được response từ G6T

**d) Frame bị lỗi**:
```
[WARNING] BCC không khớp — expected 0xFC, got 0xFD
```
→ Dữ liệu bị lỗi trong quá trình truyền

**e) Response quá ngắn**:
```
[WARNING] Response quá ngắn: 5 bytes
```
→ Frame chưa nhận đủ hoặc bị cắt

## Các vấn đề có thể phát hiện

1. **Buffer không được clear**: Nhận được response của lệnh cũ
2. **Timing issue**: G6T chưa kịp xử lý lệnh mới
3. **Hardware issue**: Dữ liệu bị lỗi (BCC mismatch)
4. **Protocol issue**: G6T trả về command ID không đúng
5. **Timeout issue**: G6T không response hoặc response quá chậm

## Bước tiếp theo

Sau khi có log chi tiết, có thể:
1. **Thêm buffer clearing** trước khi gửi TestButton
2. **Tăng delay** giữa các lệnh
3. **Tạo parser riêng** cho TestButton (như ActivateTheButton)
4. **Điều chỉnh timeout** và retry logic
5. **Kiểm tra hardware** nếu thường xuyên có BCC mismatch

## Lưu ý

- Logging level DEBUG cần được enable trong appsettings.json
- Log có thể ảnh hưởng nhẹ đến performance (do string formatting)
- Nên disable DEBUG logging trong production build
