using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FCT.G6T.Application.Services;

/// <summary>
/// Main orchestrator for RFP (Renesas Flash Programmer) flash automation.
/// Coordinates RFP window automation and LED detection.
/// </summary>
public class RfpFlashAutomationService : IRfpFlashAutomationService
{
    private readonly IRfpWindowAutomation _rfpAutomation;
    private readonly IRfpFlashLedDetectionService _ledDetection;
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly IG6TAdapter _g6tAdapter;
    private readonly TestOrchestrator _testOrchestrator;
    private readonly RfpAutomationConfig _config;
    private readonly ILogger<RfpFlashAutomationService> _logger;

    public RfpFlashAutomationService(
        IRfpWindowAutomation rfpAutomation,
        IRfpFlashLedDetectionService ledDetection,
        ICameraPreviewAppService cameraPreview,
        IG6TAdapter g6tAdapter,
        TestOrchestrator testOrchestrator,
        IOptions<RfpAutomationConfig> config,
        ILogger<RfpFlashAutomationService> logger)
    {
        _rfpAutomation = rfpAutomation;
        _ledDetection = ledDetection;
        _cameraPreview = cameraPreview;
        _g6tAdapter = g6tAdapter;
        _testOrchestrator = testOrchestrator;
        _config = config.Value;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<FirmwareFlashResult> FlashAndVerifyAsync(
        string deviceType,
        string g6tComPort,
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var startTime = DateTime.Now;
        var deviceTypeLower = deviceType.ToLowerInvariant();
        IntPtr rfpWindowHandle = IntPtr.Zero;

        try
        {
            _logger.LogInformation("Starting RFP flash automation for device: {DeviceType}", deviceType);
            progress?.Report($"[RFP-FLASH] Bắt đầu nạp code RFP cho {deviceType}...");

            // Validate device type
            if (deviceTypeLower is not ("button" or "smoke" or "heat"))
            {
                var errorMsg = $"Device type '{deviceType}' is not supported for RFP flash. Supported: button, smoke, heat.";
                _logger.LogError(errorMsg);
                return FirmwareFlashResult.Failure(
                    deviceType,
                    errorMsg,
                    startTime,
                    DateTime.Now);
            }

            // Validate G6T COM port
            if (string.IsNullOrWhiteSpace(g6tComPort))
            {
                var errorMsg = "G6T COM port is required for RFP flash.";
                _logger.LogError(errorMsg);
                return FirmwareFlashResult.Failure(
                    deviceType,
                    errorMsg,
                    startTime,
                    DateTime.Now);
            }

            // Ensure camera is running
            if (!_cameraPreview.IsRunning)
            {
                _logger.LogWarning("Camera preview is not running. Starting camera...");
                progress?.Report("[RFP-FLASH] Camera chưa chạy, đang khởi động...");
                _cameraPreview.StartPreview();
                await Task.Delay(500, ct).ConfigureAwait(false); // Give camera time to start
            }

            // Connect G6T if not connected
            if (!_g6tAdapter.IsConnected)
            {
                progress?.Report($"[RFP-FLASH] Kết nối G6T COM: {g6tComPort}");
                await _g6tAdapter.ConnectAsync(g6tComPort, 115200, ct).ConfigureAwait(false);
            }

            // ========================================
            // Step 0: Power ON G6T
            // ========================================
            progress?.Report("[RFP-FLASH] Bước 0: Cấp nguồn G6T...");
            var powerOnSuccess = await PowerOnG6TAsync(progress, ct).ConfigureAwait(false);
            if (!powerOnSuccess)
            {
                // Warning only - continue anyway as device might already be powered
                _logger.LogWarning("Power ON G6T failed or timed out, but continuing with RFP flash...");
                progress?.Report("[RFP-FLASH][WARN] Cấp nguồn G6T thất bại, nhưng tiếp tục nạp code...");
            }

            // ========================================
            // Step 1: Open RFP with .rpj file (if not already open)
            // ========================================
            var rpjFilePath = _config.GetRpjFilePathForDevice(deviceType);
            if (!string.IsNullOrWhiteSpace(rpjFilePath))
            {
                progress?.Report($"[RFP-FLASH] Bước 1a: Kiểm tra RFP...");
                var existingWindow = await _rfpAutomation.FindRfpWindowAsync(_config.RfpProcessName, ct).ConfigureAwait(false);
                
                if (existingWindow == IntPtr.Zero)
                {
                    // RFP chưa mở, mở file .rpj
                    progress?.Report($"[RFP-FLASH] Bước 1b: Mở file RFP: {Path.GetFileName(rpjFilePath)}");
                    var openSuccess = await _rfpAutomation.OpenRfpWithFileAsync(rpjFilePath, _config.DelayAfterOpenRpj, ct).ConfigureAwait(false);
                    
                    if (!openSuccess)
                    {
                        var errorMsg = $"Không thể mở file RFP: {rpjFilePath}";
                        _logger.LogError(errorMsg);
                        progress?.Report($"[RFP-FLASH][FAIL] {errorMsg}");
                        
                        // Power OFF before returning
                        progress?.Report("[RFP-FLASH] Tắt nguồn G6T do lỗi mở file...");
                        await PowerOffG6TAsync(progress, ct).ConfigureAwait(false);
                        
                        return FirmwareFlashResult.Failure(
                            deviceType,
                            errorMsg,
                            startTime,
                            DateTime.Now);
                    }
                }
                else
                {
                    progress?.Report("[RFP-FLASH] RFP đã mở sẵn, sử dụng window hiện tại.");
                }
            }

            // ========================================
            // Step 2: Find RFP window
            // ========================================
            progress?.Report("[RFP-FLASH] Bước 2: Đang tìm Renesas Flash Programmer...");
            var windowHandle = await FindRfpWindowWithRetryAsync(progress, ct).ConfigureAwait(false);

            if (windowHandle == IntPtr.Zero)
            {
                var errorMsg = "Renesas Flash Programmer chưa chạy. Vui lòng mở RFP trước khi test.";
                _logger.LogError(errorMsg);
                progress?.Report($"[RFP-FLASH][FAIL] {errorMsg}");
                
                // Power OFF before returning
                progress?.Report("[RFP-FLASH] Tắt nguồn G6T do không tìm thấy RFP...");
                await PowerOffG6TAsync(progress, ct).ConfigureAwait(false);
                
                return FirmwareFlashResult.Failure(
                    deviceType,
                    errorMsg,
                    startTime,
                    DateTime.Now);
            }

            progress?.Report("[RFP-FLASH] Đã tìm thấy RFP, đang bấm Start...");

            // Lưu handle để finally có thể đóng RFP trong mọi trường hợp
            rfpWindowHandle = windowHandle;

            // ========================================
            // Found RFP window → start the overall flash timeout budget (FlashTimeout).
            // It covers: Click Start + post-Start delay + LED detection.
            // ========================================
            using var flashTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            flashTimeoutCts.CancelAfter(_config.FlashTimeout);
            progress?.Report($"[RFP-FLASH] Bắt đầu đếm Flash timeout: {_config.FlashTimeout.TotalSeconds:0.#}s");

            // ========================================
            // Step 3: Click Start button in RFP
            // ========================================
            var clickSuccess = await _rfpAutomation.ClickStartButtonAsync(
                windowHandle,
                _config.TabCountToStartButton,
                _config.DelayBetweenKeyPress,
                _config.DelayAfterFocus,
                flashTimeoutCts.Token).ConfigureAwait(false);

            if (!clickSuccess)
            {
                var errorMsg = "Không thể bấm nút Start trong RFP.";
                _logger.LogError(errorMsg);
                progress?.Report($"[RFP-FLASH][FAIL] {errorMsg}");
                
                // Power OFF before returning
                progress?.Report("[RFP-FLASH] Tắt nguồn G6T do lỗi bấm Start...");
                await PowerOffG6TAsync(progress, ct).ConfigureAwait(false);
                
                return FirmwareFlashResult.Failure(
                    deviceType,
                    errorMsg,
                    startTime,
                    DateTime.Now);
            }

            progress?.Report($"[RFP-FLASH] Bước 3: Đã bấm Start, đang chờ nạp code... (flash timeout còn lại {_config.FlashTimeout.TotalSeconds:0.#}s)");

            // ========================================
            // Step 3b: Wait extra time for Smoke/Heat firmware to boot before LED detect.
            // This delay also runs under flashTimeoutCts so it shares the FlashTimeout budget.
            // Button device does not need this extra delay.
            // ========================================
            if (deviceTypeLower is "smoke" or "heat" && _config.SmokeHeatLedDetectDelay > TimeSpan.Zero)
            {
                progress?.Report($"[RFP-FLASH] Chờ {_config.SmokeHeatLedDetectDelay.TotalSeconds:0.#}s sau khi bấm Start trước khi detect LED ({deviceType})...");
                await Task.Delay(_config.SmokeHeatLedDetectDelay, flashTimeoutCts.Token).ConfigureAwait(false);
            }

            // ========================================
            // Step 4: Wait for flash to complete and detect LED.
            // LedDetectTimeout caps detection time, FlashTimeout caps the whole budget.
            // ========================================
            progress?.Report($"[RFP-FLASH] Bắt đầu detect LED (timeout {_config.LedDetectTimeout.TotalSeconds:0.#}s)...");
            using var ledTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(flashTimeoutCts.Token);
            ledTimeoutCts.CancelAfter(_config.LedDetectTimeout);

            var ledResult = await _ledDetection.DetectFlashLedAsync(
                deviceType,
                roi1,
                buttonRois,
                _config.LedDetectTimeout,
                _config.LedDetectPollInterval,
                progress,
                ledTimeoutCts.Token).ConfigureAwait(false);

            var endTime = DateTime.Now;

            // ========================================
            // Step 5: Return result (NO Power OFF - keep power for next tests)
            // ========================================
            if (ledResult.IsPassed)
            {
                _logger.LogInformation("RFP flash completed successfully for {DeviceType}", deviceType);
                progress?.Report($"[RFP-FLASH][PASS] Nạp code RFP thành công! LED test PASS. (thời gian: {(endTime - startTime).TotalSeconds:0.#}s)");
                progress?.Report("[RFP-FLASH] Giữ nguồn G6T để tiếp tục test flow...");

                return FirmwareFlashResult.Success(
                    deviceType,
                    startTime,
                    endTime,
                    ledDetected: true,
                    details: ledResult.Message);
            }
            else
            {
                var errorMsg = $"LED không được detect sau khi nạp code. {ledResult.Message}";
                _logger.LogWarning("RFP flash failed for {DeviceType}: {Error}", deviceType, errorMsg);
                progress?.Report($"[RFP-FLASH][FAIL] {errorMsg}");

                // Power OFF on failure
                progress?.Report("[RFP-FLASH] Tắt nguồn G6T do nạp code thất bại...");
                await PowerOffG6TAsync(progress, ct).ConfigureAwait(false);

                return FirmwareFlashResult.Failure(
                    deviceType,
                    errorMsg,
                    startTime,
                    endTime,
                    details: ledResult.Message);
            }
        }
        catch (OperationCanceledException)
        {
            var errorMsg = ct.IsCancellationRequested ? "User cancelled" : "Timeout";
            _logger.LogWarning("RFP flash cancelled for {DeviceType}: {Reason}", deviceType, errorMsg);
            progress?.Report($"[RFP-FLASH][FAIL] {errorMsg}");

            try
            {
                progress?.Report("[RFP-FLASH] Tắt nguồn G6T do bị hủy...");
                await PowerOffG6TAsync(progress, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to power off G6T after cancellation");
            }

            return FirmwareFlashResult.Failure(
                deviceType,
                errorMsg,
                startTime,
                DateTime.Now);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during RFP flash for {DeviceType}", deviceType);
            progress?.Report($"[RFP-FLASH][FAIL] Lỗi: {ex.Message}");

            try
            {
                progress?.Report("[RFP-FLASH] Tắt nguồn G6T do lỗi...");
                await PowerOffG6TAsync(progress, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception powerOffEx)
            {
                _logger.LogError(powerOffEx, "Failed to power off G6T after exception");
            }

            return FirmwareFlashResult.Failure(
                deviceType,
                ex.Message,
                startTime,
                DateTime.Now);
        }
        finally
        {
            // Đóng RFP trong mọi trường hợp: PASS, FAIL, Timeout, Exception
            if (rfpWindowHandle != IntPtr.Zero)
            {
                try
                {
                    progress?.Report("[RFP-FLASH] Đóng RFP...");
                    await _rfpAutomation.CloseRfpAsync(rfpWindowHandle, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception closeEx)
                {
                    _logger.LogError(closeEx, "Failed to close RFP window");
                }
            }
        }
    }

    private async Task<IntPtr> FindRfpWindowWithRetryAsync(IProgress<string>? progress, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= _config.RetryAttempts; attempt++)
        {
            if (ct.IsCancellationRequested)
            {
                return IntPtr.Zero;
            }

            var windowHandle = await _rfpAutomation.FindRfpWindowAsync(_config.RfpProcessName, ct).ConfigureAwait(false);

            if (windowHandle != IntPtr.Zero)
            {
                return windowHandle;
            }

            if (attempt < _config.RetryAttempts)
            {
                _logger.LogWarning("RFP window not found, retrying... (attempt {Attempt}/{MaxAttempts})", attempt, _config.RetryAttempts);
                progress?.Report($"[RFP-FLASH] Chưa tìm thấy RFP, thử lại... ({attempt}/{_config.RetryAttempts})");
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Powers ON the G6T device.
    /// </summary>
    private async Task<bool> PowerOnG6TAsync(IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            if (!_g6tAdapter.IsConnected)
            {
                _logger.LogWarning("G6T is not connected. Cannot power on.");
                progress?.Report("[RFP-FLASH][WARN] G6T chưa kết nối, bỏ qua cấp nguồn.");
                return true; // Continue anyway, maybe G6T will be connected later
            }

            _logger.LogInformation("Powering ON G6T...");
            progress?.Report("[RFP-FLASH] Đang cấp nguồn G6T...");

            var powerOnResponse = await _testOrchestrator.PowerOnAsync(ct).ConfigureAwait(false);

            if (powerOnResponse.IsSuccess)
            {
                _logger.LogInformation("G6T powered ON successfully.");
                progress?.Report("[RFP-FLASH] Đã cấp nguồn G6T thành công.");
                return true;
            }
            else
            {
                _logger.LogWarning("Failed to power ON G6T: {Status}", powerOnResponse.Status);
                progress?.Report($"[RFP-FLASH][WARN] Cấp nguồn G6T thất bại: {powerOnResponse.Status}");
                return false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while powering ON G6T");
            progress?.Report($"[RFP-FLASH][ERROR] Lỗi khi cấp nguồn G6T: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Powers OFF the G6T device.
    /// </summary>
    private async Task PowerOffG6TAsync(IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            if (!_g6tAdapter.IsConnected)
            {
                _logger.LogWarning("G6T is not connected. Cannot power off.");
                progress?.Report("[RFP-FLASH][WARN] G6T chưa kết nối, bỏ qua tắt nguồn.");
                return;
            }

            _logger.LogInformation("Powering OFF G6T...");
            progress?.Report("[RFP-FLASH] Đang tắt nguồn G6T...");

            var powerOffResponse = await _testOrchestrator.PowerOffAsync(ct).ConfigureAwait(false);

            if (powerOffResponse.IsSuccess)
            {
                _logger.LogInformation("G6T powered OFF successfully.");
                progress?.Report("[RFP-FLASH] Đã tắt nguồn G6T thành công.");
            }
            else
            {
                _logger.LogWarning("Failed to power OFF G6T: {Status}", powerOffResponse.Status);
                progress?.Report($"[RFP-FLASH][WARN] Tắt nguồn G6T thất bại: {powerOffResponse.Status}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while powering OFF G6T");
            progress?.Report($"[RFP-FLASH][ERROR] Lỗi khi tắt nguồn G6T: {ex.Message}");
        }
    }
}
