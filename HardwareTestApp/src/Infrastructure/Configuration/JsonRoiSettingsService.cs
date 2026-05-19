using System.Drawing;
using System.Text.Json;
using FCT.G6T.Application.Interfaces;

namespace FCT.G6T.Infrastructure.Configuration;

public sealed class JsonRoiSettingsService : IRoiSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _configPath;
    private readonly object _syncRoot = new();
    private RoiSettings? _settings;

    public JsonRoiSettingsService(string configPath)
    {
        _configPath = configPath;
    }

    public RoiDeviceLayout GetLayout(string deviceType)
    {
        lock (_syncRoot)
        {
            var settings = LoadSettings();
            var normalizedDeviceType = NormalizeDeviceType(deviceType);
            if (!settings.Devices.TryGetValue(normalizedDeviceType, out var device))
            {
                device = settings.Devices["smoke"];
            }

            if (string.IsNullOrWhiteSpace(device.RoiKey) || !settings.RoiSets.TryGetValue(device.RoiKey, out var roiSet))
            {
                roiSet = settings.RoiSets["smokeHeat"];
            }

            var rois = roiSet.Rois
                .Select(ToRectangle)
                .Where(roi => roi.Width > 0 && roi.Height > 0)
                .ToArray();
            var singleRoi = rois.FirstOrDefault();
            if (singleRoi.Width <= 0 || singleRoi.Height <= 0)
            {
                singleRoi = new Rectangle(1040, 220, 200, 200);
            }

            return new RoiDeviceLayout(
                normalizedDeviceType,
                string.IsNullOrWhiteSpace(device.Mode) ? "single" : device.Mode,
                singleRoi,
                rois);
        }
    }

    public void SaveSingleRoi(string deviceType, Rectangle roi)
    {
        ValidateRoi(roi, nameof(roi));
        lock (_syncRoot)
        {
            var settings = LoadSettings();
            var roiSet = ResolveWritableRoiSet(settings, deviceType);
            var current = roiSet.Rois.FirstOrDefault();
            roiSet.Rois = [ToSettings(roi, current?.Name ?? "ROI", current?.ExpectedColor ?? string.Empty)];
            SaveSettings(settings);
        }
    }

    public void SaveMultiRois(string deviceType, IReadOnlyList<Rectangle> rois)
    {
        if (rois.Count < 3)
        {
            throw new ArgumentException("Multi ROI requires at least 3 rectangles.", nameof(rois));
        }

        lock (_syncRoot)
        {
            var settings = LoadSettings();
            var roiSet = ResolveWritableRoiSet(settings, deviceType);
            var existing = roiSet.Rois;
            roiSet.Rois = rois.Take(3)
                .Select((roi, index) =>
                {
                    ValidateRoi(roi, $"ROI{index + 1}");
                    var current = existing.Count > index ? existing[index] : null;
                    return ToSettings(roi, current?.Name ?? $"ROI{index + 1}", current?.ExpectedColor ?? string.Empty);
                })
                .ToList();
            SaveSettings(settings);
        }
    }

    private RoiSettings LoadSettings()
    {
        if (_settings is not null)
        {
            return _settings;
        }

        if (File.Exists(_configPath))
        {
            var json = File.ReadAllText(_configPath);
            _settings = JsonSerializer.Deserialize<RoiSettings>(json, JsonOptions);
        }

        _settings ??= CreateDefaultSettings();
        EnsureDefaults(_settings);
        return _settings;
    }

    private void SaveSettings(RoiSettings settings)
    {
        var directory = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_configPath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    private RoiSetSettings ResolveWritableRoiSet(RoiSettings settings, string deviceType)
    {
        var normalizedDeviceType = NormalizeDeviceType(deviceType);
        if (!settings.Devices.TryGetValue(normalizedDeviceType, out var device))
        {
            device = settings.Devices["smoke"];
        }

        if (string.IsNullOrWhiteSpace(device.RoiKey))
        {
            device.RoiKey = normalizedDeviceType;
        }

        if (!settings.RoiSets.TryGetValue(device.RoiKey, out var roiSet))
        {
            roiSet = new RoiSetSettings();
            settings.RoiSets[device.RoiKey] = roiSet;
        }

        return roiSet;
    }

    private static RoiSettings CreateDefaultSettings()
    {
        return new RoiSettings
        {
            Devices = new Dictionary<string, RoiDeviceSettings>(StringComparer.OrdinalIgnoreCase)
            {
                ["smoke"] = new() { Mode = "single", RoiKey = "smokeHeat" },
                ["heat"] = new() { Mode = "single", RoiKey = "smokeHeat" },
                ["button"] = new() { Mode = "multi", RoiKey = "button" },
                ["bell"] = new() { Mode = "multi", RoiKey = "bell" },
            },
            RoiSets = new Dictionary<string, RoiSetSettings>(StringComparer.OrdinalIgnoreCase)
            {
                ["smokeHeat"] = new()
                {
                    Rois = [new() { Name = "ROI", X = 1040, Y = 220, Width = 200, Height = 200 }],
                },
                ["button"] = new()
                {
                    Rois =
                    [
                        new() { Name = "ROI1-BLUE", ExpectedColor = "Blue", X = 1170, Y = 1220, Width = 150, Height = 150 },
                        new() { Name = "ROI2-YELLOW", ExpectedColor = "Yellow", X = 1170, Y = 950, Width = 150, Height = 150 },
                        new() { Name = "ROI3-RED", ExpectedColor = "Red", X = 1170, Y = 750, Width = 150, Height = 150 },
                    ],
                },
                ["bell"] = new()
                {
                    Rois =
                    [
                        new() { Name = "ROI1-BLUE", ExpectedColor = "Blue", X = 1170, Y = 1220, Width = 150, Height = 150 },
                        new() { Name = "ROI2-YELLOW", ExpectedColor = "Yellow", X = 1170, Y = 950, Width = 150, Height = 150 },
                        new() { Name = "ROI3-RED", ExpectedColor = "Red", X = 1170, Y = 750, Width = 150, Height = 150 },
                    ],
                },
            },
        };
    }

    private static void EnsureDefaults(RoiSettings settings)
    {
        var defaults = CreateDefaultSettings();
        foreach (var (deviceType, device) in defaults.Devices)
        {
            settings.Devices.TryAdd(deviceType, device);
        }

        foreach (var (roiKey, roiSet) in defaults.RoiSets)
        {
            settings.RoiSets.TryAdd(roiKey, roiSet);
        }
    }

    private static Rectangle ToRectangle(RoiRectangleSettings settings)
    {
        return new Rectangle(settings.X, settings.Y, settings.Width, settings.Height);
    }

    private static RoiRectangleSettings ToSettings(Rectangle roi, string name, string expectedColor)
    {
        return new RoiRectangleSettings
        {
            Name = name,
            ExpectedColor = expectedColor,
            X = roi.X,
            Y = roi.Y,
            Width = roi.Width,
            Height = roi.Height,
        };
    }

    private static void ValidateRoi(Rectangle roi, string name)
    {
        if (roi.Width <= 0 || roi.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(roi), $"{name} must have positive size.");
        }
    }

    private static string NormalizeDeviceType(string deviceType)
    {
        return string.IsNullOrWhiteSpace(deviceType) ? "smoke" : deviceType.Trim().ToLowerInvariant();
    }
}
