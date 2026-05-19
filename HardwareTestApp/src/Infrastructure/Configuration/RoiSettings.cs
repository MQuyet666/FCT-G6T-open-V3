namespace FCT.G6T.Infrastructure.Configuration;

public sealed class RoiSettings
{
    public Dictionary<string, RoiDeviceSettings> Devices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, RoiSetSettings> RoiSets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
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

    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }
}
