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

public class ButtonDeviceTestService : IButtonDeviceTestService
{
    private static readonly TimeSpan ButtonBlinkTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ButtonServoAckTimeout = TimeSpan.FromSeconds(3);
    private const int ButtonServoReleaseAttempts = 2;
    private bool _buttonServoNeedsRelease;

    private readonly int _g6tBaudRate;
    private readonly int _detectorBaudRate;
    private readonly TimeSpan _ackTimeout;
    private readonly TimeSpan _detectorAckTimeout;
    private readonly TimeSpan _ledDetectTimeout;
    private readonly TimeSpan _buttonTestTimeout;
    private readonly TimeSpan _ledDetectPollDelay;

    private readonly TestOrchestrator _testOrchestrator;
    private readonly IG6TAdapter _g6tAdapter;
    private readonly IDetectorAdapter _detectorAdapter;
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly ILedDetectionService _ledDetectionService;
    private readonly ILogger<ButtonDeviceTestService> _logger;
    private readonly ITestLogService? _testLogService;

    public ButtonDeviceTestService(
        TestOrchestrator testOrchestrator,
        IG6TAdapter g6tAdapter,
        IDetectorAdapter detectorAdapter,
        ICameraPreviewAppService cameraPreview,
        ILedDetectionService ledDetectionService,
        ILogger<ButtonDeviceTestService> logger,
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

    public bool IsConnected => _g6tAdapter.IsConnected;
    public bool IsDetectorConnected => _detectorAdapter.IsConnected;

    public Task ConnectAsync(string g6tComPort, CancellationToken ct = default)
    {
        return _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct);
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        return _g6tAdapter.DisconnectAsync(ct);
    }

    public Task ConnectDetectorAsync(string detectorComPort, CancellationToken ct = default)
    {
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
        
        // Bắt đầu test session và ghi log vào file
        _testLogService?.StartTestSession("button", qrValue ?? "");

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
        var wdiFailed = false;

        try
        {
        progress?.Report("[STEP] LED ROI Detect: chờ detect đủ màu đỏ + xanh + vàng và trạng thái blink");
        progress?.Report("[ROI1][RESET]");

        var powerResults = new List<TestStepResult>();
        Task<TestStepResult>? powerTask = null;
        TestStepResult? powerResult = null;
        TestStepResult ledDetectResult;
        try
        {
            ledDetectResult = await _ledDetectionService.DetectButtonLedColorsAsync(
                roi1, buttonRois, _ledDetectTimeout, progress, ct, startPowerOn: () =>
                {
                    progress?.Report($"[STEP] Cấp nguồn: gửi frame tới G6T, chờ ACK {_ackTimeout.TotalSeconds:0.#}s");
                    powerTask = ExecuteCommandStepWithRetryAsync(
                        stepName: "Cấp nguồn",
                        timeout: _ackTimeout,
                        commandFunc: token => _testOrchestrator.PowerOnAsync(token),
                        expectedCommandId: G6TCommandId.PowerControl,
                        results: powerResults,
                        progress: null,
                        ct: ct);
                    return powerTask;
                }).ConfigureAwait(false);
        }
        finally
        {
            if (powerTask is not null)
                powerResult = await powerTask.ConfigureAwait(false);
        }

        var ledTestPassed = powerResult?.IsPassed == true && ledDetectResult.IsPassed;
        var ledTestMessage = ledTestPassed
            ? "[ACK][PASS] LED Test - ACK G6T PASS, LED ROI PASS"
            : $"[ACK][FAIL] LED Test - ACK G6T={(powerResult is null ? "SKIP" : powerResult.IsPassed ? "PASS" : "FAIL")}, LED ROI={(ledDetectResult.IsPassed ? "PASS" : "FAIL")}";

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
            return results;
        }

        progress?.Report("[STEP] UART On: gui frame toi G6T, cho ACK 3s");
        var uartOnCommand = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x01 } };
        var uartOnResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "UART On",
            timeout: _ackTimeout,
            commandFunc: token => _g6tAdapter.SendCommandAsync(uartOnCommand, token),
            expectedCommandId: G6TCommandId.RelayOutput,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        if (!uartOnResult.IsPassed)
        {
            return results;
        }

        progress?.Report("[STEP] Calib Set ON: gui frame toi G6T, cho ACK 3s");
        var calibSetOnResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "Calib Set ON",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetCalibPinAsync(true, token),
            expectedCommandId: G6TCommandId.SetCalibPin,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        if (!calibSetOnResult.IsPassed)
        {
            return results;
        }

        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            var message = "[ACK][FAIL] DT COM - Chua chon DT COM.";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "DT COM",
                IsPassed = false,
                Message = message,
            });
            return results;
        }

        if (!_detectorAdapter.IsConnected)
        {
            try
            {
                await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                progress?.Report($"[STEP] Ket noi DT COM: {detectorComPort}");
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

        progress?.Report($"[STEP] Write Serial: gui frame toi DT COM, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s moi lan");
        var writeSerialResult = await ExecuteDetectorWriteStepAsync(
            stepName: "Write Serial",
            timeout: _detectorAckTimeout,
            writeFunc: token => _detectorAdapter.WriteSerialAsync(token),
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(writeSerialResult);
        if (!writeSerialResult.IsPassed)
        {
            progress?.Report("[ACK][FAIL] Write Serial - dừng flow.");
            return results;
        }

        // Delay 1s để thiết bị xử lý serial trước khi ghi QR
        if (!string.IsNullOrWhiteSpace(qrValue))
        {
            progress?.Report("[INFO] Delay 1s de thiet bi xu ly serial truoc khi ghi QR...");
            await Task.Delay(1000, ct).ConfigureAwait(false);
            
            progress?.Report($"[STEP] Write QR: gui frame toi DT COM, QR={qrValue}, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s moi lan");
            var writeQrResult = await ExecuteDetectorWriteStepAsync(
                stepName: "Write QR",
                timeout: _detectorAckTimeout,
                writeFunc: token => _detectorAdapter.WriteQrAsync(qrValue, token),
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(writeQrResult);
            if (!writeQrResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Write QR - dừng flow.");
                return results;
            }
        }

        progress?.Report($"[STEP] Lora Test: gui frame toi DT COM, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s moi lan");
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
            progress?.Report("[ACK][FAIL] Lora Test - dừng flow.");
            return results;
        }

        progress?.Report("[STEP] UART Off: gui frame toi G6T, cho ACK 3s");
        var uartOffCommand = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x00 } };
        var uartOffResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "UART Off",
            timeout: _ackTimeout,
            commandFunc: token => _g6tAdapter.SendCommandAsync(uartOffCommand, token),
            expectedCommandId: G6TCommandId.RelayOutput,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        if (!uartOffResult.IsPassed)
        {
            return results;
        }

        progress?.Report("[STEP] Calib Set OFF: gui frame toi G6T, cho ACK 3s");
        var calibSetOffResult = await ExecuteCommandStepWithRetryAsync(
            stepName: "Calib Set OFF",
            timeout: _ackTimeout,
            commandFunc: token => _testOrchestrator.SetCalibPinAsync(false, token),
            expectedCommandId: G6TCommandId.SetCalibPin,
            results: results,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        if (!calibSetOffResult.IsPassed)
        {
            return results;
        }

        progress?.Report("[INFO] Calib Set OFF ACK PASS - cho 200ms truoc khi ha servo.");
        await Task.Delay(200, ct).ConfigureAwait(false);

        var buttonTestResult = await RunButtonTestAsync(roi1, buttonRois, results, progress, ct).ConfigureAwait(false);

        // ========================================
        // STEP 13: WDI Test (sau khi Button Test PASS)
        // ========================================
        if (buttonTestResult.IsPassed)
        {
            progress?.Report("[INFO] Button Test PASS: delay 1s truoc khi chay WDI Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 13] WDI Test - gui Close WDI ON (0x04 01), detect 3 LED blink 1 lan trong 5s");
            var wdiResult = await RunWdiTestAsync(roi1, buttonRois, progress, ct).ConfigureAwait(false);
            results.Add(wdiResult);

            if (!wdiResult.IsPassed)
            {
                wdiFailed = true;
                progress?.Report("[ACK][FAIL] Dung flow vi WDI Test that bai.");
                return results;
            }

            progress?.Report("[INFO] WDI Test PASS: delay 1s truoc khi ket thuc flow.");
            await Task.Delay(1000, ct).ConfigureAwait(false);
        }
        else
        {
            progress?.Report("[INFO] Bo qua WDI Test vi Button Test chua PASS.");
        }

            return results;
        }
        finally
        {
            // ========================================
            // CLEANUP CUOI CUNG: PowerOff, SetCalibPin OFF, UART OFF, Close WDI OFF (no-ack)
            // ALWAYS executes regardless of PASS/FAIL
            // ========================================
            await SendFinalCleanupNoAckAsync(progress, ct, retryPowerOff: wdiFailed).ConfigureAwait(false);
        }
    }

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
            progress?.Report($"[WAITING] {stepName} - cho phan hoi {timeout.TotalSeconds:0.#}s");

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
        catch (OperationCanceledException)
        {
            var message = ct.IsCancellationRequested
                ? $"[ACK][FAIL] {stepName} - canceled"
                : $"[ACK][FAIL] {stepName} - timeout";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is TimeoutException || ex is InvalidDataException || ex is InvalidOperationException)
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

    private async Task<TestStepResult> ExecuteDetectorWriteStepAsync(
        string stepName,
        TimeSpan timeout,
        Func<CancellationToken, Task<DetectorResponse>> writeFunc,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report($"[SENDING] {stepName} -> {_detectorAdapter.ConnectedComPort}");
            progress?.Report($"[WAITING] {stepName} - cho phan hoi {timeout.TotalSeconds:0.#}s");

            var response = await writeFunc(ct).ConfigureAwait(false);
            var passed = response.Value == "0x06";
            var statusText = passed ? "PASS" : "FAIL";
            var message =
                $"[PORT][{response.ComPort}] IsOpen={_detectorAdapter.IsConnected}{Environment.NewLine}" +
                $"[TX][{response.ComPort}] {ToHex(response.TxFrame)}{Environment.NewLine}" +
                $"[RX][{response.ComPort}] {ToHex(response.RxFrame)}{Environment.NewLine}" +
                $"[ACK][{statusText}] {stepName} - ACK={response.Value}";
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
        catch (OperationCanceledException)
        {
            var message = ct.IsCancellationRequested
                ? $"[ACK][FAIL] {stepName} - canceled"
                : $"[ACK][FAIL] {stepName} - timeout";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is TimeoutException || ex is InvalidDataException || ex is InvalidOperationException)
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

    public Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        // Teardown removed - no reset actions performed
        return Task.FromResult<IReadOnlyList<TestStepResult>>(new List<TestStepResult>());
    }

    /// <summary>
    /// Not applicable for Button device — Button uses RunButtonAndLoraTestsAsync instead.
    /// DEPRECATED: Use RunAfterRfpFlashAsync for full flow.
    /// </summary>
    public Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(
        string g6tComPort,
        string detectorComPort,
        string deviceType,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        throw new NotSupportedException("Button device does not use RunAfterFlashAsync. Use RunAfterRfpFlashAsync instead.");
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
        // For Button device: Run full flow identical to RunStartSequenceAsync but skip LED Test
        // Button flow: UART On → Calib SET ON → DT COM Connect → Write Serial → Write QR → Lora Test → Lora Read Value → UART Off → Calib Off
        // NO Button Test in this flow because button device already tested LED during RFP flash

        if (string.IsNullOrWhiteSpace(g6tComPort))
        {
            throw new ArgumentException("Chưa chọn G6T COM.", nameof(g6tComPort));
        }

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[STEP] Kết nối G6T COM: {g6tComPort}");
        }

        var results = new List<TestStepResult>();

        try
        {
            // ========================================
            // SKIP STEP 1: Power ON + LED Test (already done by RFP flash)
            // ========================================
            progress?.Report("[STEP] Bỏ qua LED Test - đã hoàn thành qua RFP flash.");

            // ========================================
            // STEP 2: UART On
            // ========================================
            progress?.Report("[STEP] UART On: gui frame toi G6T, cho ACK 3s");
            var uartOnCommand = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x01 } };
            var uartOnResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "UART On",
                timeout: _ackTimeout,
                commandFunc: token => _g6tAdapter.SendCommandAsync(uartOnCommand, token),
                expectedCommandId: G6TCommandId.RelayOutput,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            if (!uartOnResult.IsPassed)
            {
                return results;
            }

            // ========================================
            // STEP 3: Calib Set ON
            // ========================================
            progress?.Report("[STEP] Calib Set ON: gui frame toi G6T, cho ACK 3s");
            var calibSetOnResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "Calib Set ON",
                timeout: _ackTimeout,
                commandFunc: token => _testOrchestrator.SetCalibPinAsync(true, token),
                expectedCommandId: G6TCommandId.SetCalibPin,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            if (!calibSetOnResult.IsPassed)
            {
                return results;
            }

            // ========================================
            // STEP 4: DT COM Connect
            // ========================================
            if (string.IsNullOrWhiteSpace(detectorComPort))
            {
                var message = "[ACK][FAIL] DT COM - Chua chon DT COM.";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "DT COM",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }

            if (!_detectorAdapter.IsConnected)
            {
                try
                {
                    await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                    progress?.Report($"[STEP] Ket noi DT COM: {detectorComPort}");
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
            // STEP 5: Write Serial
            // ========================================
            progress?.Report("[STEP] Write_seri: ghi serial vao thiet bi, cho ACK trong 2s");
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
                return results;
            }

            // ========================================
            // STEP 6: Write QR (if qrValue provided)
            // ========================================
            if (!string.IsNullOrWhiteSpace(qrValue))
            {
                // Delay 1s để thiết bị xử lý serial trước khi ghi QR
                progress?.Report("[INFO] Delay 1s de thiet bi xu ly serial truoc khi ghi QR...");
                await Task.Delay(1000, ct).ConfigureAwait(false);
                
                progress?.Report("[STEP] Write_Qr: ghi gia tri QR vao thiet bi, cho ACK trong 2s");
                var writeQrResult = await ExecuteDetectorReadStepAsync(
                    stepName: "Write QR",
                    timeout: _detectorAckTimeout,
                    readFunc: token => _detectorAdapter.WriteQrAsync(qrValue, token),
                    validateFunc: response => response.RxFrame.Length > 0 && response.RxFrame[0] == 0x06,
                    progress: progress,
                    ct: ct).ConfigureAwait(false);
                results.Add(writeQrResult);

                if (!writeQrResult.IsPassed)
                {
                    return results;
                }
            }

            // ========================================
            // STEP 7: Lora Test
            // ========================================
            progress?.Report($"[STEP] Lora Test: gui frame toi DT COM, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s");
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
                return results;
            }

            // ========================================
            // STEP 8: Lora Read Value
            // ========================================
            progress?.Report($"[STEP] Lora Read Value: doc gia tri lora tu DT COM, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s");
            var loraReadValueResult = await ExecuteDetectorReadStepAsync(
                stepName: "Lora Read Value",
                timeout: _detectorAckTimeout,
                readFunc: token => _detectorAdapter.ReadLoraAsync(token),
                validateFunc: response => !string.IsNullOrWhiteSpace(response.Payload),
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(loraReadValueResult);

            // ========================================
            // STEP 9: UART Off + Calib Off
            // ========================================
            progress?.Report("[STEP] UART OFF: gui frame toi G6T, cho ACK 3s");
            var uartOffCommand = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x00 } };
            await ExecuteCommandStepWithRetryAsync(
                stepName: "UART Off",
                timeout: _ackTimeout,
                commandFunc: token => _g6tAdapter.SendCommandAsync(uartOffCommand, token),
                expectedCommandId: G6TCommandId.RelayOutput,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            progress?.Report("[STEP] Calib Set OFF: gui frame toi G6T, cho ACK 3s");
            await ExecuteCommandStepWithRetryAsync(
                stepName: "Calib Set OFF",
                timeout: _ackTimeout,
                commandFunc: token => _testOrchestrator.SetCalibPinAsync(false, token),
                expectedCommandId: G6TCommandId.SetCalibPin,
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

    /// <summary>
    /// Run Button Test and Lora Test only (skip LED Test).
    /// Used after RFP flash automation has already completed LED Test.
    /// </summary>
    public async Task<IReadOnlyList<TestStepResult>> RunButtonAndLoraTestsAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(g6tComPort))
        {
            throw new ArgumentException("Chưa chọn G6T COM.", nameof(g6tComPort));
        }

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[STEP] Kết nối G6T COM: {g6tComPort}");
        }

        var results = new List<TestStepResult>();

        try
        {
            // ========================================
            // Button Test
            // ========================================
            var buttonTestResult = await RunButtonTestAsync(roi1, buttonRois, results, progress, ct).ConfigureAwait(false);
            if (!buttonTestResult.IsPassed)
            {
                progress?.Report("[STEP] Button Test FAIL.");
                return results;
            }

            // ========================================
            // Calib Set ON
            // ========================================
            progress?.Report("[STEP] Calib Set ON: gui frame toi G6T, cho ACK 3s");
            var calibSetOnResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "Calib Set ON",
                timeout: _ackTimeout,
                commandFunc: token => _testOrchestrator.SetCalibPinAsync(true, token),
                expectedCommandId: G6TCommandId.SetCalibPin,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            if (!calibSetOnResult.IsPassed)
            {
                return results;
            }

            // ========================================
            // UART On
            // ========================================
            progress?.Report("[STEP] UART On: gui frame toi G6T, cho ACK 3s");
            var uartOnCommand = new G6TCommand { CommandId = G6TCommandId.RelayOutput, Data = new byte[] { 0x05, 0x01 } };
            var uartOnResult = await ExecuteCommandStepWithRetryAsync(
                stepName: "UART On",
                timeout: _ackTimeout,
                commandFunc: token => _g6tAdapter.SendCommandAsync(uartOnCommand, token),
                expectedCommandId: G6TCommandId.RelayOutput,
                results: results,
                progress: progress,
                ct: ct).ConfigureAwait(false);
            if (!uartOnResult.IsPassed)
            {
                return results;
            }

            // ========================================
            // Connect Detector
            // ========================================
            if (string.IsNullOrWhiteSpace(detectorComPort))
            {
                var message = "[ACK][FAIL] DT COM - Chua chon DT COM.";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "DT COM",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }

            if (!_detectorAdapter.IsConnected)
            {
                try
                {
                    await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                    progress?.Report($"[STEP] Ket noi DT COM: {detectorComPort}");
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

            // ========================================
            // Lora Test
            // ========================================
            progress?.Report($"[STEP] Lora Test: gui frame toi DT COM, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s moi lan");
            var loraResult = await ExecuteDetectorReadStepAsync(
                stepName: "Lora Test",
                timeout: _detectorAckTimeout,
                readFunc: token => _detectorAdapter.ReadLoraAsync(token),
                validateFunc: response => string.Equals(response.Payload, "1.0.H(\u0001)", StringComparison.Ordinal),
                progress: progress,
                ct: ct).ConfigureAwait(false);
            results.Add(loraResult);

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

    public Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        // Teardown removed - no reset actions performed
        return Task.CompletedTask;
    }

    /// <summary>
    /// Send final cleanup commands WITH ACK at the end of test sequence.
    /// PowerOff -> SetCalibPin OFF -> UART OFF -> WDI OFF
    /// </summary>
    private async Task SendFinalCleanupNoAckAsync(
        IProgress<string>? progress, CancellationToken ct, bool retryPowerOff = false)
    {
        try
        {
            if (_buttonServoNeedsRelease)
            {
                progress?.Report("[CLEANUP] Servo Up - thu nha lai truoc khi tat nguon.");
                await ReleaseButtonServoAsync(line => progress?.Report(line)).ConfigureAwait(false);
            }
            progress?.Report("[CLEANUP] FINAL: Gui cac lenh tat nguon, calib, uart (cho ACK)");

            var cleanupTimeout = TimeSpan.FromSeconds(2);

            var maxPowerOffAttempts = retryPowerOff ? 2 : 1;
            var powerOffConfirmed = false;
            for (var attempt = 1; attempt <= maxPowerOffAttempts && !powerOffConfirmed; attempt++)
            {
                if (attempt > 1)
                    await Task.Delay(200).ConfigureAwait(false);

                progress?.Report($"[CLEANUP] Gui lenh PowerOff (0x01 00), lan {attempt}/{maxPowerOffAttempts}, cho ACK {cleanupTimeout.TotalSeconds}s");
                try
                {
                    using var cts = new CancellationTokenSource(cleanupTimeout);
                    var powerOffResult = await _testOrchestrator.PowerOffAsync(cts.Token).ConfigureAwait(false);
                    progress?.Report($"[TX][G6T] {ToHex(powerOffResult.TxFrame)}");
                    progress?.Report($"[RX][G6T] {ToHex(powerOffResult.RxFrame)}");
                    powerOffConfirmed = powerOffResult.IsSuccess && powerOffResult.CommandId == G6TCommandId.PowerControl;
                    var powerStatus = powerOffConfirmed ? "PASS" : "FAIL";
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
            }

            if (!powerOffConfirmed)
            {
                progress?.Report("[WARN] Chua nhan ACK PowerOff hop le. Chua xac nhan nguon DUT da tat.");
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

            // Close WDI OFF with ACK
            progress?.Report($"[CLEANUP] Gui lenh Close WDI OFF, cho ACK {cleanupTimeout.TotalSeconds}s");
            try
            {
                using var cts = new CancellationTokenSource(cleanupTimeout);
                var closeWdiOffResult = await _testOrchestrator.SetWdiAsync(false, cts.Token).ConfigureAwait(false);
                var wdiStatus = closeWdiOffResult.IsSuccess ? "PASS" : "FAIL";
                progress?.Report($"[CLEANUP][{wdiStatus}] Close WDI OFF - Command={closeWdiOffResult.CommandId}, Status={closeWdiOffResult.Status}");
            }
            catch (OperationCanceledException)
            {
                progress?.Report($"[CLEANUP][FAIL] Close WDI OFF - timeout {cleanupTimeout.TotalSeconds}s");
            }
            catch (Exception ex)
            {
                progress?.Report($"[CLEANUP][FAIL] Close WDI OFF - {ex.Message}");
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

    private async Task<TestStepResult> RunButtonTestAsync(
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        List<TestStepResult> results,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        progress?.Report($"[STEP] Button Test - ha servo va cho ROI3 nhay do trong {ButtonBlinkTimeout.TotalSeconds:0.#}s.");
        var frameLog = new List<string>();
        using var observationStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var firstBlink = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blinkCountTask = _ledDetectionService.CountButtonRoi3RedBlinksAsync(
            roi1, buttonRois, observationStop.Token, onBlink: _ => firstBlink.TrySetResult());

        bool pressAck;
        bool releaseAck;
        try
        {
            observationStop.CancelAfter(ButtonBlinkTimeout);
            _buttonServoNeedsRelease = true;
            pressAck = await SendButtonServoAsync(true, ReportServoLine, observationStop.Token).ConfigureAwait(false);
            if (pressAck)
                await Task.WhenAny(firstBlink.Task, blinkCountTask).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                observationStop.Cancel();
            }
            finally
            {
                // Releasing has its own deadline even when the test was canceled.
                releaseAck = await ReleaseButtonServoAsync(ReportServoLine).ConfigureAwait(false);
            }
        }

        var blinkCount = await blinkCountTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var blinkSummary = blinkCount.HasValue ? $"{blinkCount.Value} lan" : "N/A (khong co khung ROI3 hop le)";
        var passed = pressAck && releaseAck && blinkCount >= 1;
        var summary = $"Servo Down ACK={(pressAck ? "PASS" : "FAIL")}, Servo Up ACK={(releaseAck ? "PASS" : "FAIL")}, " +
            $"ROI3 Red Blink={blinkSummary} (timeout {ButtonBlinkTimeout.TotalSeconds:0.#}s)";
        var verdict = $"[ACK][{(passed ? "PASS" : "FAIL")}] Button Test - {summary}";
        frameLog.Add(verdict);
        var message = string.Join(Environment.NewLine, frameLog);
        progress?.Report(verdict);
        try
        {
            _testLogService?.LogMessage(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            progress?.Report($"[WARN] Button Test - loi ghi file log: {ex.Message}");
        }

        var result = new TestStepResult { StepName = "Button Test", IsPassed = passed, Message = message };
        results.Add(result);
        return result;

        void ReportServoLine(string line)
        {
            frameLog.Add(line);
            progress?.Report(line);
        }
    }

    private async Task<bool> ReleaseButtonServoAsync(Action<string> report)
    {
        for (var attempt = 1; attempt <= ButtonServoReleaseAttempts; attempt++)
        {
            report($"[STEP] Servo Up - lan {attempt}/{ButtonServoReleaseAttempts}.");
            if (await SendButtonServoAsync(false, report, CancellationToken.None).ConfigureAwait(false))
            {
                _buttonServoNeedsRelease = false;
                return true;
            }
            if (attempt < ButtonServoReleaseAttempts)
                await Task.Delay(150).ConfigureAwait(false);
        }
        report("[WARN] Servo Up - chua nhan ACK nha hop le. Can kiem tra servo tren jig.");
        return false;
    }

    private async Task<bool> SendButtonServoAsync(bool pressed, Action<string> report, CancellationToken token)
    {
        var action = pressed ? "Down" : "Up";
        using var ackDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        ackDeadline.CancelAfter(ButtonServoAckTimeout);
        try
        {
            var response = await _g6tAdapter.SetButtonServoAsync(
                pressed, ackDeadline.Token, onDiagnostic: report).ConfigureAwait(false);
            ackDeadline.Token.ThrowIfCancellationRequested();
            report($"[TX][G6T] {ToHex(response.TxFrame)}");
            report($"[RX][G6T] {ToHex(response.RxFrame)}");
            var success = response.IsSuccess && response.CommandId == G6TCommandId.RelayOutput;
            report($"[ACK][{(success ? "PASS" : "FAIL")}] Servo {action} - Status=0x{(byte)response.Status:X2}");
            return success;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && ackDeadline.IsCancellationRequested)
        {
            report($"[ACK][FAIL] Servo {action} - timeout {ButtonServoAckTimeout.TotalSeconds:0.#}s");
            return false;
        }
        catch (Exception ex) when (ex is OperationCanceledException or HardwareException or IOException or
            InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            report($"[ACK][FAIL] Servo {action} - {ex.Message}");
            return false;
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

    /// <summary>
    /// Extract hex string từ message format: [TX][COM5] 1F 2F 3F ... hoặc [TX][G6T] 1F 2F 3F ...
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

        // Format: [TX][COM5] 1F 2F 3F FF ... hoặc [TX][G6T] 1F 2F 3F FF ...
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

    private static string FormatDetectorValue(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "<empty>";
        }

        var builder = new System.Text.StringBuilder();
        foreach (var ch in value)
        {
            builder.Append(ch == (char)1 ? "<SOH>" : ch);
        }

        return builder.ToString();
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

    /// <summary>
    /// Runs WDI Test for Button device.
    /// Sends Close WDI ON (0x04 01) command and detects 3 LEDs blink 1 time.
    /// </summary>
    private async Task<TestStepResult> RunWdiTestAsync(
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report("[STEP] WDI Test - lay anh nen truoc khi gui Close WDI ON (0x04 01).");
            progress?.Report("[ROI1][RESET]");
            var txHex = string.Empty;
            var rxHex = string.Empty;
            var ledBlinkResult = await _ledDetectionService.DetectButtonWdiLedColorsAsync(
                roi1,
                buttonRois,
                timeout: TimeSpan.FromSeconds(5),
                startWdi: async () =>
                {
                    var response = await _testOrchestrator.SetWdiAsync(true, ct).ConfigureAwait(false);
                    txHex = ToHex(response.TxFrame);
                    rxHex = ToHex(response.RxFrame);
                    progress?.Report($"[TX][G6T] {txHex}");
                    progress?.Report($"[RX][G6T] {rxHex}");
                    if (response.IsSuccess)
                        progress?.Report("[INFO] WDI - ACK PASS, detect ROI1 xanh duong, ROI2 vang, ROI3 do va 3 khung tat lien tiep.");
                    else
                        progress?.Report($"[INFO] WDI - Close WDI ON Status=0x{(byte)response.Status:X2}.");
                    return response.IsSuccess;
                },
                progress: progress,
                ct: ct).ConfigureAwait(false);

            if (ledBlinkResult.IsPassed)
            {
                var message = $"[ACK][PASS] WDI Test - Close WDI ON ACK PASS. {ledBlinkResult.Message}";
                progress?.Report(message);
                
                // Ghi log vào file - PASS
                _testLogService?.LogWdiTest(txHex, rxHex, isPassed: true);
                
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = true,
                    Message = $"[TX][G6T] {txHex}{Environment.NewLine}[RX][G6T] {rxHex}{Environment.NewLine}{message}",
                };
            }
            else
            {
                var message = $"[ACK][FAIL] WDI Test - {ledBlinkResult.Message}";
                progress?.Report(message);
                
                // Ghi log vào file - FAIL
                _testLogService?.LogWdiTest(txHex, rxHex, isPassed: false);
                
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = false,
                    Message = $"[TX][G6T] {txHex}{Environment.NewLine}[RX][G6T] {rxHex}{Environment.NewLine}{message}",
                };
            }
        }
        catch (OperationCanceledException)
        {
            var message = ct.IsCancellationRequested
                ? "[ACK][FAIL] WDI Test - canceled"
                : "[ACK][FAIL] WDI Test - timeout";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = "WDI Test",
                IsPassed = false,
                Message = message,
            };
        }
        catch (Exception ex)
        {
            var message = $"[ACK][FAIL] WDI Test - exception: {ex.Message}";
            _logger.LogError(ex, "{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = "WDI Test",
                IsPassed = false,
                Message = message,
            };
        }
        finally
        {
            // Always send Close WDI OFF after test (regardless of pass/fail)
            try
            {
                progress?.Report("[INFO] WDI Test cleanup: gui Close WDI OFF (0x04 00), cho ACK toi da 2s.");
                using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var closeWdiOffResponse = await _testOrchestrator.SetWdiAsync(false, cleanupCts.Token).ConfigureAwait(false);
                progress?.Report($"[TX][G6T] {ToHex(closeWdiOffResponse.TxFrame)}");
                progress?.Report($"[RX][G6T] {ToHex(closeWdiOffResponse.RxFrame)}");
                
                if (closeWdiOffResponse.IsSuccess)
                {
                    progress?.Report("[INFO] WDI Test cleanup: Close WDI OFF thanh cong.");
                }
                else
                {
                    progress?.Report($"[WARN] WDI Test cleanup: Close WDI OFF khong thanh cong, Status=0x{(byte)closeWdiOffResponse.Status:X2}");
                }
            }
            catch (Exception ex)
            {
                progress?.Report($"[WARN] WDI Test cleanup: Loi khi gui Close WDI OFF: {ex.Message}");
            }
        }
    }

}
