using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Application.Services;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Infrastructure.Camera;

public sealed class LedDetectionService : ILedDetectionService
{
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly IBellDualCameraService? _bellDualCameraService;
    private readonly ILedColorThresholdProvider _thresholdProvider;
    private readonly BellLedColorThresholds _bellLedColorThresholds;
    private readonly TimeSpan _roi3OrangeTimeout;
    private readonly TimeSpan _ledRestoreSettle;
    private readonly TimeSpan _ledRestoreTimeout;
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
        var testSettings = bellWifiConfig?.TestSettings ?? new BellTestSettings();
        if (testSettings.Roi3OrangeTimeoutMs <= 0)
            throw new InvalidDataException("testSettings.roi3OrangeTimeoutMs phai > 0.");
        if (testSettings.LedRestoreSettleMs < 0 || testSettings.LedRestoreTimeoutMs <= 0)
            throw new InvalidDataException("testSettings.ledRestoreSettleMs phai >= 0 va ledRestoreTimeoutMs phai > 0.");
        _roi3OrangeTimeout = TimeSpan.FromMilliseconds(testSettings.Roi3OrangeTimeoutMs);
        _ledRestoreSettle = TimeSpan.FromMilliseconds(testSettings.LedRestoreSettleMs);
        _ledRestoreTimeout = TimeSpan.FromMilliseconds(testSettings.LedRestoreTimeoutMs);
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi1Red, "ledColorThresholds.roi1Red");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi2Blue, "ledColorThresholds.roi2Blue");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi2Red, "ledColorThresholds.roi2Red");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi3Green, "ledColorThresholds.roi3Green");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi3Orange, "ledColorThresholds.roi3Orange");
        _logger = logger;
    }

    public bool IsBellPreviewRoiDetected(Bitmap frame, Rectangle roi, int roiNumber)
    {
        var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), roi);
        if (boundedRoi.IsEmpty)
            return false;

        bool IsDetected(int roiIndex, LedColorFlags color)
        {
            var (matched, _, required) = CountBellRoiColorMatches(frame.GetPixel, boundedRoi, (roiIndex, color));
            return matched >= required;
        }

        return roiNumber switch
        {
            1 => IsDetected(0, LedColorFlags.Red),
            2 => IsDetected(1, LedColorFlags.Blue) || IsDetected(1, LedColorFlags.Red),
            3 => IsDetected(2, LedColorFlags.Green) || IsDetected(2, LedColorFlags.Orange),
            _ => throw new ArgumentOutOfRangeException(nameof(roiNumber)),
        };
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
        CancellationToken ct = default,
        Func<CancellationToken, Task<long>>? startSequence = null)
    {
        return DetectBellLedColorsCoreAsync(roi, bellRois, timeout, pollDelay, progress, ct, startSequence);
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
        CancellationToken ct,
        Func<CancellationToken, Task<long>>? startSequence)
    {
        var camera1FrameLog = progress is null ? null : new List<string>();
        BellOrangeCapture? orangeCapture = null;
        try
        {
            return await WithBellFramesAsync((frames, framesLost) =>
                DetectBellLedFramesAsync(frames, roi, bellRois, timeout, pollDelay, progress, ct, startSequence,
                    framesLost, camera1FrameLog, capture => orangeCapture = capture)).ConfigureAwait(false);
        }
        finally
        {
            if (camera1FrameLog is { Count: > 0 })
                progress?.Report(string.Join(Environment.NewLine, camera1FrameLog));
            if (orangeCapture is { } capture)
                SaveBellOrangeCapture(capture, progress);
        }
    }

    private async Task<TestStepResult> WithBellFramesAsync(
        Func<ChannelReader<BellLedFrame>, Func<bool>, Task<TestStepResult>> readFrames)
    {
        var cameras = _bellDualCameraService
            ?? throw new InvalidOperationException("Bell LED Test can hai camera.");
        var frames = Channel.CreateBounded<BellLedFrame>(new BoundedChannelOptions(32) { SingleReader = true });
        var lostFrame = 0;

        void QueueFrame(int camera, FrameReadyEventArgs args)
        {
            if (!frames.Writer.TryWrite(new BellLedFrame(camera, args.CaptureTimestamp, args.Frame)))
                Interlocked.Exchange(ref lostFrame, 1);
        }

        void OnCamera1(object? sender, FrameReadyEventArgs args) => QueueFrame(0, args);
        void OnCamera2(object? sender, FrameReadyEventArgs args) => QueueFrame(1, args);

        cameras.Camera1RawFrameReady += OnCamera1;
        cameras.Camera2RawFrameReady += OnCamera2;
        try
        {
            if (!cameras.IsCamera1Running || !cameras.IsCamera2Running)
                cameras.StartPreview();

            return await readFrames(frames.Reader, () => Volatile.Read(ref lostFrame) != 0).ConfigureAwait(false);
        }
        finally
        {
            cameras.Camera1RawFrameReady -= OnCamera1;
            cameras.Camera2RawFrameReady -= OnCamera2;
            frames.Writer.TryComplete();
        }
    }

    private readonly record struct BellLedFrame(int Camera, long CaptureTimestamp, CameraFrame Image);
    private readonly record struct BellOrangeCapture(CameraFrame Image, CameraFrame Baseline, Rectangle Roi, BellColorMatch Match);

    private async Task<TestStepResult> DetectBellLedFramesAsync(
        ChannelReader<BellLedFrame> frames,
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        TimeSpan timeout,
        TimeSpan pollDelay,
        IProgress<string>? progress,
        CancellationToken ct,
        Func<CancellationToken, Task<long>>? startSequence,
        Func<bool> framesLost,
        List<string>? camera1FrameLog,
        Action<BellOrangeCapture> rememberOrangeCapture)
    {
        const string stepName = "Bell LED ROI Detect";
        var sequence = new (int RoiIndex, LedColorFlags Color)[]
        {
            (1, LedColorFlags.Blue),
            (1, LedColorFlags.Red),
            (2, LedColorFlags.Green),
            (2, LedColorFlags.Orange),
        };
        var orangeStepIndex = sequence.Length - 1;
        var roi1Red = (RoiIndex: 0, Color: LedColorFlags.Red);
        var bestMatches = new Dictionary<LedColorFlags, BellColorMatch>[] { new(), new(), new() };

        var baselines = new CameraFrame?[2];
        using (var baselineCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            baselineCts.CancelAfter(timeout);
            try
            {
                while (baselines[0] is null || baselines[1] is null)
                {
                    var frame = await frames.ReadAsync(baselineCts.Token).ConfigureAwait(false);
                    if (baselines[frame.Camera] is null)
                    {
                        ValidateBellFrame(frame);
                        baselines[frame.Camera] = frame.Image;
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Fail("Timeout cho anh nen moi tu ca hai camera.");
            }
        }
        var baselineCamera1 = baselines[0]!;
        var baselineCamera2 = baselines[1]!;
        var rois = ResolveBellRois(FrameSize(baselineCamera1), FrameSize(baselineCamera2), roi, bellRois);
        if (rois.Any(area => area.Width <= 0 || area.Height <= 0))
        {
            return Fail("ROI nam ngoai anh nen. ROI1 dung Camera2, ROI2/ROI3 dung Camera1.");
        }

        progress?.Report($"[INFO] {stepName}: da chup anh nen cua ca hai camera.");
        progress?.Report($"[INFO] {stepName}: ROI1 Red {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi1Red)}, " +
            $"ROI2 Blue {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi2Blue)}, " +
            $"ROI2 Red {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi2Red)}, " +
            $"ROI3 Green {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi3Green)}, " +
            $"ROI3 Orange {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi3Orange)}.");
        ct.ThrowIfCancellationRequested();
        var startTimestamp = startSequence is null
            ? Stopwatch.GetTimestamp()
            : await startSequence(ct).ConfigureAwait(false);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var orangeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
        var remaining = timeout - Stopwatch.GetElapsedTime(startTimestamp);
        timeoutCts.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        var stepIndex = 0;
        var waitForColorToClear = false;
        var lastFrameTimestamp = new long[2];
        var nextPollAt = TimeSpan.Zero;
        var orangeDeadline = TimeSpan.MaxValue;
        var roi1RedPassed = false;
        string? ledStillOn = null;
        progress?.Report($"[INFO] {stepName}: Timeout chung {timeout.TotalMilliseconds:0}ms, nghi {pollDelay.TotalMilliseconds:0}ms cho ba pha dau Camera 1. ROI1 Red Camera 2 duoc kiem tra doc lap trong cung luot.");

        while (!timeoutCts.IsCancellationRequested)
        {
            var frameToken = stepIndex == orangeStepIndex ? orangeTimeoutCts.Token : timeoutCts.Token;
            BellLedFrame frame;
            try
            {
                frame = await frames.ReadAsync(frameToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (frameToken.IsCancellationRequested)
            {
                break;
            }

            var image = frame.Image;
            if (frame.CaptureTimestamp < startTimestamp || frame.CaptureTimestamp <= lastFrameTimestamp[frame.Camera])
                continue;
            lastFrameTimestamp[frame.Camera] = frame.CaptureTimestamp;
            var elapsed = Stopwatch.GetElapsedTime(startTimestamp, frame.CaptureTimestamp);
            if (frameToken.IsCancellationRequested)
                break;
            if (frame.Camera == 0 && stepIndex == orangeStepIndex && elapsed >= orangeDeadline)
                break;
            if (elapsed >= timeout)
                continue;

            ValidateBellFrame(frame);
            var baseline = frame.Camera == 0 ? baselineCamera1 : baselineCamera2;
            if (FrameSize(image) != FrameSize(baseline))
                return Fail($"Kich thuoc anh Camera {frame.Camera + 1} da thay doi sau khi chup anh nen.");
            BellColorMatch MeasureFrame((int RoiIndex, LedColorFlags Color) step) =>
                MeasureBellRoiColor(image, rois[step.RoiIndex], step, baseline, elapsed);

            (BellColorMatch Blue, BellColorMatch Red, BellColorMatch Green, BellColorMatch Orange)? camera1Matches = null;
            if (frame.Camera == 0 && camera1FrameLog is not null)
            {
                var blue = MeasureFrame(sequence[0]);
                var red = MeasureFrame(sequence[1]);
                var green = MeasureFrame(sequence[2]);
                var orange = MeasureFrame(sequence[3]);
                camera1Matches = (blue, red, green, orange);
                var phase = stepIndex < sequence.Length
                    ? $"buoc {stepIndex + 1}/{sequence.Length} {FormatColorName(sequence[stepIndex].Color)}"
                    : "da du 4 pha";
                if (stepIndex == orangeStepIndex)
                    phase += $" (han t={Math.Min(orangeDeadline.TotalMilliseconds, timeout.TotalMilliseconds):0.0}ms)";
                var frameLabel = $"Camera 1 t={elapsed.TotalMilliseconds:0.0}ms, {phase}.";
                camera1FrameLog.Add($"[ROI2-FRAME] {frameLabel} Blue={FormatCount(blue)}; Red={FormatCount(red)}.");
                camera1FrameLog.Add($"[ROI3-FRAME] {frameLabel} Green={FormatCount(green)}; Orange={FormatCount(orange)}.");
            }

            BellColorMatch Measure((int RoiIndex, LedColorFlags Color) step)
            {
                if (camera1Matches is not { } matches)
                    return MeasureFrame(step);

                return step switch
                {
                    (1, LedColorFlags.Blue) => matches.Blue,
                    (1, LedColorFlags.Red) => matches.Red,
                    (2, LedColorFlags.Green) => matches.Green,
                    (2, LedColorFlags.Orange) => matches.Orange,
                    _ => MeasureFrame(step),
                };
            }

            if (frame.Camera == 1)
            {
                if (!roi1RedPassed)
                {
                    var red = Measure(roi1Red);
                    RememberBest(roi1Red, red);
                    roi1RedPassed = red.Matched >= red.Required;
                    if (roi1RedPassed)
                    {
                        progress?.Report($"[INFO] {stepName}: Camera 2 dat ROI1 Red, {FormatMatch(red)}.");
                        progress?.Report("[ROI1][PASS]");
                    }
                }
            }
            else if (stepIndex < sequence.Length && (stepIndex == orangeStepIndex || elapsed >= nextPollAt))
            {
                var current = sequence[stepIndex];
                var match = Measure(current);
                nextPollAt = elapsed + pollDelay;
                RememberBest(current, match);
                if (match.Matched < match.Required)
                    waitForColorToClear = false;
                else if (!waitForColorToClear)
                {
                    (int RoiIndex, LedColorFlags Color)? mustBeOff = current switch
                    {
                        (1, LedColorFlags.Red) => (1, LedColorFlags.Blue),
                        (2, LedColorFlags.Orange) => (2, LedColorFlags.Green),
                        _ => null,
                    };
                    if (mustBeOff is { } previous)
                    {
                        var (matched, sampled, required) = CountBellRoiColorMatches(
                            (x, y) => ReadBgrPixel(image, x, y), rois[previous.RoiIndex], previous);
                        var previousColor = $"ROI{previous.RoiIndex + 1} {FormatColorName(previous.Color)}";
                        if (matched >= required)
                        {
                            ledStillOn = $"{previousColor} van sang khi {FormatColorName(current.Color)} dat nguong " +
                                $"({matched}/{sampled}, required {required})";
                            continue;
                        }

                        progress?.Report($"[INFO] {stepName}: {previousColor} OFF trong pha {FormatColorName(current.Color)}, " +
                            $"{matched}/{sampled}, required {required}, t={elapsed.TotalMilliseconds:0.0}ms.");
                    }

                    ledStillOn = null;
                    progress?.Report($"[INFO] {stepName}: Camera 1 dat buoc {stepIndex + 1}/{sequence.Length} " +
                        $"ROI{current.RoiIndex + 1} {FormatColorName(current.Color)}, {FormatMatch(match)}.");
                    if (current == (1, LedColorFlags.Red))
                        progress?.Report("[ROI2][PASS]");
                    else if (current == (2, LedColorFlags.Orange))
                    {
                        rememberOrangeCapture(new BellOrangeCapture(image, baseline, rois[current.RoiIndex], match));
                        progress?.Report("[ROI3][PASS]");
                    }
                    stepIndex++;
                    if (stepIndex == orangeStepIndex)
                    {
                        orangeDeadline = elapsed + _roi3OrangeTimeout;
                        var effectiveDeadline = orangeDeadline < timeout ? orangeDeadline : timeout;
                        var orangeRemaining = effectiveDeadline - Stopwatch.GetElapsedTime(startTimestamp);
                        if (orangeRemaining > TimeSpan.Zero)
                            orangeTimeoutCts.CancelAfter(orangeRemaining);
                        else
                            orangeTimeoutCts.Cancel();

                        progress?.Report($"[INFO] {stepName}: Cham ROI3 Orange ngay sau ROI3 Green, " +
                            $"timeout rieng {_roi3OrangeTimeout.TotalMilliseconds:0}ms, han t={effectiveDeadline.TotalMilliseconds:0.0}ms.");
                    }
                    if (stepIndex < sequence.Length)
                    {
                        var next = sequence[stepIndex];
                        var nextMatch = Measure(next);
                        waitForColorToClear = nextMatch.Matched >= nextMatch.Required;
                        if (waitForColorToClear)
                        {
                            progress?.Report($"[INFO] {stepName}: ROI{next.RoiIndex + 1} {FormatColorName(next.Color)} " +
                                "da co trong khung hinh truoc, cho mau tat va xuat hien lai.");
                        }
                    }
                }
            }

            if (stepIndex == sequence.Length && roi1RedPassed)
                break;
        }

        if (stepIndex == sequence.Length && roi1RedPassed)
        {
            if (framesLost())
                return Fail("Mat khung hinh do hang doi day, khong the xac nhan ket qua camera.");

            var message = $"[ACK][PASS] {stepName} - Camera 1: ROI2 Blue -> ROI2 Red -> ROI3 Green -> ROI3 Orange. Camera 2: ROI1 Red. {BestMatches()}";
            _logger.LogInformation("{Message}", message);
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = true, Message = message };
        }

        var orangeTimedOut = !ct.IsCancellationRequested && stepIndex == orangeStepIndex && orangeDeadline < timeout;
        var reason = ct.IsCancellationRequested
            ? "Da huy do camera"
            : orangeTimedOut
                ? $"Het timeout ROI3 Orange {_roi3OrangeTimeout.TotalMilliseconds:0}ms sau ROI3 Green, han t={orangeDeadline.TotalMilliseconds:0.0}ms"
                : $"Het timeout chung {timeout.TotalMilliseconds:0}ms";
        var details = new List<string>();
        if (stepIndex < sequence.Length)
        {
            var pending = sequence[stepIndex];
            var color = $"ROI{pending.RoiIndex + 1} {FormatColorName(pending.Color)}";
            var detail = ledStillOn ?? (waitForColorToClear
                ? $"{color} xuat hien som va chua tat de ghi nhan lan sang moi"
                : $"chua thay {color} dat nguong");
            details.Add($"Camera 1 buoc {stepIndex + 1}/{sequence.Length}: {detail}");
        }
        if (!roi1RedPassed && !orangeTimedOut)
            details.Add("Camera 2: chua thay ROI1 Red dat nguong so voi anh nen");
        return Fail($"{reason}. {string.Join(". ", details)}.");

        void RememberBest((int RoiIndex, LedColorFlags Color) step, BellColorMatch match)
        {
            var roiBest = bestMatches[step.RoiIndex];
            if (!roiBest.TryGetValue(step.Color, out var best) || match.Matched > best.Matched)
                roiBest[step.Color] = match;
        }

        static string FormatCount(BellColorMatch match) =>
            $"{match.Matched}/{match.Sampled}, required {match.Required}";

        static string FormatMatch(BellColorMatch match) =>
            $"{FormatCount(match)}, t={match.Elapsed.TotalMilliseconds:0.0}ms";

        string BestMatches() => BuildBestBellRoiMatchSummary(bestMatches[0], bestMatches[1], bestMatches[2]);

        TestStepResult Fail(string detail)
        {
            var message = $"[ACK][FAIL] {stepName} - {detail} {BestMatches()}";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, Message = message };
        }
    }

    public async Task<TestStepResult> VerifyBellLedRestAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        progress?.Report($"[INFO] Bell LED Restore: Cho {_ledRestoreSettle.TotalMilliseconds:0}ms sau ACK truoc khi kiem tra LED OFF.");
        await Task.Delay(_ledRestoreSettle, ct).ConfigureAwait(false);
        var startTimestamp = Stopwatch.GetTimestamp();
        return await WithBellFramesAsync((frames, framesLost) =>
            VerifyBellLedRestFramesAsync(frames, framesLost, roi, bellRois, startTimestamp, progress, ct)).ConfigureAwait(false);
    }

    private async Task<TestStepResult> VerifyBellLedRestFramesAsync(
        ChannelReader<BellLedFrame> frames,
        Func<bool> framesLost,
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        long startTimestamp,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        const string stepName = "Bell LED Restore";
        const int requiredOffFrames = 3;
        var colorsByCamera = new (int RoiIndex, LedColorFlags Color)[][]
        {
            new[] { (1, LedColorFlags.Red), (2, LedColorFlags.Orange) },
            new[] { (0, LedColorFlags.Red) },
        };
        var lastFrameTimestamp = new[] { startTimestamp - 1, startTimestamp - 1 };
        var offFrames = new int[2];
        var lastMeasurements = new[] { "chua nhan khung hinh", "chua nhan khung hinh" };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = _ledRestoreTimeout - Stopwatch.GetElapsedTime(startTimestamp);
        timeoutCts.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);

        while (!timeoutCts.IsCancellationRequested)
        {
            BellLedFrame frame;
            try
            {
                frame = await frames.ReadAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                break;
            }

            if (frame.CaptureTimestamp <= lastFrameTimestamp[frame.Camera] ||
                Stopwatch.GetElapsedTime(startTimestamp, frame.CaptureTimestamp) >= _ledRestoreTimeout)
                continue;
            lastFrameTimestamp[frame.Camera] = frame.CaptureTimestamp;
            ValidateBellFrame(frame);

            var size = FrameSize(frame.Image);
            var rois = ResolveBellRois(size, size, roi, bellRois);
            var measurements = new List<string>();
            var allOff = true;
            foreach (var color in colorsByCamera[frame.Camera])
            {
                var area = rois[color.RoiIndex];
                if (area.Width <= 0 || area.Height <= 0)
                    return Finish(false, $"ROI{color.RoiIndex + 1} nam ngoai anh Camera {frame.Camera + 1}.");

                var (matched, sampled, required) = CountBellRoiColorMatches(
                    (x, y) => ReadBgrPixel(frame.Image, x, y), area, color);
                var isOn = matched >= required;
                allOff &= !isOn;
                measurements.Add($"ROI{color.RoiIndex + 1} {FormatColorName(color.Color)} " +
                    $"{(isOn ? "van sang" : "OFF")} ({matched}/{sampled}, required {required})");
            }

            offFrames[frame.Camera] = allOff ? offFrames[frame.Camera] + 1 : 0;
            lastMeasurements[frame.Camera] = $"{string.Join(", ", measurements)}, khung OFF lien tiep {offFrames[frame.Camera]}/{requiredOffFrames}";
            if (offFrames[0] >= requiredOffFrames && offFrames[1] >= requiredOffFrames)
            {
                if (framesLost())
                    return Finish(false, "Mat khung hinh, khong the xac nhan LED OFF lien tiep.");
                return Finish(true, "ROI2 Red, ROI3 Orange va ROI1 Red da OFF.");
            }
        }

        ct.ThrowIfCancellationRequested();
        return Finish(false, $"Khong xac nhan du {requiredOffFrames} khung OFF trong {_ledRestoreTimeout.TotalMilliseconds:0}ms. " +
            $"Camera 1: {lastMeasurements[0]}. Camera 2: {lastMeasurements[1]}.");

        TestStepResult Finish(bool passed, string detail)
        {
            var message = $"[ACK][{(passed ? "PASS" : "FAIL")}] {stepName} - {detail}";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = passed, Message = message };
        }
    }

    private void SaveBellOrangeCapture(BellOrangeCapture capture, IProgress<string>? progress)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "logs", "led-roi3-orange");
        var fileName = FormattableString.Invariant(
            $"camera1-roi3-orange-{DateTime.Now:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}-t{capture.Match.Elapsed.TotalMilliseconds:0}ms");
        var originalPath = Path.Combine(directory, fileName + "-original.png");
        var markedPath = Path.Combine(directory, fileName + "-marked.png");

        try
        {
            Directory.CreateDirectory(directory);
            using var bitmap = CameraPreviewAppService.ToBitmap(capture.Image);
            bitmap.Save(originalPath, ImageFormat.Png);

            using (var graphics = Graphics.FromImage(bitmap))
            using (var roiPen = new Pen(Color.Cyan, 2f))
            using (var matchPen = new Pen(Color.Magenta))
            {
                var roi = capture.Roi;
                graphics.DrawRectangle(roiPen, roi.Left, roi.Top, roi.Width - 1, roi.Height - 1);
                CountBellRoiColorMatches(
                    (x, y) => ReadBgrPixel(capture.Image, x, y), roi, (2, LedColorFlags.Orange),
                    (x, y) => ReadBgrPixel(capture.Baseline, x, y),
                    (x, y) => graphics.DrawRectangle(matchPen, x - 1, y - 1, 2, 2));
            }

            bitmap.Save(markedPath, ImageFormat.Png);
            progress?.Report($"[INFO] Bell LED ROI Detect - ROI3 Orange t={capture.Match.Elapsed.TotalMilliseconds:0.0}ms, " +
                $"{capture.Match.Matched}/{capture.Match.Sampled}, required {capture.Match.Required}. " +
                $"Anh goc: {originalPath}. Anh danh dau diem cam: {markedPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException or ArgumentException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not save ROI3 Orange images to {Directory}.", directory);
            progress?.Report($"[WARN] Bell LED ROI Detect - Loi luu anh ROI3 Orange tai {directory}: {ex.Message}");
        }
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
            var rois = ResolveBellRois(camera1Frame.Size, camera2Frame.Size, roi, bellRois);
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
            var rois = ResolveBellRois(camera1Frame.Size, camera2Frame.Size, roi, bellRois);
            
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
        => BoundRoi(frame.Size, roi);

    private static Rectangle BoundRoi(Size frameSize, RoiRegion roi)
    {
        return Rectangle.Intersect(
            new Rectangle(Point.Empty, frameSize),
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
        Size camera1Size,
        Size camera2Size,
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois)
    {
        if (bellRois is { Count: >= 3 })
        {
            return new[]
            {
                BoundRoi(camera2Size, bellRois[0]),
                BoundRoi(camera1Size, bellRois[1]),
                BoundRoi(camera1Size, bellRois[2]),
            };
        }

        var camera1Rois = CreateButtonRois(BoundRoi(camera1Size, roi), camera1Size);
        var camera1Bounds = new Rectangle(Point.Empty, camera1Size);
        return new[]
        {
            BoundRoi(camera2Size, roi),
            Rectangle.Intersect(camera1Bounds, camera1Rois[1]),
            Rectangle.Intersect(camera1Bounds, camera1Rois[2]),
        };
    }

    private static Size FrameSize(CameraFrame frame) => new(frame.Width, frame.Height);

    private static void ValidateBellFrame(BellLedFrame frame)
    {
        if (!frame.Image.HasValidBgr24Data)
            throw new InvalidDataException($"Du lieu BGR24 Camera {frame.Camera + 1} khong hop le.");
    }

    private BellColorMatch MeasureBellRoiColor(
        CameraFrame frame,
        Rectangle roi,
        (int RoiIndex, LedColorFlags Color) step,
        CameraFrame baseline,
        TimeSpan frameElapsed)
    {
        var (matched, sampled, required) = CountBellRoiColorMatches(
            (x, y) => ReadBgrPixel(frame, x, y), roi, step, (x, y) => ReadBgrPixel(baseline, x, y));
        return new BellColorMatch(matched, sampled, required, frameElapsed);
    }

    private (int Matched, int Sampled, int Required) CountBellRoiColorMatches(
        Func<int, int, Color> readPixel,
        Rectangle roi,
        (int RoiIndex, LedColorFlags Color) step,
        Func<int, int, Color>? readBaselinePixel = null,
        Action<int, int>? onMatchedPixel = null)
    {
        var threshold = step switch
        {
            (0, LedColorFlags.Red) => _bellLedColorThresholds.Roi1Red,
            (1, LedColorFlags.Blue) => _bellLedColorThresholds.Roi2Blue,
            (1, LedColorFlags.Red) => _bellLedColorThresholds.Roi2Red,
            (2, LedColorFlags.Green) => _bellLedColorThresholds.Roi3Green,
            (2, LedColorFlags.Orange) => _bellLedColorThresholds.Roi3Orange,
            _ => throw new InvalidOperationException($"Khong co nguong cho ROI{step.RoiIndex + 1} {step.Color}."),
        };
        return CountRoiColorMatches(
            readPixel, roi, "bell", step.Color,
            requiredRatio: 0.02,
            minimumRequiredMatches: 3,
            readBaselinePixel: readBaselinePixel,
            minValueDelta: 0.18,
            bellColorThreshold: threshold,
            allowColorChange: step.RoiIndex != 0,
            onMatchedPixel: onMatchedPixel);
    }

    private static Color ReadBgrPixel(CameraFrame frame, int x, int y)
    {
        var offset = y * frame.Stride + x * 3;
        var data = frame.Bgr24Data;
        return Color.FromArgb(data[offset + 2], data[offset + 1], data[offset]);
    }

    private readonly record struct BellColorMatch(int Matched, int Sampled, int Required, TimeSpan Elapsed);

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
        var (matchCount, _, requiredMatches) = CountRoiColorMatches(frame.GetPixel, roi, deviceType, colorFlag);
        return matchCount >= requiredMatches;
    }

    private (int MatchCount, int SampleCount, int RequiredMatches) CountRoiColorMatches(
        Func<int, int, Color> readPixel,
        Rectangle roi,
        string deviceType,
        LedColorFlags colorFlag,
        double requiredRatio = 0.04,
        int minimumRequiredMatches = 5,
        Func<int, int, Color>? readBaselinePixel = null,
        double minValueDelta = 0,
        BellLedColorThreshold? bellColorThreshold = null,
        bool allowColorChange = false,
        Action<int, int>? onMatchedPixel = null)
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
                var color = readPixel(x, y);
                if (readBaselinePixel is not null && minValueDelta > 0)
                {
                    var baselineColor = readBaselinePixel(x, y);
                    if (GetValue(color) - GetValue(baselineColor) < minValueDelta &&
                        (!allowColorChange || IsBellHsvColor(baselineColor, colorFlag, bellColorThreshold)))
                    {
                        continue;
                    }
                }

                var matched = useBellHsv
                    ? IsBellHsvColor(color, colorFlag, bellColorThreshold)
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
                    onMatchedPixel?.Invoke(x, y);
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
        if (!(threshold.MinHue is >= 0 and <= 360 && threshold.MaxHue is >= 0 and <= 360))
        {
            throw new InvalidDataException($"{configKey}: minHue va maxHue phai nam trong khoang 0 den 360.");
        }

        if (!(threshold.MinSaturation is >= 0 and <= 1 && threshold.MinValue is >= 0 and <= 1))
        {
            throw new InvalidDataException($"{configKey}: minSaturation va minValue phai nam trong khoang 0 den 1.");
        }
    }

    private static string FormatBellLedColorThreshold(BellLedColorThreshold threshold)
    {
        var hueRange = threshold.MinHue <= threshold.MaxHue
            ? $"{threshold.MinHue:0.#}-{threshold.MaxHue:0.#}"
            : $"{threshold.MinHue:0.#}-360/0-{threshold.MaxHue:0.#}";
        return $"H={hueRange}, S>={threshold.MinSaturation:0.00}, V>={threshold.MinValue:0.00}";
    }

    private static bool IsBellHsvColor(
        Color color,
        LedColorFlags colorFlag,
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
        // Hue wraps through 360/0 when the start of the range exceeds its end.
        return min <= max ? hue >= min && hue <= max : hue >= min || hue <= max;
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
