using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface IFirmwareProfileProvider
{
    IReadOnlyList<DeviceFirmwareProfile> GetProfiles();
    DeviceFirmwareProfile? GetProfileForDevice(string deviceType);
}
