using System.Text.Json;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Configuration;

public sealed class JsonFirmwareProfileProvider : IFirmwareProfileProvider
{
    private readonly string _configPath;
    private readonly JsonSerializerOptions _serializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public JsonFirmwareProfileProvider(string configPath)
    {
        _configPath = configPath;
    }

    public IReadOnlyList<DeviceFirmwareProfile> GetProfiles()
    {
        if (!File.Exists(_configPath))
        {
            return Array.Empty<DeviceFirmwareProfile>();
        }

        var json = File.ReadAllText(_configPath);
        var settings = JsonSerializer.Deserialize<FirmwareProgrammingSettings>(json, _serializerOptions);
        return settings?.Devices ?? Array.Empty<DeviceFirmwareProfile>();
    }

    public DeviceFirmwareProfile? GetProfileForDevice(string deviceType)
    {
        return GetProfiles().FirstOrDefault(profile =>
            profile.DeviceType.Equals(deviceType, StringComparison.OrdinalIgnoreCase));
    }
}
