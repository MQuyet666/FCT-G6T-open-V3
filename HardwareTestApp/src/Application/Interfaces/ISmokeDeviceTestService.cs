using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface ISmokeDeviceTestService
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
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(
        string g6tComPort,
        string detectorComPort,
        string deviceType,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default);
    Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default);
}

