using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface IFirmwareProgrammingService
{
    Task<FirmwareProgrammingResult> ProgramAsync(
        FirmwareProgrammingRequest request,
        IProgress<FirmwareProgrammingProgress>? progress = null,
        CancellationToken ct = default);
}
