using FCT.G6T.Domain.Models;
using System.Text.Json.Serialization;

namespace FCT.G6T.Infrastructure.Configuration;

public sealed class RoiSettings
{
    public Dictionary<string, RoiDeviceSettings> Devices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, RoiSetSettings> RoiSets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonInclude]
    internal Dictionary<string, BellRoi1Layout.Region> BellRoi1Regions { get; set; } = new();

    /// <summary>
    /// Kích thước frame tham chiếu (pixel) khi ROI được lưu ở dạng pixel (format cũ).
    /// Dùng để migration sang dạng tỉ lệ. Để = 0 nếu file đã ở dạng tỉ lệ.
    /// </summary>
    public int ReferenceFrameWidth { get; set; }

    /// <summary>
    /// Kích thước frame tham chiếu (pixel) khi ROI được lưu ở dạng pixel (format cũ).
    /// </summary>
    public int ReferenceFrameHeight { get; set; }
}

public sealed class RoiDeviceSettings
{
    public string Mode { get; set; } = "single";

    public string RoiKey { get; set; } = string.Empty;
}

public sealed class RoiSetSettings
{
    public List<RoiRectangleSettings> Rois { get; set; } = [];
}

public sealed class RoiRectangleSettings
{
    public string Name { get; set; } = string.Empty;

    public string ExpectedColor { get; set; } = string.Empty;

    /// <summary>
    /// X dạng tỉ lệ với frame width. Giá trị hợp lệ: 0.0 - 1.0.
    /// Nếu giá trị > 1 → file đang ở format pixel cũ và cần migration.
    /// </summary>
    public double X { get; set; }

    /// <summary>
    /// Y dạng tỉ lệ với frame height. Giá trị hợp lệ: 0.0 - 1.0.
    /// </summary>
    public double Y { get; set; }

    /// <summary>
    /// Width dạng tỉ lệ với frame width. Giá trị hợp lệ: 0.0 - 1.0.
    /// </summary>
    public double Width { get; set; }

    /// <summary>
    /// Height dạng tỉ lệ với frame height. Giá trị hợp lệ: 0.0 - 1.0.
    /// </summary>
    public double Height { get; set; }
}
