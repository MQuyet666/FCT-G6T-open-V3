using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Configuration;

public sealed class FirmwareProgrammingSettings
{
    public IReadOnlyList<DeviceFirmwareProfile> Devices { get; init; } = Array.Empty<DeviceFirmwareProfile>();
}
