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

public class BellDeviceTestService : IBellDeviceTestService
{
    private readonly int _g6tBaudRate;
    private readonly int _detectorBaudRate;
    private readonly TimeSpan _ackTimeout;
    private readonly TimeSpan _detectorAckTimeout;
    private readonly TimeSpan _ledDetectTimeout;
    private readonly TimeSpan _ledDetectPollDelay;
    private readonly TestOrchestrator _testOrchestrator;
    private readonly IG6TAdapter _g6tAdapter;
    private readonly IDetectorAdapter _detectorAdapter;
    private readonly ICameraPreviewAppService _cameraPreview;
    private readonly ILedDetectionService _ledDetectionService;
    private readonly ILogger<BellDeviceTestService> _logger;

    public BellDeviceTestService(
        TestOrchestrator testOrchestrator,
        IG6TAdapter g6tAdapter,
        IDetectorAdapter detectorAdapter,
        ICameraPreviewAppService cameraPreview,
        ILedDetectionService ledDetectionService,
        ILogger<BellDeviceTestService> logger,
        int g6tBaudRate,
        int detectorBaudRate,
        TimeSpan ackTimeout,
        TimeSpan detectorAckTimeout,
        TimeSpan ledDetectTimeout,
        TimeSpan ledDetectPollDelay)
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
        _ledDetectPollDelay = ledDetectPollDelay;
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
        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chua chon DT COM.", nameof(detectorComPort));
        }

        if (_g6tAdapter.IsConnected && string.Equals(_g6tAdapter.ConnectedComPort, detectorComPort, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"DT COM trung voi G6T COM ({detectorComPort}). Hay chon cong khac.");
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
        CancellationToken ct = default)
    {
        var results = new List<TestStepResult>();

        // ========================================
        // Step 1: Ket noi G6T COM
        // ========================================
        if (string.IsNullOrWhiteSpace(g6tComPort))
        {
            throw new ArgumentException("Chua chon G6T COM.", nameof(g6tComPort));
        }

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[STEP] Ket noi G6T COM: {g6tComPort}");
        }

        // ========================================
        // Step 2: Ket noi DT COM (UART)
        // ========================================
        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chua chon DT COM.", nameof(detectorComPort));
        }

        if (!_detectorAdapter.IsConnected)
        {
            try
            {
                await _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                progress?.Report($"[STEP] Ket noi DT COM (UART): {detectorComPort} @ {_detectorBaudRate}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or HardwareException or UnauthorizedAccessException or IOException)
            {
                var message = $"[ACK][FAIL] DT COM (UART) - Khong mo duoc {detectorComPort}: {ex.Message}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "DT COM (UART)",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }
        }
        else
        {
            // Kiem tra xem DT COM da ket noi co dung cong khong
            if (!string.Equals(_detectorAdapter.ConnectedComPort, detectorComPort, StringComparison.OrdinalIgnoreCase))
            {
                var message = $"[ACK][FAIL] DT COM (UART) - Da ket noi {_detectorAdapter.ConnectedComPort}, khong phai {detectorComPort}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "DT COM (UART)",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }
            progress?.Report($"[STEP] DT COM (UART) da ket noi: {_detectorAdapter.ConnectedComPort}");
        }

        // ========================================
        // Step 3: Bat camera preview
        // ========================================
        if (!_cameraPreview.IsRunning)
        {
            _cameraPreview.StartPreview();
            progress?.Report("[STEP] Bat camera preview de detect LED ROI");
        }

        // ========================================
        // Step 4: G6T Power On + Camera detect LED ROI
        // ========================================
        progress?.Report("[STEP] Cap nguon: gui Power On toi G6T, cho ACK");
        progress?.Report("[STEP] LED ROI Detect: cho detect ROI3=Green+Orange, ROI2=Blue+Red");

        // 4a. G6T Power On
        TestStepResult powerOnResult;
        try
        {
            using var powerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            powerCts.CancelAfter(_ackTimeout);
            var response = await _testOrchestrator.PowerOnAsync(powerCts.Token).ConfigureAwait(false);
            var powerPassed = response.IsSuccess;
            var powerMessage = powerPassed
                ? "[ACK][PASS] Cap nguon - G6T ACK OK"
                : $"[ACK][FAIL] Cap nguon - G6T response: Status={response.Status}";
            progress?.Report(powerMessage);
            powerOnResult = new TestStepResult
            {
                StepName = "Cap nguon",
                IsPassed = powerPassed,
                Message = powerMessage,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HardwareException or InvalidOperationException)
        {
            var powerMessage = $"[ACK][FAIL] Cap nguon - {ex.Message}";
            progress?.Report(powerMessage);
            powerOnResult = new TestStepResult
            {
                StepName = "Cap nguon",
                IsPassed = false,
                Message = powerMessage,
            };
        }

        results.Add(powerOnResult);

        if (!powerOnResult.IsPassed)
        {
            progress?.Report("[ACK][FAIL] LED Test - dung flow vi G6T Power On that bai.");
            return results;
        }

        // 4b. Camera detect LED ROI (ROI2 va ROI3)
        progress?.Report("[STEP] LED Test: Camera detect ROI2 va ROI3");
        TestStepResult ledDetectResult;
        try
        {
            ledDetectResult = await _ledDetectionService.DetectBellLedColorsAsync(
                roi1,
                buttonRois,
                _ledDetectTimeout,
                _ledDetectPollDelay,
                progress,
                ct).ConfigureAwait(false);

            var ledTestMessage = ledDetectResult.IsPassed
                ? "[ACK][PASS] LED Test - Camera ROI PASS (ROI3=Green+Orange, ROI2=Blue+Red)"
                : $"[ACK][FAIL] LED Test - Camera ROI FAIL: {ledDetectResult.Message}";

            if (!ledDetectResult.IsPassed)
            {
                // FAIL - report ngay va dung flow
                progress?.Report(ledTestMessage);
                results.Add(new TestStepResult
                {
                    StepName = "LED Test",
                    IsPassed = false,
                    Message = ledTestMessage,
                });
                progress?.Report("[ACK][FAIL] LED Test - dung flow vi chua detect duoc LED.");
                return results;
            }

            // PASS - delay 1s truoc khi report
            progress?.Report("[INFO] LED Test PASS - delay 1s truoc khi hien thi ket qua");
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            
            // Sau khi delay, moi report PASS
            progress?.Report(ledTestMessage);
            results.Add(new TestStepResult
            {
                StepName = "LED Test",
                IsPassed = true,
                Message = ledTestMessage,
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            var ledTestMessage = $"[ACK][FAIL] LED Test - {ex.Message}";
            progress?.Report(ledTestMessage);
            results.Add(new TestStepResult
            {
                StepName = "LED Test",
                IsPassed = false,
                Message = ledTestMessage,
            });
            return results;
        }

        // ========================================
        // Step 5: Button Test (Test nut nhan thuong)
        // PC gui TestButton 0x02 toi G6T, cho ACK 15s. Retry 1 lan neu fail (khong delay).
        // ========================================
        progress?.Report("[STEP] Button Test: gui TestButton 0x02 toi G6T, cho ACK 15s (retry 1 lan)");

        TestStepResult buttonTestResult = null!;
        const int buttonMaxAttempts = 2;

        for (var buttonAttempt = 1; buttonAttempt <= buttonMaxAttempts; buttonAttempt++)
        {
            if (buttonAttempt > 1)
            {
                progress?.Report($"[INFO] Button Test - retry lan {buttonAttempt} ngay lap tuc");
            }

            // Gui TestButton (0x02) toi G6T
            try
            {
                using var buttonCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                buttonCts.CancelAfter(TimeSpan.FromSeconds(15));

                progress?.Report($"[DEBUG] Button Test - attempt {buttonAttempt}: Sending TestButton 0x02 command...");
                var g6tResponse = await _testOrchestrator.TestButtonBuzzerAsync(buttonCts.Token).ConfigureAwait(false);
                
                // Log chi tiet ban tin nhan duoc
                progress?.Report($"[DEBUG] Button Test RX - Port: {g6tResponse.ComPort}, IsOpen: {g6tResponse.IsOpen}");
                progress?.Report($"[DEBUG] Button Test TX Frame: {BitConverter.ToString(g6tResponse.TxFrame).Replace("-", " ")}");
                progress?.Report($"[DEBUG] Button Test RX Frame: {BitConverter.ToString(g6tResponse.RxFrame).Replace("-", " ")}");
                progress?.Report($"[DEBUG] Button Test Response - CommandId: 0x{(byte)g6tResponse.CommandId:X2} (expected: 0x02), Status: 0x{(byte)g6tResponse.Status:X2}, IsSuccess: {g6tResponse.IsSuccess}");
                
                var passed = g6tResponse.IsSuccess;
                
                // Chi report ket qua khi PASS hoac da het retry
                if (passed)
                {
                    var message = $"[ACK][PASS] Button Test - G6T TestButton 0x02 ACK OK (CommandId=0x{(byte)g6tResponse.CommandId:X2}, Status=0x{(byte)g6tResponse.Status:X2})\r\n[TX] [G6T] {BitConverter.ToString(g6tResponse.TxFrame).Replace("-", " ")}\r\n[RX] [G6T] {BitConverter.ToString(g6tResponse.RxFrame).Replace("-", " ")}";
                    progress?.Report(message);
                    buttonTestResult = new TestStepResult
                    {
                        StepName = "Button Test",
                        IsPassed = true,
                        Message = message,
                    };
                    break;
                }
                else
                {
                    // Neu chua het retry, chi log INFO, chua report FAIL
                    if (buttonAttempt < buttonMaxAttempts)
                    {
                        progress?.Report($"[INFO] Button Test - lan thu {buttonAttempt} that bai, CommandId=0x{(byte)g6tResponse.CommandId:X2}, Status=0x{(byte)g6tResponse.Status:X2}");
                        progress?.Report($"[DEBUG] TX: {BitConverter.ToString(g6tResponse.TxFrame).Replace("-", " ")}");
                        progress?.Report($"[DEBUG] RX: {BitConverter.ToString(g6tResponse.RxFrame).Replace("-", " ")}");
                    }
                    else
                    {
                        // Da het retry, report FAIL
                        var message = $"[ACK][FAIL] Button Test - G6T response: CommandId=0x{(byte)g6tResponse.CommandId:X2}, Status=0x{(byte)g6tResponse.Status:X2}\r\n[TX] [G6T] {BitConverter.ToString(g6tResponse.TxFrame).Replace("-", " ")}\r\n[RX] [G6T] {BitConverter.ToString(g6tResponse.RxFrame).Replace("-", " ")}";
                        progress?.Report(message);
                        buttonTestResult = new TestStepResult
                        {
                            StepName = "Button Test",
                            IsPassed = false,
                            Message = message,
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HardwareException or InvalidOperationException)
            {
                // Log chi tiet exception
                progress?.Report($"[DEBUG] Button Test Exception - Type: {ex.GetType().Name}, Message: {ex.Message}");
                if (ex.InnerException != null)
                {
                    progress?.Report($"[DEBUG] Button Test InnerException - Type: {ex.InnerException.GetType().Name}, Message: {ex.InnerException.Message}");
                }
                
                // Neu chua het retry, chi log INFO, chua report FAIL
                if (buttonAttempt < buttonMaxAttempts)
                {
                    progress?.Report($"[INFO] Button Test - lan thu {buttonAttempt} that bai: {ex.Message}");
                }
                else
                {
                    // Da het retry, report FAIL
                    var message = $"[ACK][FAIL] Button Test - G6T TestButton 0x02: {ex.Message}";
                    progress?.Report(message);
                    buttonTestResult = new TestStepResult
                    {
                        StepName = "Button Test",
                        IsPassed = false,
                        Message = message,
                    };
                }
            }
        }

        results.Add(buttonTestResult);

        if (!buttonTestResult.IsPassed)
        {
            progress?.Report("[ACK][FAIL] Button Test - dung flow vi Button Test that bai.");
            return results;
        }

        // ========================================
        // Step 6: Device Test (LoRa, Battery, 5V) - G6T Protocol cho Bell
        // PC gui frame 0x07 toi G6T, nhan response voi error code
        // Neu fail, retry 5 lan, moi lan cach nhau 3s
        // ========================================
        progress?.Report("[STEP] Device Test: gui command 0x07 toi G6T, cho ACK (retry 5 lan neu fail)");

        TestStepResult deviceTestResult = null!;
        const int deviceMaxAttempts = 5;
        const int deviceRetryDelaySeconds = 3;

        for (var deviceAttempt = 1; deviceAttempt <= deviceMaxAttempts; deviceAttempt++)
        {
            if (deviceAttempt > 1)
            {
                progress?.Report($"[INFO] Device Test - retry lan {deviceAttempt}, delay {deviceRetryDelaySeconds}s...");
                await Task.Delay(TimeSpan.FromSeconds(deviceRetryDelaySeconds), ct).ConfigureAwait(false);
            }

            try
            {
                using var deviceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deviceCts.CancelAfter(_detectorAckTimeout);
                
                // Gui command 0x07 (EmergencyButton) toi G6T
                var command = new G6TCommand
                {
                    CommandId = G6TCommandId.EmergencyButton,
                    Data = new byte[] { 0x00 },
                };
                
                progress?.Report($"[STEP] Device Test (attempt {deviceAttempt}): gui frame 1F 2F 3F FF 00 07 00 E8 toi G6T");
                var response = await _g6tAdapter.SendCommandAsync(command, deviceCts.Token).ConfigureAwait(false);
                
                // Log TX va RX frame
                progress?.Report($"[DEBUG] Device Test TX Frame: {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
                progress?.Report($"[DEBUG] Device Test RX Frame: {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");
                
                // Parse error code tu response
                // Response format: 1F 2F 3F FF 01 07 <ErrorCode> <BCC>
                // ErrorCode: 0x00 = ALL OK, 0x01 = LoRa fail, 0x02 = Battery fail, 0x04 = 5V fail
                // PASS: Chi FAIL khi co loi LoRa (bit 0x01)
                // FAIL: Error = 0x01 (LoRa only) hoac 0x03 (LoRa + Battery)
                var errorCode = response.RxFrame.Length >= 7 ? response.RxFrame[6] : (byte)0xFF;
                
                var hasLoraError = (errorCode & 0x01) != 0;
                var passed = !hasLoraError; // Chi FAIL khi co loi LoRa
                
                string deviceMessage;
                if (passed)
                {
                    // Parse chi tiet cac loi (neu co) nhung van PASS
                    var warnings = new List<string>();
                    if ((errorCode & 0x02) != 0) warnings.Add("Battery FAIL");
                    if ((errorCode & 0x04) != 0) warnings.Add("5V FAIL");
                    
                    if (errorCode == 0x00)
                    {
                        deviceMessage = $"[ACK][PASS] Device Test - LoRa OK, Battery OK, 5V OK (Error=0x00)\r\n[TX] [G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}\r\n[RX] [G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}";
                    }
                    else
                    {
                        var warningDetail = string.Join(", ", warnings);
                        deviceMessage = $"[ACK][PASS] Device Test - LoRa OK (Error=0x{errorCode:X2}: {warningDetail} - ignored)\r\n[TX] [G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}\r\n[RX] [G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}";
                    }
                    
                    progress?.Report(deviceMessage);
                    deviceTestResult = new TestStepResult
                    {
                        StepName = "Device Test",
                        IsPassed = true,
                        Message = deviceMessage,
                    };
                    break; // PASS - thoat khoi loop
                }
                else
                {
                    // Co loi LoRa - FAIL
                    var errors = new List<string>();
                    errors.Add("LoRa FAIL");
                    if ((errorCode & 0x02) != 0) errors.Add("Battery FAIL");
                    if ((errorCode & 0x04) != 0) errors.Add("5V FAIL");
                    
                    var errorDetail = string.Join(", ", errors);
                    
                    // Neu chua het retry, chi log INFO
                    if (deviceAttempt < deviceMaxAttempts)
                    {
                        progress?.Report($"[INFO] Device Test - lan thu {deviceAttempt} that bai: Error=0x{errorCode:X2} ({errorDetail})");
                    }
                    else
                    {
                        // Da het retry, report FAIL
                        deviceMessage = $"[ACK][FAIL] Device Test - Error=0x{errorCode:X2}: {errorDetail}";
                        progress?.Report(deviceMessage);
                        deviceTestResult = new TestStepResult
                        {
                            StepName = "Device Test",
                            IsPassed = false,
                            Message = deviceMessage,
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HardwareException or InvalidOperationException or InvalidDataException)
            {
                // Neu chua het retry, chi log INFO
                if (deviceAttempt < deviceMaxAttempts)
                {
                    progress?.Report($"[INFO] Device Test - lan thu {deviceAttempt} that bai: {ex.Message}");
                }
                else
                {
                    // Da het retry, report FAIL
                    var deviceMessage = $"[ACK][FAIL] Device Test - {ex.Message}";
                    progress?.Report(deviceMessage);
                    deviceTestResult = new TestStepResult
                    {
                        StepName = "Device Test",
                        IsPassed = false,
                        Message = deviceMessage,
                    };
                }
            }
        }

        results.Add(deviceTestResult);

        return results;
    }

    public async Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var results = new List<TestStepResult>();
        var restoreAckTimeout = TimeSpan.FromSeconds(2);

        // Send PowerOff
        progress?.Report("[STEP] RESET: gui lenh Cap nguon OFF, cho ACK 2s");
        try
        {
            using var powerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            powerCts.CancelAfter(restoreAckTimeout);
            var response = await _testOrchestrator.PowerOffAsync(powerCts.Token).ConfigureAwait(false);
            var passed = response.IsSuccess;
            var message = passed
                ? "[ACK][PASS] Reset PowerOff - G6T ACK OK"
                : $"[ACK][FAIL] Reset PowerOff - G6T response: Status={response.Status}";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "Reset PowerOff",
                IsPassed = passed,
                Message = message,
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HardwareException or InvalidOperationException)
        {
            var message = $"[ACK][FAIL] Reset PowerOff - {ex.Message}";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "Reset PowerOff",
                IsPassed = false,
                Message = message,
            });
        }

        return results;
    }

    /// <summary>
    /// Not applicable for Bell device.
    /// </summary>
    public Task<IReadOnlyList<TestStepResult>> RunAfterFlashAsync(
        string g6tComPort,
        string detectorComPort,
        string deviceType,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        throw new NotSupportedException("Bell device does not use RunAfterFlashAsync.");
    }

    public async Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        // Immediately put DUT into safe initial state after connect without blocking on ACK.
        var powerOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.PowerControl,
            Data = new byte[] { (byte)G6TPowerState.Off },
        };

        progress?.Report("[STEP] RESET: gui lenh Cap nguon OFF (no-ack)");
        await _g6tAdapter.SendCommandNoAckAsync(powerOffCommand, ct).ConfigureAwait(false);

        var calibOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.SetCalibPin,
            Data = new[] { (byte)G6TCalibPinState.Unset },
        };

        progress?.Report("[STEP] RESET: gui lenh Set Calib Pin OFF (no-ack)");
        await _g6tAdapter.SendCommandNoAckAsync(calibOffCommand, ct).ConfigureAwait(false);

        var uartOffCommand = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new byte[] { 0x05, 0x00 },
        };

        progress?.Report("[STEP] RESET: gui lenh UART OFF (no-ack)");
        await _g6tAdapter.SendCommandNoAckAsync(uartOffCommand, ct).ConfigureAwait(false);
    }
}
