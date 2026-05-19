using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Services;

public sealed class FirmwareProgrammingService : IFirmwareProgrammingService
{
    private readonly IReadOnlyList<IFirmwareProgrammer> _programmers;

    public FirmwareProgrammingService(IEnumerable<IFirmwareProgrammer> programmers)
    {
        _programmers = programmers.ToList();
    }

    public Task<FirmwareProgrammingResult> ProgramAsync(
        FirmwareProgrammingRequest request,
        IProgress<FirmwareProgrammingProgress>? progress = null,
        CancellationToken ct = default)
    {
        var programmer = _programmers.FirstOrDefault(x => x.ProgrammerType == request.ProgrammerType);
        if (programmer is null)
        {
            return Task.FromResult(new FirmwareProgrammingResult
            {
                IsPassed = false,
                DeviceType = request.DeviceType,
                FirmwarePath = request.FirmwarePath,
                Message = $"Chua cau hinh programmer: {request.ProgrammerType}",
            });
        }

        return programmer.ProgramAsync(request, progress, ct);
    }
}
