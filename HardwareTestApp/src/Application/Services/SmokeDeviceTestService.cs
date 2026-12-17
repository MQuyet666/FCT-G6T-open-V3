using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Application.Services;

public sealed class SmokeDeviceTestService : DetectorDeviceTestService, ISmokeDeviceTestService
{
    protected override string DeviceType => "smoke";

    public SmokeDeviceTestService(
        TestOrchestrator testOrchestrator,
        IG6TAdapter g6tAdapter,
        IDetectorAdapter detectorAdapter,
        ICameraPreviewAppService cameraPreview,
        ILedDetectionService ledDetectionService,
        ILogger<SmokeDeviceTestService> logger,
        int g6tBaudRate,
        int detectorBaudRate,
        TimeSpan ackTimeout,
        TimeSpan detectorAckTimeout,
        TimeSpan ledDetectTimeout,
        TimeSpan buttonTestTimeout,
        TimeSpan ledDetectPollDelay,
        ITestLogService? testLogService = null)
        : base(
            testOrchestrator, g6tAdapter, detectorAdapter, cameraPreview, ledDetectionService, logger,
            g6tBaudRate, detectorBaudRate, ackTimeout, detectorAckTimeout, ledDetectTimeout,
            buttonTestTimeout, ledDetectPollDelay, testLogService)
    {
    }

    protected override Task<DetectorResponse> ReadDetectorValueAsync(CancellationToken ct)
    {
        return _detectorAdapter.ReadSmokeAsync(ct);
    }

    protected override bool ValidateDetectorValueResponse(DetectorResponse response)
    {
        return response.Payload.StartsWith("1.0.4(", StringComparison.Ordinal) &&
            response.Payload.EndsWith(")", StringComparison.Ordinal);
    }
}
