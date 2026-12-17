using System.Text.Json;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Configuration;

public sealed class JsonLedColorThresholdProvider : ILedColorThresholdProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _configPath;
    private readonly object _syncRoot = new();
    private LedColorThresholdSettings? _settings;

    public JsonLedColorThresholdProvider(string configPath)
    {
        _configPath = configPath;
    }

    public LedColorThresholdProfile GetProfile(string deviceType)
    {
        lock (_syncRoot)
        {
            var settings = LoadSettings();
            var normalizedDeviceType = NormalizeDeviceType(deviceType);
            return settings.Devices.TryGetValue(normalizedDeviceType, out var profile)
                ? CloneProfile(NormalizeProfile(profile))
                : LedColorThresholdDefaults.CreateProfile();
        }
    }

    private LedColorThresholdSettings LoadSettings()
    {
        if (_settings is not null)
        {
            return _settings;
        }

        if (File.Exists(_configPath))
        {
            var json = File.ReadAllText(_configPath);
            _settings = JsonSerializer.Deserialize<LedColorThresholdSettings>(json, JsonOptions);
        }

        _settings ??= CreateDefaultSettings();
        EnsureDefaults(_settings);

        if (!File.Exists(_configPath))
        {
            SaveSettings(_settings);
        }

        return _settings;
    }

    private void SaveSettings(LedColorThresholdSettings settings)
    {
        var directory = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_configPath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    private static LedColorThresholdSettings CreateDefaultSettings()
    {
        return new LedColorThresholdSettings
        {
            Devices = new Dictionary<string, LedColorThresholdProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["smoke"] = LedColorThresholdDefaults.CreateProfile(),
                ["heat"] = LedColorThresholdDefaults.CreateProfile(),
                ["button"] = LedColorThresholdDefaults.CreateProfile(),
                ["bell"] = LedColorThresholdDefaults.CreateProfile(),
            },
        };
    }

    private static void EnsureDefaults(LedColorThresholdSettings settings)
    {
        settings.Devices ??= new Dictionary<string, LedColorThresholdProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (var deviceType in new[] { "smoke", "heat", "button", "bell" })
        {
            settings.Devices.TryAdd(deviceType, LedColorThresholdDefaults.CreateProfile());
            settings.Devices[deviceType] = NormalizeProfile(settings.Devices[deviceType]);
        }
    }

    private static LedColorThresholdProfile NormalizeProfile(LedColorThresholdProfile? profile)
    {
        profile ??= LedColorThresholdDefaults.CreateProfile();
        profile.PowerOn ??= new PowerOnLedSettings();
        profile.ButtonLedTest ??= new ButtonLedSettings();
        profile.Red ??= LedColorThresholdDefaults.Red;
        profile.Green ??= LedColorThresholdDefaults.Green;
        profile.Blue ??= LedColorThresholdDefaults.Blue;
        profile.Yellow ??= LedColorThresholdDefaults.Yellow;
        profile.Orange ??= LedColorThresholdDefaults.Orange;
        return profile;
    }

    private static LedColorThresholdProfile CloneProfile(LedColorThresholdProfile profile)
    {
        return new LedColorThresholdProfile
        {
            PowerOn = profile.PowerOn,
            ButtonLedTest = profile.ButtonLedTest,
            Red = CloneRule(profile.Red),
            Green = CloneRule(profile.Green),
            Blue = CloneRule(profile.Blue),
            Yellow = CloneRule(profile.Yellow),
            Orange = CloneRule(profile.Orange),
        };
    }

    private static LedColorRule CloneRule(LedColorRule rule)
    {
        return new LedColorRule
        {
            RedMin = rule.RedMin,
            RedMax = rule.RedMax,
            GreenMin = rule.GreenMin,
            GreenMax = rule.GreenMax,
            BlueMin = rule.BlueMin,
            BlueMax = rule.BlueMax,
            RedToGreenMin = rule.RedToGreenMin,
            RedToGreenMax = rule.RedToGreenMax,
            RedToBlueMin = rule.RedToBlueMin,
            RedToBlueMax = rule.RedToBlueMax,
            GreenToRedMin = rule.GreenToRedMin,
            GreenToRedMax = rule.GreenToRedMax,
            GreenToBlueMin = rule.GreenToBlueMin,
            GreenToBlueMax = rule.GreenToBlueMax,
            BlueToRedMin = rule.BlueToRedMin,
            BlueToRedMax = rule.BlueToRedMax,
            BlueToGreenMin = rule.BlueToGreenMin,
            BlueToGreenMax = rule.BlueToGreenMax,
            MinRedGreenToBlueRatio = rule.MinRedGreenToBlueRatio,
        };
    }

    private static string NormalizeDeviceType(string deviceType)
    {
        return deviceType.Trim().ToLowerInvariant() switch
        {
            "heat" => "heat",
            "button" => "button",
            "bell" => "bell",
            _ => "smoke",
        };
    }
}
