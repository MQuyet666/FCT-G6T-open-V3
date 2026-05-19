using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Programming;

public sealed class UsbDfuProgrammer : IFirmwareProgrammer
{
    public ProgrammerType ProgrammerType => ProgrammerType.UsbDfu;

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
            Message = "USB DFU programmer chua duoc implement.",
        });
    }
}
