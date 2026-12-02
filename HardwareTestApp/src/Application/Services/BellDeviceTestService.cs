using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Exceptions;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FCT.G6T.Application.Services;

public class BellDeviceTestService : IBellDeviceTestService
{
    private const bool SkipWifiConfigTemporarily = false;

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
    private readonly IQrCodeScanService _qrCodeScanService;
    private readonly BellRS485Service? _rs485Service;
    private readonly BellWifiConfig? _wifiConfig;
    private readonly BellTestSettings _testSettings;
    private readonly ILogger<BellDeviceTestService> _logger;

    public BellDeviceTestService(
        TestOrchestrator testOrchestrator,
        IG6TAdapter g6tAdapter,
        IDetectorAdapter detectorAdapter,
        ICameraPreviewAppService cameraPreview,
        ILedDetectionService ledDetectionService,
        IQrCodeScanService qrCodeScanService,
        ILogger<BellDeviceTestService> logger,
        int g6tBaudRate,
        int detectorBaudRate,
        TimeSpan ackTimeout,
        TimeSpan detectorAckTimeout,
        TimeSpan ledDetectTimeout,
        TimeSpan ledDetectPollDelay,
        BellRS485Service? rs485Service = null,
        BellWifiConfig? wifiConfig = null)
    {
        _testOrchestrator = testOrchestrator;
        _g6tAdapter = g6tAdapter;
        _detectorAdapter = detectorAdapter;
        _cameraPreview = cameraPreview;
        _ledDetectionService = ledDetectionService;
        _qrCodeScanService = qrCodeScanService;
        _logger = logger;
        _g6tBaudRate = g6tBaudRate;
        _detectorBaudRate = detectorBaudRate;
        _testSettings = wifiConfig?.TestSettings ?? new BellTestSettings();
        _ackTimeout = _testSettings.G6tCommandAckTimeoutMs is int ackTimeoutMs
            ? TimeSpan.FromMilliseconds(ackTimeoutMs)
            : ackTimeout;
        _detectorAckTimeout = detectorAckTimeout;
        _ledDetectTimeout = _testSettings.LedDetectTimeoutMs is int ledTimeoutMs
            ? TimeSpan.FromMilliseconds(ledTimeoutMs)
            : ledDetectTimeout;
        _ledDetectPollDelay = _testSettings.LedDetectPollDelayMs is int ledPollDelayMs
            ? TimeSpan.FromMilliseconds(ledPollDelayMs)
            : ledDetectPollDelay;
        _rs485Service = rs485Service;
        _wifiConfig = wifiConfig;
    }

    public bool IsConnected => _g6tAdapter.IsConnected;
    
    public bool IsDetectorConnected => _rs485Service?.IsConnected ?? _detectorAdapter.IsConnected;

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

        if (_rs485Service is not null)
        {
            var rs485BaudRate = _wifiConfig?.Rs485Settings.BaudRate > 0
                ? _wifiConfig.Rs485Settings.BaudRate
                : _detectorBaudRate;
            return _rs485Service.ConnectAsync(detectorComPort, rs485BaudRate, ct);
        }

        return _detectorAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct);
    }

    public Task DisconnectDetectorAsync(CancellationToken ct = default)
    {
        if (_rs485Service is not null)
        {
            return _rs485Service.DisconnectAsync(ct);
        }

        return _detectorAdapter.DisconnectAsync(ct);
    }

    public async Task<IReadOnlyList<TestStepResult>> SendBellCleanupAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var results = new List<TestStepResult>();
        var cleanupTimeout = TimeSpan.FromMilliseconds(_testSettings.CleanupAckTimeoutMs);

        progress?.Report("[CLEANUP] Bell: gui lenh tat tat ca cac nut ButtonBell.");

        // Turn off ButtonBell1
        try
        {
            progress?.Report("[CLEANUP] Gui G6T: ButtonBell1 OFF");
            using var cts1 = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts1.CancelAfter(cleanupTimeout);
            var response1 = await _testOrchestrator.ButtonBell1OffAsync(cts1.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response1.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response1.RxFrame).Replace("-", " ")}");
            
            var message1 = response1.IsSuccess
                ? "[ACK][PASS] ButtonBell1 OFF - G6T ACK OK"
                : $"[ACK][FAIL] ButtonBell1 OFF - G6T Status=0x{(byte)response1.Status:X2}";
            progress?.Report(message1);
            
            results.Add(new TestStepResult
            {
                StepName = "ButtonBell1 OFF",
                IsPassed = response1.IsSuccess,
                Message = message1,
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException)
        {
            var message = $"[ACK][FAIL] ButtonBell1 OFF - {ex.Message}";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "ButtonBell1 OFF",
                IsPassed = false,
                Message = message,
            });
        }

        // Delay giữa các lệnh để G6T kịp xử lý
        var cleanupDelay = _wifiConfig?.TestDelays.CleanupCommandInterval ?? 500;
        await Task.Delay(cleanupDelay, ct).ConfigureAwait(false);

        // Turn off ButtonBell2
        try
        {
            progress?.Report("[CLEANUP] Gui G6T: ButtonBell2 OFF");
            using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts2.CancelAfter(cleanupTimeout);
            var response2 = await _testOrchestrator.ButtonBell2OffAsync(cts2.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response2.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response2.RxFrame).Replace("-", " ")}");
            
            var message2 = response2.IsSuccess
                ? "[ACK][PASS] ButtonBell2 OFF - G6T ACK OK"
                : $"[ACK][FAIL] ButtonBell2 OFF - G6T Status=0x{(byte)response2.Status:X2}";
            progress?.Report(message2);
            
            results.Add(new TestStepResult
            {
                StepName = "ButtonBell2 OFF",
                IsPassed = response2.IsSuccess,
                Message = message2,
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException)
        {
            var message = $"[ACK][FAIL] ButtonBell2 OFF - {ex.Message}";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "ButtonBell2 OFF",
                IsPassed = false,
                Message = message,
            });
        }

        // Turn off ButtonBell3
        try
        {
            progress?.Report("[CLEANUP] Gui G6T: ButtonBell3 OFF");
            using var cts3 = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts3.CancelAfter(cleanupTimeout);
            var response3 = await _testOrchestrator.ButtonBell3OffAsync(cts3.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response3.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response3.RxFrame).Replace("-", " ")}");
            
            var message3 = response3.IsSuccess
                ? "[ACK][PASS] ButtonBell3 OFF - G6T ACK OK"
                : $"[ACK][FAIL] ButtonBell3 OFF - G6T Status=0x{(byte)response3.Status:X2}";
            progress?.Report(message3);
            
            results.Add(new TestStepResult
            {
                StepName = "ButtonBell3 OFF",
                IsPassed = response3.IsSuccess,
                Message = message3,
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException)
        {
            var message = $"[ACK][FAIL] ButtonBell3 OFF - {ex.Message}";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "ButtonBell3 OFF",
                IsPassed = false,
                Message = message,
            });
        }

        progress?.Report("[CLEANUP] Bell: hoan tat gui lenh tat nut.");

        // Delay trước khi gửi Close WDI OFF
        await Task.Delay(cleanupDelay, ct).ConfigureAwait(false);

        // Turn off Close WDI
        try
        {
            progress?.Report("[CLEANUP] Gui G6T: Close WDI OFF (0x04 00)");
            using var ctsWdi = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ctsWdi.CancelAfter(cleanupTimeout);
            var responseWdi = await _testOrchestrator.SetWdiAsync(false, ctsWdi.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(responseWdi.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(responseWdi.RxFrame).Replace("-", " ")}");
            
            var messageWdi = responseWdi.IsSuccess
                ? "[ACK][PASS] Close WDI OFF - G6T ACK OK"
                : $"[ACK][FAIL] Close WDI OFF - G6T Status=0x{(byte)responseWdi.Status:X2}";
            progress?.Report(messageWdi);
            
            results.Add(new TestStepResult
            {
                StepName = "Close WDI OFF",
                IsPassed = responseWdi.IsSuccess,
                Message = messageWdi,
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException)
        {
            var message = $"[ACK][FAIL] Close WDI OFF - {ex.Message}";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "Close WDI OFF",
                IsPassed = false,
                Message = message,
            });
        }

        progress?.Report("[CLEANUP] Bell: hoan tat cleanup.");
        return results;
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
        return await RunStartSequenceCoreAsync(
            g6tComPort,
            detectorComPort,
            roi1,
            deviceType,
            buttonRois,
            QrScanMode.NoUse,
            null,
            progress,
            ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TestStepResult>> RunStartSequenceWithQrAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois,
        QrScanMode qrScanMode,
        string? qrComPort,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await RunStartSequenceCoreAsync(
            g6tComPort,
            detectorComPort,
            roi1,
            deviceType,
            buttonRois,
            qrScanMode,
            qrComPort,
            progress,
            ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<TestStepResult>> RunStartSequenceCoreAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois,
        QrScanMode qrScanMode,
        string? qrComPort,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var results = new List<TestStepResult>();
        string? scannedQrCode = null;

        progress?.Report("========================================");
        progress?.Report("   CHUONG DEN (BELL) - BAI TEST MOI");
        progress?.Report("========================================");
        progress?.Report("");

        if (qrScanMode == QrScanMode.Use)
        {
            progress?.Report("[STEP 1] QR Scan");
            progress?.Report("----------------------------------------");

            if (string.IsNullOrWhiteSpace(qrComPort))
            {
                var message = "[ACK][FAIL] QR Scan - Chua chon QR COM.";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "QR Scan",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }

            QrScanResult qrScanResult;
            try
            {
                progress?.Report("[STEP] QR: bat dau quet, timeout theo cau hinh QR.");
                qrScanResult = await _qrCodeScanService
                    .RunStartScanAsync(qrScanMode, qrComPort, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
            {
                var message = $"[ACK][FAIL] QR Scan - {ex.Message}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "QR Scan",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }

            if (!qrScanResult.IsScanned || qrScanResult.Data is null)
            {
                var message = $"[ACK][FAIL] QR Scan - {qrScanResult.Message}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "QR Scan",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }

            scannedQrCode = qrScanResult.Data.Value;
            var qrScanMessage = $"[ACK][PASS] QR Scan - QR={scannedQrCode}";
            progress?.Report(qrScanMessage);
            results.Add(new TestStepResult
            {
                StepName = "QR Scan",
                IsPassed = true,
                Message = qrScanMessage,
            });

            progress?.Report("");
        }
        else
        {
            progress?.Report("[INFO] QR No use: bo qua QR Scan/SET_QRCODE.");
        }

        // ========================================
        // Step 2: Ket noi G6T COM
        // ========================================
        progress?.Report("[STEP 2] Ket noi G6T COM va Power On");
        progress?.Report("----------------------------------------");
        
        if (string.IsNullOrWhiteSpace(g6tComPort))
        {
            throw new ArgumentException("Chua chon G6T COM.", nameof(g6tComPort));
        }

        if (!_g6tAdapter.IsConnected)
        {
            await _g6tAdapter.ConnectAsync(g6tComPort, _g6tBaudRate, ct).ConfigureAwait(false);
            progress?.Report($"[INFO] Ket noi G6T COM thanh cong: {g6tComPort} @ {_g6tBaudRate} baud");
        }
        else
        {
            progress?.Report($"[INFO] G6T COM da ket noi: {_g6tAdapter.ConnectedComPort}");
        }

        // ========================================
        // Step 3: G6T Power On
        // ========================================
        progress?.Report("[SENDING] Gui lenh Power On toi G6T...");

        TestStepResult powerOnResult;
        try
        {
            using var powerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            powerCts.CancelAfter(_ackTimeout);
            var response = await _testOrchestrator.PowerOnAsync(powerCts.Token).ConfigureAwait(false);
            
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");
            
            var powerPassed = response.IsSuccess;
            var powerMessage = powerPassed
                ? "[ACK][PASS] Power On - G6T ACK OK, chuong den da duoc cap nguon"
                : $"[ACK][FAIL] Power On - G6T response: Status={response.Status}";
            
            progress?.Report(powerMessage);
            
            powerOnResult = new TestStepResult
            {
                StepName = "G6T Power On",
                IsPassed = powerPassed,
                Message = powerMessage,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HardwareException or InvalidOperationException)
        {
            var powerMessage = $"[ACK][FAIL] Power On - {ex.Message}";
            progress?.Report(powerMessage);
            powerOnResult = new TestStepResult
            {
                StepName = "G6T Power On",
                IsPassed = false,
                Message = powerMessage,
            };
        }

        results.Add(powerOnResult);

        if (!powerOnResult.IsPassed)
        {
            progress?.Report("");
            progress?.Report("[STOP] Dung flow vi G6T Power On that bai.");
            progress?.Report("========================================");
            return results;
        }

        var afterPowerOnDelay = _wifiConfig?.TestDelays.AfterPowerOn ?? 500;
        progress?.Report($"[INFO] Delay {afterPowerOnDelay}ms de cho chuong den khoi dong...");
        await Task.Delay(afterPowerOnDelay, ct).ConfigureAwait(false);
        progress?.Report("");

        // ========================================
        // Step 4: Ket noi DT COM (RS485)
        // ========================================
        progress?.Report("[STEP 3] Mo RS485 va chay LED Test");
        progress?.Report("----------------------------------------");

        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chua chon DT COM.", nameof(detectorComPort));
        }

        // ========================================
        // Step 5: RS485 handshake, tam bo qua WiFi, sau do LED Test
        // ========================================
        if (_rs485Service != null && _wifiConfig != null)
        {
            var testSequence = _wifiConfig.TestSequence;
            progress?.Report("[STEP] ========== RS485 HANDSHAKE ==========");
            
            // 5a. Ket noi RS485 neu chua ket noi
            if (!_rs485Service.IsConnected)
            {
                try
                {
                    if (_detectorAdapter.IsConnected)
                    {
                        progress?.Report("[INFO] DT COM dang mo o DetectorAdapter, dong lai de chuyen sang RS485.");
                        await _detectorAdapter.DisconnectAsync(ct).ConfigureAwait(false);
                    }

                    await _rs485Service.ConnectAsync(
                        detectorComPort, 
                        _wifiConfig.Rs485Settings.BaudRate, 
                        ct).ConfigureAwait(false);
                    progress?.Report($"[INFO] RS485 ket noi thanh cong: {detectorComPort} @ {_wifiConfig.Rs485Settings.BaudRate} baud");
                }
                catch (Exception ex)
                {
                    var message = $"[ACK][FAIL] RS485 Connect - {ex.Message}";
                    progress?.Report(message);
                    results.Add(new TestStepResult
                    {
                        StepName = "RS485 Connect",
                        IsPassed = false,
                        Message = message,
                    });
                    return results;
                }
            }

            // 5b. Handshake de lay Gateway Serial
            TestStepResult handshakeResult;
            try
            {
                var serial = await _rs485Service.HandshakeAsync(progress, ct).ConfigureAwait(false);
                var message = $"[ACK][PASS] RS485 Handshake - Gateway Serial: {serial}";
                progress?.Report(message);
                handshakeResult = new TestStepResult
                {
                    StepName = "RS485 Handshake",
                    IsPassed = true,
                    Message = message,
                };
            }
            catch (Exception ex)
            {
                var message = $"[ACK][FAIL] RS485 Handshake - {ex.Message}";
                progress?.Report(message);
                handshakeResult = new TestStepResult
                {
                    StepName = "RS485 Handshake",
                    IsPassed = false,
                    Message = message,
                };
                results.Add(handshakeResult);
                return results;
            }

            results.Add(handshakeResult);

            if (!string.IsNullOrEmpty(scannedQrCode))
            {
                progress?.Report("[STEP 4.2] SET_QRCODE qua RS485");

                TestStepResult setQrResult;
                try
                {
                    setQrResult = await _rs485Service.SetQrCodeAsync(scannedQrCode, progress, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
                {
                    var message = $"[ACK][FAIL] Set QR Code - {ex.Message}";
                    progress?.Report(message);
                    setQrResult = new TestStepResult
                    {
                        StepName = "Set QR Code",
                        IsPassed = false,
                        Message = message,
                    };
                }

                results.Add(setQrResult);

                if (!setQrResult.IsPassed)
                {
                    progress?.Report("[ACK][FAIL] Dung flow vi Set QR Code that bai.");
                    return results;
                }
            }

            if (SkipWifiConfigTemporarily || !testSequence.EnableWifiConfig)
            {
                progress?.Report("[INFO] WiFi Config/Verify dang tam khoa - bo qua va chay LED Test.");
            }
            else
            {
                // 5c. Cau hinh WiFi
                var wifiProfile = _wifiConfig.WifiProfiles.FirstOrDefault(p => p.IsDefault)
                                  ?? _wifiConfig.WifiProfiles.FirstOrDefault();

                if (wifiProfile != null)
                {
                    TestStepResult wifiConfigResult;
                    try
                    {
                        progress?.Report($"[STEP] Cau hinh WiFi: SSID='{wifiProfile.Ssid}'");
                        var success = await _rs485Service.SetWifiInfoAsync(
                            wifiProfile.Ssid,
                            wifiProfile.Password,
                            progress,
                            ct).ConfigureAwait(false);

                        var message = success
                            ? $"[ACK][PASS] WiFi Config - SSID: {wifiProfile.Ssid}"
                            : $"[ACK][FAIL] WiFi Config - Gateway khong nhan cau hinh";

                        progress?.Report(message);
                        wifiConfigResult = new TestStepResult
                        {
                            StepName = "WiFi Config",
                            IsPassed = success,
                            Message = message,
                        };

                        if (_wifiConfig.Logging.LogWifiConfig)
                        {
                            progress?.Report($"[INFO] WiFi Profile: {wifiProfile.Name} - {wifiProfile.Description}");
                        }
                    }
                    catch (Exception ex)
                    {
                        var message = $"[ACK][FAIL] WiFi Config - {ex.Message}";
                        progress?.Report(message);
                        wifiConfigResult = new TestStepResult
                        {
                            StepName = "WiFi Config",
                            IsPassed = false,
                            Message = message,
                        };
                    }

                    results.Add(wifiConfigResult);

                    if (!wifiConfigResult.IsPassed)
                    {
                        progress?.Report("[ACK][FAIL] Dung flow vi WiFi Config that bai.");
                        return results;
                    }

                    var afterWifiConfigDelay = _wifiConfig.TestDelays.AfterWifiConfig;
                    progress?.Report($"[INFO] Delay {afterWifiConfigDelay}ms de cho Gateway xu ly WiFi config...");
                    await Task.Delay(afterWifiConfigDelay, ct).ConfigureAwait(false);

                    // 5d. Cau hinh Certificate (neu co) - Phai goi TRUOC khi set server
                    if (testSequence.EnableServerConfig && !string.IsNullOrEmpty(_wifiConfig.ServerConfig.DefaultUri))
                    {
                        // Gửi CA Certificate nếu có
                        if (!string.IsNullOrEmpty(_wifiConfig.ServerConfig.CaCertPath))
                        {
                            TestStepResult caCertResult;
                            try
                            {
                                progress?.Report($"[STEP] Dang gui CA Certificate: {_wifiConfig.ServerConfig.CaCertPath}");
                                
                                // Đọc file cert
                                var caCertContent = await System.IO.File.ReadAllTextAsync(
                                    _wifiConfig.ServerConfig.CaCertPath, 
                                    ct).ConfigureAwait(false);

                                // Gửi qua RS485
                                var success = await _rs485Service.SetCertificateAsync(
                                    "ca",
                                    caCertContent,
                                    progress,
                                    ct).ConfigureAwait(false);

                                var message = success
                                    ? $"[ACK][PASS] CA Certificate - Da gui thanh cong"
                                    : $"[ACK][FAIL] CA Certificate - Gateway khong nhan cert";

                                progress?.Report(message);
                                caCertResult = new TestStepResult
                                {
                                    StepName = "CA Certificate",
                                    IsPassed = success,
                                    Message = message,
                                };
                            }
                            catch (System.IO.FileNotFoundException)
                            {
                                var message = $"[ACK][WARN] CA Certificate - File khong ton tai: {_wifiConfig.ServerConfig.CaCertPath}";
                                progress?.Report(message);
                                caCertResult = new TestStepResult
                                {
                                    StepName = "CA Certificate",
                                    IsPassed = true, // Không coi là lỗi nghiêm trọng
                                    Message = message,
                                };
                            }
                            catch (Exception ex)
                            {
                                var message = $"[ACK][FAIL] CA Certificate - {ex.Message}";
                                progress?.Report(message);
                                caCertResult = new TestStepResult
                                {
                                    StepName = "CA Certificate",
                                    IsPassed = false,
                                    Message = message,
                                };
                            }

                            results.Add(caCertResult);
                        }

                        // Gửi Client Certificate nếu có
                        if (!string.IsNullOrEmpty(_wifiConfig.ServerConfig.ClientCertPath))
                        {
                            try
                            {
                                progress?.Report($"[STEP] Dang gui Client Certificate: {_wifiConfig.ServerConfig.ClientCertPath}");
                                var clientCertContent = await System.IO.File.ReadAllTextAsync(
                                    _wifiConfig.ServerConfig.ClientCertPath,
                                    ct).ConfigureAwait(false);

                                var success = await _rs485Service.SetCertificateAsync(
                                    "client",
                                    clientCertContent,
                                    progress,
                                    ct).ConfigureAwait(false);

                                progress?.Report(success
                                    ? "[ACK][PASS] Client Certificate - OK"
                                    : "[ACK][FAIL] Client Certificate - Failed");
                            }
                            catch (Exception ex)
                            {
                                progress?.Report($"[ACK][WARN] Client Certificate - {ex.Message}");
                            }
                        }

                        // Gửi Private Key nếu có
                        if (!string.IsNullOrEmpty(_wifiConfig.ServerConfig.ClientKeyPath))
                        {
                            try
                            {
                                progress?.Report($"[STEP] Dang gui Client Private Key: {_wifiConfig.ServerConfig.ClientKeyPath}");
                                var keyContent = await System.IO.File.ReadAllTextAsync(
                                    _wifiConfig.ServerConfig.ClientKeyPath,
                                    ct).ConfigureAwait(false);

                                var success = await _rs485Service.SetCertificateAsync(
                                    "key",
                                    keyContent,
                                    progress,
                                    ct).ConfigureAwait(false);

                                progress?.Report(success
                                    ? "[ACK][PASS] Client Private Key - OK"
                                    : "[ACK][FAIL] Client Private Key - Failed");
                            }
                            catch (Exception ex)
                            {
                                progress?.Report($"[ACK][WARN] Client Private Key - {ex.Message}");
                            }
                        }
                    }

                    // 5e. Cau hinh Server/MQTT (sau khi da gui cert)
                    if (testSequence.EnableServerConfig && !string.IsNullOrEmpty(_wifiConfig.ServerConfig.DefaultUri))
                    {
                        TestStepResult serverConfigResult;
                        try
                        {
                            progress?.Report($"[STEP] Cau hinh Server: URI='{_wifiConfig.ServerConfig.DefaultUri}'");
                            var success = await _rs485Service.SetServerInfoAsync(
                                _wifiConfig.ServerConfig.DefaultUri,
                                _wifiConfig.ServerConfig.Username,
                                _wifiConfig.ServerConfig.Password,
                                progress,
                                ct).ConfigureAwait(false);

                            var message = success
                                ? $"[ACK][PASS] Server Config - URI: {_wifiConfig.ServerConfig.DefaultUri}"
                                : $"[ACK][FAIL] Server Config - Gateway khong nhan cau hinh";

                            progress?.Report(message);
                            serverConfigResult = new TestStepResult
                            {
                                StepName = "Server Config",
                                IsPassed = success,
                                Message = message,
                            };
                        }
                        catch (Exception ex)
                        {
                            var message = $"[ACK][FAIL] Server Config - {ex.Message}";
                            progress?.Report(message);
                            serverConfigResult = new TestStepResult
                            {
                                StepName = "Server Config",
                                IsPassed = false,
                                Message = message,
                            };
                        }

                        results.Add(serverConfigResult);

                        if (!serverConfigResult.IsPassed)
                        {
                            progress?.Report("[ACK][FAIL] Dung flow vi Server Config that bai.");
                            return results;
                        }

                        var afterServerConfigDelay = _wifiConfig.TestDelays.AfterServerConfig;
                        progress?.Report($"[INFO] Delay {afterServerConfigDelay}ms de cho Gateway xu ly Server config...");
                        await Task.Delay(afterServerConfigDelay, ct).ConfigureAwait(false);
                    }

                    progress?.Report("[STEP] ========== HOAN THANH CAU HINH WIFI ==========");
                    progress?.Report("");

                    if (testSequence.VerifyAfterConfig)
                    {
                        // 5e. Kiem tra WiFi da connect thanh cong
                        progress?.Report("[STEP 2.4] Kiem tra WiFi connection");
                        var initialWaitBeforeVerify = _wifiConfig.WifiTestSettings.InitialWaitBeforeVerify;
                        progress?.Report($"[INFO] Cho {initialWaitBeforeVerify}ms de Gateway ket noi WiFi...");
                        await Task.Delay(initialWaitBeforeVerify, ct).ConfigureAwait(false);

                        TestStepResult wifiVerifyResult = new()
                        {
                            StepName = "WiFi Verify",
                            IsPassed = false,
                            Message = "[ACK][FAIL] WiFi Verify - Chua thuc hien kiem tra WiFi.",
                        };
                        var maxVerifyAttempts = _wifiConfig.WifiTestSettings.VerifyConnectionRetry;

                        for (int attempt = 1; attempt <= maxVerifyAttempts; attempt++)
                        {
                            try
                            {
                                progress?.Report($"[ATTEMPT {attempt}/{maxVerifyAttempts}] Gui lenh GET_WIFIINFO (0x9A) de kiem tra...");
                                var (connected, ssid, ip, rssi) = await _rs485Service.GetWifiInfoAsync(progress, ct).ConfigureAwait(false);

                                if (connected && ssid == wifiProfile.Ssid)
                                {
                                    var message = $"[ACK][PASS] WiFi Verify - Gateway da ket noi thanh cong!\n" +
                                                $"  SSID: {ssid}\n" +
                                                $"  IP: {ip}\n" +
                                                $"  RSSI: {(rssi != 0 ? $"{rssi} dBm" : "N/A")}";
                                    progress?.Report(message);

                                    wifiVerifyResult = new TestStepResult
                                    {
                                        StepName = "WiFi Verify",
                                        IsPassed = true,
                                        Message = message,
                                    };
                                    break;
                                }
                                else
                                {
                                    if (attempt < maxVerifyAttempts)
                                    {
                                        var verifyRetryDelay = _wifiConfig.WifiTestSettings.VerifyConnectionDelay;
                                        progress?.Report($"[INFO] Chua ket noi duoc (SSID: '{ssid}', IP: {ip}). Cho {verifyRetryDelay}ms va thu lai...");
                                        await Task.Delay(verifyRetryDelay, ct).ConfigureAwait(false);
                                    }
                                    else
                                    {
                                        var message = $"[ACK][FAIL] WiFi Verify - Gateway chua ket noi WiFi sau {maxVerifyAttempts} lan thu\n" +
                                                    $"  Expected SSID: {wifiProfile.Ssid}\n" +
                                                    $"  Current SSID: {ssid}\n" +
                                                    $"  IP: {ip}";
                                        progress?.Report(message);
                                        wifiVerifyResult = new TestStepResult
                                        {
                                            StepName = "WiFi Verify",
                                            IsPassed = false,
                                            Message = message,
                                        };
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                if (attempt < maxVerifyAttempts)
                                {
                                    var verifyRetryDelay = _wifiConfig.WifiTestSettings.VerifyConnectionDelay;
                                    progress?.Report($"[INFO] Loi khi kiem tra WiFi: {ex.Message}. Thu lai...");
                                    await Task.Delay(verifyRetryDelay, ct).ConfigureAwait(false);
                                }
                                else
                                {
                                    var message = $"[ACK][FAIL] WiFi Verify - {ex.Message}";
                                    progress?.Report(message);
                                    wifiVerifyResult = new TestStepResult
                                    {
                                        StepName = "WiFi Verify",
                                        IsPassed = false,
                                        Message = message,
                                    };
                                }
                            }
                        }

                        results.Add(wifiVerifyResult);
                        progress?.Report("");

                        if (!wifiVerifyResult.IsPassed)
                        {
                            progress?.Report("[ACK][FAIL] Dung flow vi WiFi Verify that bai.");
                            return results;
                        }
                    }
                    else
                    {
                        progress?.Report("[INFO] WiFi Verify da tat theo cau hinh Bell.");
                    }
                }
            }

            // 5f. LED Test: chay led_self_test qua RS485 va camera detect ROI.
            progress?.Report("[STEP 2.3] LED Test - RS485 led_self_test (0x10) + Camera ROI");
            TestStepResult? ledCommandResult = null;
            TestStepResult ledRoiResult;
            Task<TestStepResult>? ledCommandTask = null;

            async Task<long> StartLedSequenceAsync(CancellationToken token)
            {
                var beforeLedTestDelay = _wifiConfig?.TestDelays.BeforeLedTest ?? 150;
                await Task.Delay(beforeLedTestDelay, token).ConfigureAwait(false);
                var sent = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                ledCommandTask = Task.Run(() => _rs485Service.RunLedSelfTestAsync(
                    progress, token, () => sent.TrySetResult(Stopwatch.GetTimestamp())), token);
                var completed = await Task.WhenAny(sent.Task, ledCommandTask).WaitAsync(token).ConfigureAwait(false);
                if (completed == ledCommandTask && !sent.Task.IsCompleted)
                {
                    var result = await ledCommandTask.ConfigureAwait(false);
                    throw new InvalidOperationException(result.Message);
                }

                return await sent.Task.ConfigureAwait(false);
            }

            try
            {
                try
                {
                    ledRoiResult = await _ledDetectionService.DetectBellLedColorsAsync(
                        roi1, buttonRois, _ledDetectTimeout, _ledDetectPollDelay, progress, ct, StartLedSequenceAsync)
                        .ConfigureAwait(false);
                }
                finally
                {
                    if (ledCommandTask is not null)
                        ledCommandResult = await ledCommandTask.ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
            {
                _logger.LogError(ex, "Bell LED Test failed while processing the camera or RS485 response.");
                var message = $"[ACK][FAIL] LED Test - {ex.Message}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "LED Test",
                    IsPassed = false,
                    Message = message,
                });
                progress?.Report("[ACK][FAIL] Dung flow vi LED Test that bai.");
                return results;
            }

            var ledPassed = ledCommandResult?.IsPassed == true && ledRoiResult.IsPassed;
            var rs485Status = ledCommandResult is null ? "SKIPPED" : ledCommandResult.IsPassed ? "PASS" : "FAIL";
            var ledMessage =
                $"[ACK][{(ledPassed ? "PASS" : "FAIL")}] LED Test - " +
                $"RS485={rs485Status}, " +
                $"Camera ROI={(ledRoiResult.IsPassed ? "PASS" : "FAIL")}\n" +
                $"  RS485: {ledCommandResult?.Message ?? "Khong gui lenh vi camera chua san sang."}\n" +
                $"  Camera: {ledRoiResult.Message}";
            progress?.Report(ledMessage);
            results.Add(new TestStepResult
            {
                StepName = "LED Test",
                IsPassed = ledPassed,
                Message = ledMessage,
            });
            progress?.Report("[ROI1][RESET]");

            if (!ledPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi LED Test that bai.");
                return results;
            }

            // ❌ REMOVED: Buzzer Test (TC_BELL_02) đã bị xóa theo yêu cầu

            var afterLedTestDelay = _wifiConfig?.TestDelays.AfterLedTest ?? 300;
            progress?.Report($"[INFO] LED Test PASS: delay {afterLedTestDelay}ms truoc khi chay NTC Test.");
            await Task.Delay(afterLedTestDelay, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.5] NTC Test - Doc nhiet do qua RS485 GET_TEMPERATURE (0x8D)");
            var ntcResult = await RunNtcTemperatureTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(ntcResult);

            if (!ntcResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi NTC Test that bai.");
                return results;
            }

            var afterNtcTestDelay = _wifiConfig?.TestDelays.AfterNtcTest ?? 300;
            progress?.Report($"[INFO] NTC Test PASS: delay {afterNtcTestDelay}ms truoc khi chay WiFi Link Test.");
            await Task.Delay(afterNtcTestDelay, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.6] WiFi Link Test - RS485 wifi_link (0x20)");
            var wifiLinkResult = await RunWifiLinkTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(wifiLinkResult);

            if (!wifiLinkResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi WiFi Link Test that bai.");
                return results;
            }

            var afterWifiLinkTestDelay = _wifiConfig?.TestDelays.AfterWifiLinkTest ?? 300;
            progress?.Report($"[INFO] WiFi Link Test PASS: delay {afterWifiLinkTestDelay}ms truoc khi chay Button Test.");
            await Task.Delay(afterWifiLinkTestDelay, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.7] Button Test - ButtonBell1/2/3 + RS485 button_idle (0x13)");
            var buttonResult = await RunBellButtonTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(buttonResult);

            if (!buttonResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi Button Test that bai.");
                return results;
            }

            var afterButtonTestDelay = _wifiConfig?.TestDelays.AfterButtonTest ?? 500;
            progress?.Report($"[INFO] Button Test PASS: delay {afterButtonTestDelay}ms truoc khi chay Relay Test.");
            await Task.Delay(afterButtonTestDelay, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.8] Relay Test - Check Input2/3 IDLE → RS485 relay_on → Check Input2/3 ACTIVE");
            var relayResult = await RunRelayTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(relayResult);

            if (!relayResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi Relay Test that bai.");
                return results;
            }

            // ========================================
            // WDI Test - Watchdog Input Test
            // ========================================
            var afterRelayTestDelay = _wifiConfig?.TestDelays.AfterRelayTest ?? 300;
            progress?.Report($"[INFO] Relay Test PASS: delay {afterRelayTestDelay}ms truoc khi chay WDI Test.");
            await Task.Delay(afterRelayTestDelay, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.10] WDI Test - gui CloseWdi ON, sau do gui ReadSensorSignal");
            var wdiResult = await RunWdiTestAsync(roi1, buttonRois, progress, ct).ConfigureAwait(false);
            results.Add(wdiResult);

            if (!wdiResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi WDI Test that bai.");
                return results;
            }

            var afterWdiTestDelay = _wifiConfig?.TestDelays.AfterWdiTest ?? 300;
            progress?.Report($"[INFO] WDI Test PASS: delay {afterWdiTestDelay}ms truoc khi ket thuc flow.");
            await Task.Delay(afterWdiTestDelay, ct).ConfigureAwait(false);
        }
        else
        {
            var message = "[ACK][FAIL] RS485 Service - Bell RS485 service hoac config chua san sang.";
            progress?.Report(message);
            results.Add(new TestStepResult
            {
                StepName = "RS485 Service",
                IsPassed = false,
                Message = message,
            });
            return results;
        }

        // ========================================
        // CLEANUP CUOI CUNG: Close WDI OFF
        // ========================================
        progress?.Report("");
        progress?.Report("[CLEANUP] FINAL: Gui CloseWdi OFF (0x04 00) de tat WDI.");
        try
        {
            var closeWdiOffResult = await SendCloseWdiOffAsync("Final Cleanup", progress, ct).ConfigureAwait(false);
            if (closeWdiOffResult.IsPassed)
            {
                progress?.Report("[CLEANUP] CloseWdi OFF thanh cong - WDI da tat.");
            }
            else
            {
                progress?.Report($"[WARN] CloseWdi OFF khong PASS nhung van tiep tuc: {closeWdiOffResult.Message}");
            }
        }
        catch (Exception ex)
        {
            progress?.Report($"[WARN] CloseWdi OFF loi: {ex.Message}");
        }

        // Ket thuc
        progress?.Report("");
        progress?.Report("========================================");
        progress?.Report("   HOAN THANH BAI TEST CHUONG DEN");
        progress?.Report("========================================");
        
        var passCount = results.Count(r => r.IsPassed);
        var failCount = results.Count(r => !r.IsPassed);
        progress?.Report($"Tong so buoc: {results.Count}");
        progress?.Report($"PASS: {passCount} | FAIL: {failCount}");
        progress?.Report("========================================");

        return results;
    }

    // ❌ REMOVED: Method RunNewBuzzerTestAsync - TC_BELL_02 đã bị xóa
    // private async Task<TestStepResult> RunNewBuzzerTestAsync(...) { ... }

    private async Task<TestStepResult> RunNtcTemperatureTestAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var minNormalTemperatureC = _testSettings.NtcMinTemperatureC;
        var maxNormalTemperatureC = _testSettings.NtcMaxTemperatureC;

        try
        {
            var temperature = await _rs485Service!.GetTemperatureAsync(progress, ct).ConfigureAwait(false);
            var passed = temperature >= minNormalTemperatureC && temperature <= maxNormalTemperatureC;
            var message = passed
                ? $"[ACK][PASS] NTC Test - Temperature={temperature} C, Range={minNormalTemperatureC}-{maxNormalTemperatureC} C"
                : $"[ACK][FAIL] NTC Test - Temperature={temperature} C ngoai dai {minNormalTemperatureC}-{maxNormalTemperatureC} C";
            progress?.Report(message);

            return new TestStepResult
            {
                StepName = "NTC Test",
                IsPassed = passed,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] NTC Test - {ex.Message}";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = "NTC Test",
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> RunWifiLinkTestAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var maxRetries = _wifiConfig?.WifiTestSettings.WifiLinkMaxAttempts ?? 4;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    var wifiLinkRetryDelay = _wifiConfig?.TestDelays.WifiLinkTestRetryDelay ?? 1000;
                    progress?.Report($"[RETRY] WiFi Link Test - Attempt {attempt}/{maxRetries} after {wifiLinkRetryDelay}ms delay");
                    await Task.Delay(wifiLinkRetryDelay, ct).ConfigureAwait(false);
                }
                else
                {
                    progress?.Report($"[ATTEMPT {attempt}/{maxRetries}] WiFi Link Test - RS485 wifi_link (0x20)");
                }

                var rs485Result = await _rs485Service!.RunWifiLinkTestAsync(progress, ct).ConfigureAwait(false);
                
                if (rs485Result.IsPassed)
                {
                    var message = $"[ACK][PASS] WiFi Link Test - {rs485Result.Message} (Attempt {attempt}/{maxRetries})";
                    progress?.Report(message);
                    return new TestStepResult
                    {
                        StepName = "WiFi Link Test",
                        IsPassed = true,
                        Message = message,
                    };
                }
                else
                {
                    // Failed but have more retries
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[ACK][FAIL] WiFi Link Test - {rs485Result.Message} (Attempt {attempt}/{maxRetries}, will retry)");
                    }
                    else
                    {
                        // Final attempt failed
                        var message = $"[ACK][FAIL] WiFi Link Test - {rs485Result.Message} (Failed after {maxRetries} attempts)";
                        progress?.Report(message);
                        return new TestStepResult
                        {
                            StepName = "WiFi Link Test",
                            IsPassed = false,
                            Message = message,
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
            {
                if (attempt < maxRetries)
                {
                    progress?.Report($"[ACK][FAIL] WiFi Link Test - {ex.Message} (Attempt {attempt}/{maxRetries}, will retry)");
                }
                else
                {
                    var message = $"[ACK][FAIL] WiFi Link Test - {ex.Message} (Failed after {maxRetries} attempts)";
                    progress?.Report(message);
                    return new TestStepResult
                    {
                        StepName = "WiFi Link Test",
                        IsPassed = false,
                        Message = message,
                    };
                }
            }
        }

        // Fallback (should not reach here)
        var fallbackMessage = $"[ACK][FAIL] WiFi Link Test - Unexpected failure after {maxRetries} attempts";
        progress?.Report(fallbackMessage);
        return new TestStepResult
        {
            StepName = "WiFi Link Test",
            IsPassed = false,
            Message = fallbackMessage,
        };
    }

    /// <summary>
    /// Kiểm tra Input2 theo chuỗi HIGH → LOW → HIGH khi bật rồi tắt relay.
    /// Input3 chỉ dùng để ghi log tham khảo.
    /// </summary>
    private async Task<TestStepResult> RunRelayTestAsync(
        IProgress<string>? progress,
        CancellationToken ct)
    {
        const string stepName = "Relay Test";
        
        // Frame definitions - Input2 = index 0x02, Input3 = index 0x03
        // Note: ReadInput1Async dùng index 0x02, ReadInput2Async dùng index 0x03
        byte[] rxInputHigh = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x01, 0xE6 }; // HIGH = 0x01 = idle
        byte[] rxInputLow = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x00, 0xE7 };  // LOW = 0x00 = active

        try
        {
            // ========================================
            // PHẦN 0: Pre-cleanup - Đảm bảo relay OFF trước khi test
            // ========================================
            progress?.Report($"[STEP 0/4] {stepName}: Pre-cleanup - Gui RS485 relay_off (no-ACK)");
            try
            {
                var relayPreCleanupDelay = _wifiConfig?.TestDelays.RelayTestPreCleanup ?? 200;
                await _rs485Service!.SendRelayOffNoAckAsync(progress, ct).ConfigureAwait(false);
                await Task.Delay(relayPreCleanupDelay, ct).ConfigureAwait(false);
                progress?.Report($"[INFO] {stepName}: Pre-cleanup relay_off da gui");
            }
            catch (Exception ex)
            {
                progress?.Report($"[WARN] {stepName}: Pre-cleanup relay_off loi: {ex.Message}, nhung tiep tuc test");
            }

            // ========================================
            // PHẦN 1: Kiểm tra Relay IDLE (chưa có relay_on)
            // ========================================
            progress?.Report($"[STEP 1/4] {stepName}: Kiem tra Input2 IDLE (expect HIGH = 0x01, relay chua active)");

            // 1.1: Read Input2 (index 0x02) - expect HIGH
            progress?.Report($"[INFO] {stepName}: Gui G6T Read Input2 (index 0x02), expect HIGH = 0x01");
            using var input2IdleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            input2IdleCts.CancelAfter(_testSettings.RelayInputTimeoutMs);
            var input2IdleResponse = await _testOrchestrator.ReadInput1Async(input2IdleCts.Token).ConfigureAwait(false); // ReadInput1Async = index 0x02
            progress?.Report($"[TX][G6T] {BitConverter.ToString(input2IdleResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(input2IdleResponse.RxFrame).Replace("-", " ")}");

            if (!input2IdleResponse.RxFrame.SequenceEqual(rxInputHigh))
            {
                var failMessage = $"[ACK][FAIL] {stepName} - Input2 IDLE khong PASS. Expected HIGH (0x01): {BitConverter.ToString(rxInputHigh).Replace("-", " ")}, Got: {BitConverter.ToString(input2IdleResponse.RxFrame).Replace("-", " ")}";
                progress?.Report(failMessage);
                await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
                return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
            }
            var relayBetweenReadsDelay = _wifiConfig?.TestDelays.RelayTestBetweenInputReads ?? 200;
            progress?.Report($"[ACK][PASS] {stepName} - Input2 IDLE = HIGH (0x01), relay chua active");
            await Task.Delay(relayBetweenReadsDelay, ct).ConfigureAwait(false);

            await LogRelayInput3Async(stepName, "IDLE", _testSettings.RelayInputTimeoutMs, progress, ct).ConfigureAwait(false);
            await Task.Delay(relayBetweenReadsDelay, ct).ConfigureAwait(false);

            // ========================================
            // PHẦN 2: RS485 relay_on — fire-and-forget (Gateway không gửi ACK)
            // ========================================
            progress?.Report($"[STEP 2/4] {stepName}: Gui RS485 relay_on (0x16) toi DT COM (no-ACK)");
            await _rs485Service!.SendRelayOnNoAckAsync(progress, ct).ConfigureAwait(false);
            var relayAfterRelayOnDelay = _wifiConfig?.TestDelays.RelayTestAfterRelayOn ?? 1500;
            progress?.Report($"[INFO] {stepName}: relay_on da gui, delay {relayAfterRelayOnDelay}ms cho relay dong truoc khi doc Input2/3");
            await Task.Delay(relayAfterRelayOnDelay, ct).ConfigureAwait(false);

            // ========================================
            // PHẦN 3: Kiểm tra Relay ACTIVE (sau relay_on)
            // ========================================
            progress?.Report($"[STEP 3/4] {stepName}: Kiem tra Input2 ACTIVE (expect LOW = 0x00, relay da active)");

            // 3.1: Read Input2 (index 0x02) - expect LOW
            progress?.Report($"[INFO] {stepName}: Gui G6T Read Input2 (index 0x02), expect LOW = 0x00");
            using var input2ActiveCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            input2ActiveCts.CancelAfter(_testSettings.RelayInputTimeoutMs);
            var input2ActiveResponse = await _testOrchestrator.ReadInput1Async(input2ActiveCts.Token).ConfigureAwait(false); // ReadInput1Async = index 0x02
            progress?.Report($"[TX][G6T] {BitConverter.ToString(input2ActiveResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(input2ActiveResponse.RxFrame).Replace("-", " ")}");

            if (!input2ActiveResponse.RxFrame.SequenceEqual(rxInputLow))
            {
                var failMessage = $"[ACK][FAIL] {stepName} - Input2 ACTIVE khong PASS. Expected LOW (0x00): {BitConverter.ToString(rxInputLow).Replace("-", " ")}, Got: {BitConverter.ToString(input2ActiveResponse.RxFrame).Replace("-", " ")}";
                progress?.Report(failMessage);
                
                // Cleanup
                await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
                
                return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
            }
            progress?.Report($"[ACK][PASS] {stepName} - Input2 ACTIVE = LOW (0x00), relay da active");

            await LogRelayInput3Async(stepName, "ACTIVE", _testSettings.RelayInput3ActiveTimeoutMs, progress, ct).ConfigureAwait(false);
            return await VerifyRelayReleasedAsync(stepName, rxInputHigh, rxInputLow, progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Exception: {ex.Message}";
            progress?.Report(failMessage);
            
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = failMessage,
            };
        }
    }

    private async Task LogRelayInput3Async(
        string stepName, string phase, int timeoutMs, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report($"[INFO] {stepName}: Doc Input3 {phase} (index 0x03) de tham khao.");
        try
        {
            using var input3Cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            input3Cts.CancelAfter(timeoutMs);
            var response = await _testOrchestrator.ReadInput2Async(input3Cts.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");
            if (response.RxFrame.Length > 6)
                progress?.Report($"[INFO] {stepName} - Input3 {phase} = 0x{response.RxFrame[6]:X2} (tham khao).");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            progress?.Report($"[WARN] {stepName} - Khong doc duoc Input3 {phase}: {ex.Message}");
        }
    }

    private async Task<TestStepResult> VerifyRelayReleasedAsync(
        string stepName, byte[] rxInputHigh, byte[] rxInputLow, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report($"[STEP 4/4] {stepName}: Gui RS485 relay_off (0x17, no-ACK), sau do xac nhan Input2 HIGH.");
        try
        {
            await _rs485Service!.SendRelayOffNoAckAsync(progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var message = $"[ACK][FAIL] {stepName} - Loi gui relay_off: {ex.Message}";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = message };
        }

        var afterOffDelay = _wifiConfig?.TestDelays.RelayTestAfterRelayOff ?? 200;
        progress?.Report($"[INFO] {stepName}: Cho {afterOffDelay}ms sau relay_off truoc khi doc lai Input2.");
        await Task.Delay(afterOffDelay, ct).ConfigureAwait(false);

        G6TResponse response;
        try
        {
            using var input2Cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            input2Cts.CancelAfter(_testSettings.RelayInputTimeoutMs);
            response = await _testOrchestrator.ReadInput1Async(input2Cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is (TimeoutException or OperationCanceledException))
        {
            var message = $"[ACK][FAIL] {stepName} - Timeout doc Input2 sau relay_off (gioi han {_testSettings.RelayInputTimeoutMs}ms), chua xac nhan relay da nha.";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = message };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is (InvalidDataException or InvalidOperationException or HardwareException))
        {
            var message = $"[ACK][FAIL] {stepName} - Loi doc Input2 sau relay_off: {ex.Message}";
            progress?.Report(message);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = message };
        }

        progress?.Report($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
        var rxFrame = BitConverter.ToString(response.RxFrame).Replace("-", " ");
        progress?.Report($"[RX][G6T] {rxFrame}");
        var released = response.RxFrame.SequenceEqual(rxInputHigh);
        var resultMessage = released
            ? $"[ACK][PASS] {stepName} - Input2 HIGH (IDLE) -> LOW (ACTIVE) -> HIGH (relay da nha)."
            : response.RxFrame.SequenceEqual(rxInputLow)
                ? $"[ACK][FAIL] {stepName} - Input2 van LOW (0x00) sau relay_off, relay chua nha."
                : $"[ACK][FAIL] {stepName} - Frame Input2 sau relay_off khong hop le. RX: {rxFrame}";
        progress?.Report(resultMessage);
        return new TestStepResult { StepName = stepName, IsPassed = released, Message = resultMessage };
    }

    private async Task SendRelayOffCleanupAsync(string context, IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            var relayCleanupDelay = _wifiConfig?.TestDelays.RelayTestPreCleanup ?? 200;
            progress?.Report($"[CLEANUP] {context}: gui RS485 relay_off (0x17) no-ACK, delay {relayCleanupDelay}ms.");
            await _rs485Service!.SendRelayOffNoAckAsync(progress, ct).ConfigureAwait(false);
            await Task.Delay(relayCleanupDelay, ct).ConfigureAwait(false);
            progress?.Report($"[INFO] {context}: relay_off da gui.");
        }
        catch (Exception ex)
        {
            progress?.Report($"[WARN] {context}: relay_off cleanup loi: {ex.Message}");
        }
    }

    private async Task<TestStepResult> RunWdiTestAsync(
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var result = await RunWdiTestCoreAsync(progress, ct).ConfigureAwait(false);
            if (!result.IsPassed)
            {
                var wdiCleanupDelay = _wifiConfig?.TestDelays.WdiTestBeforeCleanup ?? 2000;
                progress?.Report($"[INFO] WDI Test: delay {wdiCleanupDelay}ms de G6T on dinh truoc khi gui CloseWdi OFF cleanup.");
                await Task.Delay(wdiCleanupDelay, ct).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            progress?.Report("[INFO] WDI Test: gui CloseWdi OFF truoc khi ket thuc.");
            try
            {
                await SendCloseWdiOffAsync("CloseWdi OFF Cleanup", progress, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                progress?.Report($"[WARN] WDI Test: CloseWdi OFF cleanup loi: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Flow WDI Test:
    ///   Bước 1: CloseWdi ON (0x04 01) — FAIL ngay nếu không ACK
    ///   Bước 2: ReadSensorSignal (0x0A) — số lần thử và timeout theo cấu hình Bell
    ///     - Status=0x06 → PASS
    ///     - Status=0x15 / giá trị khác / timeout / lỗi → thử lại đến khi hết số lần thử
    /// </summary>
    private async Task<TestStepResult> RunWdiTestCoreAsync(
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var maxSensorAttempts = _testSettings.WdiSensorMaxAttempts;
        var sensorTimeoutMs = _testSettings.WdiSensorTimeoutMs;

        // ========================================
        // Bước 1: CloseWdi ON (0x04 01)
        // ========================================
        progress?.Report("[STEP] WDI Test - Buoc 1: gui CloseWdi ON (0x04 01) toi G6T.");
        G6TResponse closeWdiOnResponse;
        try
        {
            using var wdiOnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wdiOnCts.CancelAfter(_ackTimeout);
            closeWdiOnResponse = await _testOrchestrator.SetWdiAsync(true, wdiOnCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is (OperationCanceledException or TimeoutException or HardwareException or InvalidOperationException or InvalidDataException))
        {
            var exMsg = $"[ACK][FAIL] WDI Test - CloseWdi ON exception: {ex.Message}";
            progress?.Report(exMsg);
            return new TestStepResult { StepName = "WDI Test", IsPassed = false, Message = exMsg };
        }

        progress?.Report($"[TX][G6T] {BitConverter.ToString(closeWdiOnResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(closeWdiOnResponse.RxFrame).Replace("-", " ")}");

        if (!closeWdiOnResponse.IsSuccess)
        {
            var failMsg = $"[ACK][FAIL] WDI Test - CloseWdi ON FAIL, Status=0x{(byte)closeWdiOnResponse.Status:X2}";
            progress?.Report(failMsg);
            return new TestStepResult { StepName = "WDI Test", IsPassed = false, Message = failMsg };
        }

        progress?.Report("[INFO] WDI Test: CloseWdi ON PASS.");

        // ========================================
        // Bước 2: ReadSensorSignal (0x0A)
        // ========================================
        progress?.Report($"[STEP] WDI Test - Buoc 2: gui ReadSensorSignal (0x0A), toi da {maxSensorAttempts} lan, timeout {sensorTimeoutMs}ms/lan.");

        for (int attempt = 1; attempt <= maxSensorAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"[ATTEMPT {attempt}/{maxSensorAttempts}] WDI Test: gui ReadSensorSignal (0x0A).");
            try
            {
                progress?.Report("[TX][G6T] 1F 2F 3F FF 00 0A 00 E5");
                var response = await _testOrchestrator.ReadSensorSignalAsync(
                    TimeSpan.FromMilliseconds(sensorTimeoutMs), ct).ConfigureAwait(false);

                progress?.Report($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");
                progress?.Report($"[INFO] WDI Test: CommandId=0x{(byte)response.CommandId:X2}, Status=0x{(byte)response.Status:X2}");

                if ((byte)response.Status == 0x06)
                {
                    var passMsg = $"[ACK][PASS] WDI Test - Status=0x06 PASS (lan {attempt}/{maxSensorAttempts}).";
                    progress?.Report(passMsg);
                    return new TestStepResult { StepName = "WDI Test", IsPassed = true, Message = passMsg };
                }

                progress?.Report($"[INFO] WDI Test: Status=0x{(byte)response.Status:X2} - chua PASS, lan {attempt}/{maxSensorAttempts}.");
            }
            catch (TimeoutException)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"[INFO] WDI Test: ReadSensorSignal timeout {sensorTimeoutMs}ms lan {attempt}/{maxSensorAttempts}.");
            }
            catch (Exception ex)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"[INFO] WDI Test: ReadSensorSignal loi lan {attempt}/{maxSensorAttempts}: {ex.Message}.");
            }
        }

        ct.ThrowIfCancellationRequested();
        var finalFailMsg = $"[ACK][FAIL] WDI Test - khong nhan duoc Status=0x06 sau {maxSensorAttempts} lan thu.";
        progress?.Report(finalFailMsg);
        return new TestStepResult { StepName = "WDI Test", IsPassed = false, Message = finalFailMsg };
    }

    /// <summary>
    /// Gộp 3 bài test Button thành 1 test duy nhất.
    /// Bật/tắt 3 button CÙNG LÚC bằng frame 0x0B (ON) / 0x0C (OFF).
    /// Flow:
    /// 1. RS485 button_idle 0x13 → PASS và en=111 press=000/000
    /// 2. G6T Button3On (0x0B) → bật 3 button cùng lúc, chờ ACK
    /// 3. RS485 button_idle 0x13 → FAIL và en=111 press=111/111
    /// 4. G6T Button3Off (0x0C) → tắt 3 button cùng lúc, chờ ACK
    /// 5. RS485 button_idle 0x13 → PASS và en=111 press=000/000
    /// </summary>
    private async Task<TestStepResult> RunBellButtonTestAsync(IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            // ========================================
            // BƯỚC 1: RS485 button_idle - Kiểm tra KHÔNG bị kẹt
            // ========================================
            progress?.Report("[STEP 1/5] Button Test: RS485 button_idle (0x13) - cho Status=Pass, en=111 press=000/000.");
            var initialIdleResult = await _rs485Service!.VerifyBellButtonInputsAsync(
                pressed: false,
                "Initial check (no stuck)",
                progress,
                ct).ConfigureAwait(false);

            if (!initialIdleResult.IsPassed)
            {
                var failMessage = $"[ACK][FAIL] Button Test - Khong xac nhan du ca 3 nut o trang thai nghi truoc khi bat. {initialIdleResult.Message}";
                progress?.Report(failMessage);
                return new TestStepResult
                {
                    StepName = "Button Test",
                    IsPassed = false,
                    Message = failMessage,
                };
            }

            progress?.Report("[INFO] Button Test: da xac nhan ca 3 nut o trang thai nghi truoc khi bat.");
            var beforeButton3OnDelay = _wifiConfig?.TestDelays.ButtonTestBeforeButton3On ?? 500;
            progress?.Report($"[INFO] Delay {beforeButton3OnDelay}ms truoc khi gui Button3On (bat 3 nut cung luc).");
            await Task.Delay(beforeButton3OnDelay, ct).ConfigureAwait(false);

            // ========================================
            // BƯỚC 2: G6T Button3On (0x0B) — bật 3 button CÙNG LÚC
            // ========================================
            progress?.Report("[STEP 2/5] Button Test: G6T Button3On (0x0B) - bat 3 button cung luc");
            var btn3OnResponse = await _g6tAdapter.Button3OnAsync(ct).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(btn3OnResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(btn3OnResponse.RxFrame).Replace("-", " ")}");

            if (!btn3OnResponse.IsSuccess)
            {
                var failMessage = $"[ACK][FAIL] Button Test - G6T Button3On that bai: Status=0x{(byte)btn3OnResponse.Status:X2}";
                progress?.Report(failMessage);
                await SendButton3OffAsync(progress, ct).ConfigureAwait(false);
                return new TestStepResult
                {
                    StepName = "Button Test",
                    IsPassed = false,
                    Message = failMessage,
                };
            }

            progress?.Report("[ACK][PASS] Button3On - G6T ACK OK, cho RS485 xac nhan trang thai ca 3 nut.");
            var afterButton3OnDelay = _wifiConfig?.TestDelays.ButtonTestAfterButton3On ?? 1000;
            progress?.Report($"[INFO] Delay {afterButton3OnDelay}ms sau khi bat 3 nut truoc khi kiem tra button_idle.");
            await Task.Delay(afterButton3OnDelay, ct).ConfigureAwait(false);

            // ========================================
            // BƯỚC 3: RS485 button_idle - Kiểm tra BỊ KẸT
            // ========================================
            progress?.Report("[STEP 3/5] Button Test: RS485 button_idle (0x13) - cho Status=Fail, en=111 press=111/111.");
            var pressedResult = await _rs485Service!.VerifyBellButtonInputsAsync(
                pressed: true,
                "After Button3On",
                progress,
                ct).ConfigureAwait(false);

            if (!pressedResult.IsPassed)
            {
                var failMessage = $"[ACK][FAIL] Button Test - Khong xac nhan du ca 3 nut dang nhan sau Button3On. {pressedResult.Message}";
                progress?.Report(failMessage);
                await SendButton3OffAsync(progress, ct).ConfigureAwait(false);
                return new TestStepResult
                {
                    StepName = "Button Test",
                    IsPassed = false,
                    Message = failMessage,
                };
            }

            progress?.Report("[INFO] Button Test: RS485 da xac nhan ca 3 nut dang nhan o hai mau.");
            var beforeButton3OffDelay = _wifiConfig?.TestDelays.ButtonTestBeforeButton3Off ?? 500;
            progress?.Report($"[INFO] Delay {beforeButton3OffDelay}ms truoc khi gui Button3Off (tat 3 nut cung luc).");
            await Task.Delay(beforeButton3OffDelay, ct).ConfigureAwait(false);

            // ========================================
            // BƯỚC 4: G6T Button3Off (0x0C) — tắt 3 button CÙNG LÚC
            // ========================================
            progress?.Report("[STEP 4/5] Button Test: G6T Button3Off (0x0C) - tat 3 button cung luc");
            var offResult = await SendButton3OffAsync(progress, ct).ConfigureAwait(false);
            if (!offResult.IsPassed)
            {
                var failMessage = $"[ACK][FAIL] Button Test - Button3Off that bai. {offResult.Message}";
                progress?.Report(failMessage);
                return new TestStepResult { StepName = "Button Test", IsPassed = false, Message = failMessage };
            }

            return await VerifyButtonsReleasedAsync(progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var failMessage = $"[ACK][FAIL] Button Test - Exception: {ex.Message}";
            progress?.Report(failMessage);
            await SendButton3OffAsync(progress, ct).ConfigureAwait(false);
            return new TestStepResult
            {
                StepName = "Button Test",
                IsPassed = false,
                Message = failMessage,
            };
        }
    }

    private async Task<TestStepResult> SendButton3OffAsync(IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            progress?.Report("[CLEANUP] Gui G6T Button3Off (0x0C) - tat 3 button cung luc");
            using var cleanupCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cleanupCts.CancelAfter(_testSettings.CleanupAckTimeoutMs);
            var btnOffResponse = await _g6tAdapter.Button3OffAsync(cleanupCts.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(btnOffResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(btnOffResponse.RxFrame).Replace("-", " ")}");
            var message = btnOffResponse.IsSuccess
                ? "[ACK][PASS] Button3Off - G6T ACK OK"
                : $"[ACK][FAIL] Button3Off - G6T Status=0x{(byte)btnOffResponse.Status:X2}";
            progress?.Report(message);
            return new TestStepResult { StepName = "Button3Off", IsPassed = btnOffResponse.IsSuccess, Message = message };
        }
        catch (Exception ex)
        {
            var reason = ex is OperationCanceledException && !ct.IsCancellationRequested
                ? $"Timeout cho G6T ACK sau {_testSettings.CleanupAckTimeoutMs}ms."
                : ex.Message;
            var message = $"[ACK][FAIL] Button3Off - {reason}";
            progress?.Report(message);
            return new TestStepResult { StepName = "Button3Off", IsPassed = false, Message = message };
        }
    }

    private async Task<TestStepResult> VerifyButtonsReleasedAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var afterButton3OffDelay = _wifiConfig?.TestDelays.ButtonTestAfterButton3Off ?? 500;
        progress?.Report($"[STEP 5/5] Button Test: cho {afterButton3OffDelay}ms roi kiem tra button_idle sau Button3Off.");
        await Task.Delay(afterButton3OffDelay, ct).ConfigureAwait(false);

        try
        {
            var idleResult = await _rs485Service!.VerifyBellButtonInputsAsync(
                pressed: false,
                "After Button3Off",
                progress,
                ct).ConfigureAwait(false);
            var message = idleResult.IsPassed
                ? "[ACK][PASS] Button Test - Ca 3 nut dat chuoi 000/000 -> 111/111 -> 000/000."
                : $"[ACK][FAIL] Button Test - Khong xac nhan duoc cac nut da ve trang thai nghi sau Button3Off. {idleResult.Message}";
            progress?.Report(message);
            return new TestStepResult { StepName = "Button Test", IsPassed = idleResult.IsPassed, Message = message };
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] Button Test - Loi kiem tra button_idle sau Button3Off: {ex.Message}";
            progress?.Report(message);
            return new TestStepResult { StepName = "Button Test", IsPassed = false, Message = message };
        }
    }

    // ❌ REMOVED: Old helper methods for individual button tests (RunBellButtonPressedSubTestAsync, etc.)
    // These are no longer needed with the new unified Button Test logic.

    private async Task<TestStepResult> RunBellButtonPressedSubTestAsync(
        int buttonIndex,
        Func<CancellationToken, Task<G6TResponse>> sendButtonFunc,
        Func<CancellationToken, Task<G6TResponse>> sendButtonOffFunc,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report($"[STEP] Button Test {buttonIndex}: gui ButtonBell{buttonIndex} toi G6T.");
            var g6tResponse = await sendButtonFunc(ct).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(g6tResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(g6tResponse.RxFrame).Replace("-", " ")}");

            if (!g6tResponse.IsSuccess)
            {
                var failMessage = $"[ACK][FAIL] Button Test {buttonIndex} - G6T ButtonBell{buttonIndex} Status=0x{(byte)g6tResponse.Status:X2} ({g6tResponse.Status})";
                progress?.Report(failMessage);
                return new TestStepResult
                {
                    StepName = $"Button Test {buttonIndex}",
                    IsPassed = false,
                    Message = failMessage,
                };
            }

            progress?.Report($"[INFO] Button Test {buttonIndex} - G6T ButtonBell{buttonIndex} ACK OK, tiep tuc kiem tra button_idle.");
            var buttonTestBeforeIdleDelay = _wifiConfig?.TestDelays.ButtonTestBeforeIdle ?? 2000;
            progress?.Report($"[INFO] Button Test {buttonIndex}: delay {buttonTestBeforeIdleDelay}ms truoc khi gui RS485 button_idle.");
            await Task.Delay(buttonTestBeforeIdleDelay, ct).ConfigureAwait(false);

            var idleResult = await RunBellButtonPressedIdleWithRetryAsync(buttonIndex, progress, ct).ConfigureAwait(false);
            
            // Luon phai CloseWdi OFF va ButtonBell OFF du PASS hay FAIL
            var closeWdiResult = await SendCloseWdiOffAsync($"Button Test {buttonIndex}", progress, ct).ConfigureAwait(false);
            
            // Delay sau CloseWdi OFF de G6T on dinh truoc khi gui ButtonBell OFF
            var buttonTestAfterCloseWdiDelay = _wifiConfig?.TestDelays.ButtonTestAfterCloseWdiOff ?? 1000;
            progress?.Report($"[INFO] Button Test {buttonIndex}: delay {buttonTestAfterCloseWdiDelay}ms sau CloseWdi OFF truoc khi gui ButtonBell{buttonIndex} OFF.");
            await Task.Delay(buttonTestAfterCloseWdiDelay, ct).ConfigureAwait(false);
            
            var buttonOffResult = await SendButtonBellOffAsync(buttonIndex, sendButtonOffFunc, progress, ct).ConfigureAwait(false);

            if (!idleResult.IsPassed)
            {
                var failMessage = $"[ACK][FAIL] Button Test {buttonIndex} - button_idle khong xac nhan duoc nut dang pressed. {idleResult.Message}{FormatG6TFrameLines(g6tResponse)}";
                progress?.Report(failMessage);
                return new TestStepResult
                {
                    StepName = $"Button Test {buttonIndex}",
                    IsPassed = false,
                    Message = failMessage,
                };
            }

            if (!closeWdiResult.IsPassed)
            {
                return closeWdiResult;
            }

            var passed = buttonOffResult.IsPassed;
            var message = passed
                ? $"[ACK][PASS] Button Test {buttonIndex} - button_idle xac nhan nut pressed (0x01), CloseWdi OFF OK, ButtonBell{buttonIndex} OFF OK.{FormatG6TFrameLines(g6tResponse)}"
                : $"[ACK][FAIL] Button Test {buttonIndex} - ButtonBell{buttonIndex} OFF khong PASS. Off={buttonOffResult.Message}{FormatG6TFrameLines(g6tResponse)}";
            progress?.Report(message);

            var buttonTestAfterButtonOffDelay = _wifiConfig?.TestDelays.ButtonTestAfterButtonOff ?? 3000;
            progress?.Report($"[INFO] Button Test {buttonIndex}: delay {buttonTestAfterButtonOffDelay}ms sau ButtonBell{buttonIndex} OFF truoc khi sang buoc tiep theo.");
            await Task.Delay(buttonTestAfterButtonOffDelay, ct).ConfigureAwait(false);

            return new TestStepResult
            {
                StepName = $"Button Test {buttonIndex}",
                IsPassed = passed,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] Button Test {buttonIndex} - {ex.Message}";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = $"Button Test {buttonIndex}",
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> RunBellButtonPressedIdleWithRetryAsync(
        int buttonIndex,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        const int maxAttempts = 2;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    progress?.Report($"[INFO] Button Test {buttonIndex} - retry RS485 button_idle attempt {attempt}/{maxAttempts}.");
                }

                // Expect Fail (0x01) de xac nhan nut dang pressed sau khi ButtonBell[X] duoc gui
                var idleResult = await _rs485Service!.RunButtonIdleTestAsync(
                    Gl302ATestResultStatus.Fail,
                    $"Button{buttonIndex} pressed",
                    progress,
                    ct).ConfigureAwait(false);

                if (idleResult.IsPassed || attempt >= maxAttempts || !IsRetryableButtonIdleFailure(idleResult))
                {
                    return idleResult;
                }

                progress?.Report($"[INFO] Button Test {buttonIndex} - RS485 button_idle loi co the retry ({idleResult.Message}), retry 1 lan nua.");
                if (buttonIndex == 3)
                {
                    await CloseWdiOffBeforeButton3RetryAsync(progress, ct).ConfigureAwait(false);
                }
            }
            catch (TimeoutException ex) when (attempt < maxAttempts)
            {
                progress?.Report($"[INFO] Button Test {buttonIndex} - khong nhan du lieu tu Gateway trong 3s ({ex.Message}), retry 1 lan nua.");
                if (buttonIndex == 3)
                {
                    await CloseWdiOffBeforeButton3RetryAsync(progress, ct).ConfigureAwait(false);
                }
            }
            catch (InvalidDataException ex) when (attempt < maxAttempts)
            {
                progress?.Report($"[INFO] Button Test {buttonIndex} - frame RS485 button_idle khong hop le ({ex.Message}), retry 1 lan nua.");
                if (buttonIndex == 3)
                {
                    await CloseWdiOffBeforeButton3RetryAsync(progress, ct).ConfigureAwait(false);
                }
            }
        }

        const string fallbackMessage = "[ACK][FAIL] RS485 button_idle - khong thuc hien duoc attempt nao.";
        progress?.Report(fallbackMessage);
        return new TestStepResult
        {
            StepName = $"Button Idle Test Button{buttonIndex} pressed",
            IsPassed = false,
            Message = fallbackMessage,
        };
    }

    private async Task CloseWdiOffBeforeButton3RetryAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var closeWdiResult = await SendCloseWdiOffAsync("Button Test 3 retry", progress, ct).ConfigureAwait(false);
        if (!closeWdiResult.IsPassed)
        {
            progress?.Report("[INFO] Button Test 3 retry - CloseWdi OFF khong PASS, van retry RS485 button_idle theo flow.");
        }

        var button3RetryDelay = _wifiConfig?.TestDelays.ButtonTestButton3RetryDelay ?? 5000;
        progress?.Report($"[INFO] Button Test 3 retry: delay {button3RetryDelay}ms sau CloseWdi OFF truoc khi retry RS485 button_idle.");
        await Task.Delay(button3RetryDelay, ct).ConfigureAwait(false);
    }

    private async Task<TestStepResult> SendButtonBellOffAsync(
        int buttonIndex,
        Func<CancellationToken, Task<G6TResponse>> sendButtonOffFunc,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report($"[STEP] Button Test {buttonIndex}: gui ButtonBell{buttonIndex} OFF toi G6T.");
            var response = await sendButtonOffFunc(ct).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");

            var message = response.IsSuccess
                ? $"[ACK][PASS] Button Test {buttonIndex} - ButtonBell{buttonIndex} OFF ACK OK."
                : $"[ACK][FAIL] Button Test {buttonIndex} - ButtonBell{buttonIndex} OFF Status=0x{(byte)response.Status:X2} ({response.Status})";
            progress?.Report(message);

            return new TestStepResult
            {
                StepName = $"Button Test {buttonIndex}",
                IsPassed = response.IsSuccess,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] Button Test {buttonIndex} - ButtonBell{buttonIndex} OFF loi: {ex.Message}";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = $"Button Test {buttonIndex}",
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> SendCloseWdiOffAsync(string stepName, IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            progress?.Report($"[STEP] {stepName}: gui CloseWdi OFF (0x04 00) toi G6T.");
            using var wdiOffCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wdiOffCts.CancelAfter(_testSettings.CleanupAckTimeoutMs);
            var response = await _testOrchestrator.SetWdiAsync(false, wdiOffCts.Token).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");

            var message = response.IsSuccess
                ? $"[ACK][PASS] {stepName} - CloseWdi OFF ACK OK."
                : $"[ACK][FAIL] {stepName} - CloseWdi OFF Status=0x{(byte)response.Status:X2} ({response.Status})";
            progress?.Report(message);

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = response.IsSuccess,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] {stepName} - CloseWdi OFF loi: {ex.Message}";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> SendCloseWdiOnAsync(string stepName, IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            progress?.Report($"[STEP] {stepName}: gui CloseWdi ON (0x04 01) toi G6T.");
            var response = await _testOrchestrator.SetWdiAsync(true, ct).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");

            var message = response.IsSuccess
                ? $"[ACK][PASS] {stepName} - CloseWdi ON ACK OK."
                : $"[ACK][FAIL] {stepName} - CloseWdi ON Status=0x{(byte)response.Status:X2} ({response.Status})";
            progress?.Report(message);

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = response.IsSuccess,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] {stepName} - CloseWdi ON loi: {ex.Message}";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> RunBellButtonFinalIdleTestAsync(IProgress<string>? progress, CancellationToken ct)
    {
        const int maxAttempts = 2;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                progress?.Report($"[STEP] Button Test Final Idle attempt {attempt}/{maxAttempts}: gui RS485 button_idle, expect PASS 0x00 khi khong co nut bi nhan/ket.");
                var idleResult = await _rs485Service!.RunButtonIdleTestAsync(
                    Gl302ATestResultStatus.Pass,
                    "Final idle",
                    progress,
                    ct).ConfigureAwait(false);

                if (!idleResult.IsPassed && attempt < maxAttempts && IsRetryableButtonIdleFailure(idleResult))
                {
                    progress?.Report($"[INFO] Button Test Final Idle - RS485 button_idle loi co the retry ({idleResult.Message}), gui CloseWdi OFF roi retry 1 lan nua.");
                    await SendCloseWdiOffBeforeFinalIdleRetryAsync(progress, ct).ConfigureAwait(false);
                    continue;
                }

                var message = idleResult.IsPassed
                    ? "[ACK][PASS] Button Test Final Idle - button_idle tra 0x00 Pass, khong co nut bi nhan/ket."
                    : $"[ACK][FAIL] Button Test Final Idle - button_idle khong tra 0x00 Pass. {idleResult.Message}";
                progress?.Report(message);

                return new TestStepResult
                {
                    StepName = "Button Test Final Idle",
                    IsPassed = idleResult.IsPassed,
                    Message = message,
                };
            }
            catch (TimeoutException ex) when (attempt < maxAttempts)
            {
                progress?.Report($"[INFO] Button Test Final Idle - khong nhan ACK trong 3s ({ex.Message}), gui CloseWdi OFF roi retry 1 lan nua.");
                await SendCloseWdiOffBeforeFinalIdleRetryAsync(progress, ct).ConfigureAwait(false);
            }
            catch (InvalidDataException ex) when (attempt < maxAttempts)
            {
                progress?.Report($"[INFO] Button Test Final Idle - frame RS485 button_idle khong hop le ({ex.Message}), gui CloseWdi OFF roi retry 1 lan nua.");
                await SendCloseWdiOffBeforeFinalIdleRetryAsync(progress, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
            {
                var message = $"[ACK][FAIL] Button Test Final Idle - {ex.Message}";
                progress?.Report(message);
                return new TestStepResult
                {
                    StepName = "Button Test Final Idle",
                    IsPassed = false,
                    Message = message,
                };
            }
        }

        const string fallbackMessage = "[ACK][FAIL] Button Test Final Idle - khong thuc hien duoc attempt nao.";
        progress?.Report(fallbackMessage);
        return new TestStepResult
        {
            StepName = "Button Test Final Idle",
            IsPassed = false,
            Message = fallbackMessage,
        };
    }

    private static bool IsRetryableButtonIdleFailure(TestStepResult result)
    {
        if (result.IsPassed)
        {
            return false;
        }

        return result.Message.Contains("RETURN frame qua ngan", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("Không nhận được dữ liệu từ Gateway", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("Khong nhan duoc du lieu tu Gateway", StringComparison.OrdinalIgnoreCase);
    }

    private async Task SendCloseWdiOffBeforeFinalIdleRetryAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var closeWdiResult = await SendCloseWdiOffAsync("Button Test Final Idle retry", progress, ct).ConfigureAwait(false);
        if (!closeWdiResult.IsPassed)
        {
            progress?.Report("[INFO] Button Test Final Idle retry - CloseWdi OFF khong PASS, van retry RS485 button_idle theo flow.");
        }

        var buttonFinalIdleRetryDelay = _wifiConfig?.TestDelays.ButtonTestFinalIdleRetry ?? 1000;
        progress?.Report($"[INFO] Button Test Final Idle retry: delay {buttonFinalIdleRetryDelay}ms sau CloseWdi OFF truoc khi retry.");
        await Task.Delay(buttonFinalIdleRetryDelay, ct).ConfigureAwait(false);
    }

    private static TestStepResult BuildBellButtonSummary(IReadOnlyList<TestStepResult> subResults)
    {
        var passed = subResults.All(result => result.IsPassed);
        var message =
            $"[ACK][{(passed ? "PASS" : "FAIL")}] Button Test - " +
            string.Join("; ", subResults.Select(result => $"{result.StepName}={(result.IsPassed ? "PASS" : "FAIL")}")) +
            Environment.NewLine +
            string.Join(Environment.NewLine, subResults.Select(result => $"[{result.StepName}]{Environment.NewLine}{result.Message}"));

        return new TestStepResult
        {
            StepName = "Button Test",
            IsPassed = passed,
            Message = message,
        };
    }

    private static string FormatG6TFrameLines(G6TResponse response)
    {
        return $"{Environment.NewLine}[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}" +
               $"{Environment.NewLine}[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}";
    }

    public async Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var results = new List<TestStepResult>();
        var restoreAckTimeout = TimeSpan.FromSeconds(2);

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
    /// Chuẩn bị kết nối ban đầu - reset G6T board về trạng thái sạch.
    /// Gửi Power OFF, Calib OFF, UART OFF (no-ack) để đưa board về idle state.
    /// </summary>
    public async Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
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
