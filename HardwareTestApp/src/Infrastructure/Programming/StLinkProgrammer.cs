using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Programming;

public sealed class StLinkProgrammer : IFirmwareProgrammer
{
    public ProgrammerType ProgrammerType => ProgrammerType.StLink;

    public Task<FirmwareProgrammingResult> ProgramAsync(
        FirmwareProgrammingRequest request,
        IProgress<FirmwareProgrammingProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.FromResult(new FirmwareProgrammingResult
        {
            IsPassed = false,
            DeviceType = request.DeviceType,
            FirmwarePath = request.FirmwarePath,
            Message = "ST-Link programmer chua duoc implement.",
        });
    }
}
