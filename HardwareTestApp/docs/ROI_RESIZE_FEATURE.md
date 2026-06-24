# ROI Resize Feature - Hướng dẫn sử dụng

## Tổng quan

Tất cả các thiết bị (Smoke, Heat, Button, Bell) giờ đây đều hỗ trợ **Resize ROI với 8 handles** và **Drag & Drop**.

## Các tính năng

### ✅ 1. Drag & Drop (Di chuyển ROI)

**Cách sử dụng:**
- Click và giữ chuột **bên trong** vùng ROI
- Kéo ROI đến vị trí mới
- Thả chuột để lưu vị trí

**Visual feedback:**
- Cursor thay đổi thành `SizeAll` (✥) khi hover bên trong ROI

### ✅ 2. Resize với 8 Handles

**8 resize handles:**
- **4 góc**: TopLeft, TopRight, BottomLeft, BottomRight
- **4 cạnh**: Left, Right, Top, Bottom

**Cách sử dụng:**
1. Di chuột đến **góc** hoặc **cạnh** của ROI
2. Cursor sẽ tự động đổi thành resize cursor:
   - `SizeNWSE` (⤡): Góc TopLeft / BottomRight
   - `SizeNESW` (⤢): Góc TopRight / BottomLeft
   - `SizeWE` (↔): Cạnh Left / Right
   - `SizeNS` (↕): Cạnh Top / Bottom
3. Click và kéo để thay đổi kích thước
4. Thả chuột để lưu kích thước mới

### ✅ 3. Visual Handles

**Hiển thị:**
- Hình vuông nhỏ màu **trắng** với viền màu ROI
- Kích thước: **6x6 pixels**
- Hiển thị ở 8 vị trí (4 góc + 4 cạnh)

**Màu sắc ROI:**
- 🟢 **Xanh lá (Lime)**: LED được phát hiện đúng
- 🔴 **Đỏ (Red)**: LED không được phát hiện hoặc sai màu

## Ràng buộc

### 1. Kích thước tối thiểu
- **20x20 pixels**: ROI không thể nhỏ hơn kích thước này

### 2. Boundary clamping
- ROI không thể di chuyển hoặc resize ra ngoài khung camera
- Tự động clamp vào biên frame

### 3. Lưu tự động
- Vị trí và kích thước được lưu ngay khi **thả chuột** (MouseUp event)
- Lưu dưới dạng **tỉ lệ %** (0.0 - 1.0) để scale-independent

## Áp dụng cho các thiết bị

### Smoke & Heat (Single ROI)
```
┌─────────────────────────────────┐
│                                 │
│        ┌──────────┐             │
│        │   ROI    │             │
│        └──────────┘             │
│                                 │
└─────────────────────────────────┘
```

**Chức năng:**
- ✅ Drag & Drop ROI
- ✅ Resize với 8 handles
- ✅ Kích thước tối thiểu 20x20px

### Button (Multi ROI - 3 ROI)
```
┌─────────────────────────────────┐
│      ┌──────┐                   │
│      │ ROI3 │  (Red)            │
│      └──────┘                   │
│                                 │
│      ┌──────┐                   │
│      │ ROI2 │  (Yellow)         │
│      └──────┘                   │
│                                 │
│      ┌──────┐                   │
│      │ ROI1 │  (Blue)           │
│      └──────┘                   │
└─────────────────────────────────┘
```

**Chức năng:**
- ✅ Drag & Drop từng ROI độc lập
- ✅ Resize từng ROI với 8 handles
- ✅ Lưu cả 3 ROI cùng lúc

### Bell (Multi ROI - 3 ROI với 2 camera)

**Camera 1 (trên):**
```
┌─────────────────────────────────┐
│   ┌──────┐         ┌──────┐    │
│   │ ROI2 │         │ ROI3 │    │
│   │Blue+ │         │Green+│    │
│   │ Red  │         │Orange│    │
│   └──────┘         └──────┘    │
└─────────────────────────────────┘
```

**Camera 2 (dưới):**
```
┌─────────────────────────────────┐
│         ┌──────┐                │
│         │ ROI1 │  (Red)         │
│         └──────┘                │
└─────────────────────────────────┘
```

**Chức năng:**
- ✅ Dual camera support
- ✅ Drag & Drop ROI2, ROI3 trên Camera 1
- ✅ Drag & Drop ROI1 trên Camera 2
- ✅ Resize tất cả ROI với 8 handles

## Lưu và Load ROI

### Lưu vào Config

**File:** `config/roi-settings.json`

```json
{
  "Devices": {
    "smoke": {
      "Mode": "single",
      "RoiKey": "smokeHeat"
    },
    "button": {
      "Mode": "multi",
      "RoiKey": "button"
    }
  },
  "RoiSets": {
    "smokeHeat": {
      "Rois": [
        {
          "Name": "ROI",
          "ExpectedColor": "",
          "X": 0.45,         // Tỉ lệ % (0.0 - 1.0)
          "Y": 0.4,
          "Width": 0.1,
          "Height": 0.1
        }
      ]
    }
  }
}
```

**Đặc điểm:**
- Lưu dưới dạng **tỉ lệ %** thay vì pixel tuyệt đối
- Tự động scale theo resolution camera
- Hỗ trợ migration từ format cũ (pixel) sang format mới (%)

### Load từ Config

**Khi khởi tạo control:**
```csharp
private void ApplyDeviceRoiLayout(string deviceType)
{
    var layout = _roiSettingsService.GetLayout(deviceType, _latestFrameSize);
    
    if (layout.IsMultiRoi && layout.MultiRois.Count >= 3)
    {
        SetButtonRois(layout.MultiRois);
    }
    else
    {
        SetRoi1(layout.SingleRoi);
    }
}
```

## Implementation Details

### State Variables

**Single ROI mode (smoke, heat):**
```csharp
private bool _isResizingSingleRoi;
private Point _resizeStartPoint;
private Rectangle _resizeStartRect;
private ResizeHandle _activeResizeHandle = ResizeHandle.None;
```

**Multi ROI mode (button, bell):**
```csharp
private int _resizingButtonRoiIndex = -1;
private Point _resizeStartPointButton;
private Rectangle _resizeStartRectButton;
private ResizeHandle _activeResizeHandleButton = ResizeHandle.None;
```

### Enum ResizeHandle

```csharp
private enum ResizeHandle
{
    None,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Left,
    Right,
    Top,
    Bottom
}
```

### Key Methods

1. **GetResizeHandle()**: Phát hiện handle nào đang được hover
2. **ApplyResize()**: Tính toán rectangle mới dựa trên handle và delta
3. **DrawRoiWithHandles()**: Vẽ ROI với 8 handles
4. **GetResizeCursor()**: Trả về cursor phù hợp cho từng handle

## Testing Checklist

### Single ROI (Smoke/Heat)
- [ ] Drag & drop ROI
- [ ] Resize từ 4 góc
- [ ] Resize từ 4 cạnh
- [ ] Cursor thay đổi đúng khi hover
- [ ] Kích thước tối thiểu 20x20 được enforce
- [ ] ROI không vượt ra ngoài frame
- [ ] Vị trí được lưu vào config
- [ ] Load lại đúng sau khi restart

### Multi ROI (Button)
- [ ] Drag & drop từng ROI độc lập
- [ ] Resize từng ROI với 8 handles
- [ ] Không conflict giữa các ROI
- [ ] Lưu cả 3 ROI đồng thời
- [ ] Load lại đúng thứ tự ROI

### Dual Camera (Bell)
- [ ] Drag & drop ROI2, ROI3 trên Camera 1
- [ ] Drag & drop ROI1 trên Camera 2
- [ ] Resize tất cả ROI
- [ ] Lưu đúng cho cả 2 camera
- [ ] Load lại đúng cho từng camera

## So sánh trước và sau

### ❌ Trước đây (CameraPreviewControl cũ)

| Thiết bị | Drag & Drop | Resize |
|----------|-------------|--------|
| Smoke    | ⚠️ Click để move | ❌ Không |
| Heat     | ⚠️ Click để move | ❌ Không |
| Button   | ✅ Có | ❌ Không |
| Bell     | ✅ Có | ✅ Có (chỉ Bell) |

### ✅ Bây giờ (CameraPreviewControl mới)

| Thiết bị | Drag & Drop | Resize | Handles |
|----------|-------------|--------|---------|
| Smoke    | ✅ Có | ✅ Có | 8 handles |
| Heat     | ✅ Có | ✅ Có | 8 handles |
| Button   | ✅ Có | ✅ Có | 8 handles |
| Bell     | ✅ Có | ✅ Có | 8 handles |

## Lợi ích

1. **Nhất quán**: Tất cả thiết bị có cùng trải nghiệm UI
2. **Linh hoạt**: Có thể điều chỉnh chính xác cả vị trí và kích thước
3. **Trực quan**: Visual handles và cursor rõ ràng
4. **An toàn**: Ràng buộc kích thước tối thiểu và boundary clamping
5. **Persistent**: Tự động lưu và load từ config

## Tham khảo

- [BELL_DUAL_CAMERA_ROI_GUIDE.md](./BELL_DUAL_CAMERA_ROI_GUIDE.md) - Chi tiết về Bell dual camera
- [Rule.md](../Rule.md) - Coding standards
- `CameraPreviewControl.cs` - Implementation cho smoke, heat, button
- `BellCameraPreviewControl.cs` - Implementation cho bell (2 cameras)
