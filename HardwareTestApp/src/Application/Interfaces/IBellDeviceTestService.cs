using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface IBellDeviceTestService : ISmokeDeviceTestService
{
    Task<IReadOnlyList<TestStepResult>> RunStartSequenceWithQrAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois,
        QrScanMode qrScanMode,
        string? qrComPort,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<TestStepResult>> SendBellCleanupAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}
