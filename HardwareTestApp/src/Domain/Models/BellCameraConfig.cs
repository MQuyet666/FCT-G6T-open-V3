namespace FCT.G6T.Domain.Models;

/// <summary>
/// Cấu hình cho 2 camera của thiết bị Bell (Chuông Đèn).
/// Camera1 (trên): ROI2 (Blue+Red), ROI3 (Green+Orange)
/// Camera2 (dưới): ROI1 (Red)
/// </summary>
public class BellCameraConfig
{
    /// <summary>
    /// Cấu hình camera 1 (nằm trên - hiển thị ROI2 và ROI3).
    /// </summary>
    public CameraConfig Camera1 { get; set; } = new();

    /// <summary>
    /// Cấu hình camera 2 (nằm dưới - hiển thị ROI1).
    /// </summary>
    public CameraConfig Camera2 { get; set; } = new();
}
