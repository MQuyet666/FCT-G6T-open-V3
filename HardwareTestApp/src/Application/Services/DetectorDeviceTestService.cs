using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Exceptions;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FCT.G6T.Application.Services;

public abstract class DetectorDeviceTestService : IDetectorDeviceTestService
{
    private readonly int _g6tBaudRate;
    private readonly int _detectorBaudRate;
    private readonly TimeSpan _ackTimeout;
    private readonly TimeSpan _detectorAckTimeout;
    private readonly TimeSpan _ledDetectTimeout;
    private readonly TimeSpan _buttonTestTimeout;
    private readonly TimeSpan _ledDetectPollDelay;

    private readonly TestOrchestrator _testOrchestrator;
    private readonly IG6TAdapter _g6tAdapter;
    protected readonly IDetectorAdapter _detectorAdapter;
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly ILedDetectionService _ledDetectionService;
    private readonly ILogger _logger;
    private readonly ITestLogService? _testLogService;

    protected DetectorDeviceTestService(
        TestOrchestrator testOrchestrator,
        IG6TAdapter g6tAdapter,
        IDetectorAdapter detectorAdapter,
        ICameraPreviewAppService cameraPreview,
        ILedDetectionService ledDetectionService,
        ILogger logger,
        int g6tBaudRate,
        int detectorBaudRate,
        TimeSpan ackTimeout,
        TimeSpan detectorAckTimeout,
        TimeSpan ledDetectTimeout,
        TimeSpan buttonTestTimeout,
        TimeSpan ledDetectPollDelay,
        ITestLogService? testLogService = null)
    {
        _testOrchestrator = testOrchestrator;
        _g6tAdapter = g6tAdapter;
        _detectorAdapter = detectorAdapter;
        _cameraPreview = cameraPreview;
        _ledDetectionService = ledDetectionService;
        _logger = logger;
        _g6tBaudRate = g6tBaudRate;
        _detectorBaudRate = detectorBaudRate;
        _ackTimeout = ackTimeout;
        _detectorAckTimeout = detectorAckTimeout;
        _ledDetectTimeout = ledDetectTimeout;
        _buttonTestTimeout = buttonTestTimeout;
        _ledDetectPollDelay = ledDetectPollDelay;
        _testLogService = testLogService;
    }

    protected abstract string DeviceType { get; }

    public bool IsConnected => _g6tAdapter.IsConnected;
    public bool IsDetectorConnected => _detectorAdapter.IsConnected;

    public Task ConnectAsync(string g6tComPort, CancellationToken ct = default)
    {
        if (_detectorAdapter.IsConnected && string.Equals(_detectorAdapter.ConnectedComPort, g6tComPort, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"G6T COM trùng với DT COM ({g6tComPort}). Hãy chọn cổng khác.");
        }

        return _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct);
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        return _g6tAdapter.DisconnectAsync(ct);
    }

    public Task ConnectDetectorAsync(string detectorComPort, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chưa chọn DT COM.", nameof(detectorComPort));
        }

        if (_g6tAdapter.IsConnected && string.Equals(_g6tAdapter.ConnectedComPort, detectorComPort, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"DT COM trùng với G6T COM ({detectorComPort}). Hãy chọn cổng khác.");
        }

        return _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct);
    }

    public Task DisconnectDetectorAsync(CancellationToken ct = default)
    {
        return _detectorAdapter.DisconnectAsync(ct);
    }

    public async Task<IReadOnlyList<TestStepResult>> RunStartSequenceAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        string? qrValue = null)
    {
        if (string.IsNullOrWhiteSpace(g6tComPort))
        {
            throw new ArgumentException("Chưa chọn G6T COM.", nameof(g6tComPort));
        }

        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chưa chọn DT COM.", nameof(detectorComPort));
        }

        if (string.Equals(g6tComPort, detectorComPort, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"G6T COM trùng với DT COM ({g6tComPort}). Hãy chọn cổng khác.");
        }
        
        // Bắt đầu test session và ghi log vào file
        _testLogService?.StartTestSession(deviceType, qrValue ?? "");

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[STEP] Kết nối G6T COM: {g6tComPort}");
        }

        if (!_cameraPreview.IsRunning)
        {
            _cameraPreview.StartPreview();
            progress?.Report("[STEP] Bật camera preview để detect ROI1");
        }

        var results = new List<TestStepResult>();

        try
        {
            // Step 1: Power ON and LED detect run together. LED Test requires both G6T ACK and PC LED detection.
        progress?.Report("[STEP] Cấp nguồn: gửi frame tới G6T, chờ ACK 3s");
        progress?.Report("[STEP] LED ROI Detect: cho Do ON / Xanh OFF, sau do Do OFF / Xanh ON");
        progress?.Report("[ROI1][RESET]");

        var powerResults = new List<TestStepResult>();
        var (powerResult, ledDetectResult) = await RunPowerOnLedTestAsync(roi1, powerResults, progress, ct)
            .ConfigureAwait(false);

        var ledTestPassed = powerResult.IsPassed && ledDetectResult.IsPassed;
        var ledTestMessage = ledTestPassed
            ? "[ACK][PASS] LED Test - ACK G6T PASS, LED ROI PASS"
            : $"[ACK][FAIL] LED Test - ACK G6T={(powerResult.IsPassed ? "PASS" : "FAIL")}, LED ROI={(ledDetectResult.IsPassed ? "PASS" : "FAIL")}";

        if (ledTestPassed)
            progress?.Report("[ROI1][PASS]");
        progress?.Report(ledTestMessage);
        results.Add(new TestStepResult
        {
            StepName = "LED Test",
            IsPassed = ledTestPassed,
            Message = ledTestMessage,
        });
        results.AddRange(powerResults);
        results.Add(ledDetectResult);

        if (!ledTestPassed)
        {
            progress?.Report("[ACK][FAIL] LED Test - dừng flow vì chưa đạt điều kiện.");
            progress?.Report("[STEP] Bỏ qua DT COM: LED Test FAIL.");
            return results;
        }

        // ⚡ OPTIMIZED: Giảm delay từ 1s → 200ms (thiết bị đã ổn định sau LED detect)
        progress?.Report("[STEP] LED Test PASS: cho 200ms de thiet bi on dinh truoc khi chay UART/Calib.");
        await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);

        // UART_On và Calib_Set_ON: gửi tuần tự để tránh xung đột serial port
        progress?.Report("[STEP] UART_On: gửi frame tới G6T, chờ ACK 3s");
        
        var uartOnCmd = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x01 } };
        var uartOnResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "UART On",
            timeout: _ackTimeout,
            commandFunc: token => _g6tAdapter.SendCommandAsync(uartOnCmd, token),
            expectedCommandId: G6TCommandId.RelayOutput,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        // Delay ngắn giữa 2 command để G6T xử lý xong
        await Task.Delay(TimeSpan.FromMilliseconds(100), ct).ConfigureAwait(false);

        progress?.Report("[STEP] Calib_On: gửi frame tới G6T, chờ ACK 3s");
        var calibSetOnResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "Calib Set ON",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetCalibPinAsync(true, token),
            expectedCommandId: G6TCommandId.SetCalibPin,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        if (!uartOnResult.IsPassed)
        {
            progress?.Report("[ACK][FAIL] UART On - không ảnh hưởng tới bước đọc giá trị.");
        }
        if (!calibSetOnResult.IsPassed)
        {
            progress?.Report("[ACK][WARN] Calib Set ON thất bại - tiếp tục chu trình nhưng kiểm tra thiết bị.");
        }

        progress?.Report("[STEP] DT COM: bắt đầu đọc giá trị LoRa, nhiệt và khói.");
        if (!_detectorAdapter.IsConnected)
        {
            try
            {
                await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                progress?.Report($"[STEP] Kết nối DT COM: {detectorComPort}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or HardwareException or UnauthorizedAccessException or IOException)
            {
                var message = $"[ACK][FAIL] DT COM - Khong mo duoc {detectorComPort}: {ex.Message}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "DT COM",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }
        }
        else
        {
            progress?.Report($"[STEP] DT COM đã kết nối: {_detectorAdapter.ConnectedComPort}");
        }

        // ⚡ OPTIMIZED: Giảm delay từ 1s → 300ms (DT COM đã kết nối)
        progress?.Report("[STEP] Write_seri: cho 300ms truoc khi ghi serial mac dinh vao thiet bi.");
        await Task.Delay(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);

        progress?.Report("[STEP] Write_seri: ghi serial mac dinh vao thiet bi, cho ACK 0x06/0x15 trong 2s");
        var writeSerialResult = await ExecuteDetectorReadStepAsync(
            stepName: "Write Seri",
            timeout: _detectorAckTimeout,
            readFunc: token => _detectorAdapter.WriteSerialAsync(token),
            validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(writeSerialResult);
        if (!writeSerialResult.IsPassed)
        {
            await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
            return results;
        }

        if (!string.IsNullOrWhiteSpace(qrValue))
        {
            progress?.Report("[STEP] Write_Qr: ghi gia tri QR vao thiet bi, cho ACK 0x06/0x15 trong 2s");
            var writeQrResult = await ExecuteDetectorReadStepAsync(
                stepName: "Write QR",
                timeout: _detectorAckTimeout,
                readFunc: token => _detectorAdapter.WriteQrAsync(qrValue, token),
                validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(writeQrResult);

            if (!writeQrResult.IsPassed && IsDetectorNak(writeQrResult))
            {
                progress?.Report("[INFO] Write QR - received NAK 0x15, retry attempt 2");
                writeQrResult = await ExecuteDetectorReadStepAsync(
                    stepName: "Write QR",
                    timeout: _detectorAckTimeout,
                    readFunc: token => _detectorAdapter.WriteQrAsync(qrValue, token),
                    validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
                    progress: progress,
                    ct: ct).ConfigureAwait(false);
                results.Add(writeQrResult);
            }

            if (!writeQrResult.IsPassed)
            {
                await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
                return results;
            }
        }

        var loraLabel = string.Equals(deviceType, "smoke", StringComparison.OrdinalIgnoreCase)
            ? "đầu báo khói"
            : "đầu báo nhiệt";
        progress?.Report($"[STEP] Lora Test: gửi frame tới {loraLabel}, chờ ACK 3s");
        var loraResult = await ExecuteDetectorReadStepAsync(
            stepName: "Lora Test",
            timeout: _detectorAckTimeout,
            readFunc: token => _detectorAdapter.ReadLoraAsync(token),
            validateFunc: response => string.Equals(response.Payload, "1.0.H(\u0001)", StringComparison.Ordinal),
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(loraResult);
        if (!loraResult.IsPassed)
        {
            await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
            return results;
        }

        var readValueResult = await ExecuteDetectorReadStepAsync(
            stepName: "Read Value Test",
            timeout: _detectorAckTimeout,
            readFunc: ReadDetectorValueAsync,
            validateFunc: ValidateDetectorValueResponse,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(readValueResult);
        if (!readValueResult.IsPassed)
        {
            await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
            return results;
        }

        await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);

        // ⚡ OPTIMIZED: Giảm delay từ 1s → 200ms (đã tắt UART/Calib)
        progress?.Report("[STEP] Da tat UART/Calib: cho 200ms de thiet bi on dinh truoc khi chay Button Test.");
        await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);

        var buttonTestResult = await RunButtonTestWithRetryAsync(results, progress, ct).ConfigureAwait(false);
        if (!buttonTestResult.IsPassed)
        {
            progress?.Report("[STEP] Button Test FAIL - dung flow, bo qua WDI Test.");
            return results;
        }

        // ========================================
        // WDI TEST (sau Button Test)
        // ========================================
        // ⚡ OPTIMIZED: Giảm delay từ 1s → 200ms (sau Button Test)
        progress?.Report("[STEP] Da hoan thanh Button Test. Cho 200ms truoc khi chay WDI Test.");
        await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);

        progress?.Report("[STEP] WDI Test: gui Close WDI On, cho ACK 3s, sau do detect LED sequence (Do -> Xanh).");
        var wdiTestResult = await RunWdiTestAsync(roi1, deviceType, progress, ct).ConfigureAwait(false);
        results.Add(wdiTestResult);

        if (!wdiTestResult.IsPassed)
        {
            progress?.Report("[STEP] WDI Test FAIL.");
        }
        else
        {
            progress?.Report("[STEP] WDI Test PASS.");
        }

        // Turn off WDI after test
        progress?.Report("[STEP] WDI Test: gui Close WDI Off");
        var closeWdiOffResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "Close WDI Off",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetWdiAsync(false, token),
            expectedCommandId: G6TCommandId.CloseWdi,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);

            return results;
        }
        finally
        {
            // ========================================
            // CLEANUP CUOI CUNG: PowerOff, SetCalibPin OFF, UART OFF (no-ack)
            // ALWAYS executes regardless of PASS/FAIL
            // ========================================
            await SendFinalCleanupNoAckAsync(progress, ct).ConfigureAwait(false);
        }
    }

    private async Task<(TestStepResult Power, TestStepResult Led)> RunPowerOnLedTestAsync(
        RoiRegion roi, List<TestStepResult> powerResults, IProgress<string>? progress, CancellationToken ct)
    {
        var result = await RunAttemptAsync().ConfigureAwait(false);
        if (result.Power.IsPassed)
            return result;

        ct.ThrowIfCancellationRequested();
        progress?.Report("[INFO] Power ON chua co ACK hop le. Gui Power OFF truoc khi thu lai.");
        var powerOff = await ExecuteCommandStepAsync(
            stepName: "Power OFF before LED retry",
            timeout: _ackTimeout,
            commandFunc: _testOrchestrator.PowerOffAsync,
            expectedCommandId: G6TCommandId.PowerControl,
            progress: null,
            ct: ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        progress?.Report(powerOff.Message);
        if (!powerOff.IsPassed)
            return result;

        await Task.Delay(150, ct).ConfigureAwait(false);
        progress?.Report("[INFO] Cap nguon - retry attempt 2, bat dau lai do LED.");
        return await RunAttemptAsync().ConfigureAwait(false);

        async Task<(TestStepResult Power, TestStepResult Led)> RunAttemptAsync()
        {
            ct.ThrowIfCancellationRequested();
            var ledTask = _ledDetectionService.DetectPowerOnLedSequenceAsync(
                roi, DeviceType, _ledDetectTimeout, progress, ct);
            var powerTask = ExecuteCommandStepAsync(
                stepName: "Cấp nguồn",
                timeout: _ackTimeout,
                commandFunc: token => _testOrchestrator.PowerOnAsync(token),
                expectedCommandId: G6TCommandId.PowerControl,
                progress: null,
                ct: ct);
            await Task.WhenAll(powerTask, ledTask).ConfigureAwait(false);
            var power = await powerTask.ConfigureAwait(false);
            powerResults.Add(power);
            return (power, await ledTask.ConfigureAwait(false));
        }
    }

    private async Task<TestStepResult> RunButtonTestWithRetryAsync(
        List<TestStepResult> results,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        progress?.Report("[STEP] Button Test: gửi frame tới G6T, chờ ACK 15s");
        TestStepResult? buttonTestResult = null;
        const int maxAttempts = 2; // initial + 1 retry

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                progress?.Report($"[INFO] Button Test - retry attempt {attempt}");
            }

            buttonTestResult = await ExecuteCommandStepAsync(
                stepName: "Button Test",
                timeout: _buttonTestTimeout,
                commandFunc: token => _testOrchestrator.TestButtonBuzzerAsync(token),
                expectedCommandId: G6TCommandId.TestButton,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            results.Add(buttonTestResult);

            if (buttonTestResult.IsPassed)
            {
                break;
            }

            if (attempt < maxAttempts)
            {
                try
                {
                    await Task.Delay(150, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        return buttonTestResult ?? new TestStepResult
        {
            StepName = "Button Test",
            IsPassed = false,
            Message = "[ACK][FAIL] Button Test - canceled",
        };
    }

    private async Task TurnOffUartAndCalibBeforeButtonAsync(
        List<TestStepResult> results,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        // UART_Off và Calib_Off: gửi tuần tự để tránh xung đột serial port
        progress?.Report("[STEP] UART_OFF: gửi frame tới G6T, chờ ACK 3s");
        
        var uartOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new byte[] { 0x05, 0x00 },
        };
        
        var uartOffResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "UART Off",
            timeout: _ackTimeout,
            commandFunc: token => _g6tAdapter.SendCommandAsync(uartOffCommand, token),
            expectedCommandId: G6TCommandId.RelayOutput,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        // Delay ngắn giữa 2 command
        await Task.Delay(TimeSpan.FromMilliseconds(100), ct).ConfigureAwait(false);

        progress?.Report("[STEP] Calib_OFF: gửi frame tới G6T, chờ ACK 3s");
        var calibOffResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "Calib Set OFF",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetCalibPinAsync(false, token),
            expectedCommandId: G6TCommandId.SetCalibPin,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<TestStepResult>> RunAfterRfpFlashAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        string? qrValue = null)
    {
        // This is IDENTICAL to RunStartSequenceAsync but skips LED Test (step 1)
        // because LED Test was already completed during RFP flash.
        
        if (string.IsNullOrWhiteSpace(g6tComPort))
        {
            throw new ArgumentException("Chưa chọn G6T COM.", nameof(g6tComPort));
        }

        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chưa chọn DT COM.", nameof(detectorComPort));
        }

        if (string.Equals(g6tComPort, detectorComPort, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"G6T COM trùng với DT COM ({g6tComPort}). Hãy chọn cổng khác.");
        }

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[STEP] Kết nối G6T COM: {g6tComPort}");
        }

        if (!_cameraPreview.IsRunning)
        {
            _cameraPreview.StartPreview();
            progress?.Report("[STEP] Bật camera preview");
        }

        var results = new List<TestStepResult>();

        try
        {
            // ========================================
            // SKIP STEP 1: Power ON + LED Test (already done by RFP flash)
            // ========================================
            progress?.Report("[STEP] Bỏ qua LED Test - đã hoàn thành qua RFP flash.");
            // ⚡ OPTIMIZED: Giảm delay từ 1s → 200ms
            progress?.Report("[STEP] Cho 200ms de thiet bi on dinh truoc khi chay UART/Calib.");
            await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);

            // ========================================
            // STEP 2-3: UART On + Calib Set ON (tuần tự)
            // ========================================
            progress?.Report("[STEP] UART_On: gửi frame tới G6T, chờ ACK 3s");
            
            var uartOnCmd = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x01 } };
            var uartOnResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "UART On",
                timeout: _ackTimeout,
                commandFunc: token => _g6tAdapter.SendCommandAsync(uartOnCmd, token),
                expectedCommandId: G6TCommandId.RelayOutput,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            // Delay ngắn giữa 2 command
            await Task.Delay(TimeSpan.FromMilliseconds(100), ct).ConfigureAwait(false);

            progress?.Report("[STEP] Calib_On: gửi frame tới G6T, chờ ACK 3s");
            var calibSetOnResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "Calib Set ON",
                timeout: _ackTimeout,
                commandFunc: token => _testOrchestrator.SetCalibPinAsync(true, token),
                expectedCommandId: G6TCommandId.SetCalibPin,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            if (!uartOnResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] UART On - không ảnh hưởng tới bước đọc giá trị.");
            }
            if (!calibSetOnResult.IsPassed)
            {
                progress?.Report("[ACK][WARN] Calib Set ON thất bại - tiếp tục chu trình nhưng kiểm tra thiết bị.");
            }

            // ========================================
            // STEP 4: DT COM Connect
            // ========================================
            progress?.Report("[STEP] DT COM: bắt đầu đọc giá trị LoRa, nhiệt và khói.");
            if (!_detectorAdapter.IsConnected)
            {
                try
                {
                    await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                    progress?.Report($"[STEP] Kết nối DT COM: {detectorComPort}");
                }
                catch (Exception ex) when (ex is InvalidOperationException or HardwareException or UnauthorizedAccessException or IOException)
                {
                    var message = $"[ACK][FAIL] DT COM - Khong mo duoc {detectorComPort}: {ex.Message}";
                    progress?.Report(message);
                    results.Add(new TestStepResult
                    {
                        StepName = "DT COM",
                        IsPassed = false,
                        Message = message,
                    });
                    return results;
                }
            }
            else
            {
                progress?.Report($"[STEP] DT COM đã kết nối: {_detectorAdapter.ConnectedComPort}");
            }

            // ========================================
            // STEP 5: Write Serial (if default serial is needed)
            // ========================================
            // ⚡ OPTIMIZED: Giảm delay từ 1s → 300ms
            progress?.Report("[STEP] Write_seri: cho 300ms truoc khi ghi serial mac dinh vao thiet bi.");
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);

            progress?.Report("[STEP] Write_seri: ghi serial mac dinh vao thiet bi, cho ACK 0x06/0x15 trong 2s");
            var writeSerialResult = await ExecuteDetectorReadStepAsync(
                stepName: "Write Seri",
                timeout: _detectorAckTimeout,
                readFunc: token => _detectorAdapter.WriteSerialAsync(token),
                validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(writeSerialResult);
            if (!writeSerialResult.IsPassed)
            {
                await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
                return results;
            }

            // ========================================
            // STEP 6: Write QR (if qrValue provided)
            // ========================================
            if (!string.IsNullOrWhiteSpace(qrValue))
            {
                progress?.Report("[STEP] Write_Qr: ghi gia tri QR vao thiet bi, cho ACK 0x06/0x15 trong 2s");
                var writeQrResult = await ExecuteDetectorReadStepAsync(
                    stepName: "Write QR",
                    timeout: _detectorAckTimeout,
                    readFunc: token => _detectorAdapter.WriteQrAsync(qrValue, token),
                    validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
                    progress: progress,
                    ct: ct).ConfigureAwait(false);
                results.Add(writeQrResult);

                if (!writeQrResult.IsPassed && IsDetectorNak(writeQrResult))
                {
                    progress?.Report("[INFO] Write QR - received NAK 0x15, retry attempt 2");
                    writeQrResult = await ExecuteDetectorReadStepAsync(
                        stepName: "Write QR",
                        timeout: _detectorAckTimeout,
                        readFunc: token => _detectorAdapter.WriteQrAsync(qrValue, token),
                        validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
                        progress: progress,
                        ct: ct).ConfigureAwait(false);
                    results.Add(writeQrResult);
                }

                if (!writeQrResult.IsPassed)
                {
                    await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
                    return results;
                }
            }

            // ========================================
            // STEP 7: Lora Test
            // ========================================
            var loraLabel = string.Equals(deviceType, "smoke", StringComparison.OrdinalIgnoreCase)
                ? "đầu báo khói"
                : "đầu báo nhiệt";
            progress?.Report($"[STEP] Lora Test: gửi frame tới {loraLabel}, chờ ACK 3s");
            var loraResult = await ExecuteDetectorReadStepAsync(
                stepName: "Lora Test",
                timeout: _detectorAckTimeout,
                readFunc: token => _detectorAdapter.ReadLoraAsync(token),
                validateFunc: response => string.Equals(response.Payload, "1.0.H(\u0001)", StringComparison.Ordinal),
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(loraResult);
            if (!loraResult.IsPassed)
            {
                await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
                return results;
            }

            // ========================================
            // STEP 8: Read Value Test
            // ========================================
            var readValueResult = await ExecuteDetectorReadStepAsync(
                stepName: "Read Value Test",
                timeout: _detectorAckTimeout,
                readFunc: ReadDetectorValueAsync,
                validateFunc: ValidateDetectorValueResponse,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(readValueResult);
            if (!readValueResult.IsPassed)
            {
                await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);
                return results;
            }

            // ========================================
            // STEP 9: Turn off UART and Calib before Button Test
            // ========================================
            await TurnOffUartAndCalibBeforeButtonAsync(results, progress, ct).ConfigureAwait(false);

            // ⚡ OPTIMIZED: Giảm delay từ 1s → 200ms
            progress?.Report("[STEP] Da tat UART/Calib: cho 200ms de thiet bi on dinh truoc khi chay Button Test.");
            await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);

            // ========================================
            // STEP 10: Button Test
            // ========================================
            var buttonTestResult = await RunButtonTestWithRetryAsync(results, progress, ct).ConfigureAwait(false);
            if (!buttonTestResult.IsPassed)
            {
                progress?.Report("[STEP] Button Test FAIL - dung flow, bo qua WDI Test.");
                return results;
            }

            // ========================================
            // STEP 11: WDI Test
            // ========================================
            // ⚡ OPTIMIZED: Giảm delay từ 1s → 200ms
            progress?.Report("[STEP] Da hoan thanh Button Test. Cho 200ms truoc khi chay WDI Test.");
            await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);

            progress?.Report("[STEP] WDI Test: gui Close WDI On, cho ACK 3s, sau do detect LED sequence (Do -> Xanh).");
            var wdiTestResult = await RunWdiTestAsync(roi1, deviceType, progress, ct).ConfigureAwait(false);
            results.Add(wdiTestResult);

            if (!wdiTestResult.IsPassed)
            {
                progress?.Report("[STEP] WDI Test FAIL.");
            }
            else
            {
                progress?.Report("[STEP] WDI Test PASS.");
            }

            // Turn off WDI after test
            progress?.Report("[STEP] WDI Test: gui Close WDI Off");
            var closeWdiOffResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "Close WDI Off",
                timeout: _ackTimeout,
                commandFunc: token => _testOrchestrator.SetWdiAsync(false, token),
                expectedCommandId: G6TCommandId.CloseWdi,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            return results;
        }
        finally
        {
            // ========================================
            // CLEANUP CUOI CUNG: PowerOff, SetCalibPin OFF, UART OFF
            // ALWAYS executes regardless of PASS/FAIL
            // ========================================
            await SendFinalCleanupNoAckAsync(progress, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(
        string g6tComPort,
        string detectorComPort,
        string deviceType,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(g6tComPort))
            throw new ArgumentException("Chưa chọn G6T COM.", nameof(g6tComPort));

        if (string.IsNullOrWhiteSpace(detectorComPort))
            throw new ArgumentException("Chưa chọn DT COM.", nameof(detectorComPort));

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[STEP] Kết nối G6T COM: {g6tComPort}");
        }

        var results = new List<TestStepResult>();

        try
        {
            // ── Button Test (TestButton 0x02) ──────────────────────────────────
        progress?.Report("[STEP] Button Test: gửi frame tới G6T, chờ ACK 15s");
        TestStepResult? buttonTestResult = null;
        const int maxAttempts = 2;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (attempt > 1)
                progress?.Report($"[INFO] Button Test - retry attempt {attempt}");

            buttonTestResult = await ExecuteCommandStepAsync(
                stepName: "Button Test",
                timeout: _buttonTestTimeout,
                commandFunc: token => _testOrchestrator.TestButtonBuzzerAsync(token),
                expectedCommandId: G6TCommandId.TestButton,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            results.Add(buttonTestResult);
            if (buttonTestResult.IsPassed) break;

            if (attempt < maxAttempts)
            {
                try { await Task.Delay(150, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        if (buttonTestResult is null || !buttonTestResult.IsPassed)
        {
            progress?.Report("[STEP] Bỏ qua DT COM: Button Test FAIL.");
            return results;
        }

        // ── UART On ────────────────────────────────────────────────────────
        progress?.Report("[STEP] UART_On: gửi frame tới G6T, chờ ACK 3s");
        var uartOnCmd = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x01 } };
        var uartOnResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "UART On",
            timeout: _ackTimeout,
            commandFunc: token => _g6tAdapter.SendCommandAsync(uartOnCmd, token),
            expectedCommandId: G6TCommandId.RelayOutput,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        if (!uartOnResult.IsPassed)
            progress?.Report("[ACK][FAIL] UART On - không ảnh hưởng tới bước đọc giá trị.");

        // ── Calib Set ON ───────────────────────────────────────────────────
        progress?.Report("[STEP] Calib Set ON: gửi frame tới G6T, chờ ACK 3s");
        var calibResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "Calib Set ON",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetCalibPinAsync(true, token),
            expectedCommandId: G6TCommandId.SetCalibPin,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        if (!calibResult.IsPassed)
            progress?.Report("[ACK][WARN] Calib Set ON thất bại - tiếp tục chu trình nhưng kiểm tra thiết bị.");

        // ── DT COM ─────────────────────────────────────────────────────────
        progress?.Report("[STEP] DT COM: bắt đầu đọc giá trị LoRa và giá trị cảm biến.");
        if (!_detectorAdapter.IsConnected)
        {
            try
            {
                await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                progress?.Report($"[STEP] Kết nối DT COM: {detectorComPort}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or HardwareException or UnauthorizedAccessException or IOException)
            {
                var msg = $"[ACK][FAIL] DT COM - Khong mo duoc {detectorComPort}: {ex.Message}";
                progress?.Report(msg);
                results.Add(new TestStepResult { StepName = "DT COM", IsPassed = false, Message = msg });
                return results;
            }
        }
        else
        {
            progress?.Report($"[STEP] DT COM đã kết nối: {_detectorAdapter.ConnectedComPort}");
        }

        // ── Lora Test ──────────────────────────────────────────────────────
        var loraLabel = string.Equals(deviceType, "smoke", StringComparison.OrdinalIgnoreCase)
            ? "đầu báo khói" : "đầu báo nhiệt";
        progress?.Report($"[STEP] Lora Test: gửi frame tới {loraLabel}, chờ ACK 3s");
        var loraResult = await ExecuteDetectorReadStepAsync(
            stepName: "Lora Test",
            timeout: _detectorAckTimeout,
            readFunc: token => _detectorAdapter.ReadLoraAsync(token),
            validateFunc: response => string.Equals(response.Payload, "1.0.H(\u0001)", StringComparison.Ordinal),
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(loraResult);
        if (!loraResult.IsPassed)
            return results;

        // ── Read Value Test ────────────────────────────────────────────────
        var readValueResult = await ExecuteDetectorReadStepAsync(
            stepName: "Read Value Test",
            timeout: _detectorAckTimeout,
            readFunc: ReadDetectorValueAsync,
            validateFunc: ValidateDetectorValueResponse,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(readValueResult);

            return results;
        }
        finally
        {
            // ========================================
            // CLEANUP CUOI CUNG: PowerOff, SetCalibPin OFF, UART OFF (no-ack)
            // ALWAYS executes regardless of PASS/FAIL
            // ========================================
            await SendFinalCleanupNoAckAsync(progress, ct).ConfigureAwait(false);
        }
    }

    private static bool IsDetectorNak(TestStepResult result)
    {
        return result.Message.Contains("Value=0x15", StringComparison.OrdinalIgnoreCase) ||
            result.Message.Contains("[RX]", StringComparison.OrdinalIgnoreCase) &&
            result.Message.Contains(" 15", StringComparison.OrdinalIgnoreCase);
    }

    protected abstract Task<DetectorResponse> ReadDetectorValueAsync(CancellationToken ct);

    protected abstract bool ValidateDetectorValueResponse(DetectorResponse response);

    private async Task<TestStepResult> ExecuteDetectorReadStepAsync(
        string stepName,
        TimeSpan timeout,
        Func<CancellationToken, Task<DetectorResponse>> readFunc,
        Func<DetectorResponse, bool>? validateFunc,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report($"[SENDING] {stepName} -> {_detectorAdapter.ConnectedComPort}");
            progress?.Report($"[WAITING] {stepName} - chờ ACK {timeout.TotalSeconds:0.#}s");

            var response = await readFunc(ct).ConfigureAwait(false);

            var passed = validateFunc?.Invoke(response) ?? true;

            var statusText = passed ? "PASS" : "FAIL";
            var message =
                $"[PORT][{response.ComPort}] IsOpen={_detectorAdapter.IsConnected}{Environment.NewLine}" +
                $"[TX][{response.ComPort}] {ToHex(response.TxFrame)}{Environment.NewLine}" +
                $"[RX][{response.ComPort}] {ToHex(response.RxFrame)}{Environment.NewLine}" +
                $"[ACK][{statusText}] {stepName} - Value={FormatDetectorValue(response.Value)}";
            if (response.TraceLines.Count > 0)
            {
                message += Environment.NewLine + string.Join(
                    Environment.NewLine,
                    response.TraceLines.Select(line => $"[TRACE] {line}"));
            }

            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = passed,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is TimeoutException || ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException)
        {
            var message = BuildInvalidFrameLog(stepName, ex.Message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    /// <summary>
    /// WDI Test cho Smoke/Heat: Gửi Close WDI On, chờ ACK, sau đó detect LED sequence (đỏ -> xanh).
    /// </summary>
    public async Task<TestStepResult> RunWdiTestAsync(
        RoiRegion roi,
        string deviceType,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report("[STEP] WDI Test: gui Close WDI On, cho ACK 3s");
        
        // Step 1: Send Close WDI On command
        var closeWdiOnResult = await ExecuteCommandStepAsync(
            stepName: "Close WDI On",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetWdiAsync(true, token),
            expectedCommandId: G6TCommandId.CloseWdi,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        // Extract TX/RX frame từ message
        // Format: [TX][COM5] 1F 2F 3F FF 00 04 01 EA
        string txHex = ExtractHexFromMessage(closeWdiOnResult.Message, "[TX]");
        string rxHex = ExtractHexFromMessage(closeWdiOnResult.Message, "[RX]");

        if (!closeWdiOnResult.IsPassed)
        {
            progress?.Report("[ACK][FAIL] WDI Test - Close WDI On khong thanh cong.");
            
            // Ghi log vào file - FAIL
            _testLogService?.LogWdiTest(txHex, rxHex, isPassed: false);
            
            return closeWdiOnResult;
        }

        // Delay ngắn để hardware relay ổn định trước khi camera bắt đầu detect
        await Task.Delay(200, ct).ConfigureAwait(false);

        var wdiLedTimeout = TimeSpan.FromSeconds(5);
        progress?.Report($"[STEP] WDI Test: bat dau detect LED Do + Xanh trong {wdiLedTimeout.TotalSeconds:0}s");

        // Step 2: Detect LED sequence (Red then Green)
        var ledDetectResult = await _ledDetectionService.DetectSmokeHeatWdiSequenceAsync(
            roi,
            deviceType,
            wdiLedTimeout,  // Use 5s timeout instead of _ledDetectTimeout (3s)
            _ledDetectPollDelay,
            progress,
            ct).ConfigureAwait(false);

        // Ghi log vào file
        _testLogService?.LogWdiTest(txHex, rxHex, isPassed: ledDetectResult.IsPassed);

        // Return kết quả với TX/RX được đính kèm trong message để DeviceTestLogWriter có thể extract
        return new TestStepResult
        {
            StepName = "WDI Test",
            IsPassed = ledDetectResult.IsPassed,
            Message = $"[TX][COM] {txHex}{Environment.NewLine}[RX][COM] {rxHex}{Environment.NewLine}{ledDetectResult.Message}"
        };
    }
    
    /// <summary>
    /// Extract hex string từ message format: [TX][COM5] 1F 2F 3F ...
    /// </summary>
    private static string ExtractHexFromMessage(string message, string marker)
    {
        if (string.IsNullOrWhiteSpace(message) || !message.Contains(marker))
        {
            return string.Empty;
        }

        var lines = message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var line = lines.FirstOrDefault(l => l.Contains(marker));
        
        if (string.IsNullOrWhiteSpace(line))
        {
            return string.Empty;
        }

        // Format: [TX][COM5] 1F 2F 3F FF ...
        // Tìm vị trí của ] thứ hai
        var firstBracket = line.IndexOf(']');
        if (firstBracket < 0)
        {
            return string.Empty;
        }
        
        var secondBracket = line.IndexOf(']', firstBracket + 1);
        if (secondBracket < 0)
        {
            return string.Empty;
        }

        // Lấy phần sau ] thứ hai
        var hex = line.Substring(secondBracket + 1).Trim();
        return hex;
    }


    public async Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        // Ensure reset executed after UI showed final result (ACK wait, retry handled by adapter)
        // g6tComPort is accepted for compatibility with UI, adapter uses its connected port internally
        var results = new List<TestStepResult>();
        await SendResetSequenceAsync(results, progress, ct).ConfigureAwait(false);
        return results;
    }

    public Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        // Immediately put DUT into safe initial state after connect without blocking on ACK.
        return SendResetSequenceNoAckAsync(progress, ct);
    }

    private async Task SendResetSequenceNoAckAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var powerOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.PowerControl,
            Data = new byte[] { (byte)G6TPowerState.Off },
        };

        progress?.Report("[STEP] RESET: gửi lệnh Cấp nguồn OFF (no-ack)");
        await _g6tAdapter.SendCommandNoAckAsync(powerOffCommand, ct).ConfigureAwait(false);

        var calibOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.SetCalibPin,
            Data = new[] { (byte)G6TCalibPinState.Unset },
        };

        progress?.Report("[STEP] RESET: gửi lệnh Set Calib Pin OFF (no-ack)");
        await _g6tAdapter.SendCommandNoAckAsync(calibOffCommand, ct).ConfigureAwait(false);

        var uartOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new byte[] { 0x05, 0x00 },
        };

        progress?.Report("[STEP] RESET: gửi lệnh UART OFF (no-ack)");
        await _g6tAdapter.SendCommandNoAckAsync(uartOffCommand, ct).ConfigureAwait(false);
    }

    private async Task SendResetSequenceAsync(
        List<TestStepResult> results,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        // ⚡ OPTIMIZED: Giảm reset timeout từ 2s → 1s (tiết kiệm 3s khi reset)
        var restoreAckTimeout = TimeSpan.FromSeconds(1);

        // Send PowerOff first then SetCalibPin OFF as requested
        progress?.Report("[STEP] RESET: gửi lệnh Cấp nguồn OFF, chờ ACK 1s");
        await ExecuteCommandStepWithRetryAsync(
            stepName: "Reset PowerOff",
            timeout: restoreAckTimeout,
            commandFunc: token => _testOrchestrator.PowerOffAsync(token),
            expectedCommandId: G6TCommandId.PowerControl,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        progress?.Report("[STEP] RESET: gửi lệnh Set Calib Pin OFF, chờ ACK 1s");
        await ExecuteCommandStepWithRetryAsync(
            stepName: "Reset SetCalibPinOff",
            timeout: restoreAckTimeout,
            commandFunc: token => _testOrchestrator.SetCalibPinAsync(false, token),
            expectedCommandId: G6TCommandId.SetCalibPin,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        progress?.Report("[STEP] RESET: gửi lệnh UART OFF, chờ ACK 1s");
        var uartOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new byte[] { 0x05, 0x00 },
        };
        await ExecuteCommandStepWithRetryAsync(
            stepName: "Reset UartOff",
            timeout: restoreAckTimeout,
            commandFunc: token => _g6tAdapter.SendCommandAsync(uartOffCommand, token),
            expectedCommandId: G6TCommandId.RelayOutput,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Send final cleanup commands WITH ACK at the end of test sequence.
    /// PowerOff -> SetCalibPin OFF -> UART OFF
    /// </summary>
    private async Task SendFinalCleanupNoAckAsync(IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            progress?.Report("[CLEANUP] FINAL: Gui cac lenh tat nguon, calib, uart (cho ACK)");

            // ⚡ OPTIMIZED: Giảm cleanup timeout từ 2s → 1s (tiết kiệm 3s khi kết thúc)
            var cleanupTimeout = TimeSpan.FromSeconds(1);

            // PowerOff with ACK
            progress?.Report($"[CLEANUP] Gui lenh PowerOff, cho ACK {cleanupTimeout.TotalSeconds}s");
            try
            {
                using var cts = new CancellationTokenSource(cleanupTimeout);
                var powerOffResult = await _testOrchestrator.PowerOffAsync(cts.Token).ConfigureAwait(false);
                var powerStatus = powerOffResult.IsSuccess ? "PASS" : "FAIL";
                progress?.Report($"[CLEANUP][{powerStatus}] PowerOff - Command={powerOffResult.CommandId}, Status={powerOffResult.Status}");
            }
            catch (OperationCanceledException)
            {
                progress?.Report($"[CLEANUP][FAIL] PowerOff - timeout {cleanupTimeout.TotalSeconds}s");
            }
            catch (Exception ex)
            {
                progress?.Report($"[CLEANUP][FAIL] PowerOff - {ex.Message}");
            }

            // SetCalibPin OFF with ACK
            progress?.Report($"[CLEANUP] Gui lenh SetCalibPin OFF, cho ACK {cleanupTimeout.TotalSeconds}s");
            try
            {
                using var cts = new CancellationTokenSource(cleanupTimeout);
                var calibOffResult = await _testOrchestrator.SetCalibPinAsync(false, cts.Token).ConfigureAwait(false);
                var calibStatus = calibOffResult.IsSuccess ? "PASS" : "FAIL";
                progress?.Report($"[CLEANUP][{calibStatus}] SetCalibPin OFF - Command={calibOffResult.CommandId}, Status={calibOffResult.Status}");
            }
            catch (OperationCanceledException)
            {
                progress?.Report($"[CLEANUP][FAIL] SetCalibPin OFF - timeout {cleanupTimeout.TotalSeconds}s");
            }
            catch (Exception ex)
            {
                progress?.Report($"[CLEANUP][FAIL] SetCalibPin OFF - {ex.Message}");
            }

            // UART OFF with ACK
            progress?.Report($"[CLEANUP] Gui lenh UART OFF, cho ACK {cleanupTimeout.TotalSeconds}s");
            try
            {
                using var cts = new CancellationTokenSource(cleanupTimeout);
                var uartOffCommand = new G6TCommand
                {
                    CommandId = G6TCommandId.RelayOutput,
                    Data = new byte[] { 0x05, 0x00 },
                };
                var uartOffResult = await _g6tAdapter.SendCommandAsync(uartOffCommand, cts.Token).ConfigureAwait(false);
                var uartStatus = uartOffResult.IsSuccess ? "PASS" : "FAIL";
                progress?.Report($"[CLEANUP][{uartStatus}] UART OFF - Command={uartOffResult.CommandId}, Status={uartOffResult.Status}");
            }
            catch (OperationCanceledException)
            {
                progress?.Report($"[CLEANUP][FAIL] UART OFF - timeout {cleanupTimeout.TotalSeconds}s");
            }
            catch (Exception ex)
            {
                progress?.Report($"[CLEANUP][FAIL] UART OFF - {ex.Message}");
            }

            progress?.Report("[CLEANUP] Da hoan thanh cleanup.");
        }
        catch (Exception ex)
        {
            progress?.Report($"[WARN] Loi khi gui lenh cleanup: {ex.Message}");
            _logger.LogWarning(ex, "Failed to send final cleanup commands");
            // Don't throw - this is cleanup, we want to return results anyway
        }
    }

    private async Task<TestStepResult> ExecuteCommandStepAsync(
        string stepName,
        TimeSpan timeout,
        Func<CancellationToken, Task<G6TResponse>> commandFunc,
        G6TCommandId expectedCommandId,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            // Report real-time sending + waiting status to UI
            var portName = string.IsNullOrWhiteSpace(_g6tAdapter.ConnectedComPort) ? "UNKNOWN" : _g6tAdapter.ConnectedComPort;
            progress?.Report($"[SENDING] {stepName} -> {portName}");
            progress?.Report($"[WAITING] {stepName} - chờ ACK {timeout.TotalSeconds:0.#}s");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);

            var response = await commandFunc(timeoutCts.Token).ConfigureAwait(false);
            var passed = response.IsSuccess && response.CommandId == expectedCommandId;
            var ackStatus = passed ? "PASS" : "FAIL";
            var message =
                $"[PORT][{response.ComPort}] IsOpen={response.IsOpen}{Environment.NewLine}" +
                $"[TX][{response.ComPort}] {ToHex(response.TxFrame)}{Environment.NewLine}" +
                $"[RX][{response.ComPort}] {ToHex(response.RxFrame)}{Environment.NewLine}" +
                $"[ACK][{ackStatus}] {stepName} - Command={response.CommandId}, Status={response.Status}";

            _logger.LogInformation("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = passed,
                Message = message,
            };
        }
        catch (OperationCanceledException)
        {
            var message = ct.IsCancellationRequested
                ? $"[ACK][FAIL] {stepName} - canceled"
                : $"[ACK][FAIL] {stepName} - timeout";
            _logger.LogWarning("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (TimeoutException ex)
        {
            var message = BuildInvalidFrameLog(stepName, ex.Message).Replace("[ACK][FAIL]", "[ACK][FAIL]");
            _logger.LogWarning("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (InvalidDataException ex)
        {
            var message = BuildInvalidFrameLog(stepName, ex.Message);
            _logger.LogWarning("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (HardwareException ex)
        {
            var message = $"[ACK][FAIL] {stepName} - hardware error: {ex.Message}";
            _logger.LogError(ex, "{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }

    }

    private async Task<TestStepResult> ExecuteCommandStepWithRetryAsync(
        string stepName,
        TimeSpan timeout,
        Func<CancellationToken, Task<G6TResponse>> commandFunc,
        G6TCommandId expectedCommandId,
        List<TestStepResult> results,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        TestStepResult? result = null;
        const int maxAttempts = 2; // initial + 1 retry

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                progress?.Report($"[INFO] {stepName} - retry attempt {attempt}");
            }

            result = await ExecuteCommandStepAsync(
                stepName: stepName,
                timeout: timeout,
                commandFunc: commandFunc,
                expectedCommandId: expectedCommandId,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            results.Add(result);

            if (result.IsPassed)
            {
                break;
            }

            if (attempt < maxAttempts)
            {
                try
                {
                    await Task.Delay(150, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        return result ?? new TestStepResult
        {
            StepName = stepName,
            IsPassed = false,
            Message = $"[ACK][FAIL] {stepName} - canceled",
        };
    }

    private static string ToHex(byte[] data)
    {
        if (data is null || data.Length == 0)
        {
            return "<empty>";
        }

        return string.Join(" ", data.Select(x => x.ToString("X2")));
    }

    private static string FormatDetectorValue(string value)
    {
        if (string.IsNullOrEmpty(value)) return "<empty>";

        var sb = new System.Text.StringBuilder();
        foreach (var ch in value)
        {
            if (ch == (char)1)
            {
                sb.Append("<SOH>");
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static string BuildInvalidFrameLog(string stepName, string rawError)
    {
        var parts = rawError.Split(" | ", StringSplitOptions.RemoveEmptyEntries);

        var tx = parts.FirstOrDefault(x => x.TrimStart().StartsWith("[TX]", StringComparison.OrdinalIgnoreCase));
        var rx = parts.FirstOrDefault(x => x.TrimStart().StartsWith("[RX]", StringComparison.OrdinalIgnoreCase));
        var portState = parts.FirstOrDefault(x => x.TrimStart().StartsWith("[PORT]", StringComparison.OrdinalIgnoreCase));

        var reasonParts = parts.Where(x =>
            !x.TrimStart().StartsWith("[TX]", StringComparison.OrdinalIgnoreCase) &&
            !x.TrimStart().StartsWith("[RX]", StringComparison.OrdinalIgnoreCase) &&
            !x.TrimStart().StartsWith("[PORT]", StringComparison.OrdinalIgnoreCase));

        var reason = string.Join(" | ", reasonParts);
        if (string.IsNullOrWhiteSpace(reason))
        {
            reason = "Frame không hợp lệ.";
        }

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(tx))
        {
            lines.Add(tx.Trim());
        }

        if (!string.IsNullOrWhiteSpace(portState))
        {
            lines.Add(portState.Trim());
        }

        if (!string.IsNullOrWhiteSpace(rx))
        {
            lines.Add(rx.Trim());
        }

        lines.Add($"[ACK][FAIL] {stepName} - {reason.Trim()}");
        return string.Join(Environment.NewLine, lines);
    }

}

