using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using FCT.G6T.HAL.Serial;
using Microsoft.Extensions.Logging;
using DomainHardwareException = FCT.G6T.Domain.Exceptions.HardwareException;
using HalHardwareException = FCT.G6T.HAL.Serial.HardwareException;

namespace FCT.G6T.Infrastructure.Serial;

public class LightBellAdapter : ILightBellAdapter
{
    private static readonly TimeSpan FrameIdleTimeout = TimeSpan.FromMilliseconds(30);

    private readonly ISerialPortWrapper _port;
    private readonly ILogger<LightBellAdapter> _logger;
    private readonly TimeSpan _ackTimeout;
    private readonly int _retryCount;
    private string _connectedComPort = string.Empty;

    public LightBellAdapter(ISerialPortWrapper port, ILogger<LightBellAdapter> logger, TimeSpan ackTimeout, int retryCount)
    {
        _port = port;
        _logger = logger;
        _ackTimeout = ackTimeout;
        _retryCount = Math.Max(0, retryCount);
    }

    public bool IsConnected => _port.IsOpen;
    public string ConnectedComPort => _connectedComPort;

    public async Task ConnectAsync(string comPort, int baudRate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(comPort))
        {
            throw new ArgumentException("COM port khong hop le.", nameof(comPort));
        }

        if (_port.IsOpen)
        {
            await _port.CloseAsync(ct).ConfigureAwait(false);
        }

        try
        {
            await _port.OpenAsync(comPort, baudRate, ct).ConfigureAwait(false);
        }
        catch (HalHardwareException ex) when (ex.InnerException is UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"COM {comPort} dang bi chiem. Hay dong ung dung khac dang su dung cong.", ex);
        }
        catch (HalHardwareException ex)
        {
            throw new InvalidOperationException($"Khong mo duoc COM {comPort}. {ex.Message}", ex);
        }

        _connectedComPort = comPort;
        _logger.LogInformation("Light bell connected on {ComPort} @ {BaudRate} (RS485)", comPort, baudRate);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_port.IsOpen)
        {
            await _port.CloseAsync(ct).ConfigureAwait(false);
        }

        _connectedComPort = string.Empty;
    }

    public Task<Gl302AResponse> HandshakeAsync(CancellationToken ct = default)
    {
        return SendAsync(Gl302AProtocol.BuildHandshakeRequest(), null, ct);
    }

    public Task<Gl302AResponse> ClearDataAsync(CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.ClearData, new byte[] { 0xFF }, null, ct);
    }

    public Task<Gl302AResponse> SetDeviceIdAsync(string serial, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.SetDeviceId, Gl302AProtocol.BuildSetDeviceIdPayload(serial), null, ct);
    }

    public Task<Gl302AResponse> RebootAsync(CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.Reboot, null, null, ct);
    }

    public Task<Gl302AResponse> SetLogEnableAsync(bool enabled, byte logLevel, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.SetLogEnable, new[] { enabled ? (byte)0x01 : (byte)0x00, logLevel }, null, ct);
    }

    public Task<Gl302AResponse> GetDeviceIdAsync(string? gatewaySerial = null, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.GetDeviceId, null, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> GetBatvolAsync(string? gatewaySerial = null, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.GetBatvol, null, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> GetTemperatureAsync(string? gatewaySerial = null, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.GetTemperature, null, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> GetTestManifestAsync(string? gatewaySerial = null, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.GetTestManifest, null, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> GetLastTestReportAsync(string? gatewaySerial = null, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.GetLastTestReport, null, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> RunAllTestsAsync(byte profileId, string? gatewaySerial = null, CancellationToken ct = default)
    {
        return SendSimpleAsync(Gl302AFunctionCode.RunAllTests, new[] { profileId }, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> RunSingleTestAsync(
        Gl302AProductionTestId testId,
        byte[]? extraConfig = null,
        string? gatewaySerial = null,
        CancellationToken ct = default)
    {
        var payload = Gl302AProtocol.BuildRunSingleTestPayload(testId, extraConfig);
        return SendSimpleAsync(Gl302AFunctionCode.RunSingleTest, payload, gatewaySerial, ct);
    }

    public Task<Gl302AResponse> RelayOnAsync(CancellationToken ct = default)
    {
        return RunSingleTestAsync(Gl302AProductionTestId.RelayOn, null, null, ct);
    }

    public Task<Gl302AResponse> RelayOffAsync(CancellationToken ct = default)
    {
        return RunSingleTestAsync(Gl302AProductionTestId.RelayOff, null, null, ct);
    }

    public Task<Gl302AResponse> DeviceTestAsync(CancellationToken ct = default)
    {
        // Frame: 1F 2F 3F FF 00 07 00 <BCC>
        // 1F 2F 3F = Header
        // FF = Request marker
        // 00 = Command code (custom device test)
        // 07 = Function code (device test)
        // 00 = Payload (empty)
        // <BCC> = CRC16 (2 bytes, little-endian)
        var frameWithoutCrc = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x00, 0x07, 0x00 };
        var txFrame = AppendCrc(frameWithoutCrc);
        return SendAsync(txFrame, null, ct);
    }

    private static byte[] AppendCrc(byte[] frameWithoutCrc)
    {
        var crc = CalculateCrc(frameWithoutCrc);
        var frame = new byte[frameWithoutCrc.Length + 2];
        Buffer.BlockCopy(frameWithoutCrc, 0, frame, 0, frameWithoutCrc.Length);
        frame[^2] = (byte)(crc & 0xFF);
        frame[^1] = (byte)((crc >> 8) & 0xFF);
        return frame;
    }

    private static ushort CalculateCrc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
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

    public async Task SendFrameNoAckAsync(Gl302AProductionTestId testId, CancellationToken ct = default)
    {
        if (!_port.IsOpen)
        {
            throw new InvalidOperationException("Light bell DT COM (RS485) chua ket noi.");
        }

        var payload = Gl302AProtocol.BuildRunSingleTestPayload(testId, null);
        var txFrame = Gl302AProtocol.BuildSimpleRequest(Gl302AFunctionCode.RunSingleTest, payload);
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;

        _logger.LogInformation("GL302A TX (no-ack) [{Port}]: {Frame}", portName, ToHex(txFrame));
        await _port.SendAsync(txFrame, ct).ConfigureAwait(false);
    }

    private Task<Gl302AResponse> SendSimpleAsync(
        Gl302AFunctionCode function,
        byte[]? payload,
        string? gatewaySerial,
        CancellationToken ct)
    {
        return SendAsync(Gl302AProtocol.BuildSimpleRequest(function, payload), gatewaySerial, ct);
    }

    private async Task<Gl302AResponse> SendAsync(byte[] txFrame, string? gatewaySerial, CancellationToken ct)
    {
        if (!_port.IsOpen)
        {
            throw new InvalidOperationException("Light bell DT COM (RS485) chua ket noi.");
        }

        Exception? lastError = null;
        var traceLines = new List<string>();
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;

        for (var attempt = 1; attempt <= _retryCount + 1; attempt++)
        {
            var txTrace = $"GL302A TX [{portName}] attempt {attempt}: {ToHex(txFrame)}";
            traceLines.Add(txTrace);
            _logger.LogInformation("{Message}", txTrace);

            try
            {
                await _port.SendAsync(txFrame, ct).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_ackTimeout);
                var rxFrame = await _port.ReceiveUntilIdleAsync(
                    FrameIdleTimeout,
                    Gl302AProtocol.MinimumFrameLength,
                    timeoutCts.Token).ConfigureAwait(false);

                var rxTrace = $"GL302A RX [{portName}] attempt {attempt}: {ToHex(rxFrame)}";
                traceLines.Add(rxTrace);
                _logger.LogInformation("{Message}", rxTrace);

                return Gl302AProtocol.ParseResponse(portName, txFrame, rxFrame, gatewaySerial, traceLines.ToList());
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastError = new TimeoutException($"GL302A timeout | [TX][{portName}] {ToHex(txFrame)} | [RX][{portName}] <empty>");
            }
            catch (InvalidDataException ex)
            {
                lastError = ex;
            }
            catch (HalHardwareException ex)
            {
                throw new DomainHardwareException($"Light bell DT COM {portName} hardware error.", ex);
            }

            if (attempt <= _retryCount)
            {
                var retryTrace = $"GL302A RX [{portName}] attempt {attempt}: timeout/invalid frame, retry";
                traceLines.Add(retryTrace);
                _logger.LogWarning("{Message}", retryTrace);
                await Task.Delay(TimeSpan.FromMilliseconds(150), ct).ConfigureAwait(false);
            }
        }

        throw lastError ?? new TimeoutException($"GL302A timeout | [TX][{portName}] {ToHex(txFrame)} | [RX][{portName}] <empty>");
    }

    private static string ToHex(byte[] data)
    {
        return data.Length == 0 ? "<empty>" : string.Join(" ", data.Select(value => value.ToString("X2")));
    }

    public void Dispose()
    {
        _connectedComPort = string.Empty;
        _port.Dispose();
    }
}
