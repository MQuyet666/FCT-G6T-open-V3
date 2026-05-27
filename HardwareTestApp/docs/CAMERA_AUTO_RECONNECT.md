# Camera Auto-Fallback System

## Tổng quan

Hệ thống camera có cơ chế **tự động chuyển đổi camera** (camera fallback) khi phát hiện mất kết nối. Thay vì cố gắng kết nối lại cùng một camera, hệ thống sẽ tự động chuyển sang camera tiếp theo trong danh sách fallback.

## Cơ chế hoạt động

### 1. Phát hiện mất kết nối (Timeout)

Hệ thống có một tiến trình ngầm (`MonitorCameraConnectionAsync` trong `CameraFallbackManager`) liên tục theo dõi thời gian nhận được frame ảnh cuối cùng. Nếu sau **5 giây** mà không nhận được bất kỳ frame ảnh mới nào từ camera, hệ thống sẽ xác định là camera đang bị mất kết nối.

### 2. Tự động chuyển sang camera tiếp theo (Camera Fallback)

Khi phát hiện camera hiện tại bị mất kết nối, hệ thống sẽ:

1. **Dừng camera hiện tại** - Đóng kết nối với camera đang bị lỗi
2. **Chuyển sang camera tiếp theo** - Thử khởi động camera tiếp theo trong danh sách `FallbackCameras`
3. **Thử tất cả các camera** - Nếu camera tiếp theo cũng thất bại, tiếp tục thử các camera còn lại

### 3. Danh sách Camera Fallback

Danh sách các camera được cấu hình trong `camera.json`:

```json
{
  "FallbackCameras": ["sdk", "1", "2", "0"]
}
```

**Ý nghĩa:**
- `"sdk"` = DVP Camera (Daheng SDK)
- `"1"`, `"2"`, `"0"` = USB Camera với index tương ứng

**Thứ tự ưu tiên:** SDK → Camera 1 → Camera 2 → Camera 0

Khi camera SDK bị mất kết nối, hệ thống sẽ tự động chuyển sang Camera 1. Nếu Camera 1 cũng thất bại, chuyển sang Camera 2, và cuối cùng là Camera 0.

### 4. Ngừng hoạt động nếu tất cả camera thất bại

Nếu hệ thống đã thử tất cả các camera trong danh sách mà vẫn không thành công, nó sẽ:
- Đánh dấu trạng thái `IsRunning = false`
- Kết thúc tiến trình theo dõi
- Các chức năng test dùng camera sau đó nếu gọi tới sẽ văng lỗi hoặc báo Fail với thông báo "Camera chưa được khởi động hoặc đã ngừng hoạt động"

## Cấu hình

### File: `config/camera.json`

```json
{
  "DeviceIndex": 0,
  "UsbDeviceIndex": 1,
  "Width": 1280,
  "Height": 720,
  "TargetFps": 30,
  "EnableAutoReconnect": true,
  "MaxReconnectAttempts": 3,
  "ReconnectDelayMs": 2000,
  "FallbackCameras": ["sdk", "1", "2", "0"]
}
```

### Các thông số quan trọng:

| Tham số | Kiểu | Mặc định | Mô tả |
|---------|------|----------|-------|
| `EnableAutoReconnect` | bool | true | Bật/tắt tính năng tự động chuyển đổi camera |
| `MaxReconnectAttempts` | int | 3 | (Không còn sử dụng trong cơ chế fallback mới, giữ để tương thích) |
| `ReconnectDelayMs` | int | 2000 | Thời gian chờ (ms) giữa các lần thử chuyển camera |
| `FallbackCameras` | string[] | ["sdk","1","2","0"] | Danh sách camera theo thứ tự ưu tiên |

## Kiến trúc

### CameraFallbackManager

Class chính quản lý việc chuyển đổi camera:

```
CameraFallbackManager (ICameraService)
├── MonitorCameraConnectionAsync() - Theo dõi kết nối camera
├── TryFallbackToNextCameraAsync() - Chuyển sang camera tiếp theo
├── TryStartCamera(index) - Thử khởi động một camera cụ thể
└── OnFrameReady() - Xử lý frame từ camera hiện tại
```

### Camera Adapters

- **SdkCameraAdapter**: Adapter cho DVP Camera (Daheng SDK)
- **OpenCvCameraAdapter**: Adapter cho USB Camera (DirectShow/OpenCV)

**Lưu ý:** Các adapter này không còn chứa logic auto-reconnect. Logic đó đã được chuyển lên `CameraFallbackManager`.

## Luồng hoạt động

```
1. Khởi động → CameraFallbackManager.StartPreview()
   ↓
2. Thử camera đầu tiên trong FallbackCameras (ví dụ: "sdk")
   ↓
3. Camera hoạt động bình thường, nhận frame liên tục
   ↓
4. [Mất kết nối] Không nhận frame trong 5 giây
   ↓
5. MonitorCameraConnectionAsync phát hiện timeout
   ↓
6. TryFallbackToNextCameraAsync() được gọi
   ↓
7. Dừng camera hiện tại (sdk)
   ↓
8. Thử camera tiếp theo (camera "1")
   ↓
9a. Thành công → Tiếp tục hoạt động với camera mới
9b. Thất bại → Thử camera tiếp theo ("2", rồi "0")
   ↓
10. Nếu tất cả thất bại → IsRunning = false, dừng hệ thống
```

## Logging

Hệ thống ghi log chi tiết về quá trình chuyển đổi camera:

```
[Info] Khởi tạo CameraFallbackManager với danh sách fallback: sdk → 1 → 2 → 0
[Info] Đang thử khởi động camera: sdk
[Info] Đã khởi động thành công camera: sdk
[Warning] Camera sdk bị mất kết nối (không nhận frame trong 5.2s). Đang chuyển sang camera tiếp theo...
[Info] Đang thử chuyển sang camera: 1 (index 2/4)
[Info] Đã chuyển thành công sang camera: 1
```

## Ví dụ sử dụng

### Kịch bản 1: Camera SDK bị rút dây
1. Camera SDK đang hoạt động bình thường
2. Người dùng vô tình rút dây camera SDK
3. Sau 5 giây không có frame, hệ thống phát hiện mất kết nối
4. Hệ thống tự động chuyển sang Camera 1 (USB)
5. Camera 1 hoạt động → Hệ thống tiếp tục test với Camera 1

### Kịch bản 2: Tất cả camera USB bị lỗi
1. Đang chạy Camera 1
2. Camera 1 bị mất kết nối
3. Hệ thống thử Camera 2 → Thất bại
4. Hệ thống thử Camera 0 → Thất bại
5. Hệ thống thử quay lại SDK → Thành công
6. Tiếp tục hoạt động với SDK

### Kịch bản 3: Cấu hình chỉ USB cameras

```json
{
  "EnableAutoReconnect": true,
  "ReconnectDelayMs": 1000,
  "FallbackCameras": ["1", "0"]
}
```

Hệ thống sẽ chỉ chuyển đổi giữa Camera 1 và Camera 0, không sử dụng SDK.

### Kịch bản 4: Ưu tiên USB camera trước

```json
{
  "EnableAutoReconnect": true,
  "ReconnectDelayMs": 2000,
  "FallbackCameras": ["1", "sdk", "0"]
}
```

Thứ tự: Camera 1 → SDK → Camera 0

## Lưu ý kỹ thuật

### Thread-safe
- Tất cả các thao tác với camera hiện tại được bảo vệ bằng `lock (_sync)`
- Không gây race condition

### Dispose pattern
- Camera cũ được dispose đúng cách trước khi chuyển sang camera mới
- Không gây memory leak

### Event forwarding
- `CameraFallbackManager` forward event `FrameReady` từ camera hiện tại lên các subscriber
- Các service khác không cần biết camera nào đang được sử dụng

### Cancellation support
- Hỗ trợ hủy bỏ quá trình monitor thông qua `CancellationToken`
- Cleanup tài nguyên đúng cách khi dừng

## Troubleshooting

### Camera không tự động chuyển đổi

**Nguyên nhân có thể:**
- `EnableAutoReconnect = false` trong config
- Tất cả camera trong danh sách đều không khả dụng
- Driver camera chưa được cài đặt

**Giải pháp:**
1. Kiểm tra `EnableAutoReconnect = true` trong `camera.json`
2. Kiểm tra log để xem camera nào đang được thử
3. Đảm bảo ít nhất một camera trong danh sách `FallbackCameras` có thể hoạt động
4. Kiểm tra driver camera đã được cài đặt đúng

### Chuyển đổi quá chậm

**Nguyên nhân:**
- `ReconnectDelayMs` quá lớn
- Camera cần thời gian khởi động lâu

**Giải pháp:**
- Giảm `ReconnectDelayMs` xuống (ví dụ: 1000ms)
- Lưu ý: Giá trị quá nhỏ có thể gây ra nhiều lần thử không cần thiết

### Tất cả camera đều thất bại

**Nguyên nhân:**
- Không có camera nào được cắm
- Driver camera bị lỗi
- Cấu hình `FallbackCameras` không đúng

**Giải pháp:**
1. Kiểm tra kết nối vật lý của các camera
2. Kiểm tra driver camera đã được cài đặt đúng
3. Xem log chi tiết để biết lỗi cụ thể của từng camera
4. Thử test từng camera riêng lẻ bằng phần mềm khác (AmCap, Camera app)

### Camera chuyển đổi liên tục

**Nguyên nhân:**
- Camera không ổn định, liên tục mất kết nối
- Timeout 5 giây quá ngắn cho camera chậm

**Giải pháp:**
- Kiểm tra chất lượng dây USB và cổng USB
- Thay dây USB hoặc đổi cổng USB khác
- Cập nhật driver camera

## Code Reference

### CameraFallbackManager.cs
- `MonitorCameraConnectionAsync()`: Giám sát kết nối camera
- `TryFallbackToNextCameraAsync()`: Thử chuyển sang camera tiếp theo
- `TryStartCamera(index)`: Khởi động một camera cụ thể
- `OnFrameReady()`: Forward event từ camera hiện tại

### SdkCameraAdapter.cs
- Adapter cho DVP Camera (Daheng SDK)
- Không còn chứa logic auto-reconnect

### OpenCvCameraAdapter.cs
- Adapter cho USB Camera (DirectShow/OpenCV)
- Không còn chứa logic auto-reconnect

### CameraConfig.cs
- Định nghĩa thuộc tính `FallbackCameras`
- Giá trị mặc định: `["sdk", "1", "2", "0"]`

### CameraServiceFactory.cs
- Tạo `CameraFallbackManager` với cấu hình từ `camera.json`
- Phương thức `CreateLegacy()` vẫn tồn tại để tương thích ngược (deprecated)
