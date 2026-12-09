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
    private const int ROI1_SAMPLE_STEP = 2;
    private const int BELL_MIN_MATCHES = 3;
    private const int STARTUP_GREEN_OFF_FRAMES = 2;
    private const int ROI1_OFF_FRAMES = 3;
    private const string BELL_ROI1_GEOMETRY_ERROR =
        "ROI1 Camera 2: can 6 o du lon, theo thu tu trai sang phai va khong chong nhau.";
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly IBellDualCameraService? _bellDualCameraService;
    private readonly ILedColorThresholdProvider _thresholdProvider;
    private readonly BellLedColorThresholds _bellLedColorThresholds;
    private readonly IRoiSettingsService? _roiSettings;
    private readonly BellRoi1Profile[] _roi1Profiles;
    private readonly TimeSpan _roi3OrangeTimeout;
    private readonly TimeSpan _roi3GreenStartupGrace;
    private readonly TimeSpan _ledPhaseOffTimeout;
    private readonly TimeSpan _roi1BeforeOffTimeout;
    private readonly TimeSpan _ledRestoreSettle;
    private readonly TimeSpan _ledRestoreTimeout;
    private readonly ILogger<LedDetectionService> _logger;

    public LedDetectionService(
        ICameraPreviewAppService cameraPreview,
        IBellDualCameraService? bellDualCameraService,
        ILedColorThresholdProvider thresholdProvider,
        ILogger<LedDetectionService> logger,
        BellWifiConfig? bellWifiConfig = null,
        IRoiSettingsService? roiSettings = null)
    {
        _cameraPreview = cameraPreview;
        _bellDualCameraService = bellDualCameraService;
        _thresholdProvider = thresholdProvider;
        _roiSettings = roiSettings;
        _bellLedColorThresholds = bellWifiConfig?.LedColorThresholds ?? new BellLedColorThresholds();
        var testSettings = bellWifiConfig?.TestSettings ?? new BellTestSettings();
        if (testSettings.Roi3OrangeTimeoutMs <= 0)
            throw new InvalidDataException("testSettings.roi3OrangeTimeoutMs phai > 0.");
        if (testSettings.Roi3GreenStartupGraceMs < 0)
            throw new InvalidDataException("testSettings.roi3GreenStartupGraceMs phai >= 0.");
        if (testSettings.LedPhaseOffTimeoutMs <= 0)
            throw new InvalidDataException("testSettings.ledPhaseOffTimeoutMs phai > 0.");
        if (testSettings.Roi1BeforeOffTimeoutMs <= 0 || testSettings.LedRestoreTimeoutMs <= 0 || testSettings.LedRestoreSettleMs < 0)
            throw new InvalidDataException("testSettings: can roi1BeforeOffTimeoutMs > 0, ledRestoreTimeoutMs > 0 va ledRestoreSettleMs >= 0.");
        _roi3OrangeTimeout = TimeSpan.FromMilliseconds(testSettings.Roi3OrangeTimeoutMs);
        _roi3GreenStartupGrace = TimeSpan.FromMilliseconds(testSettings.Roi3GreenStartupGraceMs);
        _ledPhaseOffTimeout = TimeSpan.FromMilliseconds(testSettings.LedPhaseOffTimeoutMs);
        _roi1BeforeOffTimeout = TimeSpan.FromMilliseconds(testSettings.Roi1BeforeOffTimeoutMs);
        _ledRestoreSettle = TimeSpan.FromMilliseconds(testSettings.LedRestoreSettleMs);
        _ledRestoreTimeout = TimeSpan.FromMilliseconds(testSettings.LedRestoreTimeoutMs);
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi1Red, "ledColorThresholds.roi1Red");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi2Blue, "ledColorThresholds.roi2Blue");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi2Red, "ledColorThresholds.roi2Red");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi3Green, "ledColorThresholds.roi3Green");
        ValidateBellLedColorThreshold(_bellLedColorThresholds.Roi3Orange, "ledColorThresholds.roi3Orange");
        var whiteCenter = _bellLedColorThresholds.Roi1WhiteCenter;
        if (!(whiteCenter.MinValue is > 0 and <= 1 && whiteCenter.MinIncrease is > 0 and <= 1 &&
            whiteCenter.MinContrast is > 0 and <= 1))
            throw new InvalidDataException("ledColorThresholds.roi1WhiteCenter: minValue, minIncrease va minContrast phai > 0 va <= 1.");
        _roi1Profiles = CreateRoi1Profiles(_bellLedColorThresholds);
        _logger = logger;
    }

    public bool IsBellPreviewRoiDetected(Bitmap frame, Rectangle roi, int roiNumber)
    {
        var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), roi);
        if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
            return false;

        bool IsDetected(int roiIndex, LedColorFlags color)
        {
            var (matched, _, required) = CountBellRoiColorMatches(frame.GetPixel, boundedRoi, (roiIndex, color));
            return matched >= required;
        }

        return roiNumber switch
        {
            1 => IsBellRoi1PreviewDetected(frame, boundedRoi),
            2 => IsDetected(1, LedColorFlags.Blue) || IsDetected(1, LedColorFlags.Red),
            3 => IsDetected(2, LedColorFlags.Green) || IsDetected(2, LedColorFlags.Orange),
            _ => throw new ArgumentOutOfRangeException(nameof(roiNumber)),
        };
    }

    private bool IsBellRoi1PreviewDetected(Bitmap frame, Rectangle roi)
    {
        var windows = GetBellRoi1Windows(roi);
        if (!CanMeasureBellRoi1(windows))
            return false;

        var matches = new BellRoi1Match[windows.Count];
        MeasureBellRoi1(frame.GetPixel, windows, GetBellRoi1Centers(roi, windows), matches);
        return matches.All(match => match.Passed);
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
    private readonly record struct BellOrangeCapture(CameraFrame Image, Rectangle Roi, BellColorMatch Match);

    private sealed class BellPhaseOffCheck(TimeSpan start, TimeSpan deadline)
    {
        public TimeSpan Start { get; } = start;
        public TimeSpan Deadline { get; } = deadline;
        public int ConsecutiveOffFrames { get; set; }
        public bool Complete => ConsecutiveOffFrames >= 2;
    }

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
        const int greenStepIndex = 2;
        var bestMatches = new Dictionary<LedColorFlags, BellColorMatch>[] { new(), new() };
        var bestRoi1Count = -1;
        var bestRoi1Pixels = -1;
        var bestRoi1Summary = "NotChecked";

        var cameraSizes = new Size?[2];
        BellLedFrame? idleCamera2 = null;
        var roi1Matches = new BellRoi1Match[BellRoi1Layout.LED_COUNT];
        using (var frameSizeCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            frameSizeCts.CancelAfter(timeout);
            try
            {
                while (cameraSizes[0] is null || cameraSizes[1] is null)
                {
                    var frame = await frames.ReadAsync(frameSizeCts.Token).ConfigureAwait(false);
                    frameSizeCts.Token.ThrowIfCancellationRequested();
                    if (cameraSizes[frame.Camera] is null)
                    {
                        ValidateBellFrame(frame);
                        cameraSizes[frame.Camera] = FrameSize(frame.Image);
                    }

                    if (frame.Camera == 1 &&
                        (idleCamera2 is null || frame.CaptureTimestamp > idleCamera2.Value.CaptureTimestamp))
                        idleCamera2 = frame;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && frameSizeCts.IsCancellationRequested)
            {
                return Fail("Timeout cho khung hinh tu ca hai camera truoc lenh.");
            }
        }

        var rois = ResolveBellRois(cameraSizes[0]!.Value, cameraSizes[1]!.Value, roi, bellRois);
        if (rois.Any(area => area.Width <= 0 || area.Height <= 0))
            return Fail("ROI nam ngoai khung hinh. ROI1 dung Camera2, ROI2/ROI3 dung Camera1.");

        var ledWindows = GetBellRoi1Windows(rois[0]);
        if (!CanMeasureBellRoi1(ledWindows))
            return Fail(BELL_ROI1_GEOMETRY_ERROR);

        var roi1Source = bellRois is { Count: >= 3 } ? bellRois[0] : roi;
        var beforeOff = await WaitForBellRoi1OffAsync(frames, framesLost, roi1Source, _roi1BeforeOffTimeout, ct,
            idleCamera2, cameraSizes[1]).ConfigureAwait(false);
        if (beforeOff.OffFrame is not { } offFrame)
            return Fail($"ROI1 OFF truoc lenh: {beforeOff.Detail}");

        var ledCenters = GetBellRoi1Centers(rois[0], ledWindows);
        var centerBaseline = ledCenters.Select(center => ReadBellRoi1Signals(
            (x, y) => ReadBgrPixel(offFrame, x, y), center)).ToArray();
        progress?.Report($"[INFO] {stepName}: ROI1 OFF truoc lenh. {beforeOff.Detail}");
        progress?.Report($"[INFO] {stepName}: da nhan khung hinh cua ca hai camera.");
        progress?.Report($"[INFO] {stepName}: ROI2 Blue {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi2Blue)}, " +
            $"ROI2 Red {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi2Red)}, " +
            $"ROI3 Green {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi3Green)}, " +
            $"ROI3 Orange {FormatBellLedColorThreshold(_bellLedColorThresholds.Roi3Orange)}.");
        ct.ThrowIfCancellationRequested();
        var startTimestamp = startSequence is null
            ? Stopwatch.GetTimestamp()
            : await startSequence(ct).ConfigureAwait(false);
        var greenOffPending = _roi3GreenStartupGrace > TimeSpan.Zero;
        var startupGreenOffFrames = 0;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var orangeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
        using var startupGreenCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
        var remaining = timeout - Stopwatch.GetElapsedTime(startTimestamp);
        timeoutCts.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        if (greenOffPending)
        {
            var startupRemaining = _roi3GreenStartupGrace - Stopwatch.GetElapsedTime(startTimestamp);
            startupGreenCts.CancelAfter(startupRemaining > TimeSpan.Zero ? startupRemaining : TimeSpan.Zero);
        }
        var stepIndex = 0;
        var previousWasOff = false;
        var lastFrameTimestamp = new long[2];
        var camera1Matches = new BellColorMatch[sequence.Length];
        var nextPollAt = TimeSpan.Zero;
        var orangeDeadline = TimeSpan.MaxValue;
        long? orangeOnTimestamp = null;
        string? ledStillOn = null;
        var offChecks = new BellPhaseOffCheck?[sequence.Length];
        const int CAMERA2_HANDOFF_FRAMES = 3;
        var camera2Handoff = new Queue<BellLedFrame>(CAMERA2_HANDOFF_FRAMES);
        progress?.Report($"[INFO] {stepName}: Timeout chung {timeout.TotalMilliseconds:0}ms, nghi {pollDelay.TotalMilliseconds:0}ms cho ba pha dau Camera 1. Chi cham ROI1 Red tren khung Camera 2 chup sau khi ROI3 Orange dat.");
        progress?.Report($"[INFO] {stepName}: Trong chuoi Camera 1, hai pha lien nhau co the sang chong; " +
            $"kiem tra LED pha truoc OFF 2 khung lien tiep trong {_ledPhaseOffTimeout.TotalMilliseconds:0}ms.");
        if (greenOffPending)
            progress?.Report($"[INFO] {stepName}: Bat dau chuyen tiep ROI3 Green tu luc TX; van cham ROI2 Blue, " +
                $"can OFF {STARTUP_GREEN_OFF_FRAMES} khung lien tiep trong {_roi3GreenStartupGrace.TotalMilliseconds:0}ms sau TX.");

        while (!timeoutCts.IsCancellationRequested)
        {
            var stageToken = greenOffPending ? startupGreenCts.Token
                : stepIndex == orangeStepIndex ? orangeTimeoutCts.Token
                : timeoutCts.Token;
            var firstPendingOff = orangeOnTimestamp is null ? FindFirstPendingOff() : -1;
            using var offReadCts = firstPendingOff >= 0 ? CancellationTokenSource.CreateLinkedTokenSource(stageToken) : null;
            if (offReadCts is not null)
            {
                var offRemaining = offChecks[firstPendingOff]!.Deadline - Stopwatch.GetElapsedTime(startTimestamp);
                if (offRemaining <= TimeSpan.Zero)
                    return OffTimeout(firstPendingOff);
                offReadCts.CancelAfter(offRemaining);
            }
            var frameToken = offReadCts?.Token ?? stageToken;
            BellLedFrame frame;
            try
            {
                frame = await frames.ReadAsync(frameToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (frameToken.IsCancellationRequested)
            {
                if (offReadCts is not null && !stageToken.IsCancellationRequested)
                    return OffTimeout(firstPendingOff);
                break;
            }

            var image = frame.Image;
            if (frame.CaptureTimestamp < startTimestamp)
                continue;
            if (frame.CaptureTimestamp <= lastFrameTimestamp[frame.Camera])
                continue;
            lastFrameTimestamp[frame.Camera] = frame.CaptureTimestamp;
            var elapsed = Stopwatch.GetElapsedTime(startTimestamp, frame.CaptureTimestamp);
            if (frameToken.IsCancellationRequested)
            {
                if (offReadCts is not null && !stageToken.IsCancellationRequested)
                    return OffTimeout(firstPendingOff);
                break;
            }
            if (frame.Camera == 0 && stepIndex == orangeStepIndex && elapsed >= orangeDeadline)
                break;
            if (elapsed >= timeout)
                continue;

            if (frame.Camera == 1)
            {
                if (orangeOnTimestamp is { } orangeAt)
                {
                    if (frame.CaptureTimestamp > orangeAt && ObserveRoi1(frame))
                        return Pass();
                }
                else
                {
                    // Keep recent frames for callbacks that arrive before the Orange frame.
                    if (camera2Handoff.Count == CAMERA2_HANDOFF_FRAMES)
                        camera2Handoff.Dequeue();
                    camera2Handoff.Enqueue(frame);
                }
                continue;
            }

            if (orangeOnTimestamp is not null)
                continue;

            ValidateBellFrame(frame);
            if (FrameSize(image) != cameraSizes[frame.Camera])
                return Fail($"Kich thuoc anh Camera {frame.Camera + 1} da thay doi trong luot test.");

            for (var colorIndex = 0; colorIndex < sequence.Length; colorIndex++)
            {
                var color = sequence[colorIndex];
                var (matched, sampled, required) = CountBellRoiColorMatches(
                    (x, y) => ReadBgrPixel(image, x, y), rois[color.RoiIndex], color);
                camera1Matches[colorIndex] = new BellColorMatch(matched, sampled, required, elapsed);
                if (!ObserveOff(colorIndex, elapsed, matched >= required))
                    return OffTimeout(colorIndex);
            }

            var current = sequence[stepIndex];
            var phase = $"buoc {stepIndex + 1}/{sequence.Length} {FormatColorName(current.Color)}";
            if (stepIndex == orangeStepIndex)
                phase += $" (han t={Math.Min(orangeDeadline.TotalMilliseconds, timeout.TotalMilliseconds):0.0}ms)";
            if (camera1FrameLog is not null)
            {
                var frameLabel = $"Camera 1 t={elapsed.TotalMilliseconds:0.0}ms, {phase}.";
                camera1FrameLog.Add($"[ROI2-FRAME] {frameLabel} Blue={FormatCount(camera1Matches[0])}; Red={FormatCount(camera1Matches[1])}.");
                camera1FrameLog.Add($"[ROI3-FRAME] {frameLabel} Green={FormatCount(camera1Matches[2])}; Orange={FormatCount(camera1Matches[3])}.");
            }

            if (greenOffPending)
            {
                var green = camera1Matches[greenStepIndex];
                if (elapsed >= _roi3GreenStartupGrace)
                    return GreenStartupTimeout();
                startupGreenOffFrames = green.Matched < green.Required ? startupGreenOffFrames + 1 : 0;
                if (startupGreenOffFrames >= STARTUP_GREEN_OFF_FRAMES)
                {
                    greenOffPending = false;
                    progress?.Report($"[INFO] {stepName}: ROI3 Green tu trang thai nghi da OFF " +
                        $"{STARTUP_GREEN_OFF_FRAMES} khung lien tiep, {FormatMatch(green)}.");
                }
            }

            var previousMatch = stepIndex > 0 ? camera1Matches[stepIndex - 1] : default;
            var previousOn = stepIndex > 0 && previousMatch.Matched >= previousMatch.Required;
            if (stepIndex > 0 && !previousOn)
                previousWasOff = true;

            var currentMatch = camera1Matches[stepIndex];
            var currentOn = currentMatch.Matched >= currentMatch.Required;
            for (var colorIndex = 0; colorIndex < sequence.Length; colorIndex++)
            {
                var color = sequence[colorIndex];
                var match = camera1Matches[colorIndex];
                var leavingPreviousPhase = colorIndex == stepIndex - 1 && !previousWasOff;
                var lingeringIdleGreen = colorIndex == greenStepIndex && greenOffPending;
                var adjacentOverlap = colorIndex == stepIndex - 2 && !currentOn &&
                    offChecks[colorIndex] is { Complete: false };
                if (match.Matched >= match.Required && colorIndex != stepIndex &&
                    !leavingPreviousPhase && !lingeringIdleGreen && !adjacentOverlap)
                    return Fail($"Camera 1 {phase}: ROI{color.RoiIndex + 1} {FormatColorName(color.Color)} " +
                        $"sang sai pha ({FormatMatch(match)}).");
            }

            ledStillOn = previousOn
                ? $"{PhaseColor(stepIndex - 1)} van sang ({FormatCount(previousMatch)}) khi {phase}"
                : null;
            if (stepIndex == greenStepIndex && greenOffPending)
                continue;
            if (stepIndex != orangeStepIndex && elapsed < nextPollAt)
                continue;

            nextPollAt = elapsed + pollDelay;
            RememberBest(current, currentMatch);
            if (!currentOn)
                continue;

            if (stepIndex > 0 && stepIndex < orangeStepIndex)
            {
                StartOffCheck(stepIndex - 1, elapsed);
                ObserveOff(stepIndex - 1, elapsed, previousOn);
            }

            ledStillOn = null;
            previousWasOff = false;
            progress?.Report($"[INFO] {stepName}: Camera 1 dat buoc {stepIndex + 1}/{sequence.Length} " +
                $"ROI{current.RoiIndex + 1} {FormatColorName(current.Color)}, {FormatMatch(currentMatch)}.");
            if (current == (1, LedColorFlags.Red))
                progress?.Report("[ROI2][PASS]");
            else if (current == (2, LedColorFlags.Orange))
            {
                orangeOnTimestamp = frame.CaptureTimestamp;
                rememberOrangeCapture(new BellOrangeCapture(image, rois[current.RoiIndex], currentMatch));
                progress?.Report("[ROI3][PASS]");
                progress?.Report($"[INFO] {stepName}: Camera 1 da du bon pha. Camera 2 bat dau cham ROI1 Red " +
                    $"tu sau t={elapsed.TotalMilliseconds:0.0}ms.");
                while (camera2Handoff.TryDequeue(out var buffered))
                {
                    if (buffered.CaptureTimestamp > frame.CaptureTimestamp && ObserveRoi1(buffered))
                        return Pass();
                }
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
        }

        if (!ct.IsCancellationRequested && greenOffPending && _roi3GreenStartupGrace <= timeout)
            return GreenStartupTimeout();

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
            var detail = ledStillOn ?? $"chua thay {color} dat nguong";
            details.Add($"Camera 1 buoc {stepIndex + 1}/{sequence.Length}: {detail}");
        }
        if (orangeOnTimestamp is null && FindFirstPendingOff() is var pendingOff && pendingOff >= 0)
            details.Add($"Chua xac nhan {PhaseColor(pendingOff)} OFF du 2 khung lien tiep");
        if (orangeOnTimestamp is not null)
        {
            details.Add($"Camera 2: ROI1 Red chua dat {ledWindows.Count}/{ledWindows.Count} trong mot khung hinh sau ROI3 Orange");
        }
        return Fail($"{reason}. {string.Join(". ", details)}.");

        bool ObserveRoi1(BellLedFrame frame)
        {
            ValidateBellFrame(frame);
            if (FrameSize(frame.Image) != cameraSizes[1])
                throw new InvalidDataException("Kich thuoc anh Camera 2 da thay doi trong pha ROI1 Red.");

            MeasureBellRoi1((x, y) => ReadBgrPixel(frame.Image, x, y), ledWindows, ledCenters, roi1Matches, centerBaseline);
            var litCount = roi1Matches.Count(match => match.Passed);
            var matchedPixels = roi1Matches.Sum(match => match.Matched);
            if (litCount > bestRoi1Count || litCount == bestRoi1Count && matchedPixels > bestRoi1Pixels)
            {
                bestRoi1Count = litCount;
                bestRoi1Pixels = matchedPixels;
                var elapsed = Stopwatch.GetElapsedTime(startTimestamp, frame.CaptureTimestamp);
                bestRoi1Summary = $"{litCount}/{ledWindows.Count} LED do, t={elapsed.TotalMilliseconds:0.0}ms. " +
                    FormatBellRoi1Matches(roi1Matches);
            }

            return litCount == ledWindows.Count;
        }

        TestStepResult Pass()
        {
            if (framesLost())
                return Fail("Mat khung hinh do hang doi day, khong the xac nhan ket qua camera.");

            progress?.Report($"[INFO] {stepName}: Camera 2 dat ROI1 Red sau pha ROI3 Orange, {bestRoi1Summary}.");
            var message = $"[ACK][PASS] {stepName} - ROI2 Blue -> ROI2 Red -> ROI3 Green -> ROI3 Orange -> ROI1 Red. {BestMatches()}";
            _logger.LogInformation("{Message}", message);
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = true, Message = message };
        }

        TestStepResult GreenStartupTimeout() =>
            Fail($"ROI3 Green tu trang thai nghi chua OFF du {STARTUP_GREEN_OFF_FRAMES} khung lien tiep " +
                $"trong {_roi3GreenStartupGrace.TotalMilliseconds:0}ms sau khi gui led_self_test " +
                $"({startupGreenOffFrames}/{STARTUP_GREEN_OFF_FRAMES}).");

        string PhaseColor(int index) => $"ROI{sequence[index].RoiIndex + 1} {FormatColorName(sequence[index].Color)}";

        int FindFirstPendingOff() => Array.FindIndex(offChecks, check => check is { Complete: false });

        void StartOffCheck(int index, TimeSpan elapsed)
        {
            var deadline = elapsed + _ledPhaseOffTimeout;
            offChecks[index] = new BellPhaseOffCheck(elapsed, deadline);
            progress?.Report($"[INFO] {stepName}: Cho {PhaseColor(index)} OFF 2 khung lien tiep, han t={deadline.TotalMilliseconds:0.0}ms.");
        }

        bool ObserveOff(int index, TimeSpan elapsed, bool isOn)
        {
            if (offChecks[index] is not { Complete: false } check || elapsed < check.Start)
                return true;
            if (elapsed >= check.Deadline)
                return false;
            check.ConsecutiveOffFrames = isOn ? 0 : check.ConsecutiveOffFrames + 1;
            if (check.Complete)
                progress?.Report($"[INFO] {stepName}: {PhaseColor(index)} da OFF 2 khung lien tiep, t={elapsed.TotalMilliseconds:0.0}ms.");
            return true;
        }

        TestStepResult OffTimeout(int index) =>
            Fail($"{PhaseColor(index)} chua OFF du 2 khung lien tiep trong {_ledPhaseOffTimeout.TotalMilliseconds:0}ms sau khi pha ke tiep bat.");

        void RememberBest((int RoiIndex, LedColorFlags Color) step, BellColorMatch match)
        {
            var roiBest = bestMatches[step.RoiIndex - 1];
            if (!roiBest.TryGetValue(step.Color, out var best) || match.Matched > best.Matched)
                roiBest[step.Color] = match;
        }

        static string FormatCount(BellColorMatch match) =>
            $"{match.Matched}/{match.Sampled}, required {match.Required}";

        static string FormatMatch(BellColorMatch match) =>
            $"{FormatCount(match)}, t={match.Elapsed.TotalMilliseconds:0.0}ms";

        string BestMatches() => BuildBestBellRoiMatchSummary(bestRoi1Summary, bestMatches[0], bestMatches[1]);

        TestStepResult Fail(string detail)
        {
            var message = $"[ACK][FAIL] {stepName} - {detail} {BestMatches()}";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, Message = message };
        }
    }

    public async Task<TestStepResult> VerifyBellRoi1OffAsync(
        RoiRegion roi,
        IReadOnlyList<RoiRegion>? bellRois,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        const string stepName = "Bell ROI1 Restore";
        await Task.Delay(_ledRestoreSettle, ct).ConfigureAwait(false);
        var observationStart = Stopwatch.GetTimestamp();
        var roi1Source = bellRois is { Count: >= 3 } ? bellRois[0] : roi;
        return await WithBellFramesAsync(async (frames, framesLost) =>
        {
            var (offFrame, detail) = await WaitForBellRoi1OffAsync(
                frames, framesLost, roi1Source, _ledRestoreTimeout, ct, observationStart: observationStart).ConfigureAwait(false);
            var passed = offFrame is not null;
            if (passed)
                progress?.Report("[ROI1][PASS]");

            var message = $"[ACK][{(passed ? "PASS" : "FAIL")}] {stepName} - {detail}";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = passed, Message = message };
        }).ConfigureAwait(false);
    }

    private async Task<(CameraFrame? OffFrame, string Detail)> WaitForBellRoi1OffAsync(
        ChannelReader<BellLedFrame> frames,
        Func<bool> framesLost,
        RoiRegion roi1,
        TimeSpan timeout,
        CancellationToken ct,
        BellLedFrame? firstFrame = null,
        Size? expectedSize = null,
        long? observationStart = null)
    {
        var startedAt = observationStart ?? Stopwatch.GetTimestamp();
        var lastTimestamp = (firstFrame?.CaptureTimestamp ?? startedAt) - 1;
        var consecutiveOff = 0;
        var summary = "chua nhan khung Camera 2";
        IReadOnlyList<Rectangle>? windows = null;
        BellRoi1CenterRegions[]? centers = null;
        var matches = new BellRoi1Match[BellRoi1Layout.LED_COUNT];

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var remaining = timeout - Stopwatch.GetElapsedTime(startedAt);
        deadline.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        try
        {
            while (!deadline.IsCancellationRequested)
            {
                var frame = firstFrame ?? await frames.ReadAsync(deadline.Token).ConfigureAwait(false);
                firstFrame = null;
                deadline.Token.ThrowIfCancellationRequested();
                if (frame.Camera == 0)
                    continue;

                if (frame.CaptureTimestamp <= lastTimestamp)
                    continue;
                if (Stopwatch.GetElapsedTime(startedAt, frame.CaptureTimestamp) >= timeout)
                    break;

                lastTimestamp = frame.CaptureTimestamp;
                ValidateBellFrame(frame);
                var size = FrameSize(frame.Image);
                expectedSize ??= size;
                if (size != expectedSize)
                    return (null, "Kich thuoc anh Camera 2 da thay doi khi xac nhan ROI1 OFF.");
                if (windows is null)
                {
                    var parent = BoundRoi(size, roi1);
                    windows = GetBellRoi1Windows(parent);
                    if (!CanMeasureBellRoi1(windows))
                        return (null, BELL_ROI1_GEOMETRY_ERROR);
                    centers = GetBellRoi1Centers(parent, windows);
                }

                var anyOn = MeasureBellRoi1((x, y) => ReadBgrPixel(frame.Image, x, y), windows, centers!, matches);
                consecutiveOff = anyOn ? 0 : consecutiveOff + 1;
                summary = FormatBellRoi1Matches(matches, checkOff: true);
                if (consecutiveOff >= ROI1_OFF_FRAMES)
                {
                    if (framesLost())
                        return (null, "Mat khung hinh, khong the xac nhan ROI1 OFF lien tiep.");
                    return (frame.Image, $"Ca 6 o ROI1 OFF trong {ROI1_OFF_FRAMES} khung lien tiep. {summary}.");
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            // Report the latest Camera 2 measurements below.
        }

        ct.ThrowIfCancellationRequested();
        return (null, $"Chua du {ROI1_OFF_FRAMES} khung OFF lien tiep trong {timeout.TotalMilliseconds:0}ms " +
            $"({consecutiveOff}/{ROI1_OFF_FRAMES}). {summary}.");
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
                    onMatchedPixel: (x, y) => graphics.DrawRectangle(matchPen, x - 1, y - 1, 2, 2));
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

    private IReadOnlyList<Rectangle> GetBellRoi1Windows(Rectangle parent) =>
        _roiSettings?.GetBellRoi1Windows(parent) ?? BellRoi1Layout.GetWindows(parent);

    private static bool CanMeasureBellRoi1(IReadOnlyList<Rectangle> windows)
    {
        if (windows.Count != BellRoi1Layout.LED_COUNT)
            return false;

        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            var columns = (window.Width + ROI1_SAMPLE_STEP - 1) / ROI1_SAMPLE_STEP;
            var rows = (window.Height + ROI1_SAMPLE_STEP - 1) / ROI1_SAMPLE_STEP;
            if (columns * rows < BELL_MIN_MATCHES || (i > 0 && windows[i - 1].Right > window.Left))
                return false;
        }

        return true;
    }

    private static BellRoi1CenterRegions[] GetBellRoi1Centers(Rectangle parent, IReadOnlyList<Rectangle> windows)
    {
        var regions = new BellRoi1CenterRegions[windows.Count];
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (window.Width < 3)
                continue;

            var insetX = Math.Max(1, window.Width / 4);
            var insetY = window.Height / 4;
            var center = Rectangle.Inflate(window, -insetX, -insetY);
            var leftBoundary = i == 0 ? parent.Left : windows[i - 1].Right;
            var rightBoundary = i == windows.Count - 1 ? parent.Right : windows[i + 1].Left;
            regions[i] = new BellRoi1CenterRegions(center,
                SideStrip(leftBoundary, window.Left, window.Left),
                SideStrip(window.Right, rightBoundary, window.Right - insetX));

            Rectangle SideStrip(int gapStart, int gapEnd, int insideEdge)
            {
                var gap = gapEnd - gapStart;
                if (gap <= 0)
                    return new Rectangle(insideEdge, center.Top, insetX, center.Height);

                var width = Math.Min(gap, insetX);
                return new Rectangle(gapStart + (gap - width) / 2, center.Top, width, center.Height);
            }
        }

        return regions;
    }

    private static BellRoi1CenterSignals ReadBellRoi1Signals(
        Func<int, int, Color> readPixel, BellRoi1CenterRegions regions)
    {
        var center = MeanSignals(regions.Center);
        var left = MeanSignals(regions.Left);
        var right = MeanSignals(regions.Right);
        return new BellRoi1CenterSignals(
            new BellRoi1CenterLight(center.White, left.White, right.White),
            new BellRoi1CenterLight(center.Red, left.Red, right.Red));

        (double White, double Red) MeanSignals(Rectangle area)
        {
            var whiteTotal = 0L;
            var redTotal = 0L;
            var samples = 0;
            for (var y = area.Top; y < area.Bottom; y += ROI1_SAMPLE_STEP)
            {
                for (var x = area.Left; x < area.Right; x += ROI1_SAMPLE_STEP)
                {
                    var pixel = readPixel(x, y);
                    // The lowest channel measures white brightness. Red excess isolates saturated red.
                    whiteTotal += Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
                    redTotal += Math.Max(0, pixel.R - Math.Max(pixel.G, pixel.B));
                    samples++;
                }
            }

            var scale = 255.0 * samples;
            return samples > 0 ? (whiteTotal / scale, redTotal / scale) : default;
        }
    }

    private bool MeasureBellRoi1(
        Func<int, int, Color> readPixel,
        IReadOnlyList<Rectangle> windows,
        BellRoi1CenterRegions[] centers,
        BellRoi1Match[] results,
        BellRoi1CenterSignals[]? baseline = null)
    {
        var anyOn = false;
        var whiteThreshold = _bellLedColorThresholds.Roi1WhiteCenter;
        for (var i = 0; i < windows.Count; i++)
        {
            var profile = _roi1Profiles[i];
            var (matched, sampled, _) = CountRoiColorMatches(
                readPixel, windows[i], "bell", LedColorFlags.Red,
                bellColorThreshold: profile.Color, sampleStep: ROI1_SAMPLE_STEP);
            var ratio = (double)matched / sampled;
            var signals = ReadBellRoi1Signals(readPixel, centers[i]);
            var dark = baseline is null ? default : baseline[i];
            var redRise = signals.Red.IncreaseFrom(dark.Red);
            var redOn = matched >= BELL_MIN_MATCHES && ratio >= profile.MinOnMatchRatio &&
                signals.Red.Contrast >= profile.MinRedCenterContrast &&
                redRise.Center >= profile.MinRedCenterContrast && redRise.Contrast >= profile.MinRedCenterContrast;

            var light = signals.White;
            var rise = light.IncreaseFrom(dark.White);
            var whiteVisible = light.Center >= whiteThreshold.MinValue && light.Contrast >= whiteThreshold.MinContrast;
            var whiteOn = whiteVisible && rise.Center >= whiteThreshold.MinIncrease && rise.Contrast >= whiteThreshold.MinContrast;
            results[i] = new BellRoi1Match(redOn, whiteOn, whiteVisible, matched, sampled,
                profile.MinOnMatchRatio, profile.MaxOffMatchRatio, light, rise.Center, rise.Contrast,
                signals.Red.Contrast, redRise.Center, redRise.Contrast, profile.MinRedCenterContrast);
            anyOn |= !results[i].IsOff;
        }
        return anyOn;
    }

    private string FormatBellRoi1Matches(BellRoi1Match[] results, bool checkOff = false)
    {
        var whiteThreshold = _bellLedColorThresholds.Roi1WhiteCenter;
        return string.Join(", ", results.Select((match, i) =>
        {
            var summary = checkOff
                ? $"{BellRoi1Layout.GetName(i)} {(match.IsOff ? "OFF" : "van sang")} " +
                    $"({match.Matched}/{match.Sampled}, toi da {match.OffLimit:P1}" +
                    $"{(match.WhiteVisible ? ", tam trang sang" : string.Empty)})"
                : $"{BellRoi1Layout.GetName(i)} {(match.RedOn ? "ON" : match.WhiteOn ? "ON (tam trang)" : "thieu sang")} " +
                    $"({match.Matched}/{match.Sampled}, toi thieu {match.OnLimit:P1}, tam={match.Light.Center:F2}, " +
                    $"tang={match.CenterRise:F2}, noi hon hai ben={match.RiseContrast:F2}, " +
                    $"tuong phan do={match.RedContrast:F3}, do tang tai tam={match.RedCenterRise:F3}, " +
                    $"tuong phan tang do={match.RedRiseContrast:F3}, nguong tam do={match.RedCenterLimit:F3})";
            if (i != 0)
                return summary;

            var light = match.Light;
            var values = FormattableString.Invariant(
                $"tam={light.Center:F4}, dai trai={light.Left:F4}, dai phai={light.Right:F4}, tuong phan truc tiep={light.Contrast:F4}");
            var limits = FormattableString.Invariant(
                $"minValue={whiteThreshold.MinValue:F4}, minIncrease={whiteThreshold.MinIncrease:F4}, minContrast={whiteThreshold.MinContrast:F4}");
            return $"{summary} [{values}; {limits}]";
        }));
    }

    private static BellRoi1Profile[] CreateRoi1Profiles(BellLedColorThresholds thresholds)
    {
        var names = Enumerable.Range(0, BellRoi1Layout.LED_COUNT).Select(BellRoi1Layout.GetName).ToArray();
        var configured = thresholds.Roi1RedLeds;
        const string configKey = "ledColorThresholds.roi1RedLeds";
        if (configured is null || configured.Any(entry => !names.Contains(entry.Key) || entry.Value is null))
            throw new InvalidDataException($"{configKey}: chi dung cac khoa ROI1.1 den ROI1.6.");

        var profiles = new BellRoi1Profile[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            var settings = configured.GetValueOrDefault(names[i]) ?? new BellRoi1LedThreshold();
            var color = new BellLedColorThreshold
            {
                MinHue = settings.MinHue ?? thresholds.Roi1Red.MinHue,
                MaxHue = settings.MaxHue ?? thresholds.Roi1Red.MaxHue,
                MinSaturation = settings.MinSaturation ?? thresholds.Roi1Red.MinSaturation,
                MinValue = settings.MinValue ?? thresholds.Roi1Red.MinValue,
            };
            var name = $"{configKey}.{names[i]}";
            ValidateBellLedColorThreshold(color, name);
            if (!(settings.MaxOffMatchRatio >= 0 && settings.MaxOffMatchRatio < settings.MinOnMatchRatio &&
                settings.MinOnMatchRatio <= 1))
                throw new InvalidDataException($"{name}: can 0 <= maxOffMatchRatio < minOnMatchRatio <= 1.");
            if (!(settings.MinRedCenterContrast is > 0 and <= 1))
                throw new InvalidDataException($"{name}.minRedCenterContrast phai > 0 va <= 1.");

            profiles[i] = new BellRoi1Profile(color, settings.MinOnMatchRatio, settings.MaxOffMatchRatio,
                settings.MinRedCenterContrast);
        }

        return profiles;
    }

    private readonly record struct BellRoi1Profile(
        BellLedColorThreshold Color, double MinOnMatchRatio, double MaxOffMatchRatio, double MinRedCenterContrast);

    private readonly record struct BellRoi1CenterRegions(Rectangle Center, Rectangle Left, Rectangle Right);

    private readonly record struct BellRoi1CenterSignals(BellRoi1CenterLight White, BellRoi1CenterLight Red);

    private readonly record struct BellRoi1CenterLight(double Center, double Left, double Right)
    {
        public double Contrast => Center - Math.Max(Left, Right);

        public BellRoi1CenterLight IncreaseFrom(BellRoi1CenterLight baseline) =>
            new(Center - baseline.Center, Left - baseline.Left, Right - baseline.Right);
    }

    private readonly record struct BellRoi1Match(
        bool RedOn, bool WhiteOn, bool WhiteVisible, int Matched, int Sampled, double OnLimit, double OffLimit,
        BellRoi1CenterLight Light, double CenterRise, double RiseContrast,
        double RedContrast, double RedCenterRise, double RedRiseContrast, double RedCenterLimit)
    {
        public bool Passed => RedOn || WhiteOn;
        public bool IsOff => !WhiteVisible && (double)Matched / Sampled <= OffLimit;
    }

    private (int Matched, int Sampled, int Required) CountBellRoiColorMatches(
        Func<int, int, Color> readPixel,
        Rectangle roi,
        (int RoiIndex, LedColorFlags Color) step,
        Action<int, int>? onMatchedPixel = null)
    {
        var threshold = step switch
        {
            (1, LedColorFlags.Blue) => _bellLedColorThresholds.Roi2Blue,
            (1, LedColorFlags.Red) => _bellLedColorThresholds.Roi2Red,
            (2, LedColorFlags.Green) => _bellLedColorThresholds.Roi3Green,
            (2, LedColorFlags.Orange) => _bellLedColorThresholds.Roi3Orange,
            _ => throw new InvalidOperationException($"Khong co nguong cho ROI{step.RoiIndex + 1} {step.Color}."),
        };
        return CountRoiColorMatches(
            readPixel, roi, "bell", step.Color,
            requiredRatio: 0.02,
            minimumRequiredMatches: BELL_MIN_MATCHES,
            bellColorThreshold: threshold,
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
        string roi1Summary,
        IReadOnlyDictionary<LedColorFlags, BellColorMatch> roi2Matches,
        IReadOnlyDictionary<LedColorFlags, BellColorMatch> roi3Matches)
    {
        static string FormatMatches(IReadOnlyDictionary<LedColorFlags, BellColorMatch> matches)
            => matches.Count == 0 ? "NotChecked" : string.Join("; ", matches.Select(item =>
                $"{FormatColorName(item.Key)}={item.Value.Matched}/{item.Value.Sampled}, required {item.Value.Required}, t={item.Value.Elapsed.TotalMilliseconds:0}ms"));

        return $"Best by color: ROI1({roi1Summary}); ROI2({FormatMatches(roi2Matches)}); ROI3({FormatMatches(roi3Matches)})";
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
        BellLedColorThreshold? bellColorThreshold = null,
        Action<int, int>? onMatchedPixel = null,
        int sampleStep = 4)
    {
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
