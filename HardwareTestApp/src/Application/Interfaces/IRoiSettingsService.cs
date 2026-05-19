using System.Drawing;

namespace FCT.G6T.Application.Interfaces;

public interface IRoiSettingsService
{
    RoiDeviceLayout GetLayout(string deviceType);

    void SaveSingleRoi(string deviceType, Rectangle roi);

    void SaveMultiRois(string deviceType, IReadOnlyList<Rectangle> rois);
}

public sealed record RoiDeviceLayout(
    string DeviceType,
    string Mode,
    Rectangle SingleRoi,
    IReadOnlyList<Rectangle> MultiRois)
{
    public bool IsMultiRoi => string.Equals(Mode, "multi", StringComparison.OrdinalIgnoreCase);
}
