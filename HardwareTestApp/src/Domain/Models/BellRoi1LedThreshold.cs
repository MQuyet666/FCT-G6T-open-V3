namespace FCT.G6T.Domain.Models;

public sealed class BellRoi1LedThreshold
{
    public float? MinHue { get; set; }
    public float? MaxHue { get; set; }
    public double? MinSaturation { get; set; }
    public double? MinValue { get; set; }
    public double MinOnMatchRatio { get; set; } = 0.10;
    public double MaxOffMatchRatio { get; set; } = 0.05;
    public double MinRedCenterContrast { get; set; } = 0.10;
}
