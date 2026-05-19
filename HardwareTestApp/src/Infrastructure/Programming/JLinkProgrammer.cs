using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Programming;

public sealed class JLinkProgrammer : IFirmwareProgrammer
{
    public ProgrammerType ProgrammerType => ProgrammerType.JLink;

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
            Message = "J-Link programmer chua duoc implement.",
        });
    }
}
