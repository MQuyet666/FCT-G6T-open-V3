using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface ILedDetectionService
{
    bool IsBellPreviewRoiDetected(Bitmap frame, Rectangle roi, int roiNumber);
    // The live border uses the OFF measurement during the Button LED Test's OFF phase.
    IReadOnlyList<bool> GetButtonPreviewRoiStates(Bitmap frame, IReadOnlyList<Rectangle> rois);

    Task<TestStepResult> DetectPowerOnLedSequenceAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        IProgress<string>? progress,
        CancellationToken ct = default);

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
        IProgress<string>? progress,
        CancellationToken ct = default,
        Func<Task<TestStepResult>>? startPowerOn = null);

    Task<TestStepResult> DetectButtonWdiLedColorsAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        Func<Task<bool>> startWdi,
        IProgress<string>? progress,
        CancellationToken ct = default);

    /// <summary>Counts observed red intervals in ROI3 until stopped, or returns null if no valid frame arrived.</summary>
    Task<int?> CountButtonRoi3RedBlinksAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        CancellationToken stopToken,
        Action<int>? onBlink = null);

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
