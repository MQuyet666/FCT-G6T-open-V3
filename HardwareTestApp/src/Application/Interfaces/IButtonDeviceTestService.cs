using FCT.G6T.Domain.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FCT.G6T.Application.Interfaces;

public interface IButtonDeviceTestService : IDetectorDeviceTestService
{
    /// <summary>
    /// Run Button Test and Lora Test only (skip LED Test).
    /// Used after RFP flash automation has already completed LED Test.
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> RunButtonAndLoraTestsAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}
