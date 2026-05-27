namespace FCT.G6T.Domain.Models;

public class CameraConfig
{
    /// <summary>
    /// Index của DVP Camera (Daheng SDK). Mặc định = 0.
    /// </summary>
    public int DeviceIndex { get; set; }

    /// <summary>
    /// Index của USB Camera khi fallback (DirectShow). Mặc định = 0.
    /// </summary>
    public int UsbDeviceIndex { get; set; }

    public int Width { get; set; }
    public int Height { get; set; }
    public int TargetFps { get; set; }

    /// <summary>
    /// Cấu hình các thông số ảnh cho USB Camera (chỉ áp dụng cho OpenCvCameraAdapter).
    /// Để null nếu muốn dùng giá trị mặc định của driver/camera.
    /// </summary>
    public UsbCameraImageSettings? UsbCamera { get; set; }

    /// <summary>
    /// Bật tính năng tự động reconnect khi camera bị mất kết nối. Mặc định = true.
    /// </summary>
    public bool EnableAutoReconnect { get; set; } = true;

    /// <summary>
    /// Số lần thử reconnect tối đa khi camera bị mất. Mặc định = 3.
    /// </summary>
    public int MaxReconnectAttempts { get; set; } = 3;

    /// <summary>
    /// Thời gian chờ giữa các lần thử reconnect (milliseconds). Mặc định = 2000ms.
    /// </summary>
    public int ReconnectDelayMs { get; set; } = 2000;

    /// <summary>
    /// Danh sách các camera fallback theo thứ tự ưu tiên.
    /// Ví dụ: ["sdk", "1", "2", "0"] - khi SDK mất kết nối sẽ chuyển sang camera 1, rồi 2, rồi 0.
    /// "sdk" = DVP Camera (Daheng SDK), số = USB Camera index.
    /// </summary>
    public List<string> FallbackCameras { get; set; } = new() { "sdk", "1", "2", "0" };
}

/// <summary>
/// Thông số chỉnh ảnh cho USB Camera qua DirectShow / OpenCV.
/// Tất cả thuộc tính nullable: null = bỏ qua, giữ giá trị mặc định của driver.
/// Phạm vi giá trị thường là -1.0 đến 1.0 (sẽ được scale theo camera) hoặc 0-255 tùy driver.
/// Bạn có thể test bằng phần mềm như "AmCap" để biết phạm vi thật của cam.
/// </summary>
public class UsbCameraImageSettings
{
    /// <summary>Độ sáng (Brightness). Phạm vi tham khảo: -1.0 đến 1.0 hoặc 0-255 tùy driver.</summary>
    public double? Brightness { get; set; }

    /// <summary>Độ tương phản (Contrast).</summary>
    public double? Contrast { get; set; }

    /// <summary>Độ bão hòa màu (Saturation).</summary>
    public double? Saturation { get; set; }

    /// <summary>Tông màu (Hue).</summary>
    public double? Hue { get; set; }

    /// <summary>Độ sắc nét (Sharpness).</summary>
    public double? Sharpness { get; set; }

    /// <summary>Gamma.</summary>
    public double? Gamma { get; set; }

    /// <summary>Cân bằng trắng (White Balance Blue/U). Set null để dùng auto-WB.</summary>
    public double? WhiteBalance { get; set; }

    /// <summary>
    /// Phơi sáng (Exposure). Phạm vi thường là log2 của giây, ví dụ -7 = 1/128s.
    /// Set null để dùng auto-exposure.
    /// </summary>
    public double? Exposure { get; set; }

    /// <summary>Gain (khuếch đại tín hiệu sensor).</summary>
    public double? Gain { get; set; }

    /// <summary>Tự động phơi sáng (1 = bật, 0 = tắt). null = giữ nguyên.</summary>
    public int? AutoExposure { get; set; }

    /// <summary>Tự động cân bằng trắng (1 = bật, 0 = tắt). null = giữ nguyên.</summary>
    public int? AutoWhiteBalance { get; set; }
}
