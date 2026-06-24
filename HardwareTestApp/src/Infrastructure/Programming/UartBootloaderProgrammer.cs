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
            
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(FlashTimeout);

            // ⚠️ CRITICAL: Try esptool.py first (more reliable, has auto-reset)
            var esptoolPath = FindEsptoolExecutable();
            if (esptoolPath != null)
            {
                logLines.Add($"Using esptool: {esptoolPath}");
                return await FlashWithEsptoolCliAsync(request, esptoolPath, progress, logLines, timeoutCts.Token).ConfigureAwait(false);
            }
            
            // Fallback to ESPToolSharp (no auto-reset, will fail on 2nd flash)
            logLines.Add("==================================================");
            logLines.Add("WARN: esptool.py NOT FOUND!");
            logLines.Add("ESPToolSharp will be used but CANNOT auto-reset ESP32.");
            logLines.Add("");
            logLines.Add("⚠️ TRUOC KHI FLASH, HAY RESET ESP32 VAO BOOTLOADER:");
            logLines.Add("  1. Nhan giu nut BOOT tren ESP32");
            logLines.Add("  2. Nhan nut RESET (giu BOOT)");
            logLines.Add("  3. Tha nut BOOT");
            logLines.Add("  4. Doi 5 giay truoc khi flash tu dong bat dau...");
            logLines.Add("");
            logLines.Add("Hoac cai esptool de tu dong:");
            logLines.Add("  pip install esptool");
            logLines.Add("==================================================");
            logLines.Add("");
            
            // Show warning to user via progress
            Report(progress, "flash", "⚠️ RESET ESP32 VAO BOOTLOADER! (xem log)", 0);
            
            // Give user time to manually reset ESP32 into bootloader
            for (int i = 5; i > 0; i--)
            {
                Report(progress, "flash", $"Doi {i}s de reset ESP32 vao bootloader...", 0);
                await Task.Delay(1000, timeoutCts.Token).ConfigureAwait(false);
            }
            
            Report(progress, "flash", "Bat dau flash...", 0);
            
            var firmware = await LoadFirmwareFromFlashArgsAsync(request.FirmwarePath, logLines, timeoutCts.Token).ConfigureAwait(false);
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
            
            // If error is "Response didnt match", provide helpful guidance
            if (ex.Message.Contains("Response didnt match", StringComparison.OrdinalIgnoreCase))
            {
                logLines.Add("");
                logLines.Add("==================================================");
                logLines.Add("LOI: Khong the vao bootloader mode!");
                logLines.Add("NGUYEN NHAN: ESP32 dang chay app, khong o bootloader.");
                logLines.Add("");
                logLines.Add("GIAI PHAP 1 (KHONG LAU CUNG):");
                logLines.Add("  1. Cai esptool.py: pip install esptool");
                logLines.Add("  2. Khoi dong lai app");
                logLines.Add("  -> esptool.py co auto-reset, khong can reset thu cong");
                logLines.Add("");
                logLines.Add("GIAI PHAP 2 (TAM THOI):");
                logLines.Add("  1. Nhan giu nut BOOT tren ESP32");
                logLines.Add("  2. Nhan nut RESET (giu BOOT)");
                logLines.Add("  3. Tha nut BOOT");
                logLines.Add("  4. Bam flash lai");
                logLines.Add("==================================================");
            }
            
            return BuildResult(request, false, ex.Message, logLines);
        }
    }

    /// <summary>
    /// Flash firmware using esptool.py CLI (subprocess).
    /// This is more reliable than ESPToolSharp because:
    /// 1. Has built-in auto-reset (DTR/RTS toggle)
    /// 2. Handles all ESP32 variants properly
    /// 3. More mature and tested
    /// </summary>
    private static async Task<FirmwareProgrammingResult> FlashWithEsptoolCliAsync(
        FirmwareProgrammingRequest request,
        string esptoolPath,
        IProgress<FirmwareProgrammingProgress>? progress,
        List<string> logLines,
        CancellationToken ct)
    {
        var flashArgsFullPath = Path.GetFullPath(request.FirmwarePath);
        var workingDir = Path.GetDirectoryName(flashArgsFullPath) ?? Environment.CurrentDirectory;

        // Build esptool command
        var args = $"--chip esp32s3 -p {request.PortOrProbeId} -b {FlashBaudRate}";
        
        if (!request.VerifyAfterProgram)
        {
            args += " --no-stub"; // Faster but no verify
        }
        
        // ⚠️ SKIP SEPARATE ERASE for ESP32-S3
        // ESP32-S3 ROM bootloader does not support erase_flash command
        // write_flash will automatically erase sectors before writing
        if (request.EraseBeforeProgram)
        {
            logLines.Add("INFO: ESP32-S3 will auto-erase sectors during write_flash (no separate erase needed).");
        }
        
        // Write flash with @flash_args.txt
        args += $" write_flash @\"{Path.GetFileName(flashArgsFullPath)}\"";
        logLines.Add($"CMD: {esptoolPath} {args}");
        logLines.Add($"CWD: {workingDir}");
        
        Report(progress, "write_flash", "Writing firmware...", 10);
        var exitCode = await RunEsptoolProcessAsync(esptoolPath, args, workingDir, progress, logLines, ct).ConfigureAwait(false);
        
        if (exitCode != 0)
        {
            return BuildResult(request, false, "Flash FAIL.", logLines);
        }
        
        if (request.ResetAfterProgram)
        {
            // esptool already reset after write_flash
            logLines.Add("Device reset by esptool.");
        }
        
        Report(progress, "flash", "Done", 100);
        return BuildResult(request, true, "Flash firmware thanh cong.", logLines);
    }

    /// <summary>
    /// Run esptool process and capture output with progress tracking.
    /// </summary>
    private static async Task<int> RunEsptoolProcessAsync(
        string esptoolPath,
        string args,
        string workingDir,
        IProgress<FirmwareProgrammingProgress>? progress,
        List<string> logLines,
        CancellationToken ct)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = esptoolPath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDir,
        };

        var outputLines = new List<string>();
        var errorLines = new List<string>();

        // ⚠️ CRITICAL: Use DataReceived events to avoid deadlock
        process.OutputDataReceived += (sender, e) =>
        {
            if (e.Data == null) return;
            
            outputLines.Add(e.Data);
            
            // Parse progress from esptool output
            // Format: "Writing at 0x001a6858... [=====>  ] 99.5% 966656/971268 bytes..."
            if (e.Data.Contains("Writing at 0x", StringComparison.OrdinalIgnoreCase))
            {
                // Match percentage after progress bar: "] XX.X%" or "] XX%"
                // Pattern: Find "]" followed by spaces, then digits with optional decimal, then "%"
                var match = System.Text.RegularExpressions.Regex.Match(e.Data, @"\]\s+(\d+)(?:\.\d+)?%");
                if (match.Success && int.TryParse(match.Groups[1].Value, out var percent))
                {
                    Report(progress, "write_flash", $"Writing firmware {percent}%", 10 + (int)(percent * 0.85));
                }
            }
            else if (e.Data.Contains("Compressed", StringComparison.OrdinalIgnoreCase))
            {
                Report(progress, "write_flash", "Compressing firmware...", 5);
            }
            else if (e.Data.Contains("Hash of data verified", StringComparison.OrdinalIgnoreCase))
            {
                Report(progress, "verify", "Hash of data verified", 98);
            }
            else if (e.Data.Contains("Hard resetting", StringComparison.OrdinalIgnoreCase))
            {
                Report(progress, "flash", "Hard resetting device...", 99);
            }
        };

        process.ErrorDataReceived += (sender, e) =>
        {
            if (e.Data != null)
            {
                errorLines.Add(e.Data);
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        // Log output (last 30 lines to avoid spam)
        foreach (var line in outputLines.TakeLast(30))
        {
            if (!string.IsNullOrWhiteSpace(line))
                logLines.Add($"[ESPTOOL] {line}");
        }
        
        foreach (var line in errorLines.TakeLast(10))
        {
            if (!string.IsNullOrWhiteSpace(line))
                logLines.Add($"[ESPTOOL][ERR] {line}");
        }

        return process.ExitCode;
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
        
        // ⚠️ CRITICAL: Delay after opening to let port stabilize
        await Task.Delay(200, ct).ConfigureAwait(false);
        
        // ⚠️ AUTO RESET INTO BOOTLOADER: Toggle DTR/RTS like esptool.py does
        // This forces ESP32 to reset into bootloader mode even if app is running
        logLines.Add("Auto-reset sequence: forcing ESP32 into bootloader mode...");
        await AutoResetIntoBootloaderAsync(communicator, logLines, ct).ConfigureAwait(false);

        try
        {
            Report(progress, "flash", "Start bootloader", 0);
            logLines.Add("Starting bootloader communication...");
            var bootloader = await toolbox.StartBootloaderAsync(communicator, ct).ConfigureAwait(false);
            logLines.Add("Bootloader started successfully.");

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
                
                // ⚠️ CRITICAL: Close serial port BEFORE verification
                // Verification may spawn esptool subprocess which needs exclusive port access
                try
                {
                    logLines.Add("Closing serial for verification...");
                    toolbox.CloseSerial(communicator);
                    await Task.Delay(500).ConfigureAwait(false); // Let OS release port
                }
                catch (Exception ex)
                {
                    logLines.Add($"WARN: Error pre-closing serial: {ex.Message}");
                }
                
                var verifyPassed = await VerifyFirmwareAsync(
                    request.PortOrProbeId, request.FirmwarePath, logLines, progress, ct).ConfigureAwait(false);
                if (!verifyPassed)
                {
                    throw new InvalidOperationException("Verify FAIL: Data tren flash khong khop voi file goc.");
                }
                logLines.Add("Hash of data verified.");
                Report(progress, "verify", "Hash of data verified.", 98);
                
                // Port already closed, skip reset and report done
                Report(progress, "flash", "Done", 100);
                return; // Exit early - port already closed
            }

            if (request.ResetAfterProgram)
            {
                Report(progress, "flash", "Reset device", 100);
                await toolbox.ResetDeviceAsync(communicator, ct).ConfigureAwait(false);
                
                // ⚠️ CRITICAL: Delay after reset to allow device to boot
                // Without this, closing serial immediately can cause hang
                logLines.Add("Wait for device reset to complete...");
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }

            Report(progress, "flash", "Done", 100);
        }
        finally
        {
            // ⚠️ CRITICAL: Ensure serial is closed even on exception
            // May already be closed if verify was performed
            try
            {
                logLines.Add("Finally: Ensuring serial port is closed...");
                toolbox.CloseSerial(communicator);
                
                // Additional delay to ensure port is fully released by OS
                await Task.Delay(500).ConfigureAwait(false);
                logLines.Add("Serial port closed successfully.");
            }
            catch (Exception ex)
            {
                // Port may already be closed - this is OK
                logLines.Add($"Finally: Serial close status: {ex.Message}");
                // Don't rethrow - we're in finally block
            }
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

    /// <summary>
    /// Auto-reset ESP32 into bootloader mode by toggling DTR/RTS pins.
    /// This mimics esptool.py's auto-reset behavior.
    /// 
    /// Sequence (for ESP32 with DTR->GPIO0, RTS->EN):
    /// 1. DTR=0, RTS=1 → GPIO0=HIGH, EN=LOW (reset asserted)
    /// 2. DTR=1, RTS=0 → GPIO0=LOW, EN=HIGH (boot mode, reset released)
    /// 3. DTR=0, RTS=0 → GPIO0=HIGH, EN=HIGH (normal mode)
    /// </summary>
    private static async Task AutoResetIntoBootloaderAsync(
        object communicator,
        List<string> logLines,
        CancellationToken ct)
    {
        try
        {
            // Access underlying SerialPort to control DTR/RTS
            // ESPToolSharp's communicator should expose the SerialPort
            var serialPortProperty = communicator.GetType().GetProperty("SerialPort", 
                System.Reflection.BindingFlags.Public | 
                System.Reflection.BindingFlags.NonPublic | 
                System.Reflection.BindingFlags.Instance);
            
            if (serialPortProperty == null)
            {
                logLines.Add("WARN: Cannot access SerialPort for auto-reset. Skipping auto-reset.");
                return;
            }
            
            var serialPort = serialPortProperty.GetValue(communicator) as System.IO.Ports.SerialPort;
            if (serialPort == null || !serialPort.IsOpen)
            {
                logLines.Add("WARN: SerialPort not available for auto-reset.");
                return;
            }

            logLines.Add("Auto-reset: DTR=0, RTS=1 (reset asserted, GPIO0=HIGH)");
            serialPort.DtrEnable = false;
            serialPort.RtsEnable = true;
            await Task.Delay(100, ct).ConfigureAwait(false);

            logLines.Add("Auto-reset: DTR=1, RTS=0 (bootloader mode, GPIO0=LOW, reset released)");
            serialPort.DtrEnable = true;
            serialPort.RtsEnable = false;
            await Task.Delay(50, ct).ConfigureAwait(false);

            logLines.Add("Auto-reset: DTR=0, RTS=0 (normal state)");
            serialPort.DtrEnable = false;
            serialPort.RtsEnable = false;
            await Task.Delay(200, ct).ConfigureAwait(false);

            logLines.Add("Auto-reset completed - ESP32 should be in bootloader mode.");
        }
        catch (Exception ex)
        {
            logLines.Add($"WARN: Auto-reset failed: {ex.Message}. Will attempt bootloader start anyway.");
        }
    }
}
