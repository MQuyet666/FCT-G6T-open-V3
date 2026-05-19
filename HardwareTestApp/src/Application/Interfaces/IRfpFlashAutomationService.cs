using System;
using System.Threading;
using System.Threading.Tasks;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

/// <summary>
/// Main service for RFP (Renesas Flash Programmer) flash automation.
/// Orchestrates RFP window automation and LED detection.
/// Applies to: Button, Smoke, Heat devices.
/// </summary>
public interface IRfpFlashAutomationService
{
    /// <summary>
    /// Performs firmware flash using RFP and verifies by detecting LED.
    /// </summary>
    /// <param name="deviceType">Device type: button, smoke, or heat.</param>
    /// <param name="g6tComPort">G6T COM port for power control.</param>
    /// <param name="roi1">Primary ROI region for LED detection.</param>
    /// <param name="buttonRois">Additional ROI regions for button device (optional).</param>
    /// <param name="progress">Progress reporter for logging.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>FirmwareFlashResult indicating success or failure.</returns>
    Task<FirmwareFlashResult> FlashAndVerifyAsync(
        string deviceType,
        string g6tComPort,
        RoiRegion roi1,
        System.Collections.Generic.IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}
