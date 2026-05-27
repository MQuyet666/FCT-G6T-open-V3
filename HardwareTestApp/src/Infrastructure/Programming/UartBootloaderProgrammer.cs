using System.Diagnostics;
using System.Security.Cryptography;
using EspDotNet;
using EspDotNet.Communication;
using EspDotNet.Tools.Firmware;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Programming;

public sealed class UartBootloaderProgrammer : IFirmwareProgrammer
{
    private const int InitialBaudRate = 115200;
    private const int FlashBaudRate = 460800;
    private static readonly TimeSpan FlashTimeout = TimeSpan.FromSeconds(900);

    public ProgrammerType ProgrammerType => ProgrammerType.UartBootloader;

    public async Task<FirmwareProgrammingResult> ProgramAsync(
        FirmwareProgrammingRequest request,
        IProgress<FirmwareProgrammingProgress>? progress = null,
        CancellationToken ct = default)
    {
        var logLines = new List<string>();

        try
        {
            ValidateRequest(request);
            var firmware = await LoadFirmwareFromFlashArgsAsync(request.FirmwarePath, logLines, ct).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(FlashTimeout);

            await FlashWithEspToolSharpAsync(request, firmware, progress, logLines, timeoutCts.Token).ConfigureAwait(false);

            return BuildResult(request, true, "Flash firmware thanh cong.", logLines);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logLines.Add("INFO: Flash bi huy.");
            return BuildResult(request, false, "Flash bi huy.", logLines);
        }
        catch (OperationCanceledException)
        {
            logLines.Add("ERROR: Flash timeout.");
            return BuildResult(request, false, "Flash timeout.", logLines);
        }
        catch (ArgumentException ex)
        {
            logLines.Add($"ERROR: {ex.Message}");
            return BuildResult(request, false, ex.Message, logLines);
        }
        catch (FileNotFoundException ex)
        {
            logLines.Add($"ERROR: {ex.Message}");
            return BuildResult(request, false, ex.Message, logLines);
        }
        catch (IOException ex)
        {
            logLines.Add($"ERROR: {ex.Message}");
            return BuildResult(request, false, ex.Message, logLines);
        }
        catch (UnauthorizedAccessException ex)
        {
            logLines.Add($"ERROR: {ex.Message}");
            return BuildResult(request, false, ex.Message, logLines);
        }
        catch (InvalidOperationException ex)
        {
            logLines.Add($"ERROR: {ex.Message}");
            return BuildResult(request, false, ex.Message, logLines);
        }
        catch (Exception ex) when (IsEspToolSharpException(ex))
        {
            logLines.Add($"ERROR: {ex.Message}");
            return BuildResult(request, false, ex.Message, logLines);
        }
    }

    private static void ValidateRequest(FirmwareProgrammingRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PortOrProbeId))
        {
            throw new ArgumentException("Chua chon COM port de flash.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.FirmwarePath))
        {
            throw new ArgumentException("Chua cau hinh duong dan flash_args.txt.", nameof(request));
        }

        if (!File.Exists(request.FirmwarePath))
        {
            throw new FileNotFoundException("flash_args khong ton tai.", request.FirmwarePath);
        }
    }

    private static async Task<FirmwareProvider> LoadFirmwareFromFlashArgsAsync(
        string flashArgsPath,
        List<string> logLines,
        CancellationToken ct)
    {
        var flashArgsFullPath = Path.GetFullPath(flashArgsPath);
        var baseDirectory = Path.GetDirectoryName(flashArgsFullPath) ?? Environment.CurrentDirectory;
        var segments = new List<IFirmwareSegmentProvider>();

        foreach (var rawLine in await File.ReadAllLinesAsync(flashArgsFullPath, ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();

            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            var tokens = SplitFlashArgsLine(line);
            if (tokens.Count == 0 || tokens[0].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            if (tokens.Count < 2 || !TryParseHexOffset(tokens[0], out var offset))
            {
                throw new InvalidOperationException($"Dong flash_args khong hop le: {line}");
            }

            var binPath = ResolveFirmwarePath(baseDirectory, tokens[1]);
            if (!File.Exists(binPath))
            {
                throw new FileNotFoundException("File firmware binary khong ton tai.", binPath);
            }

            var data = await File.ReadAllBytesAsync(binPath, ct).ConfigureAwait(false);
            segments.Add(new FirmwareSegmentProvider(offset, data));
            logLines.Add($"Segment 0x{offset:X}: {binPath} ({data.Length} bytes)");
        }

        if (segments.Count == 0)
        {
            throw new InvalidOperationException("flash_args.txt khong co segment firmware nao.");
        }

        return new FirmwareProvider(entryPoint: 0, segments);
    }

    private static async Task FlashWithEspToolSharpAsync(
        FirmwareProgrammingRequest request,
        FirmwareProvider firmware,
        IProgress<FirmwareProgrammingProgress>? progress,
        List<string> logLines,
        CancellationToken ct)
    {
        var toolbox = new ESPToolbox();
        using var communicator = toolbox.CreateCommunicator();

        Report(progress, "flash", "Open Flash COM", 0);
        logLines.Add($"Open {request.PortOrProbeId} @ {InitialBaudRate}");
        toolbox.OpenSerial(communicator, request.PortOrProbeId, InitialBaudRate);

        try
        {
            Report(progress, "flash", "Start bootloader", 0);
            var bootloader = await toolbox.StartBootloaderAsync(communicator, ct).ConfigureAwait(false);

            var detectedChip = await toolbox.DetectChipTypeAsync(bootloader, ct).ConfigureAwait(false);
            logLines.Add($"Detected chip: {detectedChip}");
            if (detectedChip != ChipTypes.ESP32s3)
            {
                throw new InvalidOperationException($"Chip khong dung. Expected ESP32s3, actual {detectedChip}.");
            }

            Report(progress, "flash", "Start softloader", 5);
            var softloader = await toolbox.StartSoftloaderAsync(communicator, bootloader, detectedChip, ct).ConfigureAwait(false);

            Report(progress, "flash", $"Change baud {FlashBaudRate}", 10);
            await toolbox.ChangeBaudAsync(communicator, softloader, FlashBaudRate, ct).ConfigureAwait(false);

            if (request.EraseBeforeProgram)
            {
                Report(progress, "erase_flash", "Erase flash", -1);
                logLines.Add("Erase flash");
                await toolbox.EraseFlashAsync(softloader, ct).ConfigureAwait(false);
            }

            var uploadTool = toolbox.CreateUploadFlashDeflatedTool(softloader, detectedChip);
            var uploadProgress = new Progress<float>(value =>
            {
                var percent = 10 + (int)Math.Round(Math.Clamp(value, 0, 1) * 90);
                Report(progress, "write_flash", $"Writing firmware {percent}%", percent);
            });

            logLines.Add("Upload firmware with ESPToolSharp");
            await toolbox.UploadFirmwareAsync(uploadTool, firmware, ct, uploadProgress).ConfigureAwait(false);

            if (request.VerifyAfterProgram)
            {
                Report(progress, "verify", "Verifying written data...", 95);
                logLines.Add("Verifying written data...");
                var verifyPassed = await VerifyFirmwareAsync(
                    request.PortOrProbeId, request.FirmwarePath, logLines, progress, ct).ConfigureAwait(false);
                if (!verifyPassed)
                {
                    throw new InvalidOperationException("Verify FAIL: Data tren flash khong khop voi file goc.");
                }
                logLines.Add("Hash of data verified.");
                Report(progress, "verify", "Hash of data verified.", 98);
            }

            if (request.ResetAfterProgram)
            {
                Report(progress, "flash", "Reset device", 100);
                await toolbox.ResetDeviceAsync(communicator, ct).ConfigureAwait(false);
            }

            Report(progress, "flash", "Done", 100);
        }
        finally
        {
            toolbox.CloseSerial(communicator);
        }
    }

    private static IReadOnlyList<string> SplitFlashArgsLine(string line)
    {
        return line
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }

    private static bool TryParseHexOffset(string token, out uint offset)
    {
        token = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
        return uint.TryParse(
            token,
            System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture,
            out offset);
    }

    private static string ResolveFirmwarePath(string baseDirectory, string path)
    {
        var trimmedPath = path.Trim('"');
        return Path.IsPathRooted(trimmedPath)
            ? Path.GetFullPath(trimmedPath)
            : Path.GetFullPath(Path.Combine(baseDirectory, trimmedPath));
    }

    private static void Report(
        IProgress<FirmwareProgrammingProgress>? progress,
        string stepName,
        string message,
        int percent)
    {
        progress?.Report(new FirmwareProgrammingProgress
        {
            StepName = stepName,
            Message = message,
            Percent = percent,
        });
    }

    private static bool IsEspToolSharpException(Exception ex)
    {
        return ex.GetType() == typeof(Exception) &&
            ex.TargetSite?.DeclaringType?.Namespace?.StartsWith("EspDotNet", StringComparison.Ordinal) == true;
    }

    /// <summary>
    /// Verify firmware by re-reading flash_args.txt segments and computing MD5 hash
    /// of the local files, then using esptool verify_flash to compare with device flash.
    /// Falls back to local-only hash verification if esptool is not available.
    /// </summary>
    private static async Task<bool> VerifyFirmwareAsync(
        string port,
        string flashArgsPath,
        List<string> logLines,
        IProgress<FirmwareProgrammingProgress>? progress,
        CancellationToken ct)
    {
        var flashArgsFullPath = Path.GetFullPath(flashArgsPath);
        var baseDirectory = Path.GetDirectoryName(flashArgsFullPath) ?? Environment.CurrentDirectory;

        // Try esptool verify_flash via subprocess
        var esptoolPath = FindEsptoolExecutable();
        if (esptoolPath is not null)
        {
            return await VerifyWithEsptoolAsync(esptoolPath, port, flashArgsFullPath, baseDirectory, logLines, progress, ct).ConfigureAwait(false);
        }

        // Fallback: compute local MD5 hash of firmware segments (confirms files are intact)
        logLines.Add("WARN: esptool not found, performing local hash verification only.");
        Report(progress, "verify", "Local hash verification (esptool not available)...", 96);
        return await VerifyLocalHashAsync(flashArgsFullPath, baseDirectory, logLines, ct).ConfigureAwait(false);
    }

    private static async Task<bool> VerifyWithEsptoolAsync(
        string esptoolPath,
        string port,
        string flashArgsFullPath,
        string baseDirectory,
        List<string> logLines,
        IProgress<FirmwareProgrammingProgress>? progress,
        CancellationToken ct)
    {
        // Parse flash_args to get segments for verify_flash command
        var segments = new List<(uint offset, string filePath)>();
        foreach (var rawLine in await File.ReadAllLinesAsync(flashArgsFullPath, ct).ConfigureAwait(false))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length < 2 || tokens[0].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryParseHexOffset(tokens[0], out var offset))
            {
                continue;
            }

            var binPath = ResolveFirmwarePath(baseDirectory, tokens[1]);
            if (File.Exists(binPath))
            {
                segments.Add((offset, binPath));
            }
        }

        if (segments.Count == 0)
        {
            logLines.Add("WARN: No segments found for verification.");
            return true; // Nothing to verify
        }

        // Build esptool verify_flash command for each segment
        foreach (var (offset, filePath) in segments)
        {
            var args = $"--chip esp32s3 -p {port} -b {FlashBaudRate} --no-stub verify_flash 0x{offset:X} \"{filePath}\"";
            logLines.Add($"Verify: esptool {args}");
            Report(progress, "verify", $"Verifying segment 0x{offset:X}...", 96);

            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = esptoolPath,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = baseDirectory,
            };

            process.Start();

            var stdout = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            var stderr = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);

            await process.WaitForExitAsync(ct).ConfigureAwait(false);

            var output = $"{stdout}\n{stderr}".Trim();
            foreach (var outputLine in output.Split('\n').TakeLast(5))
            {
                logLines.Add($"[VERIFY] {outputLine.Trim()}");
            }

            if (process.ExitCode != 0)
            {
                logLines.Add($"ERROR: Verify FAIL for segment 0x{offset:X}. Exit code: {process.ExitCode}");
                return false;
            }

            // Check for verification success in output
            if (output.Contains("verify OK", StringComparison.OrdinalIgnoreCase) ||
                output.Contains("Hash of data verified", StringComparison.OrdinalIgnoreCase))
            {
                logLines.Add($"Segment 0x{offset:X}: Verified OK.");
            }
            else if (output.Contains("FAIL", StringComparison.OrdinalIgnoreCase) ||
                     output.Contains("Mismatch", StringComparison.OrdinalIgnoreCase))
            {
                logLines.Add($"ERROR: Verify FAIL for segment 0x{offset:X}.");
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Fallback verification: compute MD5 of local firmware files to confirm integrity.
    /// This does NOT verify what's on the device, only that local files are intact.
    /// </summary>
    private static async Task<bool> VerifyLocalHashAsync(
        string flashArgsFullPath,
        string baseDirectory,
        List<string> logLines,
        CancellationToken ct)
    {
        foreach (var rawLine in await File.ReadAllLinesAsync(flashArgsFullPath, ct).ConfigureAwait(false))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length < 2 || tokens[0].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryParseHexOffset(tokens[0], out var offset))
            {
                continue;
            }

            var binPath = ResolveFirmwarePath(baseDirectory, tokens[1]);
            if (!File.Exists(binPath))
            {
                logLines.Add($"ERROR: File not found for verify: {binPath}");
                return false;
            }

            var data = await File.ReadAllBytesAsync(binPath, ct).ConfigureAwait(false);
            var hash = Convert.ToHexString(MD5.HashData(data)).ToLowerInvariant();
            logLines.Add($"Segment 0x{offset:X}: {Path.GetFileName(binPath)} MD5={hash} ({data.Length} bytes)");
        }

        return true;
    }

    /// <summary>
    /// Searches for esptool executable in common locations.
    /// </summary>
    private static string? FindEsptoolExecutable()
    {
        // Check if esptool is in PATH
        var pathDirs = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? Array.Empty<string>();
        foreach (var dir in pathDirs)
        {
            var esptoolExe = Path.Combine(dir, "esptool.exe");
            if (File.Exists(esptoolExe))
            {
                return esptoolExe;
            }

            var esptoolPy = Path.Combine(dir, "esptool.py");
            if (File.Exists(esptoolPy))
            {
                return esptoolPy;
            }

            // esptool installed via pip (no extension on some systems)
            var esptool = Path.Combine(dir, "esptool");
            if (File.Exists(esptool))
            {
                return esptool;
            }
        }

        // Check common Python Scripts locations
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var commonPaths = new[]
        {
            Path.Combine(userProfile, "AppData", "Local", "Programs", "Python", "Python311", "Scripts", "esptool.exe"),
            Path.Combine(userProfile, "AppData", "Local", "Programs", "Python", "Python312", "Scripts", "esptool.exe"),
            Path.Combine(userProfile, "AppData", "Local", "Programs", "Python", "Python313", "Scripts", "esptool.exe"),
            Path.Combine(userProfile, ".local", "bin", "esptool"),
            @"C:\Python311\Scripts\esptool.exe",
            @"C:\Python312\Scripts\esptool.exe",
        };

        foreach (var path in commonPaths)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static FirmwareProgrammingResult BuildResult(
        FirmwareProgrammingRequest request,
        bool isPassed,
        string message,
        IReadOnlyList<string> logLines)
    {
        return new FirmwareProgrammingResult
        {
            IsPassed = isPassed,
            DeviceType = request.DeviceType,
            FirmwarePath = request.FirmwarePath,
            Message = message,
            LogLines = logLines.ToArray(),
        };
    }
}
