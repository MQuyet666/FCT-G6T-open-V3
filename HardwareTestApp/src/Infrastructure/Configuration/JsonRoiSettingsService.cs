using System.Drawing;
using System.Text.Json;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Configuration;

public sealed class JsonRoiSettingsService : IRoiSettingsService
{
    /// <summary>
    /// Frame size mặc định khi caller không biết frame size hiện tại.
    /// Phải khớp với native resolution của camera DVP đang dùng để ROI cũ
    /// (đã lưu ở dạng pixel) được migrate sang tỉ lệ một cách chính xác.
    /// </summary>
    private const int DefaultReferenceFrameWidth = 2592;
    private const int DefaultReferenceFrameHeight = 1944;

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

    public RoiDeviceLayout GetLayout(string deviceType, Size frameSize)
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

            var targetSize = ResolveTargetSize(frameSize);
            var rois = roiSet.Rois
                .Select(r => ToRectangle(r, targetSize))
                .Where(roi => roi.Width > 0 && roi.Height > 0)
                .ToArray();

            var singleRoi = rois.FirstOrDefault();
            if (singleRoi.Width <= 0 || singleRoi.Height <= 0)
            {
                singleRoi = CreateFallbackRoi(targetSize);
            }

            return new RoiDeviceLayout(
                normalizedDeviceType,
                string.IsNullOrWhiteSpace(device.Mode) ? "single" : device.Mode,
                singleRoi,
                rois);
        }
    }

    public void SaveSingleRoi(string deviceType, Rectangle roi, Size frameSize)
    {
        ValidateRoi(roi, nameof(roi));
        var targetSize = ResolveTargetSize(frameSize);
        lock (_syncRoot)
        {
            var settings = LoadSettings();
            var roiSet = ResolveWritableRoiSet(settings, deviceType);
            var current = roiSet.Rois.FirstOrDefault();
            roiSet.Rois = [ToSettings(roi, targetSize, current?.Name ?? "ROI", current?.ExpectedColor ?? string.Empty)];
            SaveSettings(settings);
        }
    }

    public IReadOnlyList<Rectangle> GetBellRoi1Windows(Rectangle parent)
    {
        lock (_syncRoot)
        {
            var regions = LoadSettings().BellRoi1Regions;
            var names = Enumerable.Range(0, BellRoi1Layout.LED_COUNT).Select(BellRoi1Layout.GetName);
            if (regions is null || regions.Any(entry => !names.Contains(entry.Key) || !entry.Value.IsValid))
                throw new InvalidDataException("BellRoi1Regions: dung ten ROI1.1 den ROI1.6 va toa do tuong doi nam trong ROI1.");

            return BellRoi1Layout.GetWindows(parent, regions);
        }
    }

    public void SaveMultiRois(string deviceType, IReadOnlyList<Rectangle> rois, Size frameSize)
    {
        if (rois.Count < 3)
        {
            throw new ArgumentException("Multi ROI requires at least 3 rectangles.", nameof(rois));
        }

        var targetSize = ResolveTargetSize(frameSize);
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
                    return ToSettings(roi, targetSize, current?.Name ?? $"ROI{index + 1}", current?.ExpectedColor ?? string.Empty);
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
        MigrateLegacyPixelRoisIfNeeded(_settings);
        return _settings;
    }

    /// <summary>
    /// Migrate ROI từ dạng pixel (giá trị > 1) sang dạng tỉ lệ (0.0 - 1.0)
    /// dùng <see cref="RoiSettings.ReferenceFrameWidth"/>/<see cref="RoiSettings.ReferenceFrameHeight"/>.
    /// Sau khi migrate sẽ ghi đè file ngay để các lần load sau không phải migrate nữa.
    /// </summary>
    private void MigrateLegacyPixelRoisIfNeeded(RoiSettings settings)
    {
        var hasPixelValues = settings.RoiSets.Values
            .SelectMany(set => set.Rois)
            .Any(r => r.X > 1.0 || r.Y > 1.0 || r.Width > 1.0 || r.Height > 1.0);

        if (!hasPixelValues)
        {
            return;
        }

        var refWidth = settings.ReferenceFrameWidth > 0 ? settings.ReferenceFrameWidth : DefaultReferenceFrameWidth;
        var refHeight = settings.ReferenceFrameHeight > 0 ? settings.ReferenceFrameHeight : DefaultReferenceFrameHeight;

        foreach (var roiSet in settings.RoiSets.Values)
        {
            foreach (var roi in roiSet.Rois)
            {
                if (roi.X > 1.0) roi.X = roi.X / refWidth;
                if (roi.Y > 1.0) roi.Y = roi.Y / refHeight;
                if (roi.Width > 1.0) roi.Width = roi.Width / refWidth;
                if (roi.Height > 1.0) roi.Height = roi.Height / refHeight;

                roi.X = Math.Clamp(roi.X, 0.0, 1.0);
                roi.Y = Math.Clamp(roi.Y, 0.0, 1.0);
                roi.Width = Math.Clamp(roi.Width, 0.0, 1.0);
                roi.Height = Math.Clamp(roi.Height, 0.0, 1.0);
            }
        }

        // Sau khi migration, không cần lưu reference frame nữa.
        settings.ReferenceFrameWidth = 0;
        settings.ReferenceFrameHeight = 0;

        try
        {
            SaveSettings(settings);
        }
        catch
        {
            // Migration vẫn áp dụng được trong memory dù save thất bại.
        }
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
        // Default ROI dạng tỉ lệ — khớp với layout pixel cũ trên frame 2592x1944.
        // smokeHeat: X=1040/2592≈0.401, Y=220/1944≈0.113, W=200/2592≈0.077, H=200/1944≈0.103
        // button/bell ROI1: X=1170/2592≈0.451, Y=1220/1944≈0.628, W=150/2592≈0.058, H=150/1944≈0.077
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
                    Rois = [new() { Name = "ROI", X = 0.401, Y = 0.113, Width = 0.077, Height = 0.103 }],
                },
                ["button"] = new()
                {
                    Rois =
                    [
                        new() { Name = "ROI1-BLUE", ExpectedColor = "Blue", X = 0.451, Y = 0.628, Width = 0.058, Height = 0.077 },
                        new() { Name = "ROI2-YELLOW", ExpectedColor = "Yellow", X = 0.451, Y = 0.489, Width = 0.058, Height = 0.077 },
                        new() { Name = "ROI3-RED", ExpectedColor = "Red", X = 0.451, Y = 0.386, Width = 0.058, Height = 0.077 },
                    ],
                },
                ["bell"] = new()
                {
                    Rois =
                    [
                        new() { Name = "ROI1-BLUE", ExpectedColor = "Blue", X = 0.451, Y = 0.628, Width = 0.058, Height = 0.077 },
                        new() { Name = "ROI2-YELLOW", ExpectedColor = "Yellow", X = 0.451, Y = 0.489, Width = 0.058, Height = 0.077 },
                        new() { Name = "ROI3-RED", ExpectedColor = "Red", X = 0.451, Y = 0.386, Width = 0.058, Height = 0.077 },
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

    private static Size ResolveTargetSize(Size frameSize)
    {
        if (frameSize.Width > 0 && frameSize.Height > 0)
        {
            return frameSize;
        }

        return new Size(DefaultReferenceFrameWidth, DefaultReferenceFrameHeight);
    }

    private static Rectangle ToRectangle(RoiRectangleSettings settings, Size frameSize)
    {
        var x = (int)Math.Round(settings.X * frameSize.Width);
        var y = (int)Math.Round(settings.Y * frameSize.Height);
        var w = Math.Max(1, (int)Math.Round(settings.Width * frameSize.Width));
        var h = Math.Max(1, (int)Math.Round(settings.Height * frameSize.Height));
        return new Rectangle(x, y, w, h);
    }

    private static RoiRectangleSettings ToSettings(Rectangle roi, Size frameSize, string name, string expectedColor)
    {
        var width = frameSize.Width > 0 ? frameSize.Width : DefaultReferenceFrameWidth;
        var height = frameSize.Height > 0 ? frameSize.Height : DefaultReferenceFrameHeight;
        return new RoiRectangleSettings
        {
            Name = name,
            ExpectedColor = expectedColor,
            X = Math.Clamp((double)roi.X / width, 0.0, 1.0),
            Y = Math.Clamp((double)roi.Y / height, 0.0, 1.0),
            Width = Math.Clamp((double)roi.Width / width, 0.0, 1.0),
            Height = Math.Clamp((double)roi.Height / height, 0.0, 1.0),
        };
    }

    private static Rectangle CreateFallbackRoi(Size frameSize)
    {
        var w = Math.Max(20, frameSize.Width / 5);
        var h = Math.Max(20, frameSize.Height / 5);
        var x = Math.Max(0, (frameSize.Width - w) / 2);
        var y = Math.Max(0, (frameSize.Height - h) / 2);
        return new Rectangle(x, y, w, h);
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
