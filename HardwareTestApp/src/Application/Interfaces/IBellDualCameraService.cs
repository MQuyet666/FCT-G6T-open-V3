using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

/// <summary>
/// Service quản lý 2 camera đồng thời cho thiết bị Bell (Chuông Đèn).
/// Camera1 (trên): ROI2 (Blue+Red), ROI3 (Green+Orange)
/// Camera2 (dưới): ROI1 (Red)
/// </summary>
public interface IBellDualCameraService
{
    /// <summary>
    /// Event phát ra khi camera 1 (trên) có frame mới.
    /// </summary>
    event EventHandler<BitmapFrameReadyEventArgs> Camera1FrameReady;

    /// <summary>
    /// Event phát ra khi camera 2 (dưới) có frame mới.
    /// </summary>
    event EventHandler<BitmapFrameReadyEventArgs> Camera2FrameReady;

    event EventHandler<FrameReadyEventArgs> Camera1RawFrameReady;
    event EventHandler<FrameReadyEventArgs> Camera2RawFrameReady;

    /// <summary>
    /// Kiểm tra camera 1 có đang chạy không.
    /// </summary>
    bool IsCamera1Running { get; }

    /// <summary>
    /// Kiểm tra camera 2 có đang chạy không.
    /// </summary>
    bool IsCamera2Running { get; }

    /// <summary>
    /// Bắt đầu preview cả 2 camera.
    /// </summary>
    void StartPreview();

    /// <summary>
    /// Dừng preview cả 2 camera.
    /// </summary>
    void StopPreview();

    /// <summary>
    /// Chụp frame hiện tại từ camera 1 (trên) để detect ROI2/ROI3.
    /// </summary>
    Task<Bitmap> CaptureCamera1FrameAsync();

    Task<Bitmap> CaptureCamera2FrameAsync();
}
