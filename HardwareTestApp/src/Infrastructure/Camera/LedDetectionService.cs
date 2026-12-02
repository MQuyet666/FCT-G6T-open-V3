using System.Diagnostics;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Infrastructure.Camera;

public sealed class LedDetectionService : ILedDetectionService
{
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly IBellDualCameraService? _bellDualCameraService;
    private readonly ILedColorThresholdProvider _thresholdProvider;
    private readonly BellLedColorThresholds _bellLedColorThresholds;
    private readonly ILogger<LedDetectionService> _logger;

    public LedDetectionService(
        ICameraPreviewAppService cameraPreview,
        IBellDualCameraService? bellDualCameraService,
        ILedColorThresholdProvider thresholdProvider,
        ILogger<LedDetectionService> logger,
        BellWifiConfig? bellWifiConfig = null)
    {
        _cameraPreview = cameraPreview;
        _bellDualCameraService = bellDualCameraService;
        _thresholdProvider = thresholdProvider;
        _bellLedColorThresholds = bellWifiConfig?.LedColorThresholds ?? new BellLedColorThresholds();
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi2Blue, "ledColorThresholds.roi2Blue");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi3Green, "ledColorThresholds.roi3Green");
        _logger = logger;
    }

    public Task<TestStepResult> DetectSmokeLedColorsAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectLedColorsAsync(
            roi,
            deviceType,
            timeout,
            pollDelay,
            requiredColors: LedColorFlags.Red | LedColorFlags.Green,
            progress,
            ct);
    }

    public Task<TestStepResult> DetectButtonLedColorsAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectButtonLedColorsCoreAsync(roi, buttonRois, timeout, pollDelay, progress, ct);
    }

    public Task<TestStepResult> DetectButtonRoi3RedAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectButtonRoi3RedCoreAsync(roi, buttonRois, timeout, pollDelay, progress, ct);
    }

    public Task<TestStepResult> DetectBellLedColorsAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectBellLedColorsCoreAsync(roi, bellRois, timeout, pollDelay, progress, ct);
    }

    public Task<TestStepResult> DetectBellWdiRoi2Roi3Async(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        bool expectedOn,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectBellWdiRoi2Roi3CoreAsync(roi, bellRois, expectedOn, timeout, pollDelay, progress, ct);
    }

    public Task<TestStepResult> DetectBellWdiBlinkAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        int expectedBlinkCount,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectBellWdiBlinkCoreAsync(roi, bellRois, expectedBlinkCount, timeout, pollDelay, progress, ct);
    }

    public Task<TestStepResult> DetectSmokeHeatWdiSequenceAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        return DetectSmokeHeatWdiSequenceCoreAsync(roi, deviceType, timeout, pollDelay, progress, ct);
    }

    private async Task<TestStepResult> DetectLedColorsAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        LedColorFlags requiredColors,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        // Dùng hàm sequence detect: đỏ phải xuất hiện trước, rồi mới xanh
        return await DetectRedThenGreenSequenceAsync(
            roi, deviceType, timeout, pollDelay, "LED ROI Detect", progress, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Hàm core dùng chung cho LED Test và WDI Test.
    /// Bắt buộc sequence 2 phase theo đúng thứ tự:
    ///   Phase 1 — Red-only  : hasRed=true,  hasGreen=false → redSeen=true
    ///   Phase 2 — Green-only: hasRed=false, hasGreen=true  → greenSeen=true → PASS
    ///
    /// NOTE: Không yêu cầu frame Off (tắt hẳn) giữa Red và Green vì camera FPS thấp
    /// (~30 FPS, poll delay 100ms) không đủ nhanh để bắt kịp trạng thái Off ngắn
    /// khi thiết bị chuyển từ LED đỏ sang LED xanh.
    ///
    /// Các trường hợp FAIL ngay (không chờ timeout):
    ///   - Green-only xuất hiện TRƯỚC khi thấy Red-only → sai sequence, FAIL ngay
    ///   - Frame có cả Red+Green cùng lúc → bỏ qua frame đó (không tính phase nào)
    /// </summary>
    private async Task<TestStepResult> DetectRedThenGreenSequenceAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        string stepName,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var redSeen = false;   // Phase 1: đã thấy Red-only
        var greenSeen = false; // Phase 2: đã thấy Green-only sau khi redSeen
        string? lastSummary = null;

        while (!timeoutCts.IsCancellationRequested)
        {
            using var frame = await _cameraPreview.CaptureFrameAsync().ConfigureAwait(false);
            var boundedRoi = BoundRoi(frame, roi);
            if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
            {
                return new TestStepResult
                {
                    StepName = stepName,
                    IsPassed = false,
                    Message = $"[ACK][FAIL] {stepName} - ROI nam ngoai khung anh.",
                };
            }

            var colors = AnalyzeRoiColors(frame, boundedRoi, deviceType);
            var hasRed = colors.HasFlag(LedColorFlags.Red);
            var hasGreen = colors.HasFlag(LedColorFlags.Green);

            // EARLY FAIL: Green-only xuất hiện trước khi đã thấy Red → sai sequence
            if (!redSeen && hasGreen && !hasRed)
            {
                var earlyFailMessage = $"[ACK][FAIL] {stepName} - Xanh xuat hien TRUOC Do - sai sequence. LED={FormatRoiColors(colors)}";
                _logger.LogWarning("{Message}", earlyFailMessage);
                progress?.Report(earlyFailMessage);
                return new TestStepResult
                {
                    StepName = stepName,
                    IsPassed = false,
                    Message = earlyFailMessage,
                };
            }

            // Bỏ qua frame có cả Red+Green cùng lúc (ánh sáng trộn, không tính phase nào)
            if (hasRed && hasGreen)
            {
                var skipSummary = $"LED={FormatRoiColors(colors)}, Phase=SKIP(Red+Green), RedSeen={redSeen}, GreenSeen={greenSeen}";
                if (!string.Equals(skipSummary, lastSummary, StringComparison.Ordinal))
                {
                    lastSummary = skipSummary;
                    progress?.Report($"[ROI1] {skipSummary}");
                }
                try { await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                continue;
            }

            // Phase 1: Red-only → redSeen
            if (!redSeen && hasRed)
                redSeen = true;

            // Phase 2: sau khi redSeen, Green-only → greenSeen → PASS
            // (không yêu cầu frame Off giữa 2 phase - camera FPS thấp không bắt kịp)
            if (redSeen && !greenSeen && hasGreen)
                greenSeen = true;

            var summary = $"LED={FormatRoiColors(colors)}, RedSeen={redSeen}, GreenSeen={greenSeen}";
            if (!string.Equals(summary, lastSummary, StringComparison.Ordinal))
            {
                lastSummary = summary;
                progress?.Report($"[ROI1] {summary}");
            }

            if (redSeen && greenSeen)
            {
                var passMessage = $"[ACK][PASS] {stepName} - Sequence: Red-only -> Green-only. {summary}";
                _logger.LogInformation("{Message}", passMessage);
                progress?.Report("[ROI1][PASS]");
                progress?.Report(passMessage);
                return new TestStepResult
                {
                    StepName = stepName,
                    IsPassed = true,
                    Message = passMessage,
                };
            }

            try
            {
                await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var failReason = !redSeen
            ? "Chua thay Red-only trong timeout"
            : "Da thay Red-only nhung chua thay Green-only sau do";
        var failMessage = $"[ACK][FAIL] {stepName} - {failReason} trong {timeout.TotalSeconds:0.#}s. Last={lastSummary ?? "None"}";
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = stepName,
            IsPassed = false,
            Message = failMessage,
        };
    }

    private Task<Bitmap> CaptureBellCamera1FrameAsync()
    {
        if (_bellDualCameraService is not null)
        {
            if (!_bellDualCameraService.IsCamera1Running || !_bellDualCameraService.IsCamera2Running)
            {
                _bellDualCameraService.StartPreview();
            }

            return _bellDualCameraService.CaptureCamera1FrameAsync();
        }

        return _cameraPreview.CaptureFrameAsync();
    }

    private Task<Bitmap> CaptureBellCamera2FrameAsync()
    {
        if (_bellDualCameraService is not null)
        {
            if (!_bellDualCameraService.IsCamera1Running || !_bellDualCameraService.IsCamera2Running)
            {
                _bellDualCameraService.StartPreview();
            }

            return _bellDualCameraService.CaptureCamera2FrameAsync();
        }

        return _cameraPreview.CaptureFrameAsync();
    }

    private async Task<TestStepResult> DetectButtonLedColorsCoreAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout); // ← FIX: Thêm dòng này để set timeout

        var roiNames = new[] { "ROI1", "ROI2", "ROI3" };
        var requiredByRoi = new[] { LedColorFlags.Blue, LedColorFlags.Yellow, LedColorFlags.Red };
        var detectedByRoi = new[] { LedColorFlags.None, LedColorFlags.None, LedColorFlags.None };
        var wasExpectedOnByRoi = new[] { false, false, false };
        var blinkOffAfterOnByRoi = new[] { false, false, false };
        string? lastSummary = null;

        while (!timeoutCts.IsCancellationRequested)
        {
            using var frame = await _cameraPreview.CaptureFrameAsync().ConfigureAwait(false);
            var boundedRoi = BoundRoi(frame, roi);
            if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
            {
                return new TestStepResult
                {
                    StepName = "LED ROI Detect",
                    IsPassed = false,
                    Message = "ROI1 nam ngoai khung anh.",
                };
            }

            var rois = ResolveButtonRois(frame, roi, buttonRois);
            if (rois.Any(segment => segment.Width <= 0 || segment.Height <= 0))
            {
                return new TestStepResult
                {
                    StepName = "LED ROI Detect",
                    IsPassed = false,
                    Message = "Mot hoac nhieu ROI button nam ngoai khung anh.",
                };
            }

            var roiResults = rois.Select(segment => AnalyzeRoiColors(frame, segment, "button")).ToArray();
            for (var i = 0; i < detectedByRoi.Length; i++)
            {
                var expectedIsOn = roiResults[i].HasFlag(requiredByRoi[i]);
                if (expectedIsOn)
                {
                    detectedByRoi[i] |= requiredByRoi[i];
                    wasExpectedOnByRoi[i] = true;
                }
                else if (wasExpectedOnByRoi[i])
                {
                    blinkOffAfterOnByRoi[i] = true;
                }
            }

            var summary = string.Join(", ", roiResults.Select((result, index) =>
                $"{roiNames[index]}={FormatRoiColors(result)} Blink={FormatBlinkState(wasExpectedOnByRoi[index], blinkOffAfterOnByRoi[index])}"));

            if (!string.Equals(summary, lastSummary, StringComparison.Ordinal))
            {
                lastSummary = summary;
                progress?.Report($"[ROI] {summary}");
            }

            if (detectedByRoi[0].HasFlag(LedColorFlags.Blue) &&
                detectedByRoi[1].HasFlag(LedColorFlags.Yellow) &&
                detectedByRoi[2].HasFlag(LedColorFlags.Red) &&
                blinkOffAfterOnByRoi.All(blinked => blinked))
            {
                var passMessage = $"LED ROI Detect: {summary}. Blink confirmed.";
                _logger.LogInformation("{Message}", passMessage);
                progress?.Report("[ROI1][PASS]");
                progress?.Report($"[ACK][PASS] LED ROI Detect - {passMessage}");
                return new TestStepResult
                {
                    StepName = "LED ROI Detect",
                    IsPassed = true,
                    Message = $"[ACK][PASS] LED ROI Detect - {passMessage}",
                };
            }

            try
            {
                await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var failMessage = $"[ACK][FAIL] LED ROI Detect - khong thay dung ROI1=Blue, ROI2=Yellow, ROI3=Red va trang thai blink trong {timeout.TotalSeconds:0.#}s. {BuildMissingButtonRoiColors(detectedByRoi)} {BuildMissingButtonBlinkStates(blinkOffAfterOnByRoi)}";
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = "LED ROI Detect",
            IsPassed = false,
            Message = failMessage,
        };
    }

    private async Task<TestStepResult> DetectButtonRoi3RedCoreAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        string? lastSummary = null;
        var previousRed = false;
        var redBlinkCount = 0;
        const int requiredRedBlinkCount = 1;

        while (!timeoutCts.IsCancellationRequested)
        {
            using var frame = await _cameraPreview.CaptureFrameAsync().ConfigureAwait(false);
            var rois = ResolveButtonRois(frame, roi, buttonRois);
            if (rois.Count < 3 || rois[2].Width <= 0 || rois[2].Height <= 0)
            {
                return new TestStepResult
                {
                    StepName = "Button ROI3 Red Detect",
                    IsPassed = false,
                    Message = "ROI3 button nam ngoai khung anh.",
                };
            }

            var roi3Colors = AnalyzeRoiColors(frame, rois[2], "button");
            var currentRed = roi3Colors.HasFlag(LedColorFlags.Red);
            if (currentRed && !previousRed)
            {
                redBlinkCount++;
            }

            previousRed = currentRed;

            var summary = $"ROI3={FormatRoiColors(roi3Colors)} Blink={redBlinkCount}/{requiredRedBlinkCount}";
            if (!string.Equals(summary, lastSummary, StringComparison.Ordinal))
            {
                lastSummary = summary;
                progress?.Report($"[ROI] {summary}");
            }

            if (redBlinkCount >= requiredRedBlinkCount)
            {
                var passMessage = $"Button ROI3 Red Blink Detect: {summary}.";
                _logger.LogInformation("{Message}", passMessage);
                progress?.Report("[ROI3][PASS]");
                progress?.Report($"[ACK][PASS] Button ROI3 Red Detect - {passMessage}");
                return new TestStepResult
                {
                    StepName = "Button ROI3 Red Detect",
                    IsPassed = true,
                    Message = $"[ACK][PASS] Button ROI3 Red Detect - {passMessage}",
                };
            }

            try
            {
                await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var failMessage = $"[ACK][FAIL] Button ROI3 Red Detect - khong thay ROI3=Red blink 1 lan trong {timeout.TotalSeconds:0.#}s. Blink={redBlinkCount}/{requiredRedBlinkCount}";
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = "Button ROI3 Red Detect",
            IsPassed = false,
            Message = failMessage,
        };
    }

    private async Task<TestStepResult> DetectBellLedColorsCoreAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var clock = Stopwatch.StartNew();

        var roiNames = new[] { "ROI1", "ROI2", "ROI3" };
        var requiredByRoi = new[]
        {
            LedColorFlags.Red,
            LedColorFlags.Blue | LedColorFlags.Red,
            LedColorFlags.Green | LedColorFlags.Orange,
        };
        string? lastSummary = null;
        var bestRoi1Matches = new Dictionary<LedColorFlags, BellColorMatch>();
        var bestRoi2Matches = new Dictionary<LedColorFlags, BellColorMatch>();
        var bestRoi3Matches = new Dictionary<LedColorFlags, BellColorMatch>();
        var roi2BlueSeen = false;
        var roi2RedAfterBlueSeen = false;
        var roi3GreenSeen = false;
        var roi3OrangeAfterGreenSeen = false;
        using var baselineCamera1Frame = await CaptureBellCamera1FrameAsync().ConfigureAwait(false);
        using var baselineCamera2Frame = await CaptureBellCamera2FrameAsync().ConfigureAwait(false);
        var baselineRois = ResolveBellRois(baselineCamera1Frame, baselineCamera2Frame, roi, bellRois);
        progress?.Report($"[INFO] Bell LED ROI Detect: da chup baseline. Timeout chung {timeout.TotalMilliseconds:0}ms, nghi {pollDelay.TotalMilliseconds:0}ms giua cac luot do.");
        progress?.Report($"[INFO] Bell LED ROI Detect: ROI2 Blue {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi2Blue)}, " +
            $"ROI3 Green {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi3Green)}.");
        var roi2Roi3Deadline = DateTime.UtcNow.Add(timeout);
        var roi1CheckStarted = false;
        var roi1Deadline = DateTime.MinValue;

        while (!timeoutCts.IsCancellationRequested)
        {
            using var camera1Frame = await CaptureBellCamera1FrameAsync().ConfigureAwait(false);
            var camera1Elapsed = clock.Elapsed;
            using var camera2Frame = await CaptureBellCamera2FrameAsync().ConfigureAwait(false);
            var camera2Elapsed = clock.Elapsed;
            var rois = ResolveBellRois(camera1Frame, camera2Frame, roi, bellRois);
            if (rois.Any(segment => segment.Width <= 0 || segment.Height <= 0))
            {
                return new TestStepResult
                {
                    StepName = "Bell LED ROI Detect",
                    IsPassed = false,
                    Message = "Mot hoac nhieu ROI bell nam ngoai khung anh. ROI1 dung Camera2, ROI2/ROI3 dung Camera1.",
                };
            }

            var roi2Result = AnalyzeBellRoiColorsByCount(camera1Frame, rois[1], requiredByRoi[1],
                baselineCamera1Frame, baselineRois[1], minValueDelta: 0, bestRoi2Matches, camera1Elapsed);
            var roi3Result = AnalyzeBellRoiColorsByCount(camera1Frame, rois[2], requiredByRoi[2],
                baselineCamera1Frame, baselineRois[2], minValueDelta: 0, bestRoi3Matches, camera1Elapsed);

            if (roi2Result.HasFlag(LedColorFlags.Blue))
            {
                roi2BlueSeen = true;
            }

            if (roi2BlueSeen && roi2Result.HasFlag(LedColorFlags.Red))
            {
                roi2RedAfterBlueSeen = true;
            }

            if (roi3Result.HasFlag(LedColorFlags.Green))
            {
                roi3GreenSeen = true;
            }

            if (roi3GreenSeen && roi3Result.HasFlag(LedColorFlags.Orange))
            {
                roi3OrangeAfterGreenSeen = true;
            }

            var roi2Roi3Passed = roi2BlueSeen &&
                roi2RedAfterBlueSeen &&
                roi3GreenSeen &&
                roi3OrangeAfterGreenSeen;

            var roi1Result = LedColorFlags.None;
            if (roi2Roi3Passed)
            {
                if (!roi1CheckStarted)
                {
                    roi1CheckStarted = true;
                    roi1Deadline = DateTime.UtcNow.Add(timeout);
                    var remainingMs = Math.Max(0, (timeout - clock.Elapsed).TotalMilliseconds);
                    progress?.Report($"[INFO] Bell LED ROI Detect: ROI2/ROI3 dat chuoi, bat dau do ROI1. Con khoang {remainingMs:0}ms trong timeout chung.");
                }

                roi1Result = AnalyzeBellRoiColorsByCount(camera2Frame, rois[0], requiredByRoi[0],
                    baselineCamera2Frame, baselineRois[0], minValueDelta: 0.18, bestRoi1Matches, camera2Elapsed, allowBrightRedBloom: true);
            }

            var roiResults = new[] { roi1Result, roi2Result, roi3Result };
            var summary = string.Join(", ", roiResults.Select((result, index) =>
                $"{roiNames[index]}={(index == 0 && !roi1CheckStarted ? "NotChecked" : FormatRoiColors(result))}"));

            if (!string.Equals(summary, lastSummary, StringComparison.Ordinal))
            {
                lastSummary = summary;
                progress?.Report($"[ROI] {summary}");
            }

            if (roi1Result.HasFlag(LedColorFlags.Red) && roi2Roi3Passed)
            {
                var bestMatchSummary = BuildBestBellRoiMatchSummary(bestRoi1Matches, bestRoi2Matches, bestRoi3Matches);
                var passMessage = $"ROI1=Red, ROI2=Blue->Red, ROI3=Green->Orange. {bestMatchSummary}";
                _logger.LogInformation("{Message}", passMessage);
                progress?.Report("[ROI1][PASS]");
                progress?.Report("[ROI2][PASS]");
                progress?.Report("[ROI3][PASS]");
                progress?.Report($"[ACK][PASS] Bell LED ROI Detect - {passMessage}");
                return new TestStepResult
                {
                    StepName = "Bell LED ROI Detect",
                    IsPassed = true,
                    Message = $"[ACK][PASS] Bell LED ROI Detect - {passMessage}",
                };
            }

            if (!roi2Roi3Passed && DateTime.UtcNow >= roi2Roi3Deadline)
            {
                break;
            }

            if (roi1CheckStarted && DateTime.UtcNow >= roi1Deadline)
            {
                break;
            }

            try
            {
                await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var unmet = new List<string>();
        if (!roi2BlueSeen)
            unmet.Add("ROI2 Blue");
        else if (!roi2RedAfterBlueSeen)
            unmet.Add("ROI2 Red sau Blue");
        if (!roi3GreenSeen)
            unmet.Add("ROI3 Green");
        else if (!roi3OrangeAfterGreenSeen)
            unmet.Add("ROI3 Orange sau Green");
        if (roi1CheckStarted)
            unmet.Add("ROI1 Red");

        var failReason = ct.IsCancellationRequested
            ? "Da huy do camera"
            : $"Het timeout chung {timeout.TotalMilliseconds:0}ms";
        var roi1Status = roi1CheckStarted ? "" : " ROI1 chua kiem tra.";
        var failMessage = $"[ACK][FAIL] Bell LED ROI Detect - {failReason}. Chua dat: {string.Join(", ", unmet)}.{roi1Status} " +
            BuildBestBellRoiMatchSummary(bestRoi1Matches, bestRoi2Matches, bestRoi3Matches);
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = "Bell LED ROI Detect",
            IsPassed = false,
            Message = failMessage,
        };
    }

    private async Task<TestStepResult> DetectBellWdiRoi2Roi3CoreAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        bool expectedOn,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        string? lastSummary = null;

        while (!timeoutCts.IsCancellationRequested)
        {
            using var camera1Frame = await CaptureBellCamera1FrameAsync().ConfigureAwait(false);
            using var camera2Frame = await CaptureBellCamera2FrameAsync().ConfigureAwait(false);
            var rois = ResolveBellRois(camera1Frame, camera2Frame, roi, bellRois);
            if (rois[1].Width <= 0 || rois[1].Height <= 0 || rois[2].Width <= 0 || rois[2].Height <= 0)
            {
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = false,
                    Message = "[ACK][FAIL] WDI Test - ROI2/ROI3 nam ngoai khung anh.",
                };
            }

            var roi2Colors = AnalyzeRoiColors(camera1Frame, rois[1], "bell");
            var roi3Colors = AnalyzeRoiColors(camera1Frame, rois[2], "bell");
            var roi2On = roi2Colors != LedColorFlags.None;
            var roi3On = roi3Colors != LedColorFlags.None;
            var summary = $"ROI2={FormatRoiColors(roi2Colors)}, ROI3={FormatRoiColors(roi3Colors)}";

            if (!string.Equals(summary, lastSummary, StringComparison.Ordinal))
            {
                lastSummary = summary;
                progress?.Report($"[ROI][WDI] {summary}");
            }

            var passed = expectedOn
                ? roi2On && roi3On
                : !roi2On && !roi3On;

            if (passed)
            {
                var message = expectedOn
                    ? $"[ACK][PASS] WDI Test - ROI2/ROI3 sang. {summary}"
                    : $"[ACK][PASS] WDI Test - ROI2/ROI3 khong sang. {summary}";
                progress?.Report(message);
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = true,
                    Message = message,
                };
            }

            try
            {
                await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var failMessage = expectedOn
            ? $"[ACK][FAIL] WDI Test - khong thay ROI2/ROI3 sang trong {timeout.TotalSeconds:0.#}s. Last={lastSummary ?? "None"}"
            : $"[ACK][FAIL] WDI Test - van thay ROI2/ROI3 sang trong {timeout.TotalSeconds:0.#}s. Last={lastSummary ?? "None"}";
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = "WDI Test",
            IsPassed = false,
            Message = failMessage,
        };
    }

    private async Task<TestStepResult> DetectBellWdiBlinkCoreAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        int expectedBlinkCount,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var roi2BlinkCount = 0;
        var roi3BlinkCount = 0;
        bool roi2PreviousState = false; // false = OFF, true = ON
        bool roi3PreviousState = false;
        bool roi2StateInitialized = false;
        bool roi3StateInitialized = false;
        string? lastSummary = null;

        progress?.Report($"[INFO] WDI Blink Test: bat dau detect blink it nhat {expectedBlinkCount} lan (1 hoac 2 lan deu PASS) trong {timeout.TotalSeconds:0.#}s.");

        while (!timeoutCts.IsCancellationRequested)
        {
            using var camera1Frame = await CaptureBellCamera1FrameAsync().ConfigureAwait(false);
            using var camera2Frame = await CaptureBellCamera2FrameAsync().ConfigureAwait(false);
            var rois = ResolveBellRois(camera1Frame, camera2Frame, roi, bellRois);
            
            if (rois[1].Width <= 0 || rois[1].Height <= 0 || rois[2].Width <= 0 || rois[2].Height <= 0)
            {
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = false,
                    Message = "[ACK][FAIL] WDI Test - ROI2/ROI3 nam ngoai khung anh.",
                };
            }

            var roi2Colors = AnalyzeRoiColors(camera1Frame, rois[1], "bell");
            var roi3Colors = AnalyzeRoiColors(camera1Frame, rois[2], "bell");
            
            // ROI2 detect: Blue hoặc Red
            var roi2On = (roi2Colors & (LedColorFlags.Blue | LedColorFlags.Red)) != LedColorFlags.None;
            // ROI3 detect: Green hoặc Orange
            var roi3On = (roi3Colors & (LedColorFlags.Green | LedColorFlags.Orange)) != LedColorFlags.None;

            var summary = $"ROI2={FormatRoiColors(roi2Colors)}({roi2On})[{roi2BlinkCount}], ROI3={FormatRoiColors(roi3Colors)}({roi3On})[{roi3BlinkCount}]";
            
            if (!string.Equals(summary, lastSummary, StringComparison.Ordinal))
            {
                lastSummary = summary;
                progress?.Report($"[ROI][WDI] {summary}");
            }

            // Initialize previous state on first read
            if (!roi2StateInitialized)
            {
                roi2PreviousState = roi2On;
                roi2StateInitialized = true;
            }
            if (!roi3StateInitialized)
            {
                roi3PreviousState = roi3On;
                roi3StateInitialized = true;
            }

            // Detect ROI2 blink: OFF->ON transition
            if (!roi2PreviousState && roi2On)
            {
                roi2BlinkCount++;
                progress?.Report($"[INFO] WDI Blink: ROI2 blink {roi2BlinkCount}/{expectedBlinkCount}");
            }

            // Detect ROI3 blink: OFF->ON transition
            if (!roi3PreviousState && roi3On)
            {
                roi3BlinkCount++;
                progress?.Report($"[INFO] WDI Blink: ROI3 blink {roi3BlinkCount}/{expectedBlinkCount}");
            }

            // Update previous states
            roi2PreviousState = roi2On;
            roi3PreviousState = roi3On;

            // Check if both ROI2 and ROI3 reached expected blink count
            if (roi2BlinkCount >= expectedBlinkCount && roi3BlinkCount >= expectedBlinkCount)
            {
                var message = $"[ACK][PASS] WDI Test - ROI2 va ROI3 deu blink {expectedBlinkCount} lan. {summary}";
                progress?.Report(message);
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = true,
                    Message = message,
                };
            }

            try
            {
                await Task.Delay(pollDelay, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        var failMessage = $"[ACK][FAIL] WDI Test - khong thay ROI2/ROI3 blink {expectedBlinkCount} lan trong {timeout.TotalSeconds:0.#}s. ROI2={roi2BlinkCount}, ROI3={roi3BlinkCount}. Last={lastSummary ?? "None"}";
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = "WDI Test",
            IsPassed = false,
            Message = failMessage,
        };
    }

    private static Rectangle BoundRoi(Bitmap frame, RoiRegion roi)
    {
        return Rectangle.Intersect(
            new Rectangle(Point.Empty, frame.Size),
            new Rectangle(roi.X, roi.Y, roi.Width, roi.Height));
    }

    private static IReadOnlyList<Rectangle> CreateButtonRois(Rectangle roi, Size frameSize)
    {
        var buttonRoiWidth = Math.Max(1, roi.Width);
        var buttonRoiHeight = Math.Max(1, roi.Height);
        var groupWidth = buttonRoiWidth * 3;
        var maxGroupX = Math.Max(0, frameSize.Width - groupWidth);
        var maxY = Math.Max(0, frameSize.Height - buttonRoiHeight);
        var groupX = Math.Clamp(roi.X, 0, maxGroupX);
        var y = Math.Clamp(roi.Y, 0, maxY);

        return new[]
        {
            new Rectangle(groupX, y, buttonRoiWidth, buttonRoiHeight),
            new Rectangle(groupX + buttonRoiWidth, y, buttonRoiWidth, buttonRoiHeight),
            new Rectangle(groupX + buttonRoiWidth * 2, y, buttonRoiWidth, buttonRoiHeight),
        };

    }

    private static IReadOnlyList<Rectangle> ResolveButtonRois(Bitmap frame, RoiRegion roi, IReadOnlyList<RoiRegion>? buttonRois)
    {
        if (buttonRois is { Count: >= 3 })
        {
            return buttonRois
                .Take(3)
                .Select(item => BoundRoi(frame, item))
                .ToArray();
        }

        return CreateButtonRois(BoundRoi(frame, roi), frame.Size);
    }

    private static IReadOnlyList<Rectangle> ResolveBellRois(
        Bitmap camera1Frame,
        Bitmap camera2Frame,
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois)
    {
        if (bellRois is { Count: >= 3 })
        {
            return new[]
            {
                BoundRoi(camera2Frame, bellRois[0]),
                BoundRoi(camera1Frame, bellRois[1]),
                BoundRoi(camera1Frame, bellRois[2]),
            };
        }

        var camera1Rois = CreateButtonRois(BoundRoi(camera1Frame, roi), camera1Frame.Size);
        return new[]
        {
            BoundRoi(camera2Frame, roi),
            camera1Rois[1],
            camera1Rois[2],
        };
    }

    private LedColorFlags AnalyzeBellRoiColorsByCount(
        Bitmap frame,
        Rectangle roi,
        LedColorFlags requiredColors,
        Bitmap baselineFrame,
        Rectangle baselineRoi,
        double minValueDelta,
        Dictionary<LedColorFlags, BellColorMatch> bestMatches,
        TimeSpan frameElapsed,
        bool allowBrightRedBloom = false)
    {
        var detected = LedColorFlags.None;

        foreach (var colorFlag in EnumerateRequiredColors(requiredColors))
        {
            var bellColorThreshold = colorFlag switch
            {
                LedColorFlags.Blue => _bellLedColorThresholds.Roi2Blue,
                LedColorFlags.Green => _bellLedColorThresholds.Roi3Green,
                _ => null,
            };
            var (matchCount, sampleCount, requiredMatches) = CountRoiColorMatches(
                frame,
                roi,
                "bell",
                colorFlag,
                requiredRatio: 0.02,
                minimumRequiredMatches: 3,
                baselineFrame,
                baselineRoi,
                minValueDelta,
                allowBrightRedBloom,
                bellColorThreshold);

            if (matchCount >= requiredMatches)
            {
                detected |= colorFlag;
            }

            if (!bestMatches.TryGetValue(colorFlag, out var best) || matchCount > best.Matched)
            {
                bestMatches[colorFlag] = new BellColorMatch(matchCount, sampleCount, requiredMatches, frameElapsed);
            }
        }

        return detected;
    }

    private readonly record struct BellColorMatch(int Matched, int Sampled, int Required, TimeSpan Elapsed);

    private static IEnumerable<LedColorFlags> EnumerateRequiredColors(LedColorFlags requiredColors)
    {
        foreach (var colorFlag in new[]
        {
            LedColorFlags.Red,
            LedColorFlags.Green,
            LedColorFlags.Blue,
            LedColorFlags.Yellow,
            LedColorFlags.Orange,
        })
        {
            if (requiredColors.HasFlag(colorFlag))
            {
                yield return colorFlag;
            }
        }
    }

    private static string BuildBestBellRoiMatchSummary(
        IReadOnlyDictionary<LedColorFlags, BellColorMatch> roi1Matches,
        IReadOnlyDictionary<LedColorFlags, BellColorMatch> roi2Matches,
        IReadOnlyDictionary<LedColorFlags, BellColorMatch> roi3Matches)
    {
        static string FormatMatches(IReadOnlyDictionary<LedColorFlags, BellColorMatch> matches)
            => matches.Count == 0 ? "NotChecked" : string.Join("; ", matches.Select(item =>
                $"{FormatColorName(item.Key)}={item.Value.Matched}/{item.Value.Sampled}, required {item.Value.Required}, t={item.Value.Elapsed.TotalMilliseconds:0}ms"));

        return $"Best by color: ROI1({FormatMatches(roi1Matches)}); ROI2({FormatMatches(roi2Matches)}); ROI3({FormatMatches(roi3Matches)})";
    }

    private static string FormatColorName(LedColorFlags colorFlag)
    {
        return colorFlag switch
        {
            LedColorFlags.Red => "Red",
            LedColorFlags.Green => "Green",
            LedColorFlags.Blue => "Blue",
            LedColorFlags.Yellow => "Yellow",
            LedColorFlags.Orange => "Orange",
            _ => colorFlag.ToString(),
        };
    }

    private LedColorFlags AnalyzeRoiColors(Bitmap frame, Rectangle roi, string deviceType)
    {
        const int sampleStep = 4;
        var detected = LedColorFlags.None;
        var useBellHsv = deviceType.Equals("bell", StringComparison.OrdinalIgnoreCase);
        var thresholds = useBellHsv ? null : _thresholdProvider.GetProfile(deviceType);

        for (var y = roi.Top; y < roi.Bottom; y += sampleStep)
        {
            for (var x = roi.Left; x < roi.Right; x += sampleStep)
            {
                var color = frame.GetPixel(x, y);

                if (useBellHsv ? IsBellHsvColor(color, LedColorFlags.Red) : thresholds!.IsRed(color.R, color.G, color.B))
                {
                    detected |= LedColorFlags.Red;
                }

                if (useBellHsv ? IsBellHsvColor(color, LedColorFlags.Green) : thresholds!.IsGreen(color.R, color.G, color.B))
                {
                    detected |= LedColorFlags.Green;
                }

                if (useBellHsv ? IsBellHsvColor(color, LedColorFlags.Blue) : thresholds!.IsBlue(color.R, color.G, color.B))
                {
                    detected |= LedColorFlags.Blue;
                }

                if (useBellHsv ? IsBellHsvColor(color, LedColorFlags.Yellow) : thresholds!.IsYellow(color.R, color.G, color.B))
                {
                    detected |= LedColorFlags.Yellow;
                }

                if (useBellHsv ? IsBellHsvColor(color, LedColorFlags.Orange) : thresholds!.IsOrange(color.R, color.G, color.B))
                {
                    detected |= LedColorFlags.Orange;
                }

                if ((detected & (LedColorFlags.Red | LedColorFlags.Green | LedColorFlags.Yellow | LedColorFlags.Blue)) ==
                    (LedColorFlags.Red | LedColorFlags.Green | LedColorFlags.Yellow | LedColorFlags.Blue))
                {
                    return detected;
                }
            }
        }

        return detected;
    }

    private bool HasStrongRoiColor(Bitmap frame, Rectangle roi, string deviceType, LedColorFlags colorFlag)
    {
        var (matchCount, _, requiredMatches) = CountRoiColorMatches(frame, roi, deviceType, colorFlag);
        return matchCount >= requiredMatches;
    }

    private (int MatchCount, int SampleCount, int RequiredMatches) CountRoiColorMatches(
        Bitmap frame,
        Rectangle roi,
        string deviceType,
        LedColorFlags colorFlag,
        double requiredRatio = 0.04,
        int minimumRequiredMatches = 5,
        Bitmap? baselineFrame = null,
        Rectangle? baselineRoi = null,
        double minValueDelta = 0,
        bool allowBrightRedBloom = false,
        BellLedColorThreshold? bellColorThreshold = null)
    {
        const int sampleStep = 4;
        var useBellHsv = deviceType.Equals("bell", StringComparison.OrdinalIgnoreCase);
        var thresholds = useBellHsv ? null : _thresholdProvider.GetProfile(deviceType);
        var sampleCount = 0;
        var matchCount = 0;

        for (var y = roi.Top; y < roi.Bottom; y += sampleStep)
        {
            for (var x = roi.Left; x < roi.Right; x += sampleStep)
            {
                sampleCount++;
                var color = frame.GetPixel(x, y);
                if (baselineFrame is not null && baselineRoi.HasValue && minValueDelta > 0)
                {
                    var baselineX = baselineRoi.Value.Left + (x - roi.Left);
                    var baselineY = baselineRoi.Value.Top + (y - roi.Top);
                    if (baselineX < 0 || baselineX >= baselineFrame.Width || baselineY < 0 || baselineY >= baselineFrame.Height)
                    {
                        continue;
                    }

                    var baselineColor = baselineFrame.GetPixel(baselineX, baselineY);
                    if (GetValue(color) - GetValue(baselineColor) < minValueDelta)
                    {
                        continue;
                    }
                }

                var matched = useBellHsv
                    ? IsBellHsvColor(color, colorFlag, allowBrightRedBloom, bellColorThreshold)
                    : colorFlag switch
                    {
                        LedColorFlags.Red => thresholds!.IsRed(color.R, color.G, color.B),
                        LedColorFlags.Green => thresholds!.IsGreen(color.R, color.G, color.B),
                        LedColorFlags.Blue => thresholds!.IsBlue(color.R, color.G, color.B),
                        LedColorFlags.Yellow => thresholds!.IsYellow(color.R, color.G, color.B),
                        LedColorFlags.Orange => thresholds!.IsOrange(color.R, color.G, color.B),
                        _ => false,
                    };

                if (matched)
                {
                    matchCount++;
                }
            }
        }

        if (sampleCount == 0)
        {
            return (0, 0, 1);
        }

        var requiredMatches = Math.Max(minimumRequiredMatches, (int)Math.Ceiling(sampleCount * requiredRatio));
        return (matchCount, sampleCount, requiredMatches);
    }

    private static double GetValue(Color color)
    {
        return Math.Max(color.R, Math.Max(color.G, color.B)) / 255.0;
    }

    private static void ValidateBellLedColorThreshold(BellLedColorThreshold threshold, string configKey)
    {
        if (!(threshold.MinHue >= 0 && threshold.MaxHue <= 360 && threshold.MinHue <= threshold.MaxHue))
        {
            throw new InvalidDataException($"{configKey}: Hue phai dam bao 0 <= minHue <= maxHue <= 360.");
        }

        if (!(threshold.MinSaturation is >= 0 and <= 1 && threshold.MinValue is >= 0 and <= 1))
        {
            throw new InvalidDataException($"{configKey}: minSaturation va minValue phai nam trong khoang 0 den 1.");
        }
    }

    private static string FormatBellLedColorThreshold(BellLedColorThreshold threshold)
        => $"H={threshold.MinHue:0.#}-{threshold.MaxHue:0.#}, S>={threshold.MinSaturation:0.00}, V>={threshold.MinValue:0.00}";

    private static bool IsBellHsvColor(
        Color color,
        LedColorFlags colorFlag,
        bool allowBrightBloom = false,
        BellLedColorThreshold? threshold = null)
    {
        var hue = color.GetHue();
        var saturation = color.GetSaturation();
        var value = Math.Max(color.R, Math.Max(color.G, color.B)) / 255.0;

        if (threshold is not null)
        {
            return IsHueInRange(hue, threshold.MinHue, threshold.MaxHue) &&
                saturation >= threshold.MinSaturation && value >= threshold.MinValue;
        }

        if (allowBrightBloom &&
            colorFlag == LedColorFlags.Red &&
            value >= 0.75 &&
            (saturation < 0.35 || IsHueInRange(hue, 0, 70) || IsHueInRange(hue, 330, 360)))
        {
            return true;
        }

        if (saturation < 0.40 || value < 0.60)
        {
            return false;
        }

        return colorFlag switch
        {
            LedColorFlags.Red => IsHueInRange(hue, 350, 360) || IsHueInRange(hue, 0, 18),
            LedColorFlags.Green => IsHueInRange(hue, 95, 160),
            LedColorFlags.Blue => IsHueInRange(hue, 185, 230),
            LedColorFlags.Yellow => IsHueInRange(hue, 45, 65),
            LedColorFlags.Orange => IsHueInRange(hue, 20, 38),
            _ => false,
        };
    }

    private static bool IsHueInRange(float hue, float min, float max)
    {
        return hue >= min && hue <= max;
    }

    private static string BuildMissingColors(LedColorFlags detected, LedColorFlags required)
    {
        var missing = new List<string>();
        if (required.HasFlag(LedColorFlags.Red) && !detected.HasFlag(LedColorFlags.Red))
        {
            missing.Add("Red");
        }

        if (required.HasFlag(LedColorFlags.Green) && !detected.HasFlag(LedColorFlags.Green))
        {
            missing.Add("Green");
        }

        if (required.HasFlag(LedColorFlags.Yellow) && !detected.HasFlag(LedColorFlags.Yellow))
        {
            missing.Add("Yellow");
        }

        return missing.Count == 0 ? "Missing=None" : $"Missing={string.Join(",", missing)}";
    }

    private static string BuildMissingButtonRoiColors(IReadOnlyList<LedColorFlags> detectedByRoi)
    {
        var missing = new List<string>();
        if (!detectedByRoi[0].HasFlag(LedColorFlags.Blue))
        {
            missing.Add("ROI1=Blue");
        }

        if (!detectedByRoi[1].HasFlag(LedColorFlags.Yellow))
        {
            missing.Add("ROI2=Yellow");
        }

        if (!detectedByRoi[2].HasFlag(LedColorFlags.Red))
        {
            missing.Add("ROI3=Red");
        }

        return missing.Count == 0 ? "Missing=None" : $"Missing={string.Join(",", missing)}";
    }

    private static string BuildMissingButtonBlinkStates(IReadOnlyList<bool> blinkOffAfterOnByRoi)
    {
        var missing = new List<string>();
        if (!blinkOffAfterOnByRoi[0])
        {
            missing.Add("ROI1=BlueBlink");
        }

        if (!blinkOffAfterOnByRoi[1])
        {
            missing.Add("ROI2=YellowBlink");
        }

        if (!blinkOffAfterOnByRoi[2])
        {
            missing.Add("ROI3=RedBlink");
        }

        return missing.Count == 0 ? "BlinkMissing=None" : $"BlinkMissing={string.Join(",", missing)}";
    }

    private static string FormatRoiColors(LedColorFlags result)
    {
        if (result == LedColorFlags.None)
        {
            return "None";
        }

        var colors = new List<string>();
        if (result.HasFlag(LedColorFlags.Green))
        {
            colors.Add("Green");
        }

        if (result.HasFlag(LedColorFlags.Blue))
        {
            colors.Add("Blue");
        }

        if (result.HasFlag(LedColorFlags.Yellow))
        {
            colors.Add("Yellow");
        }

        if (result.HasFlag(LedColorFlags.Red))
        {
            colors.Add("Red");
        }

        if (result.HasFlag(LedColorFlags.Orange))
        {
            colors.Add("Orange");
        }

        return string.Join("+", colors);
    }

    private static string FormatBlinkState(bool wasExpectedOn, bool blinkOffAfterOn)
    {
        if (blinkOffAfterOn)
        {
            return "OK";
        }

        return wasExpectedOn ? "WaitingOff" : "WaitingOn";
    }

    /// <summary>
    /// WDI Test cho Smoke/Heat: detect LED đỏ và xanh trong ROI.
    /// Logic giống hệt LED Test — accumulate màu, pass khi thấy đủ đỏ + xanh trong timeout.
    /// Thiết bị smoke khi WDI ON sẽ nhấp nháy đỏ → xanh → lặp lại.
    /// </summary>
    private async Task<TestStepResult> DetectSmokeHeatWdiSequenceCoreAsync(
        RoiRegion roi,
        string deviceType,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        // Dùng cùng hàm sequence: đỏ trước, xanh sau
        return await DetectRedThenGreenSequenceAsync(
            roi, deviceType, timeout, pollDelay, "WDI Test", progress, ct)
            .ConfigureAwait(false);
    }

    [Flags]
    private enum LedColorFlags
    {
        None = 0,
        Red = 1,
        Green = 2,
        Yellow = 4,
        Blue = 8,
        Orange = 16,
    }
}
