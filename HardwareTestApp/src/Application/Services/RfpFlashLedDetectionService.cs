using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Application.Services;

/// <summary>
/// Service for detecting LED blink after RFP firmware flash.
/// Handles device-specific LED detection patterns.
/// </summary>
public class RfpFlashLedDetectionService : IRfpFlashLedDetectionService
{
    private readonly ILedDetectionService _ledDetectionService;
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly ILogger<RfpFlashLedDetectionService> _logger;

    public RfpFlashLedDetectionService(
        ILedDetectionService ledDetectionService,
        ICameraPreviewAppService cameraPreview,
        ILogger<RfpFlashLedDetectionService> logger)
    {
        _ledDetectionService = ledDetectionService;
        _cameraPreview = cameraPreview;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<TestStepResult> DetectFlashLedAsync(
        string deviceType,
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        int pollInterval,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var stepName = "RFP Flash LED Detection";
        var deviceTypeLower = deviceType.ToLowerInvariant();

        try
        {
            if (!_cameraPreview.IsRunning)
            {
                var message = "[RFP-FLASH][FAIL] Camera preview is not running.";
                progress?.Report(message);
                _logger.LogError(message);
                return new TestStepResult
                {
                    StepName = stepName,
                    IsPassed = false,
                    Message = message,
                };
            }

            progress?.Report($"[RFP-FLASH] Detecting LED for {deviceType}... (timeout {timeout.TotalSeconds:0.#}s)");

            TestStepResult result;

            switch (deviceTypeLower)
            {
                case "button":
                    // Button: Detect all 3 ROIs blink
                    result = await DetectButtonLedAsync(roi1, buttonRois, timeout, pollInterval, progress, ct).ConfigureAwait(false);
                    break;

                case "smoke":
                case "heat":
                    // Smoke/Heat: Detect ROI1 blue blink
                    result = await DetectSmokeHeatLedAsync(deviceType, roi1, timeout, pollInterval, progress, ct).ConfigureAwait(false);
                    break;

                default:
                    var message = $"[RFP-FLASH][FAIL] Unsupported device type: {deviceType}";
                    progress?.Report(message);
                    _logger.LogError(message);
                    return new TestStepResult
                    {
                        StepName = stepName,
                        IsPassed = false,
                        Message = message,
                    };
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            var message = ct.IsCancellationRequested
                ? $"[RFP-FLASH][FAIL] {stepName} - cancelled"
                : $"[RFP-FLASH][FAIL] {stepName} - timeout";
            progress?.Report(message);
            _logger.LogWarning(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (Exception ex)
        {
            var message = $"[RFP-FLASH][FAIL] {stepName} - {ex.Message}";
            progress?.Report(message);
            _logger.LogError(ex, message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> DetectButtonLedAsync(
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        int pollInterval,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var stepName = "Button LED Detection (3 ROIs)";

        if (buttonRois is null || buttonRois.Count < 2)
        {
            var message = "[RFP-FLASH][FAIL] Button ROIs not configured.";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }

        // Use existing button LED detection service
        var result = await _ledDetectionService.DetectButtonLedColorsAsync(
            roi1,
            buttonRois,
            timeout,
            TimeSpan.FromMilliseconds(pollInterval),
            progress,
            ct).ConfigureAwait(false);

        if (result.IsPassed)
        {
            progress?.Report("[RFP-FLASH][PASS] Button LED detected - All 3 ROIs blink");
        }
        else
        {
            progress?.Report("[RFP-FLASH][FAIL] Button LED not detected");
        }

        return result;
    }

    private async Task<TestStepResult> DetectSmokeHeatLedAsync(
        string deviceType,
        RoiRegion roi1,
        TimeSpan timeout,
        int pollInterval,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var stepName = $"{deviceType} LED Detection (ROI1 Blue)";

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var startTime = DateTime.Now;
        var detected = false;

        try
        {
            while (!timeoutCts.Token.IsCancellationRequested)
            {
                // Check if blue LED is detected in ROI1
                // Capture current frame from camera
                var frame = await _cameraPreview.CaptureFrameAsync().ConfigureAwait(false);
                if (frame is not null)
                {
                    // TODO: Implement actual blue LED blink detection logic
                    // For now, we'll use a placeholder
                    // You need to integrate with your existing LED detection service
                    // to check if ROI1 has blue LED blink
                    detected = CheckBlueLedInRoi(frame, roi1);

                    if (detected)
                    {
                        frame.Dispose();
                        break;
                    }

                    frame.Dispose();
                }

                await Task.Delay(pollInterval, timeoutCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Timeout occurred
        }

        var endTime = DateTime.Now;
        var elapsed = endTime - startTime;

        if (detected)
        {
            var message = $"[RFP-FLASH][PASS] {deviceType} LED detected - ROI1 Blue blink (elapsed: {elapsed.TotalSeconds:0.#}s)";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = true,
                Message = message,
            };
        }
        else
        {
            var message = $"[RFP-FLASH][FAIL] {deviceType} LED not detected - timeout {timeout.TotalSeconds:0.#}s";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private bool CheckBlueLedInRoi(System.Drawing.Bitmap frame, RoiRegion roi1)
    {
        // TODO: Implement actual blue LED detection logic
        // This is a placeholder - you'll need to integrate with your existing LED detection service
        // 
        // Suggested implementation:
        // 1. Crop frame to ROI1 region
        // 2. Check for blue color in the cropped region
        // 3. Check for blink pattern (brightness changes over time)
        // 
        // For now, return false to indicate not detected
        return false;
    }
}
