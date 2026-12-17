using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface IDetectorDeviceTestService
{
    bool IsConnected { get; }
    bool IsDetectorConnected { get; }
    Task ConnectAsync(string g6tComPort, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task ConnectDetectorAsync(string detectorComPort, CancellationToken ct = default);
    Task DisconnectDetectorAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TestStepResult>> RunStartSequenceAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        string? qrValue = null);

    /// <summary>
    /// Run tests after RFP flash (skip LED Test, start from Button Test).
    /// Used when LED Test was already completed via RFP flash automation.
    /// DEPRECATED: Use RunAfterRfpFlashAsync instead for full flow.
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(
        string g6tComPort,
        string detectorComPort,
        string deviceType,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Run full test sequence after RFP flash (skip LED Test, but include Write Serial/QR, UART, Calib, Lora, ReadValue, Button, WDI).
    /// Used when LED Test was already completed via RFP flash automation.
    /// This runs the SAME flow as RunStartSequenceAsync but skips the LED detection step.
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> RunAfterRfpFlashAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        string? qrValue = null);

    Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default);
    Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default);
}

