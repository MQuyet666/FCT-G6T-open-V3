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
        var stepName = $"{deviceType} LED Detection (ROI1 Red+Green)";
        var startTime = DateTime.Now;

        // Reuse the same single-ROI detector used by smoke/heat in the regular test flow.
        // It polls camera frames until both Red and Green are observed in ROI1, or until timeout.
        var result = await _ledDetectionService.DetectSmokeLedColorsAsync(
            roi1,
            deviceType,
            timeout,
            TimeSpan.FromMilliseconds(pollInterval),
            progress,
            ct).ConfigureAwait(false);

        var elapsed = DateTime.Now - startTime;

        if (result.IsPassed)
        {
            var message = $"[RFP-FLASH][PASS] {deviceType} LED detected - ROI1 Red+Green (elapsed: {elapsed.TotalSeconds:0.#}s)";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = true,
                Message = message,
            };
        }

        var failMessage = $"[RFP-FLASH][FAIL] {deviceType} LED not detected - ROI1 Red+Green - timeout {timeout.TotalSeconds:0.#}s. {result.Message}";
        progress?.Report(failMessage);
        return new TestStepResult
        {
            StepName = stepName,
            IsPassed = false,
            Message = failMessage,
        };
    }
}
