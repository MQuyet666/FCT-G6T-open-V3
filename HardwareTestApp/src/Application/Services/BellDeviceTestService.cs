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
        _ackTimeout = ackTimeout;
        _detectorAckTimeout = detectorAckTimeout;
        _ledDetectTimeout = ledDetectTimeout;
        _ledDetectPollDelay = ledDetectPollDelay;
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
        var cleanupTimeout = TimeSpan.FromSeconds(3); // Timeout ngắn hơn cho cleanup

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

        // Delay 500ms giữa các lệnh để G6T kịp xử lý
        await Task.Delay(500, ct).ConfigureAwait(false);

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

        // Delay 500ms trước khi gửi Close WDI OFF
        await Task.Delay(500, ct).ConfigureAwait(false);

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

        progress?.Report("[INFO] Delay 1s de cho chuong den khoi dong...");
        await Task.Delay(1000, ct).ConfigureAwait(false);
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

            if (SkipWifiConfigTemporarily || !_wifiConfig.TestSequence.EnableWifiConfig)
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

                    progress?.Report("[INFO] Delay 1s de cho Gateway xu ly WiFi config...");
                    await Task.Delay(1000, ct).ConfigureAwait(false);

                    // 5d. Cau hinh Server/MQTT (neu co)
                    if (_wifiConfig.TestSequence.EnableServerConfig && !string.IsNullOrEmpty(_wifiConfig.ServerConfig.DefaultUri))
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

                        progress?.Report("[INFO] Delay 1s de cho Gateway xu ly Server config...");
                        await Task.Delay(1000, ct).ConfigureAwait(false);
                    }

                    progress?.Report("[STEP] ========== HOAN THANH CAU HINH WIFI ==========");
                    progress?.Report("");

                    // 5e. Kiem tra WiFi da connect thanh cong
                    progress?.Report("[STEP 2.4] Kiem tra WiFi connection");
                    progress?.Report("[INFO] Cho 3s de Gateway ket noi WiFi...");
                    await Task.Delay(3000, ct).ConfigureAwait(false);

                    TestStepResult wifiVerifyResult = new()
                    {
                        StepName = "WiFi Verify",
                        IsPassed = false,
                        Message = "[ACK][FAIL] WiFi Verify - Chua thuc hien kiem tra WiFi.",
                    };
                    const int maxVerifyAttempts = 2;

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
                                    progress?.Report($"[INFO] Chua ket noi duoc (SSID: '{ssid}', IP: {ip}). Cho 3s va thu lai...");
                                    await Task.Delay(3000, ct).ConfigureAwait(false);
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
                                progress?.Report($"[INFO] Loi khi kiem tra WiFi: {ex.Message}. Thu lai...");
                                await Task.Delay(3000, ct).ConfigureAwait(false);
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
            }

            // 5f. LED Test: chay led_self_test qua RS485 va camera detect ROI.
            progress?.Report("[STEP 2.3] LED Test - RS485 led_self_test (0x10) + Camera ROI");
            TestStepResult ledCommandResult;
            TestStepResult ledRoiResult;

            try
            {
                var ledRoiTask = _ledDetectionService.DetectBellLedColorsAsync(
                    roi1,
                    buttonRois,
                    _ledDetectTimeout,
                    _ledDetectPollDelay,
                    progress,
                    ct);

                await Task.Delay(150, ct).ConfigureAwait(false);
                ledCommandResult = await _rs485Service.RunLedSelfTestAsync(progress, ct).ConfigureAwait(false);
                ledRoiResult = await ledRoiTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
            {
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

            var ledPassed = ledCommandResult.IsPassed && ledRoiResult.IsPassed;
            var ledMessage =
                $"[ACK][{(ledPassed ? "PASS" : "FAIL")}] LED Test - " +
                $"RS485={(ledCommandResult.IsPassed ? "PASS" : "FAIL")}, " +
                $"Camera ROI={(ledRoiResult.IsPassed ? "PASS" : "FAIL")}\n" +
                $"  RS485: {ledCommandResult.Message}\n" +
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

            progress?.Report("[INFO] LED Test PASS: delay 1s truoc khi chay Buzzer Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.4] Buzzer Test - RS485 buzzer_self_test (0x11) + ReadSensorSignal (0x0A)");
            var buzzerResult = await RunNewBuzzerTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(buzzerResult);

            if (!buzzerResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi Buzzer Test that bai.");
                return results;
            }

            progress?.Report("[INFO] Buzzer Test PASS: delay 1s truoc khi chay NTC Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.5] NTC Test - Doc nhiet do qua RS485 GET_TEMPERATURE (0x8D)");
            var ntcResult = await RunNtcTemperatureTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(ntcResult);

            if (!ntcResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi NTC Test that bai.");
                return results;
            }

            progress?.Report("[INFO] NTC Test PASS: delay 1s truoc khi chay WiFi Link Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.6] WiFi Link Test - RS485 wifi_link (0x20)");
            var wifiLinkResult = await RunWifiLinkTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(wifiLinkResult);

            if (!wifiLinkResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi WiFi Link Test that bai.");
                return results;
            }

            progress?.Report("[INFO] WiFi Link Test PASS: delay 1s truoc khi chay Button Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.7] Button Test - ButtonBell1/2/3 + RS485 button_idle (0x13)");
            var buttonResult = await RunBellButtonTestAsync(progress, ct).ConfigureAwait(false);
            results.Add(buttonResult);

            if (!buttonResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi Button Test that bai.");
                return results;
            }

            progress?.Report("[INFO] Button Test PASS: delay 1s truoc khi chay Relay1 Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.8] Relay1 Test - RS485 relay_on (0x16) + delay 1s + G6T Read Input1 Status");
            var relay1Result = await RunRelay1TestAsync(progress, ct).ConfigureAwait(false);
            results.Add(relay1Result);

            if (!relay1Result.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi Relay1 Test that bai.");
                return results;
            }

            progress?.Report("[INFO] Relay1 Test PASS: delay 1s truoc khi chay Relay2 Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.9] Relay2 Test - delay 1s + G6T Read Input2 Status (khong gui relay_on)");
            var relay2Result = await RunRelay2TestAsync(progress, ct).ConfigureAwait(false);
            results.Add(relay2Result);

            if (!relay2Result.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi Relay2 Test that bai.");
                return results;
            }

            // ========================================
            // WDI Test - Watchdog Input Test
            // ========================================
            progress?.Report("[INFO] Relay2 Test PASS: delay 1s truoc khi chay WDI Test.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            progress?.Report("[STEP 2.10] WDI Test - gui TestButton 0x02, delay 3s, gui CloseWdi ON, cho ACK 5s");
            var wdiResult = await RunWdiTestAsync(roi1, buttonRois, progress, ct).ConfigureAwait(false);
            results.Add(wdiResult);

            if (!wdiResult.IsPassed)
            {
                progress?.Report("[ACK][FAIL] Dung flow vi WDI Test that bai.");
                return results;
            }

            progress?.Report("[INFO] WDI Test PASS: delay 1s truoc khi ket thuc flow.");
            await Task.Delay(1000, ct).ConfigureAwait(false);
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

    private async Task<TestStepResult> RunNewBuzzerTestAsync(IProgress<string>? progress, CancellationToken ct, int maxRetries = 5)
    {
        TestStepResult? lastResult = null;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    progress?.Report($"[INFO] Buzzer Test - Retry attempt {attempt}/{maxRetries}");
                }

                progress?.Report($"[STEP] Buzzer Test (Attempt {attempt}/{maxRetries}) - Buoc 1+2: Song song gui RS485 buzzer_self_test (0x11) + ReadSensorSignal (0x0A)");
                
                // ===========================================
                // Bước 1: Gửi ReadSensorSignal (0x0A) trước
                // ===========================================
                var readSensorTask = _testOrchestrator.ReadSensorSignalAsync(ct);
                
                // Delay 150ms để ReadSensorSignal được gửi trước
                await Task.Delay(150, ct).ConfigureAwait(false);
                
                // ===========================================
                // Bước 2: Gửi RS485 buzzer_self_test (không đợi response)
                // ===========================================
                try
                {
                    progress?.Report("[INFO] Buzzer Test: gui RS485 buzzer_self_test (0x11) toi DT COM (no-ack).");
                    await _rs485Service!.SendBuzzerSelfTestNoAckAsync(progress, ct).ConfigureAwait(false);
                    progress?.Report("[INFO] Buzzer Test: RS485 buzzer_self_test da gui thanh cong.");
                }
                catch (Exception ex)
                {
                    var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - RS485 buzzer_self_test loi: {ex.Message}";
                    progress?.Report(message);
                    
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = false,
                        Message = $"[ACK][FAIL] Buzzer Test - RS485 buzzer_self_test loi sau {maxRetries} lan thu.",
                    };
                }

                // ===========================================
                // Đợi ReadSensorSignal response (timeout 5s)
                // ===========================================
                G6TResponse readSensorResponse;
                try
                {
                    progress?.Report("[INFO] Buzzer Test: cho ReadSensorSignal (0x0A) response tu G6T (timeout 5s)...");
                    readSensorResponse = await readSensorTask.ConfigureAwait(false);
                    progress?.Report($"[TX][G6T] ReadSensorSignal: {BitConverter.ToString(readSensorResponse.TxFrame).Replace("-", " ")}");
                    progress?.Report($"[RX][G6T] ReadSensorSignal: {BitConverter.ToString(readSensorResponse.RxFrame).Replace("-", " ")}");
                    progress?.Report($"[INFO] Buzzer Test: ReadSensorSignal response - CommandId=0x{(byte)readSensorResponse.CommandId:X2}, Status=0x{(byte)readSensorResponse.Status:X2}");
                }
                catch (TimeoutException ex)
                {
                    var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - ReadSensorSignal timeout 5s: {ex.Message}";
                    progress?.Report(message);
                    
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = false,
                        Message = $"[ACK][FAIL] Buzzer Test - ReadSensorSignal timeout sau {maxRetries} lan thu.",
                    };
                }
                catch (Exception ex)
                {
                    var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - ReadSensorSignal loi: {ex.Message}";
                    progress?.Report(message);
                    
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = false,
                        Message = $"[ACK][FAIL] Buzzer Test - ReadSensorSignal exception sau {maxRetries} lan thu.",
                    };
                }

                // ===========================================
                // Kiểm tra ReadSensorSignal response
                // ===========================================
                // CommandId phải là 0x02 (TestButton), Status: 0x06=SUCCESS, 0x15=FAIL
                if (readSensorResponse.CommandId != G6TCommandId.TestButton)
                {
                    var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - ReadSensorSignal response CommandId khong hop le: 0x{(byte)readSensorResponse.CommandId:X2}, expected 0x02";
                    progress?.Report(message);
                    
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = false,
                        Message = $"[ACK][FAIL] Buzzer Test - ReadSensorSignal CommandId khong hop le sau {maxRetries} lan thu.",
                    };
                }

                bool testPassed = (byte)readSensorResponse.Status == 0x06;
                
                if (testPassed)
                {
                    var message = $"[ACK][PASS] Buzzer Test - ReadSensorSignal Status=0x06 (SUCCESS) - Buzzer hoat dong tot!";
                    progress?.Report(message);
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = true,
                        Message = message,
                    };
                }
                else if ((byte)readSensorResponse.Status == 0x15)
                {
                    var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - ReadSensorSignal Status=0x15 (FAILED) - Buzzer khong keu hoac G6T khong nhan duoc tin hieu.";
                    progress?.Report(message);
                    
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = false,
                        Message = $"[ACK][FAIL] Buzzer Test - ReadSensorSignal tra ve Status=0x15 (FAILED) sau {maxRetries} lan thu.",
                    };
                }
                else
                {
                    var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - ReadSensorSignal Status khong hop le: 0x{(byte)readSensorResponse.Status:X2}";
                    progress?.Report(message);
                    
                    if (attempt < maxRetries)
                    {
                        progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    
                    return new TestStepResult
                    {
                        StepName = "Buzzer Test",
                        IsPassed = false,
                        Message = $"[ACK][FAIL] Buzzer Test - ReadSensorSignal Status khong hop le sau {maxRetries} lan thu.",
                    };
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
            {
                var message = $"[ACK][FAIL] Buzzer Test Attempt {attempt} - Exception: {ex.Message}";
                progress?.Report(message);
                
                if (attempt < maxRetries)
                {
                    progress?.Report($"[INFO] Retry lai toan bo quy trinh...");
                    await Task.Delay(2000, ct).ConfigureAwait(false);
                    continue;
                }
                
                lastResult = new TestStepResult
                {
                    StepName = "Buzzer Test",
                    IsPassed = false,
                    Message = message,
                };
            }
        }

        return lastResult ?? new TestStepResult
        {
            StepName = "Buzzer Test",
            IsPassed = false,
            Message = $"[ACK][FAIL] Buzzer Test - That bai sau {maxRetries} lan thu.",
        };
    }

    private async Task<TestStepResult> RunNtcTemperatureTestAsync(IProgress<string>? progress, CancellationToken ct)
    {
        const int minNormalTemperatureC = 15;
        const int maxNormalTemperatureC = 45;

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
        const int maxRetries = 4;
        const int retryDelayMs = 1000;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    progress?.Report($"[RETRY] WiFi Link Test - Attempt {attempt}/{maxRetries} after {retryDelayMs}ms delay");
                    await Task.Delay(retryDelayMs, ct).ConfigureAwait(false);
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

    private async Task<TestStepResult> RunRelay1TestAsync(
        IProgress<string>? progress,
        CancellationToken ct)
    {
        const string stepName = "Relay1 Test";
        byte[] expectedPassFrame = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x00, 0xE7 };
        byte[] expectedFailFrame = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x01, 0xE6 };

        try
        {
            // Step 1: Gửi RS485 relay_on (0x16)
            progress?.Report($"[STEP] {stepName}: gui RS485 relay_on (0x16) den DT COM, cho ACK 3s.");
            var relayOnResult = await _rs485Service!.RunRelayOnTestAsync(stepName, progress, ct).ConfigureAwait(false);
            if (!relayOnResult.IsPassed)
            {
                var failMessage = $"[ACK][FAIL] {stepName} - RS485 relay_on FAIL. {relayOnResult.Message}";
                progress?.Report(failMessage);
                
                // Luôn gửi relay_off dù relay_on thất bại
                await SendRelayOffAsync(stepName, progress, ct).ConfigureAwait(false);
                
                return new TestStepResult
                {
                    StepName = stepName,
                    IsPassed = false,
                    Message = failMessage,
                };
            }

            // Step 2: Delay 1s
            progress?.Report($"[INFO] {stepName}: delay 1s truoc khi doc G6T Input1 Status.");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            // Step 3: Đọc G6T Input1 Status (0x02)
            progress?.Report($"[STEP] {stepName}: doc G6T Input1 Status (index 0x02).");
            var inputResponse = await _testOrchestrator.ReadInput1Async(ct).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(inputResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(inputResponse.RxFrame).Replace("-", " ")}");

            // Step 4: Kiểm tra frame
            bool passed = false;
            string message;

            if (inputResponse.RxFrame.Length != 8)
            {
                message = $"[ACK][FAIL] {stepName} - Read Input1 response length invalid: {inputResponse.RxFrame.Length} bytes, expected 8 bytes";
            }
            else if (inputResponse.RxFrame.SequenceEqual(expectedPassFrame))
            {
                passed = true;
                message = $"[ACK][PASS] {stepName} - Input1 frame matched PASS pattern: {BitConverter.ToString(expectedPassFrame).Replace("-", " ")}";
            }
            else if (inputResponse.RxFrame.SequenceEqual(expectedFailFrame))
            {
                passed = false;
                message = $"[ACK][FAIL] {stepName} - Input1 frame matched FAIL pattern: {BitConverter.ToString(expectedFailFrame).Replace("-", " ")}";
            }
            else
            {
                passed = false;
                message = $"[ACK][FAIL] {stepName} - Input1 frame unknown: {BitConverter.ToString(inputResponse.RxFrame).Replace("-", " ")}. Expected PASS: {BitConverter.ToString(expectedPassFrame).Replace("-", " ")} or FAIL: {BitConverter.ToString(expectedFailFrame).Replace("-", " ")}";
            }

            progress?.Report(message);

            // Step 5: Luôn gửi relay_off (0x17) dù PASS hay FAIL
            await SendRelayOffAsync(stepName, progress, ct).ConfigureAwait(false);

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = passed,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] {stepName} - {ex.Message}";
            progress?.Report(message);
            
            // Luôn gửi relay_off ngay cả khi exception
            try
            {
                await SendRelayOffAsync(stepName, progress, ct).ConfigureAwait(false);
            }
            catch
            {
                // Ignore relay_off error in exception handler
            }

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task<TestStepResult> RunRelay2TestAsync(
        IProgress<string>? progress,
        CancellationToken ct)
    {
        const string stepName = "Relay2 Test";
        byte[] expectedPassFrame = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x01, 0xE6 };
        byte[] expectedFailFrame = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x00, 0xE7 };

        try
        {
            // Step 1: Delay 1s (KHÔNG gửi relay_on)
            progress?.Report($"[INFO] {stepName}: delay 1s truoc khi doc G6T Input2 Status (khong gui relay_on).");
            await Task.Delay(1000, ct).ConfigureAwait(false);

            // Step 2: Đọc G6T Input2 Status (0x03)
            progress?.Report($"[STEP] {stepName}: doc G6T Input2 Status (index 0x03).");
            var inputResponse = await _testOrchestrator.ReadInput2Async(ct).ConfigureAwait(false);
            progress?.Report($"[TX][G6T] {BitConverter.ToString(inputResponse.TxFrame).Replace("-", " ")}");
            progress?.Report($"[RX][G6T] {BitConverter.ToString(inputResponse.RxFrame).Replace("-", " ")}");

            // Step 3: Kiểm tra frame
            bool passed = false;
            string message;

            if (inputResponse.RxFrame.Length != 8)
            {
                message = $"[ACK][FAIL] {stepName} - Read Input2 response length invalid: {inputResponse.RxFrame.Length} bytes, expected 8 bytes";
            }
            else if (inputResponse.RxFrame.SequenceEqual(expectedPassFrame))
            {
                passed = true;
                message = $"[ACK][PASS] {stepName} - Input2 frame matched PASS pattern: {BitConverter.ToString(expectedPassFrame).Replace("-", " ")}";
            }
            else if (inputResponse.RxFrame.SequenceEqual(expectedFailFrame))
            {
                passed = false;
                message = $"[ACK][FAIL] {stepName} - Input2 frame matched FAIL pattern: {BitConverter.ToString(expectedFailFrame).Replace("-", " ")}";
            }
            else
            {
                passed = false;
                message = $"[ACK][FAIL] {stepName} - Input2 frame unknown: {BitConverter.ToString(inputResponse.RxFrame).Replace("-", " ")}. Expected PASS: {BitConverter.ToString(expectedPassFrame).Replace("-", " ")} or FAIL: {BitConverter.ToString(expectedFailFrame).Replace("-", " ")}";
            }

            progress?.Report(message);

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = passed,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
        {
            var message = $"[ACK][FAIL] {stepName} - {ex.Message}";
            progress?.Report(message);

            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private async Task SendRelayOffAsync(string context, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report($"[INFO] {context}: gui RS485 relay_off (0x17) den DT COM.");
        var relayOffResult = await _rs485Service!.RunRelayOffTestAsync(context, progress, ct).ConfigureAwait(false);
        if (relayOffResult.IsPassed)
        {
            progress?.Report($"[INFO] {context}: RS485 relay_off thanh cong.");
        }
        else
        {
            progress?.Report($"[WARN] {context}: RS485 relay_off FAIL nhung tiep tuc flow. {relayOffResult.Message}");
        }
    }

    private async Task<TestStepResult> RunWdiTestAsync(
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            return await RunWdiTestCoreAsync(roi1, buttonRois, progress, ct).ConfigureAwait(false);
        }
        finally
        {
            progress?.Report("[INFO] WDI Test: delay 2s de G6T on dinh truoc khi gui CloseWdi OFF cleanup.");
            await Task.Delay(2000, ct).ConfigureAwait(false);
            
            progress?.Report("[INFO] WDI Test: gui CloseWdi OFF truoc khi ket thuc (du PASS hay FAIL).");
            try
            {
                await SendCloseWdiOffAsync("WDI Test Cleanup", progress, ct).ConfigureAwait(false);
            }
            catch
            {
                // Ignore cleanup errors
            }
        }
    }

    private async Task<TestStepResult> RunWdiTestCoreAsync(
        RoiRegion roi1,
        IReadOnlyList<RoiRegion>? buttonRois,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        const int MaxRetries = 2; // Tối đa 2 lần (1 lần đầu + 1 retry)
        
        for (int attempt = 1; attempt <= MaxRetries; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    progress?.Report($"[INFO] WDI Test: thu lai lan {attempt}/{MaxRetries}");
                }

                // Bước 1: Gửi CloseWdi ON (0x04 01) trước
                progress?.Report("[STEP] WDI Test - Buoc 1: gui CloseWdi ON (0x04 01) toi G6T.");
                var closeWdiOnResponse = await _testOrchestrator.SetWdiAsync(true, ct).ConfigureAwait(false);
                
                progress?.Report($"[TX][G6T] {BitConverter.ToString(closeWdiOnResponse.TxFrame).Replace("-", " ")}");
                progress?.Report($"[RX][G6T] {BitConverter.ToString(closeWdiOnResponse.RxFrame).Replace("-", " ")}");
                
                if (!closeWdiOnResponse.IsSuccess)
                {
                    var message = $"[INFO] WDI Test: CloseWdi ON khong gui duoc toi G6T, Status=0x{(byte)closeWdiOnResponse.Status:X2}";
                    progress?.Report(message);
                    
                    if (attempt < MaxRetries)
                    {
                        progress?.Report($"[INFO] WDI Test: retry lan {attempt + 1}...");
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    else
                    {
                        return new TestStepResult
                        {
                            StepName = "WDI Test",
                            IsPassed = false,
                            Message = $"[ACK][FAIL] WDI Test - CloseWdi ON fail sau {MaxRetries} lan thu.",
                        };
                    }
                }
                
                progress?.Report("[INFO] WDI Test - CloseWdi ON da gui toi G6T thanh cong, tiep tuc Step 2.");

                // Bước 2: Delay 1 giây
                progress?.Report("[INFO] WDI Test: delay 1s truoc khi gui ReadSensorSignal...");
                await Task.Delay(1000, ct).ConfigureAwait(false);

                // Bước 3: Gửi ReadSensorSignal (0x0A) và đợi response
                progress?.Report("[STEP] WDI Test - Buoc 2: gui ReadSensorSignal (0x0A) toi G6T.");
                
                G6TResponse? readSensorResponse = null;
                
                try
                {
                    // Gửi lệnh ReadSensorSignal với timeout 5s
                    using var readSensorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    readSensorCts.CancelAfter(TimeSpan.FromSeconds(5));
                    
                    readSensorResponse = await _testOrchestrator.ReadSensorSignalAsync(readSensorCts.Token).ConfigureAwait(false);
                    
                    progress?.Report($"[TX][G6T] {BitConverter.ToString(readSensorResponse.TxFrame).Replace("-", " ")}");
                    progress?.Report($"[RX][G6T] {BitConverter.ToString(readSensorResponse.RxFrame).Replace("-", " ")}");
                    progress?.Report($"[INFO] WDI Test: ReadSensorSignal response - CommandId=0x{(byte)readSensorResponse.CommandId:X2}, Status=0x{(byte)readSensorResponse.Status:X2}");
                    
                    // Kiểm tra response
                    if (readSensorResponse.CommandId == G6TCommandId.TestButton && (byte)readSensorResponse.Status == 0x06)
                    {
                        // SUCCESS
                        var message = "[ACK][PASS] WDI Test - nhan 0x06 (SUCCESS) tu ReadSensorSignal.";
                        progress?.Report(message);
                        return new TestStepResult
                        {
                            StepName = "WDI Test",
                            IsPassed = true,
                            Message = message,
                        };
                    }
                    else if (readSensorResponse.CommandId == G6TCommandId.TestButton && (byte)readSensorResponse.Status == 0x15)
                    {
                        // FAIL - retry
                        progress?.Report("[INFO] WDI Test: nhan 0x15 (FAIL) tu ReadSensorSignal, se retry lai toan bo qua trinh.");
                        if (attempt < MaxRetries)
                        {
                            await Task.Delay(2000, ct).ConfigureAwait(false);
                            continue;
                        }
                        else
                        {
                            var message = "[ACK][FAIL] WDI Test - nhan 0x15 (FAIL) sau 2 lan thu.";
                            progress?.Report(message);
                            return new TestStepResult
                            {
                                StepName = "WDI Test",
                                IsPassed = false,
                                Message = message,
                            };
                        }
                    }
                    else
                    {
                        // Response không hợp lệ
                        progress?.Report($"[INFO] WDI Test: ReadSensorSignal tra ve CommandId=0x{(byte)readSensorResponse.CommandId:X2}, Status=0x{(byte)readSensorResponse.Status:X2} (khong hop le).");
                        if (attempt < MaxRetries)
                        {
                            progress?.Report("[INFO] WDI Test: retry lai toan bo qua trinh...");
                            await Task.Delay(2000, ct).ConfigureAwait(false);
                            continue;
                        }
                        else
                        {
                            var message = $"[ACK][FAIL] WDI Test - ReadSensorSignal tra ve response khong hop le sau {MaxRetries} lan thu.";
                            progress?.Report(message);
                            return new TestStepResult
                            {
                                StepName = "WDI Test",
                                IsPassed = false,
                                Message = message,
                            };
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Timeout 5s - retry toàn bộ
                    progress?.Report("[INFO] WDI Test: ReadSensorSignal timeout 5s, se retry lai toan bo qua trinh.");
                    if (attempt < MaxRetries)
                    {
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    else
                    {
                        var message = "[ACK][FAIL] WDI Test - ReadSensorSignal timeout sau 2 lan thu.";
                        progress?.Report(message);
                        return new TestStepResult
                        {
                            StepName = "WDI Test",
                            IsPassed = false,
                            Message = message,
                        };
                    }
                }
                catch (Exception ex)
                {
                    progress?.Report($"[WARN] WDI Test: ReadSensorSignal exception: {ex.Message}, se retry lai toan bo qua trinh.");
                    if (attempt < MaxRetries)
                    {
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                    else
                    {
                        var message = $"[ACK][FAIL] WDI Test - ReadSensorSignal exception sau {MaxRetries} lan thu: {ex.Message}";
                        progress?.Report(message);
                        return new TestStepResult
                        {
                            StepName = "WDI Test",
                            IsPassed = false,
                            Message = message,
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HardwareException)
            {
                var exceptionMessage = $"[ACK][FAIL] WDI Test - {ex.Message}";
                progress?.Report(exceptionMessage);
                
                if (attempt < MaxRetries)
                {
                    progress?.Report($"[INFO] WDI Test: loi xay ra, retry lan {attempt + 1}...");
                    await Task.Delay(2000, ct).ConfigureAwait(false);
                    continue;
                }
                
                return new TestStepResult
                {
                    StepName = "WDI Test",
                    IsPassed = false,
                    Message = exceptionMessage,
                };
            }
        }

        // Nếu đã retry hết mà vẫn không PASS
        var finalMessage = $"[ACK][FAIL] WDI Test - da thu {MaxRetries} lan nhung van khong PASS.";
        progress?.Report(finalMessage);
        return new TestStepResult
        {
            StepName = "WDI Test",
            IsPassed = false,
            Message = finalMessage,
        };
    }

    private async Task<TestStepResult> RunBellButtonTestAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var subResults = new List<TestStepResult>();

        subResults.Add(await RunBellButtonPressedSubTestAsync(
            buttonIndex: 1,
            sendButtonFunc: token => _testOrchestrator.ButtonBell1Async(token),
            sendButtonOffFunc: token => _testOrchestrator.ButtonBell1OffAsync(token),
            progress,
            ct).ConfigureAwait(false));
        if (!subResults[^1].IsPassed)
        {
            return BuildBellButtonSummary(subResults);
        }

        subResults.Add(await RunBellButtonPressedSubTestAsync(
            buttonIndex: 2,
            sendButtonFunc: token => _testOrchestrator.ButtonBell2Async(token),
            sendButtonOffFunc: token => _testOrchestrator.ButtonBell2OffAsync(token),
            progress,
            ct).ConfigureAwait(false));
        if (!subResults[^1].IsPassed)
        {
            return BuildBellButtonSummary(subResults);
        }

        subResults.Add(await RunBellButtonPressedSubTestAsync(
            buttonIndex: 3,
            sendButtonFunc: token => _testOrchestrator.ButtonBell3Async(token),
            sendButtonOffFunc: token => _testOrchestrator.ButtonBell3OffAsync(token),
            progress,
            ct).ConfigureAwait(false));
        if (!subResults[^1].IsPassed)
        {
            return BuildBellButtonSummary(subResults);
        }

        progress?.Report("[INFO] Button 1/2/3 PASS: chay Button Final Idle.");
        var finalIdleResult = await RunBellButtonFinalIdleTestAsync(progress, ct).ConfigureAwait(false);
        subResults.Add(finalIdleResult);

        var closeWdiFinalResult = await SendCloseWdiOffAsync("Button Test Final Idle", progress, ct).ConfigureAwait(false);
        if (!closeWdiFinalResult.IsPassed && finalIdleResult.IsPassed)
        {
            subResults.Add(closeWdiFinalResult);
        }

        progress?.Report("[INFO] Button Test Final Idle: delay 1s sau CloseWdi OFF truoc khi ket thuc Button Test.");
        await Task.Delay(1000, ct).ConfigureAwait(false);
        return BuildBellButtonSummary(subResults);
    }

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
            progress?.Report($"[INFO] Button Test {buttonIndex}: delay 2s truoc khi gui RS485 button_idle.");
            await Task.Delay(2000, ct).ConfigureAwait(false);

            var idleResult = await RunBellButtonPressedIdleWithRetryAsync(buttonIndex, progress, ct).ConfigureAwait(false);
            
            // Luon phai CloseWdi OFF va ButtonBell OFF du PASS hay FAIL
            var closeWdiResult = await SendCloseWdiOffAsync($"Button Test {buttonIndex}", progress, ct).ConfigureAwait(false);
            
            // Delay 1s sau CloseWdi OFF de G6T on dinh truoc khi gui ButtonBell OFF
            progress?.Report($"[INFO] Button Test {buttonIndex}: delay 1s sau CloseWdi OFF truoc khi gui ButtonBell{buttonIndex} OFF.");
            await Task.Delay(1000, ct).ConfigureAwait(false);
            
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

            progress?.Report($"[INFO] Button Test {buttonIndex}: delay 3s sau ButtonBell{buttonIndex} OFF truoc khi sang buoc tiep theo.");
            await Task.Delay(3000, ct).ConfigureAwait(false);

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

        progress?.Report("[INFO] Button Test 3 retry: delay 5s sau CloseWdi OFF truoc khi retry RS485 button_idle.");
        await Task.Delay(5000, ct).ConfigureAwait(false);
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
            var response = await _testOrchestrator.SetWdiAsync(false, ct).ConfigureAwait(false);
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

        progress?.Report("[INFO] Button Test Final Idle retry: delay 1s sau CloseWdi OFF truoc khi retry.");
        await Task.Delay(1000, ct).ConfigureAwait(false);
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
