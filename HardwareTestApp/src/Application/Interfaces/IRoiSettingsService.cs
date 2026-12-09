using System.Drawing;

namespace FCT.G6T.Application.Interfaces;

public interface IRoiSettingsService
{
    /// <summary>
    /// Lấy layout ROI cho device, scale theo <paramref name="frameSize"/> hiện tại.
    /// </summary>
    /// <param name="deviceType">Loại device (smoke/heat/button/bell).</param>
    /// <param name="frameSize">
    /// Kích thước frame hiện tại (pixel). Nếu = <see cref="Size.Empty"/>,
    /// sẽ trả về layout dạng pixel theo reference frame mặc định.
    /// </param>
    RoiDeviceLayout GetLayout(string deviceType, Size frameSize);

    IReadOnlyList<Rectangle> GetBellRoi1Windows(Rectangle parent);

    /// <summary>
    /// Lưu single ROI dạng pixel theo frame size hiện tại. Service tự convert sang tỉ lệ.
    /// </summary>
    void SaveSingleRoi(string deviceType, Rectangle roi, Size frameSize);

    /// <summary>
    /// Lưu multi ROI dạng pixel theo frame size hiện tại. Service tự convert sang tỉ lệ.
    /// </summary>
    void SaveMultiRois(string deviceType, IReadOnlyList<Rectangle> rois, Size frameSize);
}

public sealed record RoiDeviceLayout(
    string DeviceType,
    string Mode,
    Rectangle SingleRoi,
    IReadOnlyList<Rectangle> MultiRois)
{
    public bool IsMultiRoi => string.Equals(Mode, "multi", StringComparison.OrdinalIgnoreCase);
}
