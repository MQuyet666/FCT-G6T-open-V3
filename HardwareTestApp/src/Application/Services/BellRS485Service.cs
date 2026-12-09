using FCT.G6T.Domain.Exceptions;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;
using System;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FCT.G6T.Application.Services;

/// <summary>
/// Service giao tiếp RS485 với thiết bị chuông đèn (Bell) theo giao thức GL302A
/// </summary>
public class BellRS485Service : IDisposable
{
    private static readonly Regex ButtonIdleDetailPattern = new(
        @"\A\s*en=(?<enabled>[01]{3})\s+press=(?<first>[01]{3})/(?<second>[01]{3})\s*\z",
        RegexOptions.CultureInvariant);
    private readonly ILogger<BellRS485Service> _logger;
    private readonly Rs485Settings _settings;
    private SerialPort? _serialPort;
    private readonly object _lock = new();
    private string? _gatewaySerial;
    private byte[]? _aesKey;

    // Header cố định theo đặc tả RS485_TOOL_PROTOCOL_STANDARD.md
    private static readonly byte[] FRAME_HEADER = { 0x1F, 0x2F, 0x3F, 0xFF };
    
    // Base AES key theo đặc tả
    private static readonly byte[] BASE_AES_KEY = 
    {
        0x2B, 0x7E, 0x15, 0x16, 0x29, 0xAE, 0xD2, 0xA6,
        0xAB, 0xF7, 0x15, 0x99, 0x09, 0xCF, 0x4F, 0x3C
    };

    public BellRS485Service(ILogger<BellRS485Service> logger, BellWifiConfig? config = null)
    {
        _logger = logger;
        _settings = config?.Rs485Settings ?? new Rs485Settings();
    }

    public bool IsConnected => _serialPort?.IsOpen ?? false;
    public string? ConnectedPort => _serialPort?.PortName;
    public string? GatewaySerial => _gatewaySerial;

    /// <summary>
    /// Kết nối RS485 COM port
    /// </summary>
    public Task ConnectAsync(string comPort, int baudRate = 9600, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_serialPort?.IsOpen == true)
            {
                _logger.LogWarning("RS485 đã kết nối trên port {Port}", _serialPort.PortName);
                return Task.CompletedTask;
            }

            try
            {
                _serialPort = new SerialPort
                {
                    PortName = comPort,
                    BaudRate = baudRate,
                    DataBits = _settings.DataBits,
                    Parity = Enum.Parse<Parity>(_settings.Parity, ignoreCase: true),
                    StopBits = (StopBits)_settings.StopBits,
                    ReadTimeout = _settings.ReadTimeoutMs,
                    WriteTimeout = _settings.WriteTimeoutMs
                };

                _serialPort.Open();
                _logger.LogInformation("[RS485] Đã kết nối {Port} @ {BaudRate} baud, DataBits={DataBits}, Parity={Parity}, StopBits={StopBits}",
                    comPort, baudRate, _serialPort.DataBits, _serialPort.Parity, _serialPort.StopBits);
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[RS485] Lỗi kết nối {Port}", comPort);
                throw new HardwareException($"Không thể mở RS485 port {comPort}: {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// Ngắt kết nối RS485
    /// </summary>
    public Task DisconnectAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_serialPort?.IsOpen == true)
            {
                var port = _serialPort.PortName;
                _serialPort.Close();
                _serialPort.Dispose();
                _serialPort = null;
                _gatewaySerial = null;
                _aesKey = null;
                _logger.LogInformation("[RS485] Đã ngắt kết nối {Port}", port);
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Handshake với Gateway để lấy serial
    /// </summary>
    public async Task<string> HandshakeAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();

        progress?.Report("[STEP] RS485 Handshake: gửi 0x01 để lấy Gateway Serial");

        // Frame: 1F 2F 3F FF 01 [CRC]
        var frame = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01 };
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");
        
        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        // Chờ ACK: 1F 2F 3F FF 02 [serial_12_bytes] [CRC]
        await Task.Delay(_settings.HandshakeResponseDelayMs, ct);
        
        var rxFrame = ReadFrame(7, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        // Validate ACK frame
        if (rxFrame.Length < 19) // Header(4) + CMD(1) + Serial(12) + CRC(2)
        {
            throw new InvalidDataException($"ACK frame quá ngắn: {rxFrame.Length} bytes");
        }

        if (!rxFrame.Take(4).SequenceEqual(FRAME_HEADER))
        {
            throw new InvalidDataException("ACK frame header không hợp lệ");
        }

        if (rxFrame[4] != 0x02)
        {
            throw new InvalidDataException($"ACK command không hợp lệ: 0x{rxFrame[4]:X2}");
        }

        // Validate CRC
        var receivedCrc = (ushort)((rxFrame[^2] << 8) | rxFrame[^1]);
        var calculatedCrc = CalculateCrc16(rxFrame.Take(rxFrame.Length - 2).ToArray());
        if (receivedCrc != calculatedCrc)
        {
            throw new InvalidDataException($"CRC không khớp: received=0x{receivedCrc:X4}, calculated=0x{calculatedCrc:X4}");
        }

        // Lấy serial 12 bytes ASCII
        _gatewaySerial = Encoding.ASCII.GetString(rxFrame, 5, 12);
        progress?.Report($"[ACK][PASS] Handshake - Gateway Serial: {_gatewaySerial}");

        // Derive AES key từ serial
        DeriveAesKey(_gatewaySerial);
        progress?.Report($"[INFO] AES Key derived từ serial: {BitConverter.ToString(_aesKey).Replace("-", " ")}");

        return _gatewaySerial;
    }

    /// <summary>
    /// Cấu hình WiFi cho Gateway
    /// </summary>
    public async Task<bool> SetWifiInfoAsync(string ssid, string password, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report($"[STEP] RS485 Set WiFi: SSID='{ssid}'");

        // Payload: ssid\0password\0
        var payload = Encoding.ASCII.GetBytes($"{ssid}\0{password}\0");
        
        // Build frame: 1F 2F 3F FF 05 0D [payload] [CRC]
        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0x0D }).Concat(payload).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");
        
        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        // Chờ RETURN
        await Task.Delay(_settings.CommandResponseDelayMs, ct);
        
        var rxFrame = ReadFrame(7, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        // Parse RETURN: 1F 2F 3F [status] 04 [CRC]
        if (rxFrame.Length < 6)
        {
            throw new InvalidDataException("RETURN frame quá ngắn");
        }

        var status = rxFrame[3];
        var success = status == 0x00;

        if (success)
        {
            progress?.Report($"[ACK][PASS] Set WiFi - Gateway đã nhận cấu hình WiFi (Status=0x{status:X2})");
        }
        else
        {
            progress?.Report($"[ACK][FAIL] Set WiFi - Gateway trả lỗi (Status=0x{status:X2})");
        }

        return success;
    }

    /// <summary>
    /// Ghi QR code cho chuong den bang simple command SET_QRCODE (0x19).
    /// </summary>
    public async Task<TestStepResult> SetQrCodeAsync(string qrCode, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        var normalizedQrCode = qrCode?.Trim() ?? string.Empty;
        var validationMessage = ValidateQrCodePayload(normalizedQrCode);
        if (validationMessage is not null)
        {
            var invalidMessage = $"[ACK][FAIL] Set QR Code - {validationMessage}";
            progress?.Report(invalidMessage);
            return new TestStepResult
            {
                StepName = "Set QR Code",
                IsPassed = false,
                Message = invalidMessage,
            };
        }

        progress?.Report($"[STEP] RS485 Set QR Code: QR='{normalizedQrCode}'");

        var payload = Encoding.ASCII.GetBytes(normalizedQrCode);
        var frame = FRAME_HEADER
            .Concat(new[] { (byte)Gl302ACommandCode.Simple, (byte)Gl302AFunctionCode.SetQrCode })
            .Concat(payload)
            .ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");

        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        await Task.Delay(_settings.CommandResponseDelayMs, ct).ConfigureAwait(false);

        var rxFrame = ReadFrame(7, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        if (rxFrame.Length < 7)
        {
            var shortMessage = $"[ACK][FAIL] Set QR Code - RETURN frame qua ngan: {rxFrame.Length} bytes";
            progress?.Report(shortMessage);
            return new TestStepResult
            {
                StepName = "Set QR Code",
                IsPassed = false,
                Message = shortMessage,
            };
        }

        ValidateResponseCrc(rxFrame);

        var status = rxFrame[3];
        var passed = status == 0x00;
        var message = passed
            ? $"[ACK][PASS] Set QR Code - Gateway da nhan QR, Status=0x{status:X2}"
            : $"[ACK][FAIL] Set QR Code - Gateway tra loi Status=0x{status:X2}";
        progress?.Report(message);

        return new TestStepResult
        {
            StepName = "Set QR Code",
            IsPassed = passed,
            Message = message,
        };
    }

    /// <summary>
    /// Chay production test led_self_test (0x10) tren Gateway.
    /// </summary>
    public async Task<TestStepResult> RunLedSelfTestAsync(
        IProgress<string>? progress = null, CancellationToken ct = default, Action? onSent = null)
    {
        return await RunSingleProductionTestAsync(
            Gl302AProductionTestId.LedSelfTest,
            "LED Self Test",
            "led_self_test",
            progress,
            ct,
            onSent: onSent).ConfigureAwait(false);
    }

    /// <summary>
    /// Chay production test buzzer_self_test (0x11) tren Gateway.
    /// </summary>
    public async Task<TestStepResult> RunBuzzerSelfTestAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        return await RunSingleProductionTestAsync(
            Gl302AProductionTestId.BuzzerSelfTest,
            "Buzzer Self Test",
            "buzzer_self_test",
            progress,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Chay production test wifi_link (0x20) tren Gateway.
    /// </summary>
    public async Task<TestStepResult> RunWifiLinkTestAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        return await RunSingleProductionTestAsync(
            Gl302AProductionTestId.WifiLink,
            "WiFi Link Test",
            "wifi_link",
            progress,
            ct,
            requireReport: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Chay production test button_idle (0x13) tren Gateway.
    /// </summary>
    public async Task<TestStepResult> RunButtonIdleTestAsync(
        Gl302ATestResultStatus expectedStatus,
        string context,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        bool requireReport = false)
    {
        return await RunSingleProductionTestAsync(
            Gl302AProductionTestId.ButtonIdle,
            $"Button Idle Test {context}",
            "button_idle",
            progress,
            ct,
            expectedStatus,
            requireReport: requireReport).ConfigureAwait(false);
    }

    public Task<TestStepResult> VerifyBellButtonInputsAsync(
        bool pressed, string context, IProgress<string>? progress, CancellationToken ct)
    {
        var expectedStatus = pressed ? Gl302ATestResultStatus.Fail : Gl302ATestResultStatus.Pass;
        var expectedSample = pressed ? "111" : "000";
        return RunSingleProductionTestAsync(
            Gl302AProductionTestId.ButtonIdle,
            $"Button Idle Test {context}",
            "button_idle",
            progress,
            ct,
            expectedStatus,
            requireReport: true,
            validateReport: report => ValidateBellButtonSamples(report.Detail, expectedSample));
    }

    /// <summary>
    /// Chay production test relay_on (0x16) tren Gateway.
    /// </summary>
    public async Task<TestStepResult> RunRelayOnTestAsync(
        string context,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await RunSingleProductionTestAsync(
            Gl302AProductionTestId.RelayOn,
            $"Relay On Test {context}",
            "relay_on",
            progress,
            ct,
            readTimeoutMs: 20000).ConfigureAwait(false);
    }

    /// <summary>
    /// Gui relay_on (0x16) KHONG doc response — Gateway khong gui ACK cho lenh nay.
    /// Dung ket hop voi kiem tra Input2/3 de verify relay da bat.
    /// </summary>
    public Task SendRelayOnNoAckAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report("[STEP] RS485 relay_on: gui RUN_SINGLE_TEST relay_on (0x16), khong doc ACK");

        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0xC0, (byte)Gl302AProductionTestId.RelayOn }).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");

        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Chay production test relay_off (0x17) tren Gateway.
    /// </summary>
    public async Task<TestStepResult> RunRelayOffTestAsync(
        string context,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await RunSingleProductionTestAsync(
            Gl302AProductionTestId.RelayOff,
            $"Relay Off Test {context}",
            "relay_off",
            progress,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Gui relay_off (0x17) KHONG doc response — bo ACK, chi delay 0.5s.
    /// </summary>
    public Task SendRelayOffNoAckAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report("[STEP] RS485 relay_off: gui RUN_SINGLE_TEST relay_off (0x17), khong doc ACK");

        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0xC0, (byte)Gl302AProductionTestId.RelayOff }).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");

        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Gui buzzer_self_test (0x11) nhung khong doc RETURN/ACK tu RS485.
    /// </summary>
    public Task SendBuzzerSelfTestNoAckAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report("[STEP] RS485 Buzzer Self Test: gui RUN_SINGLE_TEST buzzer_self_test (0x11), khong doc ACK RS485");

        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0xC0, (byte)Gl302AProductionTestId.BuzzerSelfTest }).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");

        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        return Task.CompletedTask;
    }

    private async Task<TestStepResult> RunSingleProductionTestAsync(
        Gl302AProductionTestId testId,
        string stepName,
        string testName,
        IProgress<string>? progress,
        CancellationToken ct,
        Gl302ATestResultStatus expectedStatus = Gl302ATestResultStatus.Pass,
        int readTimeoutMs = 0,
        bool requireReport = false,
        Func<Gl302ATestReport, string?>? validateReport = null,
        Action? onSent = null)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report($"[STEP] RS485 {stepName}: gui RUN_SINGLE_TEST {testName} (0x{(byte)testId:X2})");

        // Frame: 1F 2F 3F FF 05 C0 [test_id] [CRC]
        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0xC0, (byte)testId }).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");

        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        onSent?.Invoke();
        await Task.Delay(_settings.CommandResponseDelayMs, ct).ConfigureAwait(false);

        // Dùng readTimeoutMs nếu được truyền vào (ví dụ relay_on cần 20s), ngược lại dùng ReadTimeout mặc định
        var rxFrame = readTimeoutMs > 0
            ? ReadFrame(19, readTimeoutMs, progress)
            : ReadFrame(19, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        if (rxFrame.Length < 7)
        {
            var shortMessage = $"[ACK][FAIL] {stepName} - RETURN frame qua ngan: {rxFrame.Length} bytes";
            progress?.Report(shortMessage);
            return new TestStepResult
            {
                StepName = $"{stepName} Command",
                IsPassed = false,
                Message = shortMessage,
            };
        }

        ValidateResponseCrc(rxFrame);

        var status = rxFrame[3];
        if (status != 0x00)
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Gateway tra loi Status=0x{status:X2}";
            progress?.Report(failMessage);
            return new TestStepResult
            {
                StepName = $"{stepName} Command",
                IsPassed = false,
                Message = failMessage,
            };
        }

        var encryptedPayload = rxFrame.Skip(5).Take(rxFrame.Length - 7).ToArray();
        var payload = encryptedPayload.Length > 0 ? DecryptAes(encryptedPayload) : Array.Empty<byte>();
        return EvaluateSingleProductionTestReport(testId, stepName, expectedStatus, payload, requireReport, progress, validateReport);
    }

    private static TestStepResult EvaluateSingleProductionTestReport(
        Gl302AProductionTestId testId,
        string stepName,
        Gl302ATestResultStatus expectedStatus,
        byte[] payload,
        bool requireReport,
        IProgress<string>? progress,
        Func<Gl302ATestReport, string?>? validateReport = null)
    {
        var report = TryParseSingleTestReport(payload, requireCompletePayload: requireReport || validateReport is not null);
        if (report is null)
        {
            var message = requireReport
                ? $"[ACK][FAIL] {stepName} - Gateway ACK OK nhung thieu report hop le cho TestId=0x{(byte)testId:X2}."
                : $"[ACK][PASS] {stepName} - Gateway ACK OK, khong co report payload.";
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = $"{stepName} Command",
                IsPassed = !requireReport,
                Message = message,
            };
        }

        var matchesTestId = !requireReport || report.TestId == (byte)testId;
        var detailError = matchesTestId ? validateReport?.Invoke(report) : null;
        var passed = matchesTestId && report.Status == expectedStatus && detailError is null;
        var testIdMismatch = matchesTestId ? string.Empty : $", Expected TestId=0x{(byte)testId:X2}";
        var reportMessage =
            $"[ACK][{(passed ? "PASS" : "FAIL")}] {stepName} - " +
            $"TestId=0x{report.TestId:X2}, Status={report.Status}, Duration={report.DurationMs}ms, " +
            $"Expected={expectedStatus}{testIdMismatch}, Name='{report.Name}', Detail='{report.Detail}'";
        if (detailError is not null)
            reportMessage += $", {detailError}";
        progress?.Report(reportMessage);

        return new TestStepResult
        {
            StepName = $"{stepName} Command",
            IsPassed = passed,
            Message = reportMessage,
        };
    }

    private static string? ValidateBellButtonSamples(string detail, string expectedSample)
    {
        var match = ButtonIdleDetailPattern.Match(detail);
        if (!match.Success)
            return $"Detail khong hop le. Mong doi en=111 press={expectedSample}/{expectedSample}.";

        var enabled = match.Groups["enabled"].Value;
        if (enabled != "111")
            return $"Chua bat kiem tra du 3 nut. Mong doi en=111, nhan en={enabled}.";

        var first = match.Groups["first"].Value;
        var second = match.Groups["second"].Value;
        return first == expectedSample && second == expectedSample
            ? null
            : $"Mong doi press={expectedSample}/{expectedSample}, nhan press={first}/{second}.";
    }

    /// <summary>
    /// Lấy thông tin WiFi hiện tại từ Gateway
    /// </summary>
    public async Task<(bool connected, string ssid, string ipAddress, int rssi)> GetWifiInfoAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report("[STEP] RS485 Get WiFi Info: gui lenh 0x9A");

        // Build frame: 1F 2F 3F FF 05 9A [CRC]
        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0x9A }).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");
        
        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        // Chờ RETURN với payload
        await Task.Delay(_settings.CommandResponseDelayMs, ct);
        
        var rxFrame = ReadFrame(7, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        // Parse RETURN: 1F 2F 3F [status] 04 [encrypted_payload] [CRC]
        if (rxFrame.Length < 6)
        {
            throw new InvalidDataException("RETURN frame quá ngắn");
        }

        var status = rxFrame[3];
        if (status != 0x00)
        {
            progress?.Report($"[ACK][FAIL] Get WiFi Info - Gateway trả lỗi (Status=0x{status:X2})");
            return (false, "", "", 0);
        }

        // Payload bắt đầu từ byte 5, kết thúc trước 2 byte CRC cuối
        var encryptedPayload = rxFrame.Skip(5).Take(rxFrame.Length - 7).ToArray();
        
        // Decrypt payload bằng AES
        var decryptedPayload = DecryptAes(encryptedPayload);
        
        // Parse payload: mac[6] ip[4] gw[4] nm[4] mode[1] ssid[33]
        // Total: 52 bytes
        if (decryptedPayload.Length < 52)
        {
            throw new InvalidDataException($"Payload quá ngắn: {decryptedPayload.Length} bytes");
        }

        // Parse IP address (bytes 6-9)
        var ipBytes = decryptedPayload.Skip(6).Take(4).ToArray();
        var ipAddress = $"{ipBytes[0]}.{ipBytes[1]}.{ipBytes[2]}.{ipBytes[3]}";
        
        // Parse SSID (bytes 19-51, null-terminated)
        var ssidBytes = decryptedPayload.Skip(19).Take(33).ToArray();
        var ssidLength = Array.IndexOf(ssidBytes, (byte)0);
        if (ssidLength < 0) ssidLength = 33;
        var ssid = Encoding.ASCII.GetString(ssidBytes, 0, ssidLength);

        // Kiểm tra connected: IP khác 0.0.0.0 và SSID không rỗng
        var connected = ipAddress != "0.0.0.0" && !string.IsNullOrEmpty(ssid);

        progress?.Report($"[INFO] WiFi Info - Connected: {connected}, SSID: '{ssid}', IP: {ipAddress}");

        // Nếu connected, lấy thêm RSSI
        int rssi = 0;
        if (connected)
        {
            try
            {
                rssi = await GetWifiRssiAsync(progress, ct);
            }
            catch
            {
                rssi = 0; // Không lấy được RSSI thì để 0
            }
        }

        return (connected, ssid, ipAddress, rssi);
    }

    /// <summary>
    /// Doc nhiet do NTC qua GET_TEMPERATURE (0x8D). Payload sau decrypt: int8 do C.
    /// </summary>
    public async Task<int> GetTemperatureAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report("[STEP] RS485 Get Temperature: gui GET_TEMPERATURE (0x8D)");

        var frame = FRAME_HEADER.Concat(new[] { (byte)Gl302ACommandCode.Simple, (byte)Gl302AFunctionCode.GetTemperature }).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");

        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        await Task.Delay(_settings.CommandResponseDelayMs, ct).ConfigureAwait(false);

        var rxFrame = ReadFrame(7, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        if (rxFrame.Length < 7)
        {
            throw new InvalidDataException($"GET_TEMPERATURE RETURN frame qua ngan: {rxFrame.Length} bytes");
        }

        ValidateResponseCrc(rxFrame);

        var status = rxFrame[3];
        if (status != 0x00)
        {
            throw new InvalidDataException($"GET_TEMPERATURE Gateway tra loi Status=0x{status:X2}");
        }

        var encryptedPayload = rxFrame.Skip(5).Take(rxFrame.Length - 7).ToArray();
        if (encryptedPayload.Length == 0)
        {
            throw new InvalidDataException("GET_TEMPERATURE khong co payload.");
        }

        var payload = encryptedPayload.Length % 16 == 0
            ? DecryptAes(encryptedPayload)
            : encryptedPayload;
        if (payload.Length < 1)
        {
            throw new InvalidDataException("GET_TEMPERATURE payload qua ngan.");
        }

        var temperature = unchecked((sbyte)payload[0]);
        progress?.Report($"[INFO] NTC Temperature - {temperature} C");
        return temperature;
    }

    /// <summary>
    /// Lấy RSSI của WiFi hiện tại (từ wifi_link test)
    /// </summary>
    private async Task<int> GetWifiRssiAsync(IProgress<string>? progress, CancellationToken ct)
    {
        // Tạm thời return 0, sẽ implement sau nếu cần
        await Task.CompletedTask;
        return 0;
    }

    /// <summary>
    /// Decrypt AES-128-ECB payload
    /// </summary>
    private byte[] DecryptAes(byte[] encryptedData)
    {
        if (_aesKey == null)
        {
            throw new InvalidOperationException("AES key chưa được khởi tạo");
        }

        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = _aesKey;
        aes.Mode = System.Security.Cryptography.CipherMode.ECB;
        aes.Padding = System.Security.Cryptography.PaddingMode.None;

        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(encryptedData, 0, encryptedData.Length);
    }

    private TestStepResult BuildCrcFailResult(byte[] rxFrame)
    {
        try
        {
            ValidateResponseCrc(rxFrame);
            return new TestStepResult
            {
                StepName = "CRC",
                IsPassed = true,
                Message = "[ACK][PASS] CRC OK",
            };
        }
        catch (InvalidDataException ex)
        {
            return new TestStepResult
            {
                StepName = "CRC",
                IsPassed = false,
                Message = ex.Message,
            };
        }
    }

    private static string? ValidateQrCodePayload(string qrCode)
    {
        if (string.IsNullOrEmpty(qrCode))
        {
            return "QR payload rong.";
        }

        var byteCount = Encoding.ASCII.GetByteCount(qrCode);
        if (byteCount > 32)
        {
            return $"QR payload qua dai: {byteCount} bytes, toi da 32 bytes.";
        }

        if (qrCode.Any(ch => ch < 0x20 || ch > 0x7E))
        {
            return "QR payload chi duoc chua ky tu ASCII in duoc (0x20-0x7E).";
        }

        return null;
    }

    /// <summary>
    /// Gửi certificate (CA/Client/Key) cho Gateway qua RS485
    /// Function Code: 0x0A (SetCertificate)
    /// </summary>
    /// <param name="certType">Loại certificate: "ca", "client", "key"</param>
    /// <param name="certContent">Nội dung certificate (PEM format)</param>
    public async Task<bool> SetCertificateAsync(string certType, string certContent, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        if (string.IsNullOrWhiteSpace(certContent))
        {
            progress?.Report($"[WARN] SetCertificate '{certType}' - Cert content is empty, skipping");
            return true; // Không coi là lỗi nếu cert rỗng
        }

        progress?.Report($"[STEP] RS485 Set Certificate: Type='{certType}', Size={certContent.Length} bytes");

        // Validate cert type
        var normalizedType = certType.ToLowerInvariant();
        if (normalizedType != "ca" && normalizedType != "client" && normalizedType != "key")
        {
            throw new ArgumentException($"Invalid cert type: {certType}. Must be 'ca', 'client', or 'key'");
        }

        // Certificate thường rất dài (~1.5KB), cần split thành chunks
        const int maxChunkSize = 240; // 256 - header(4) - cmd(2) - func(1) - chunk_info(3) - crc(2) = 244, dùng 240 cho an toàn
        var certBytes = Encoding.ASCII.GetBytes(certContent);
        var totalChunks = (certBytes.Length + maxChunkSize - 1) / maxChunkSize;

        progress?.Report($"[INFO] Certificate sẽ được gửi qua {totalChunks} chunks");

        for (int chunkIndex = 0; chunkIndex < totalChunks; chunkIndex++)
        {
            var offset = chunkIndex * maxChunkSize;
            var chunkSize = Math.Min(maxChunkSize, certBytes.Length - offset);
            var chunkData = new byte[chunkSize];
            Array.Copy(certBytes, offset, chunkData, 0, chunkSize);

            // Payload: type(1 byte) | chunk_index(1 byte) | total_chunks(1 byte) | chunk_data
            var payload = new[] { (byte)normalizedType[0], (byte)chunkIndex, (byte)totalChunks }
                .Concat(chunkData)
                .ToArray();

            // Build frame: 1F 2F 3F FF 05 0A [payload] [CRC]
            //                              ↑ Function code 0x0A (SetCertificate)
            var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0x0A }).Concat(payload).ToArray();
            var crc = CalculateCrc16(frame);
            var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

            progress?.Report($"[TX][RS485] Chunk {chunkIndex + 1}/{totalChunks}: {BitConverter.ToString(txFrame.Take(20).ToArray()).Replace("-", " ")}... (total {txFrame.Length} bytes)");

            lock (_lock)
            {
                _serialPort!.DiscardInBuffer();
                _serialPort.Write(txFrame, 0, txFrame.Length);
            }

            // Chờ RETURN (cert lớn, gateway cần thời gian xử lý)
            await Task.Delay(_settings.CertificateChunkResponseDelayMs, ct);

            var rxFrame = ReadFrame(7, progress);
            progress?.Report($"[RX][RS485] Chunk {chunkIndex + 1}/{totalChunks}: {BitConverter.ToString(rxFrame).Replace("-", " ")}");

            var status = rxFrame[3];
            if (status != 0x00)
            {
                var message = $"[ACK][FAIL] Set Certificate '{certType}' Chunk {chunkIndex + 1}/{totalChunks} - Gateway trả lỗi (Status=0x{status:X2})";
                progress?.Report(message);
                return false;
            }

            progress?.Report($"[ACK][PASS] Chunk {chunkIndex + 1}/{totalChunks} OK");
        }

        progress?.Report($"[ACK][PASS] Set Certificate '{certType}' - Hoàn thành {totalChunks} chunks");
        return true;
    }

    /// <summary>
    /// Cấu hình Server/MQTT cho Gateway
    /// </summary>
    public async Task<bool> SetServerInfoAsync(string uri, string? username = null, string? password = null, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        EnsureHandshaked();

        progress?.Report($"[STEP] RS485 Set Server: URI='{uri}'");

        // Payload: uri\0[user\0][pass\0], pad đến bội số 16
        var payloadStr = string.IsNullOrEmpty(username) 
            ? $"{uri}\0" 
            : $"{uri}\0{username}\0{password}\0";
        
        var payload = Encoding.ASCII.GetBytes(payloadStr);
        
        // Pad đến bội số 16
        var paddedLength = ((payload.Length + 15) / 16) * 16;
        var paddedPayload = new byte[paddedLength];
        Array.Copy(payload, paddedPayload, payload.Length);

        // Build frame: 1F 2F 3F FF 05 09 [payload] [CRC]
        var frame = FRAME_HEADER.Concat(new byte[] { 0x05, 0x09 }).Concat(paddedPayload).ToArray();
        var crc = CalculateCrc16(frame);
        var txFrame = frame.Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) }).ToArray();

        progress?.Report($"[TX][RS485] {BitConverter.ToString(txFrame).Replace("-", " ")}");
        
        lock (_lock)
        {
            _serialPort!.DiscardInBuffer();
            _serialPort.Write(txFrame, 0, txFrame.Length);
        }

        // Chờ RETURN
        await Task.Delay(_settings.CommandResponseDelayMs, ct);
        
        var rxFrame = ReadFrame(7, progress);
        progress?.Report($"[RX][RS485] {BitConverter.ToString(rxFrame).Replace("-", " ")}");

        var status = rxFrame[3];
        var success = status == 0x00;

        if (success)
        {
            progress?.Report($"[ACK][PASS] Set Server - Gateway đã nhận cấu hình Server (Status=0x{status:X2})");
        }
        else
        {
            progress?.Report($"[ACK][FAIL] Set Server - Gateway trả lỗi (Status=0x{status:X2})");
        }

        return success;
    }

    /// <summary>
    /// Đọc frame từ serial port
    /// </summary>
    private byte[] ReadFrame(int minimumBytes, IProgress<string>? progress = null)
        => ReadFrame(minimumBytes, _serialPort!.ReadTimeout, progress);

    /// <summary>
    /// Đọc frame từ serial port với custom timeout (ms).
    /// </summary>
    private byte[] ReadFrame(int minimumBytes, int timeoutMs, IProgress<string>? progress = null)
    {
        lock (_lock)
        {
            var port = _serialPort!;
            var buffer = new List<byte>();
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(100, timeoutMs));

            DateTime? lastReadAt = null;
            var idleTimeout = TimeSpan.FromMilliseconds(_settings.FrameIdleTimeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                while (port.BytesToRead > 0)
                {
                    buffer.Add((byte)port.ReadByte());
                    lastReadAt = DateTime.UtcNow;
                }

                if (buffer.Count >= minimumBytes &&
                    lastReadAt.HasValue &&
                    DateTime.UtcNow - lastReadAt.Value >= idleTimeout)
                {
                    return ExtractLatestResponseFrame(buffer);
                }

                Thread.Sleep(_settings.FramePollIntervalMs);
            }
            
            if (buffer.Count == 0)
            {
                throw new TimeoutException("Không nhận được dữ liệu từ Gateway");
            }

            return ExtractLatestResponseFrame(buffer);
        }
    }

    private static byte[] ExtractLatestResponseFrame(List<byte> buffer)
    {
        for (var i = buffer.Count - 3; i >= 0; i--)
        {
            if (buffer[i] == 0x1F && buffer[i + 1] == 0x2F && buffer[i + 2] == 0x3F)
            {
                return buffer.Skip(i).ToArray();
            }
        }

        return buffer.ToArray();
    }

    private void ValidateResponseCrc(byte[] rxFrame)
    {
        if (rxFrame.Length < 3)
        {
            throw new InvalidDataException("Frame qua ngan, khong co CRC.");
        }

        var receivedCrc = (ushort)((rxFrame[^2] << 8) | rxFrame[^1]);
        var calculatedCrc = CalculateCrc16(rxFrame.Take(rxFrame.Length - 2).ToArray());
        if (receivedCrc != calculatedCrc)
        {
            throw new InvalidDataException($"CRC khong khop: received=0x{receivedCrc:X4}, calculated=0x{calculatedCrc:X4}");
        }
    }

    private static Gl302ATestReport? TryParseSingleTestReport(byte[] payload, bool requireCompletePayload)
    {
        if (payload.Length < 8 || payload[0] != 0xA1)
        {
            return null;
        }

        var offset = 8;
        if (requireCompletePayload)
        {
            if (offset >= payload.Length)
                return null;

            var detailLengthOffset = offset + 1 + payload[offset];
            if (detailLengthOffset >= payload.Length ||
                detailLengthOffset + 1 + payload[detailLengthOffset] > payload.Length)
                return null;
        }

        var name = ReadLengthPrefixedString(payload, ref offset);
        var detail = ReadLengthPrefixedString(payload, ref offset);

        return new Gl302ATestReport
        {
            ReportType = payload[0],
            Version = payload[1],
            TestId = payload[2],
            Status = (Gl302ATestResultStatus)payload[3],
            Category = (Gl302ATestCategory)payload[4],
            Flags = payload[5],
            DurationMs = payload[6] | (payload[7] << 8),
            Name = name,
            Detail = detail,
        };
    }

    private static string ReadLengthPrefixedString(byte[] payload, ref int offset)
    {
        if (offset >= payload.Length)
        {
            return string.Empty;
        }

        var length = payload[offset++];
        if (length == 0 || offset >= payload.Length)
        {
            return string.Empty;
        }

        var available = Math.Min(length, payload.Length - offset);
        var value = Encoding.UTF8.GetString(payload, offset, available).TrimEnd('\0');
        offset += available;
        return value;
    }

    /// <summary>
    /// Tính CRC16 theo lookup table chuẩn RS485 Gateway
    /// </summary>
    private ushort CalculateCrc16(byte[] data)
    {
        ushort crc = 0xFFFF;
        
        foreach (var b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
            {
                if ((crc & 0x0001) != 0)
                {
                    crc = (ushort)((crc >> 1) ^ 0xA001);
                }
                else
                {
                    crc >>= 1;
                }
            }
        }
        
        return crc;
    }

    /// <summary>
    /// Derive AES key từ Gateway serial
    /// </summary>
    private void DeriveAesKey(string serial)
    {
        _aesKey = new byte[16];
        Array.Copy(BASE_AES_KEY, _aesKey, 16);

        // Tính CRC16 trên 12 ký tự ASCII của serial
        var serialBytes = Encoding.ASCII.GetBytes(serial);
        var crc = CalculateCrc16(serialBytes);

        // Ghi đè key[14] = crc_high, key[15] = crc_low
        _aesKey[14] = (byte)(crc >> 8);
        _aesKey[15] = (byte)(crc & 0xFF);
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("RS485 chưa kết nối. Hãy gọi ConnectAsync() trước.");
        }
    }

    private void EnsureHandshaked()
    {
        if (string.IsNullOrEmpty(_gatewaySerial))
        {
            throw new InvalidOperationException("Chưa thực hiện Handshake. Hãy gọi HandshakeAsync() trước.");
        }
    }

    public void Dispose()
    {
        DisconnectAsync().GetAwaiter().GetResult();
    }
}
