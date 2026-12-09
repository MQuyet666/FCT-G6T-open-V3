using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface ILedDetectionService
{
    bool IsBellPreviewRoiDetected(Bitmap frame, Rectangle roi, int roiNumber);

    Task<TestStepResult> DetectSmokeLedColorsAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default);

    Task<TestStepResult> DetectButtonLedColorsAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default);

    Task<TestStepResult> DetectButtonRoi3RedAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default);

    Task<TestStepResult> DetectBellLedColorsAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default,
        Func<CancellationToken, Task<long>>? startSequence = null);

    Task<TestStepResult> VerifyBellRoi1OffAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        IProgress<string>? progress,
        CancellationToken ct = default);

    Task<TestStepResult> DetectBellWdiRoi2Roi3Async(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        bool expectedOn,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default);

    Task<TestStepResult> DetectBellWdiBlinkAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        int expectedBlinkCount,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default);

    /// <summary>
    /// WDI Test cho Smoke/Heat: chụp baseline (LED tắt), gửi WDI ON, detect LED sequence đỏ → xanh
    /// bằng cách so sánh delta brightness so với baseline để lọc màu nền.
    /// </summary>
    Task<TestStepResult> DetectSmokeHeatWdiSequenceAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default);
}
