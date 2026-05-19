using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

/// <summary>
/// Service for detecting LED after RFP firmware flash.
/// Detects LED blink patterns specific to each device type.
/// </summary>
public interface IRfpFlashLedDetectionService
{
    /// <summary>
    /// Detects LED blink after firmware flash based on device type.
    /// </summary>
    /// <param name="deviceType">Device type: button, smoke, or heat.</param>
    /// <param name="roi1">Primary ROI region for detection.</param>
    /// <param name="buttonRois">Additional ROI regions for button device (ROI2, ROI3).</param>
    /// <param name="timeout">Timeout for LED detection.</param>
    /// <param name="pollInterval">Polling interval in milliseconds.</param>
    /// <param name="progress">Progress reporter for logging.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>TestStepResult indicating whether LED was detected.</returns>
    Task<TestStepResult> DetectFlashLedAsync(
        string deviceType,
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        TimeSpan timeout,
        int pollInterval,
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}
