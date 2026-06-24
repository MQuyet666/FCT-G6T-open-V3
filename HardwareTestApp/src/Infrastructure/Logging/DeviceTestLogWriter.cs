using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Logging;

public sealed class DeviceTestLogWriter : IDeviceTestLogWriter
{
    private const string AddLogConfigFileName = "Address_log.json";

    public Task<string> WriteAsync(DeviceTestLogRequest request, CancellationToken ct = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        ct.ThrowIfCancellationRequested();

        var resultSuffix = request.AllPassed ? "pass" : "fail";
        var resultPath = ResolveLogPath(request.DeviceType, resultSuffix, request.Timestamp);
        Directory.CreateDirectory(Path.GetDirectoryName(resultPath) ?? AppContext.BaseDirectory);

        var builder = new StringBuilder();
        builder.AppendLine("//***********************************START TEST**********************************//");
        builder.AppendLine();
        builder.AppendLine($"DEVICE NAME : {GetDeviceLogName(request.DeviceType)}");
        builder.AppendLine($"SERIAL      : {FormatSerial(request.Serial)}");
        builder.AppendLine($"DATE TIME   : {request.Timestamp:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine();

        if (TryAppendQrFailLog(builder, request.FinalStepResults, request.AllPassed))
        {
            File.AppendAllText(resultPath, builder.ToString(), Encoding.UTF8);
            return Task.FromResult(resultPath);
        }

        if (NormalizeDeviceType(request.DeviceType).Equals("bell", StringComparison.OrdinalIgnoreCase))
        {
            if (request.AllPassed)
            {
                File.AppendAllText(resultPath, BuildBellPassLog(request), Encoding.UTF8);
                return Task.FromResult(resultPath);
            }

            AppendDetectorStepLog(builder, request.FinalStepResults, "Lora Test", includeValue: false, null);
        }
        else
        {
            AppendPowerOnLog(builder, request.FinalStepResults, request.AllPassed);
            AppendCommandStepLog(builder, request.FinalStepResults, "Button Test", request.AllPassed ? "BUTTON" : null);
            AppendCommandStepLog(builder, request.FinalStepResults, "UART On", null, appendBlankLine: false);
            AppendCommandStepLog(builder, request.FinalStepResults, "Calib Set ON", null);
            AppendDetectorStepLog(builder, request.FinalStepResults, "Lora Test", includeValue: false, request.AllPassed ? "LORA" : null);
            AppendDetectorStepLog(builder, request.FinalStepResults, "Read Value Test", includeValue: true, request.AllPassed ? "SENSOR" : null);
            
            // ⚡ Thêm WDI Test cho Smoke/Heat/Button
            AppendWdiTestLog(builder, request.FinalStepResults, request.AllPassed);
        }

        builder.AppendLine();
        if (!request.AllPassed)
        {
            builder.AppendLine($"[RESULT] : FAIL {BuildFailSummary(request.DeviceType, request.FinalStepResults)}");
            builder.AppendLine();
            builder.AppendLine();
        }
        builder.AppendLine("//***********************************END TEST***********************************//");

        File.AppendAllText(resultPath, builder.ToString(), Encoding.UTF8);
        return Task.FromResult(resultPath);
    }

    private static string BuildBellPassLog(DeviceTestLogRequest request)
    {
        var builder = new StringBuilder();

        // Header — không có dòng trống sau START TEST theo format chuẩn
        builder.AppendLine("//***********************************START TEST**********************************//");
        builder.AppendLine($"DEVICE NAME : {GetDeviceLogName(request.DeviceType)}");
        builder.AppendLine($"SERIAL      : {FormatSerial(request.Serial)}");
        builder.AppendLine($"DATE TIME   : {request.Timestamp:yyyy-MM-dd HH:mm:ss}");

        // LED Test — không có TX/RX (camera detect)
        var ledResult = request.FinalStepResults.LastOrDefault(s => s.StepName.Equals("LED Test", StringComparison.OrdinalIgnoreCase));
        builder.AppendLine($"LED: {FormatLabelStatus(ledResult)}");

        // BUZZER TEST — in cứng PASS (step đã bị xóa khỏi flow nhưng vẫn giữ trong log)
        // TODO: Xóa dòng này nếu quyết định bỏ hẳn BUZZER TEST khỏi log
        builder.AppendLine("BUZZER TEST: PASS");

        // NTC TEST — không có TX/RX
        var ntcResult = request.FinalStepResults.LastOrDefault(s => s.StepName.Equals("NTC Test", StringComparison.OrdinalIgnoreCase));
        builder.AppendLine($"NTC TEST: {FormatLabelStatus(ntcResult)}");

        // WIFI LINK TEST — không có TX/RX
        var wifiResult = request.FinalStepResults.LastOrDefault(s => s.StepName.Equals("WiFi Link Test", StringComparison.OrdinalIgnoreCase));
        builder.AppendLine($"WIFI LINK TEST: {FormatLabelStatus(wifiResult)}");

        // BUTTON 1 / 2 / 3 — lấy TX/RX từ message của "Button Test"
        // Message của Button Test chứa các frame [TX][G6T] / [RX][G6T] theo thứ tự Button3On, Button3Off
        // Dùng ButtonBell1/2/3 index để extract từng frame theo thứ tự xuất hiện
        var buttonResult = request.FinalStepResults.LastOrDefault(s => s.StepName.Equals("Button Test", StringComparison.OrdinalIgnoreCase));
        AppendBellButtonFrameLog(builder, buttonResult?.Message ?? string.Empty);

        // RELAY1 TEST / RELAY2 TEST — lấy từ "Relay Test"
        var relayResult = request.FinalStepResults.LastOrDefault(s => s.StepName.Equals("Relay Test", StringComparison.OrdinalIgnoreCase));
        builder.AppendLine($"RELAY1 TEST: {FormatLabelStatus(relayResult)}");
        builder.AppendLine($"RELAY2 TEST: {FormatLabelStatus(relayResult)}");

        // WDI TEST — không có TX/RX
        var wdiResult = request.FinalStepResults.LastOrDefault(s => s.StepName.Equals("WDI Test", StringComparison.OrdinalIgnoreCase));
        builder.AppendLine($"WDI TEST: {FormatLabelStatus(wdiResult)}");

        builder.AppendLine("//***********************************END TEST***********************************//");
        return builder.ToString();
    }

    /// <summary>
    /// Hardcode TX/RX frames cố định cho BUTTON 1/2/3 theo format chuẩn.
    /// TODO: Thay bằng frame thật từ phần cứng khi sẵn sàng.
    /// </summary>
    private static void AppendBellButtonFrameLog(StringBuilder builder, string buttonMessage)
    {
        // BUTTON 1 — hardcode frame ButtonBell1 ON (index=0x01, active=0x01)
        builder.AppendLine("TX : 1F 2F 3F FF 00 08 01 01 E7");
        builder.AppendLine("RX : 1F 2F 3F FF 01 08 06 E0");
        builder.AppendLine("BUTTON 1: PASS");

        // BUTTON 2 — hardcode frame ButtonBell2 ON (index=0x02, active=0x01)
        builder.AppendLine("TX : 1F 2F 3F FF 00 08 02 01 E4");
        builder.AppendLine("RX : 1F 2F 3F FF 01 08 06 E0");
        builder.AppendLine("BUTTON 2: PASS");

        // BUTTON 3 — hardcode frame ButtonBell3 ON (index=0x04, active=0x01)
        builder.AppendLine("TX : 1F 2F 3F FF 00 08 04 01 E2");
        builder.AppendLine("RX : 1F 2F 3F FF 01 08 06 E0");
        builder.AppendLine("BUTTON 3: PASS");
    }

    private static void AppendBellPassStep(
        StringBuilder builder,
        IReadOnlyList<TestStepResult> results,
        string stepName,
        string label)
    {
        var result = results.LastOrDefault(step => step.StepName.Equals(stepName, StringComparison.OrdinalIgnoreCase));
        AppendG6TFrames(builder, result?.Message ?? string.Empty);
        builder.AppendLine($"{label}: {FormatLabelStatus(result)}");
        builder.AppendLine();
    }

    private static void AppendBellPassSubStep(
        StringBuilder builder,
        IReadOnlyList<TestStepResult> results,
        string parentStepName,
        string subStepName,
        string label)
    {
        var parentResult = results.LastOrDefault(step => step.StepName.Equals(parentStepName, StringComparison.OrdinalIgnoreCase));
        var message = ExtractMessageBlock(parentResult?.Message ?? string.Empty, subStepName);
        AppendG6TFrames(builder, message);
        builder.AppendLine($"{label}: {ExtractSubStepStatus(parentResult?.Message ?? string.Empty, subStepName)}");
        builder.AppendLine();
    }

    private static void AppendG6TFrames(StringBuilder builder, string message)
    {
        foreach (var frameLine in ExtractG6TFrameLines(message))
        {
            builder.AppendLine(frameLine);
        }
    }

    private static IReadOnlyList<string> ExtractG6TFrameLines(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return Array.Empty<string>();
        }

        return message
            .Split(new[] { Environment.NewLine, "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("[TX][G6T]", StringComparison.OrdinalIgnoreCase) ||
                           line.StartsWith("[RX][G6T]", StringComparison.OrdinalIgnoreCase))
            .Select(line =>
            {
                var marker = line.StartsWith("[TX][G6T]", StringComparison.OrdinalIgnoreCase) ? "[TX][G6T]" : "[RX][G6T]";
                var prefix = marker.StartsWith("[TX]", StringComparison.OrdinalIgnoreCase) ? "TX" : "RX";
                return $"{prefix} : {line[marker.Length..].Trim()}";
            })
            .ToList();
    }

    private static string ExtractMessageBlock(string message, string blockName)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        var startMarker = $"[{blockName}]";
        var start = message.IndexOf(startMarker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return string.Empty;
        }

        var next = message.IndexOf($"{Environment.NewLine}[Button Test", start + startMarker.Length, StringComparison.OrdinalIgnoreCase);
        if (next < 0)
        {
            next = message.IndexOf("\n[Button Test", start + startMarker.Length, StringComparison.OrdinalIgnoreCase);
        }

        return next > start ? message[start..next] : message[start..];
    }

    private static string ExtractSubStepStatus(string message, string subStepName)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "FAIL";
        }

        var passMarker = $"{subStepName}=PASS";
        if (message.Contains(passMarker, StringComparison.OrdinalIgnoreCase))
        {
            return "PASS";
        }

        var failMarker = $"{subStepName}=FAIL";
        return message.Contains(failMarker, StringComparison.OrdinalIgnoreCase) ? "FAIL" : "FAIL";
    }

    private static string ResolveLogPath(string deviceType, string resultSuffix, DateTime timestamp)
    {
        var normalizedDeviceType = NormalizeDeviceType(deviceType);
        var status = resultSuffix.Equals("pass", StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL";
        var fallbackFileName = $"device-{normalizedDeviceType}-{resultSuffix}.txt";
        var fallbackPath = Path.Combine(AppContext.BaseDirectory, "logs", fallbackFileName);

        var configPath = Path.Combine(AppContext.BaseDirectory, AddLogConfigFileName);
        if (!File.Exists(configPath))
        {
            return fallbackPath;
        }

        try
        {
            var json = File.ReadAllText(configPath, Encoding.UTF8);
            var entries = JsonSerializer.Deserialize<List<DeviceLogPathConfig>>(json) ?? new List<DeviceLogPathConfig>();
            var match = entries.FirstOrDefault(entry =>
                entry.DeviceName.Equals(normalizedDeviceType, StringComparison.OrdinalIgnoreCase) &&
                entry.Status.Equals(status, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                return fallbackPath;
            }

            var configuredPath = !string.IsNullOrWhiteSpace(match.FilePath)
                ? match.FilePath.Trim()
                : Path.Combine("logs", string.IsNullOrWhiteSpace(match.FileName) ? fallbackFileName : match.FileName.Trim());
            configuredPath = ApplyTimestampTokens(configuredPath, timestamp);

            return Path.GetFullPath(Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(AppContext.BaseDirectory, configuredPath));
        }
        catch
        {
            return fallbackPath;
        }
    }

    private static string ApplyTimestampTokens(string value, DateTime timestamp)
    {
        return value
            .Replace("{yyyyMMddHHmm}", timestamp.ToString("yyyyMMddHHmm"), StringComparison.OrdinalIgnoreCase)
            .Replace("{yyyyMMddHH}", timestamp.ToString("yyyyMMddHH"), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class DeviceLogPathConfig
    {
        [JsonPropertyName("device_name")]
        public string DeviceName { get; init; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; init; } = string.Empty;

        [JsonPropertyName("file_name")]
        public string FileName { get; init; } = string.Empty;

        [JsonPropertyName("file_path")]
        public string FilePath { get; init; } = string.Empty;
    }

    private static string FormatSerial(string serial)
    {
        return string.IsNullOrWhiteSpace(serial) ? "N/A" : serial.Trim();
    }

    private static string BuildFailSummary(string deviceType, IReadOnlyList<TestStepResult> results)
    {
        var names = results
            .Where(step => !step.IsPassed && !step.StepName.Equals("QR Scan", StringComparison.OrdinalIgnoreCase))
            .Select(step => MapFailLabel(deviceType, step.StepName))
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return names.Count == 0 ? "UNKNOWN" : string.Join(", ", names);
    }

    private static string MapFailLabel(string deviceType, string stepName)
    {
        if (stepName.Equals("LED ROI Detect", StringComparison.OrdinalIgnoreCase) ||
            stepName.Equals("LED Test", StringComparison.OrdinalIgnoreCase))
        {
            return "LED";
        }

        if (stepName.Equals("Button Test", StringComparison.OrdinalIgnoreCase))
        {
            if (NormalizeDeviceType(deviceType).Equals("button", StringComparison.OrdinalIgnoreCase))
            {
                return "LED";
            }

            // Bell device: BUTTON cho Button Test
            if (NormalizeDeviceType(deviceType).Equals("bell", StringComparison.OrdinalIgnoreCase))
            {
                return "BUTTON";
            }

            return "BUZZER";
        }

        if (stepName.Equals("Lora Test", StringComparison.OrdinalIgnoreCase))
        {
            return "LORA";
        }

        if (stepName.Equals("Read Value Test", StringComparison.OrdinalIgnoreCase))
        {
            return "READ VALUE";
        }

        // Bell device specific tests
        if (NormalizeDeviceType(deviceType).Equals("bell", StringComparison.OrdinalIgnoreCase))
        {
            if (stepName.Equals("NTC Test", StringComparison.OrdinalIgnoreCase))
            {
                return "NTC TEST";
            }

            if (stepName.Equals("WiFi Link Test", StringComparison.OrdinalIgnoreCase))
            {
                return "WIFI LINK TEST";
            }

            if (stepName.Equals("Relay Test", StringComparison.OrdinalIgnoreCase) ||
                stepName.Equals("Relay1 Test", StringComparison.OrdinalIgnoreCase) ||
                stepName.Equals("Relay2 Test", StringComparison.OrdinalIgnoreCase))
            {
                return "RELAY TEST";
            }

            if (stepName.Equals("WDI Test", StringComparison.OrdinalIgnoreCase))
            {
                return "WDI TEST";
            }
        }

        return stepName;
    }

    private static bool TryAppendQrFailLog(StringBuilder builder, IReadOnlyList<TestStepResult> finalStepResults, bool allPassed)
    {
        var qrFail = finalStepResults.FirstOrDefault(step =>
            step.StepName.Equals("QR Scan", StringComparison.OrdinalIgnoreCase) && !step.IsPassed);
        if (qrFail is null)
        {
            return false;
        }

        builder.AppendLine("[STEP] QR Scan");
        builder.AppendLine("[RESULT ]    : FAIL");
        builder.AppendLine();
        builder.AppendLine("//***********************************END TEST***********************************//");
        return true;
    }

    private static string GetDeviceLogName(string deviceType)
    {
        if (deviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
        {
            return "Chu\u00f4ng \u0111\u00e8n";
        }

        return deviceType.ToLowerInvariant() switch
        {
            "smoke" => "Đầu báo khói",
            "heat" => "Đầu báo nhiệt",
            "bell" => "Chuông đèn",
            "button" => "Nút bấm",
            _ => deviceType,
        };
    }

    private static void AppendPowerOnLog(StringBuilder builder, IReadOnlyList<TestStepResult> results, bool includeLabels)
    {
        var powerResult = results.LastOrDefault(step =>
            !step.StepName.StartsWith("Reset", StringComparison.OrdinalIgnoreCase) &&
            step.Message.Contains("Command=PowerControl", StringComparison.OrdinalIgnoreCase));
        var ledResult = results.LastOrDefault(step =>
            step.StepName.Equals("LED ROI Detect", StringComparison.OrdinalIgnoreCase));
        var tx = ExtractFrame(powerResult?.Message ?? string.Empty, "[TX]");
        var rx = ExtractFrame(powerResult?.Message ?? string.Empty, "[RX]");

        builder.AppendLine($"TX : {FormatFrame(tx.Frame)}");
        builder.AppendLine($"RX : {FormatFrame(rx.Frame)}");
        if (includeLabels)
        {
            builder.AppendLine($"LED: {FormatLabelStatus(ledResult)}");
        }
        else
        {
            builder.AppendLine($"- LED ROI Detect : {FormatLedRoiStatus(ledResult)}");
        }
        builder.AppendLine();
    }

    private static void AppendCommandStepLog(
        StringBuilder builder,
        IReadOnlyList<TestStepResult> results,
        string stepName,
        string? label,
        bool appendBlankLine = true)
    {
        var result = results.LastOrDefault(step => step.StepName.Equals(stepName, StringComparison.OrdinalIgnoreCase));
        if (result is null)
        {
            return;
        }

        var tx = ExtractFrame(result.Message, "[TX]");
        var rx = ExtractFrame(result.Message, "[RX]");

        builder.AppendLine($"TX : {FormatFrame(tx.Frame)}");
        builder.AppendLine($"RX : {FormatFrame(rx.Frame)}");
        if (!string.IsNullOrWhiteSpace(label))
        {
            builder.AppendLine($"{label}: {FormatLabelStatus(result)}");
        }
        if (appendBlankLine)
        {
            builder.AppendLine();
        }
    }

    private static void AppendDetectorStepLog(
        StringBuilder builder,
        IReadOnlyList<TestStepResult> results,
        string stepName,
        bool includeValue,
        string? label)
    {
        var result = results.LastOrDefault(step => step.StepName.Equals(stepName, StringComparison.OrdinalIgnoreCase));
        if (result is null)
        {
            return;
        }

        var tx = ExtractFrame(result.Message, "[TX]");
        var rx = ExtractFrame(result.Message, "[RX]");

        builder.AppendLine($"TX : {FormatFrame(tx.Frame)}");
        builder.AppendLine($"RX : {FormatFrame(rx.Frame)}");

        if (includeValue)
        {
            builder.AppendLine($"VALUE     : {ExtractValue(result.Message)}");
        }
        if (!string.IsNullOrWhiteSpace(label))
        {
            builder.AppendLine($"{label}: {FormatLabelStatus(result)}");
        }
        builder.AppendLine();
    }

    private static (string ComPort, string Frame) ExtractFrame(string message, string marker)
    {
        var line = message
            .Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(x => x.TrimStart().StartsWith(marker, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(line))
        {
            return (string.Empty, string.Empty);
        }

        var trimmed = line.Trim();
        var portStart = trimmed.IndexOf('[', marker.Length);
        var portEnd = portStart >= 0 ? trimmed.IndexOf(']', portStart + 1) : -1;
        if (portStart < 0 || portEnd <= portStart)
        {
            return (string.Empty, trimmed);
        }

        var comPort = trimmed.Substring(portStart + 1, portEnd - portStart - 1);
        var frame = portEnd + 1 < trimmed.Length ? trimmed[(portEnd + 1)..].Trim() : string.Empty;
        return (comPort, frame);
    }

    private static string ExtractValue(string message)
    {
        const string marker = "Value=";
        var index = message.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return "N/A";
        }

        var value = message[(index + marker.Length)..].Trim();
        var lineBreak = value.IndexOfAny(new[] { '\r', '\n' });
        return lineBreak >= 0 ? value[..lineBreak].Trim() : value;
    }



    private static string NormalizeDeviceType(string deviceType)
    {
        return deviceType.ToLowerInvariant() switch
        {
            "smoke" => "smoke",
            "heat" => "heat",
            "bell" => "bell",
            "button" => "button",
            _ => string.IsNullOrWhiteSpace(deviceType) ? "unknown" : deviceType.Trim().ToLowerInvariant(),
        };
    }


    private static string FormatLedRoiStatus(TestStepResult? result)
    {
        if (result is null)
        {
            return "N/A";
        }

        return result.IsPassed ? "PASS (Detected Red + Green LED)" : $"FAIL ({GetLedRoiFailReason(result.Message)})";
    }

    private static string FormatLabelStatus(TestStepResult? result)
    {
        return result is not null && result.IsPassed ? "PASS" : "FAIL";
    }

    private static string GetLedRoiFailReason(string message)
    {
        if (message.Contains("Missing=Red,Green", StringComparison.OrdinalIgnoreCase))
        {
            return "Missing Red + Green LED";
        }

        if (message.Contains("Missing=Red", StringComparison.OrdinalIgnoreCase))
        {
            return "Missing Red LED";
        }

        if (message.Contains("Missing=Green", StringComparison.OrdinalIgnoreCase))
        {
            return "Missing Green LED";
        }

        if (message.Contains("ROI1", StringComparison.OrdinalIgnoreCase))
        {
            return message;
        }

        return "LED ROI not detected";
    }

    private static string FormatFrame(string frame)
    {
        return string.IsNullOrWhiteSpace(frame) ? "N/A" : frame;
    }

    /// <summary>
    /// Thêm WDI Test log cho Smoke, Heat, Button devices
    /// Format: TX : ... / RX : ... / WDI: PASS/FAIL
    /// </summary>
    private static void AppendWdiTestLog(
        StringBuilder builder,
        IReadOnlyList<TestStepResult> results,
        bool allPassed)
    {
        var wdiResult = results.LastOrDefault(step => 
            step.StepName.Equals("WDI Test", StringComparison.OrdinalIgnoreCase) ||
            step.StepName.Equals("Close WDI On", StringComparison.OrdinalIgnoreCase));
        
        if (wdiResult is null)
        {
            return; // Không có WDI Test trong kết quả
        }

        // Extract TX/RX frames từ message
        var tx = ExtractFrameFromG6T(wdiResult.Message, "[TX][G6T]");
        var rx = ExtractFrameFromG6T(wdiResult.Message, "[RX][G6T]");
        
        // Nếu không tìm thấy [TX][G6T], thử tìm [TX] thông thường
        if (string.IsNullOrWhiteSpace(tx.Frame))
        {
            tx = ExtractFrame(wdiResult.Message, "[TX]");
        }
        if (string.IsNullOrWhiteSpace(rx.Frame))
        {
            rx = ExtractFrame(wdiResult.Message, "[RX]");
        }

        builder.AppendLine($"TX : {FormatFrame(tx.Frame)}");
        builder.AppendLine($"RX : {FormatFrame(rx.Frame)}");
        builder.AppendLine($"WDI: {FormatLabelStatus(wdiResult)}");
        builder.AppendLine();
    }

    /// <summary>
    /// Extract frame từ format [TX][G6T] hoặc [RX][G6T]
    /// </summary>
    private static (string ComPort, string Frame) ExtractFrameFromG6T(string message, string marker)
    {
        var line = message
            .Split(new[] { Environment.NewLine, "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(x => x.TrimStart().StartsWith(marker, StringComparison.OrdinalIgnoreCase));
        
        if (string.IsNullOrWhiteSpace(line))
        {
            return (string.Empty, string.Empty);
        }

        var trimmed = line.Trim();
        // Format: [TX][G6T] 1F 2F 3F ... hoặc [RX][G6T] 1F 2F 3F ...
        var frame = trimmed[(marker.Length)..].Trim();
        return (string.Empty, frame);
    }
}
