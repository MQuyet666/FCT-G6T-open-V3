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
}
