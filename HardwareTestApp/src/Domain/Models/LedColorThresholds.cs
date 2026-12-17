namespace FCT.G6T.Domain.Models;

public sealed class LedColorThresholdSettings
{
    public Dictionary<string, LedColorThresholdProfile> Devices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class LedColorThresholdProfile
{
    public PowerOnLedSettings PowerOn { get; set; } = new();
    public ButtonLedSettings ButtonLedTest { get; set; } = new();
    public LedColorRule Red { get; set; } = LedColorThresholdDefaults.Red;
    public LedColorRule Green { get; set; } = LedColorThresholdDefaults.Green;
    public LedColorRule Blue { get; set; } = LedColorThresholdDefaults.Blue;
    public LedColorRule Yellow { get; set; } = LedColorThresholdDefaults.Yellow;
    public LedColorRule Orange { get; set; } = LedColorThresholdDefaults.Orange;

    public bool IsRed(int red, int green, int blue) => Red.Matches(red, green, blue);
    public bool IsGreen(int red, int green, int blue) => Green.Matches(red, green, blue);
    public bool IsBlue(int red, int green, int blue) => Blue.Matches(red, green, blue);
    public bool IsYellow(int red, int green, int blue) => Yellow.Matches(red, green, blue);
    public bool IsOrange(int red, int green, int blue) => Orange.Matches(red, green, blue);
}

public sealed record ButtonLedSettings
{
    public bool UseOffBaseline { get; init; } = true;
    public bool SaveRoi2DebugImages { get; init; }
    public int OffMaxChannel { get; init; } = 100;
    public int BrightnessDelta { get; init; } = 20;
    public int? OffBrightnessDelta { get; init; }
    public int MaxOffBrightPixels { get; init; } = 0;
    public int MinColorPixels { get; init; } = 5;
    public double MinColorRatio { get; init; } = 0.04;
    public LedReflectionFilterSettings BlueReflectionFilter { get; init; } = new();
    public LedReflectionFilterSettings RedReflectionFilter { get; init; } = new();
    public YellowCoreDetectionSettings YellowCoreDetection { get; init; } = new();
}

public sealed record YellowCoreDetectionSettings
{
    public bool Enabled { get; init; }
    public int CoreMinChannel { get; init; } = 180;
    public int CorePeakDrop { get; init; } = 20;
    public int MinCorePixels { get; init; } = 5;
    public int ColorRingWidthPixels { get; init; } = 4;
    public int MinClusterPixels { get; init; } = 10;
    public double MinClusterRingAreaRatio { get; init; } = 0.1;
    public int MinYellowRingPixels { get; init; } = 10;
    public double MinYellowRingRatio { get; init; } = 0.6;
}

public sealed record LedReflectionFilterSettings
{
    public bool Enabled { get; init; }
    public int MinClusterPixels { get; init; } = 20;
    public double MinClusterAreaRatio { get; init; } = 0.04;
    // Older configs use MinClusterAreaRatio as the fallback ratio, now measured on the ring.
    public double? MinClusterRingAreaRatio { get; init; }
    public int CoreMinChannel { get; init; } = 220;
    public int MinCorePixels { get; init; } = 5;
    public int CorePeakDrop { get; init; } = 10;
    public int ColorRingWidthPixels { get; init; } = 3;
    public int MinColorRingPixels { get; init; } = 5;
    public double MinColorRingRatio { get; init; } = 0.6;
    public int MinSurroundPixels { get; init; } = 10;
    public int SurroundMarginPixels { get; init; } = 3;
    public double MinCoreContrast { get; init; } = 25;
}

public sealed record PowerOnLedSettings
{
    public int ConfirmFrames { get; init; } = 2;
    public int MinOnPixels { get; init; } = 5;
    public int MaxOffPixels { get; init; } = 0;
    public int? MaxRedOffPixels { get; init; }
    public int PresenceMinChannel { get; init; } = 70;
    public int PresenceMinColorDifference { get; init; } = 25;
}

public sealed class LedColorRule
{
    public int? RedMin { get; set; }
    public int? RedMax { get; set; }
    public int? GreenMin { get; set; }
    public int? GreenMax { get; set; }
    public int? BlueMin { get; set; }
    public int? BlueMax { get; set; }

    public double? RedToGreenMin { get; set; }
    public double? RedToGreenMax { get; set; }
    public double? RedToBlueMin { get; set; }
    public double? RedToBlueMax { get; set; }
    public double? GreenToRedMin { get; set; }
    public double? GreenToRedMax { get; set; }
    public double? GreenToBlueMin { get; set; }
    public double? GreenToBlueMax { get; set; }
    public double? BlueToRedMin { get; set; }
    public double? BlueToRedMax { get; set; }
    public double? BlueToGreenMin { get; set; }
    public double? BlueToGreenMax { get; set; }
    public double? MinRedGreenToBlueRatio { get; set; }

    public bool Matches(int red, int green, int blue)
    {
        return IsInRange(red, RedMin, RedMax) &&
            IsInRange(green, GreenMin, GreenMax) &&
            IsInRange(blue, BlueMin, BlueMax) &&
            IsRatioInRange(red, green, RedToGreenMin, RedToGreenMax) &&
            IsRatioInRange(red, blue, RedToBlueMin, RedToBlueMax) &&
            IsRatioInRange(green, red, GreenToRedMin, GreenToRedMax) &&
            IsRatioInRange(green, blue, GreenToBlueMin, GreenToBlueMax) &&
            IsRatioInRange(blue, red, BlueToRedMin, BlueToRedMax) &&
            IsRatioInRange(blue, green, BlueToGreenMin, BlueToGreenMax) &&
            IsMinRedGreenToBlueRatioMatched(red, green, blue);
    }

    private static bool IsInRange(int value, int? min, int? max)
    {
        return (!min.HasValue || value >= min.Value) &&
            (!max.HasValue || value <= max.Value);
    }

    private static bool IsRatioInRange(int numerator, int denominator, double? min, double? max)
    {
        return (!min.HasValue || numerator >= denominator * min.Value) &&
            (!max.HasValue || numerator <= denominator * max.Value);
    }

    private bool IsMinRedGreenToBlueRatioMatched(int red, int green, int blue)
    {
        return !MinRedGreenToBlueRatio.HasValue ||
            Math.Min(red, green) >= blue * MinRedGreenToBlueRatio.Value;
    }
}

public static class LedColorThresholdDefaults
{
    public static LedColorThresholdProfile CreateProfile()
    {
        return new LedColorThresholdProfile
        {
            Red = Red,
            Green = Green,
            Blue = Blue,
            Yellow = Yellow,
            Orange = Orange,
        };
    }

    public static LedColorRule Red => new()
    {
        // Siết chặt để loại trừ khi Green LED cũng đang sáng cùng lúc:
        // - GreenMax giảm 105 → 80: khi chỉ Red sáng, Green channel thường < 80
        //   Khi cả 2 sáng, Green channel tăng lên cao → bị loại
        // - RedToGreenMin tăng 1.8 → 2.5: Red phải vượt trội Green rõ ràng hơn
        // - RedToBlueMin tăng 1.8 → 2.5: tránh màu cam/vàng bị nhận nhầm
        RedMin = 200,
        GreenMax = 80,
        BlueMax = 100,
        RedToGreenMin = 2.5,
        RedToBlueMin = 2.5,
    };

    public static LedColorRule Green => new()
    {
        // Siết chặt để loại trừ khi Red LED cũng đang sáng cùng lúc:
        // - RedMax giảm 160 → 100: khi chỉ Green sáng, Red channel thường < 100
        //   Khi cả 2 sáng, Red channel tăng lên cao → bị loại
        // - GreenToRedMin tăng 1.25 → 2.0: Green phải vượt trội Red rõ ràng hơn
        // - GreenToBlueMin tăng 1.25 → 1.8: phân biệt với màu cyan/trắng
        GreenMin = 170,
        RedMax = 100,
        BlueMax = 150,
        GreenToRedMin = 2.0,
        GreenToBlueMin = 1.8,
    };

    public static LedColorRule Yellow => new()
    {
        RedMin = 195,
        GreenMin = 175,
        BlueMax = 80,
        RedToGreenMax = 1.35,
        GreenToRedMax = 1.15,
        MinRedGreenToBlueRatio = 2.4,
    };

    public static LedColorRule Blue => new()
    {
        BlueMin = 170,
        GreenMin = 150,
        RedMax = 120,
        BlueToRedMin = 1.8,
        GreenToRedMin = 1.5,
    };

    public static LedColorRule Orange => new()
    {
        RedMin = 200,
        GreenMin = 100,
        GreenMax = 180,
        BlueMax = 100,
        RedToGreenMin = 1.3,
        RedToBlueMin = 2.0,
        GreenToBlueMin = 1.2,
    };
}

public static class LedColorThresholds
{
    private static readonly LedColorThresholdProfile DefaultProfile = LedColorThresholdDefaults.CreateProfile();

    public static bool IsRed(int red, int green, int blue) => DefaultProfile.IsRed(red, green, blue);
    public static bool IsGreen(int red, int green, int blue) => DefaultProfile.IsGreen(red, green, blue);
    public static bool IsBlue(int red, int green, int blue) => DefaultProfile.IsBlue(red, green, blue);
    public static bool IsYellow(int red, int green, int blue) => DefaultProfile.IsYellow(red, green, blue);
    public static bool IsOrange(int red, int green, int blue) => DefaultProfile.IsOrange(red, green, blue);
}
