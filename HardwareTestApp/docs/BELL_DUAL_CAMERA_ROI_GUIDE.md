# Bell Dual Camera ROI Guide

## Tổng quan

Thiết bị Bell (Chuông Đèn) sử dụng **2 camera đồng thời** với **3 ROI** để phát hiện LED:

- **Camera 1 (trên)**: ROI2 (Blue+Red), ROI3 (Green+Orange)
- **Camera 2 (dưới)**: ROI1 (Red)

## Kiến trúc

### Clean Architecture 5 Layers

```
Presentation (BellCameraPreviewControl)
    ↓
Application (IBellDualCameraService)
    ↓
Infrastructure (BellDualCameraService)
    ↓
Domain (BellCameraConfig, ROI models)
```

### Các file chính

| File | Layer | Mô tả |
|------|-------|-------|
| `BellCameraPreviewControl.cs` | Presentation | UI control hiển thị 2 camera với split view 50/50 |
| `IBellDualCameraService.cs` | Application | Interface cho dual camera service |
| `BellDualCameraService.cs` | Infrastructure | Implementation quản lý 2 camera đồng thời |
| `BellCameraConfig.cs` | Domain | Model cấu hình 2 camera |
| `bell-camera.json` | Config | Cấu hình camera (resolution, FPS, fallback) |
| `roi-settings.json` | Config | Vị trí ROI (tỉ lệ %, auto-scale) |

## Chức năng ROI

### 1. Drag & Drop (Di chuyển ROI)

**Cách sử dụng:**
- Click và giữ chuột bên trong ROI
- Kéo ROI đến vị trí mới
- Thả chuột để lưu vị trí

**Ràng buộc:**
- ROI không thể di chuyển ra ngoài khung camera
- Vị trí được tự động clamp vào biên

### 2. Resize (Thay đổi kích thước)

**8 resize handles:**
- **4 góc**: TopLeft, TopRight, BottomLeft, BottomRight
- **4 cạnh**: Left, Right, Top, Bottom

**Cách sử dụng:**
- Di chuột đến góc hoặc cạnh của ROI
- Con trỏ chuột sẽ đổi thành resize cursor
- Click và kéo để thay đổi kích thước
- Thả chuột để lưu kích thước mới

**Ràng buộc:**
- Kích thước tối thiểu: **20x20 pixels**
- ROI không thể resize ra ngoài khung camera

### 3. Visual Feedback

**Màu sắc ROI:**
- 🟢 **Xanh lá (Lime)**: LED được phát hiện đúng
- 🔴 **Đỏ (Red)**: LED không được phát hiện hoặc sai màu

**Resize handles:**
- Hình vuông nhỏ màu trắng viền màu ROI
- Kích thước: 6x6 pixels
- Hiển thị ở 8 vị trí (4 góc + 4 cạnh)

**Cursor:**
- `SizeAll` (✥): Khi hover bên trong ROI (drag mode)
- `SizeNWSE` (⤡): Khi hover góc TopLeft/BottomRight
- `SizeNESW` (⤢): Khi hover góc TopRight/BottomLeft
- `SizeWE` (↔): Khi hover cạnh Left/Right
- `SizeNS` (↕): Khi hover cạnh Top/Bottom

## Lưu và Load ROI

### Load ROI từ Config

**Khi khởi tạo control:**
```csharp
private void ApplyBellRoiLayout()
{
    var layout = _roiSettingsService.GetLayout("bell", Size.Empty);
    
    if (layout.IsMultiRoi && layout.MultiRois.Count >= 3)
    {
        _roi1SourceRect = layout.MultiRois[0];  // Camera 2 - ROI1-RED
        _roi2SourceRect = layout.MultiRois[1];  // Camera 1 - ROI2-BLUE-RED
        _roi3SourceRect = layout.MultiRois[2];  // Camera 1 - ROI3-GREEN-ORANGE
    }
}
```

**Thứ tự ROI trong config:**
1. `MultiRois[0]` = ROI1-RED (Camera 2, bottom)
2. `MultiRois[1]` = ROI2-BLUE-RED (Camera 1, top)
3. `MultiRois[2]` = ROI3-GREEN-ORANGE (Camera 1, top)

### Save ROI khi User Thay Đổi

**Camera 1 (ROI2, ROI3):**
```csharp
private void SaveCamera1Rois()
{
    var allRois = new List<Rectangle>
    {
        _roi1SourceRect,  // Keep Camera2 ROI unchanged
        _roi2SourceRect,  // Camera1 ROI2 (updated)
        _roi3SourceRect   // Camera1 ROI3 (updated)
    };
    
    _roiSettingsService.SaveMultiRois("bell", allRois, _camera1FrameSize);
}
```

**Camera 2 (ROI1):**
```csharp
private void SaveCamera2Roi()
{
    var allRois = new List<Rectangle>
    {
        _roi1SourceRect,  // Camera2 ROI1 (updated)
        _roi2SourceRect,  // Keep Camera1 ROI2 unchanged
        _roi3SourceRect   // Keep Camera1 ROI3 unchanged
    };
    
    _roiSettingsService.SaveMultiRois("bell", allRois, _camera2FrameSize);
}
```

**Lưu ý:**
- Luôn lưu cả 3 ROI cùng lúc (để giữ thứ tự)
- Service tự động convert từ pixel sang tỉ lệ % (scale-independent)
- Lưu ngay khi user thả chuột (MouseUp event)

## Cấu hình ROI trong roi-settings.json

```json
{
  "Devices": {
    "bell": {
      "Mode": "multi",
      "RoiKey": "bell"
    }
  },
  "RoiSets": {
    "bell": {
      "Rois": [
        {
          "Name": "ROI1-RED",
          "ExpectedColor": "Red",
          "X": 0.35,
          "Y": 0.65,
          "Width": 0.02,
          "Height": 0.02
        },
        {
          "Name": "ROI2-BLUE-RED",
          "ExpectedColor": "Blue,Red",
          "X": 0.45,
          "Y": 0.65,
          "Width": 0.02,
          "Height": 0.02
        },
        {
          "Name": "ROI3-GREEN-ORANGE",
          "ExpectedColor": "Green,Orange",
          "X": 0.55,
          "Y": 0.65,
          "Width": 0.02,
          "Height": 0.02
        }
      ]
    }
  }
}
```

**Giải thích:**
- `X`, `Y`, `Width`, `Height`: Tỉ lệ % (0.0 - 1.0) so với kích thước frame
- `ExpectedColor`: Màu LED cần phát hiện (có thể nhiều màu, phân cách bằng dấu phẩy)
- Service tự động scale theo frame size thực tế

## Thread Safety

### Frame Buffer Management

```csharp
private readonly ConcurrentQueue<Bitmap> _camera1FrameBuffer = new();
private readonly ConcurrentQueue<Bitmap> _camera2FrameBuffer = new();
```

**Quy tắc:**
- Giới hạn tối đa **3 frames** trong buffer
- Frame cũ được `Dispose()` khi buffer đầy
- Sử dụng `InvokeRequired` để update UI thread-safe

### Disposal Pattern

```csharp
protected override void OnHandleDestroyed(EventArgs e)
{
    try
    {
        StopPreview();  // Không throw exception nếu đã disposed
    }
    catch (Exception ex)
    {
        Debug.WriteLine($"Error stopping preview: {ex.Message}");
    }
    
    // Dispose all frames in buffers
    while (_camera1FrameBuffer.TryDequeue(out var frame))
        frame.Dispose();
    
    while (_camera2FrameBuffer.TryDequeue(out var frame))
        frame.Dispose();
}
```

## Xử lý lỗi đã fix

### 1. ObjectDisposedException khi đóng form

**Vấn đề:**
```
System.ObjectDisposedException: Cannot access a disposed object.
Object name: 'BellDualCameraService'.
```

**Giải pháp:**
- Xóa `ThrowIfDisposed()` trong `StopPreview()`
- Thêm check `if (_disposed) return;` thay vì throw
- Wrap `StopPreview()` trong `try-catch` ở `OnHandleDestroyed`

### 2. FileNotFoundException cho bell-camera.json

**Vấn đề:**
```
System.IO.FileNotFoundException: Không tìm thấy file cấu hình Bell camera
```

**Giải pháp:**
- Thêm vào `HardwareTestApp.csproj`:
```xml
<ItemGroup>
  <None Update="config\bell-camera.json">
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

## Testing Checklist

- [ ] Build thành công không có error
- [ ] Cả 2 camera khởi động đồng thời
- [ ] ROI2 và ROI3 có thể drag & drop trên Camera 1
- [ ] ROI1 có thể drag & drop trên Camera 2
- [ ] Cả 3 ROI có thể resize với 8 handles
- [ ] Cursor thay đổi đúng khi hover handles
- [ ] ROI không di chuyển ra ngoài khung camera
- [ ] Kích thước tối thiểu 20x20 được enforce
- [ ] Vị trí ROI được lưu vào `roi-settings.json`
- [ ] Vị trí ROI được load lại khi khởi động
- [ ] Không có memory leak sau 50+ lần test
- [ ] Không có ObjectDisposedException khi đóng form

## Tham khảo

- [Rule.md](../Rule.md) - Coding standards
- [BELL_DUAL_CAMERA_GUIDE.md](./BELL_DUAL_CAMERA_GUIDE.md) - Architecture overview
- [CAMERA_AUTO_RECONNECT.md](./CAMERA_AUTO_RECONNECT.md) - Camera reconnection logic
