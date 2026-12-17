using System.IO;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using FCT.G6T.HAL.Serial;
using Microsoft.Extensions.Logging;
using DomainHardwareException = FCT.G6T.Domain.Exceptions.HardwareException;
using HalHardwareException = FCT.G6T.HAL.Serial.HardwareException;

namespace FCT.G6T.Infrastructure.Serial;

public class G6TAdapter : IG6TAdapter
{
    private const int DefaultG6tBaudRate = 9600;
    private readonly int _frameRetryCount;
    private readonly TimeSpan _frameAckTimeout;
    private static readonly byte[] FrameHeader = { 0x1F, 0x2F, 0x3F, 0xFF };
    private const byte DirSend = 0x00;
    private const byte DirReceive = 0x01;

    private readonly ISerialPortWrapper _port;
    private readonly ILogger<G6TAdapter> _logger;
    private string _connectedComPort = string.Empty;

    public event EventHandler<G6TTraceEventArgs>? Trace;

    public bool IsConnected => _port.IsOpen;
    public string ConnectedComPort => _connectedComPort;

    public G6TAdapter(ISerialPortWrapper port, ILogger<G6TAdapter> logger, TimeSpan frameAckTimeout, int frameRetryCount)
    {
        _port = port;
        _logger = logger;
        _frameAckTimeout = frameAckTimeout;
        _frameRetryCount = Math.Max(0, frameRetryCount);
    }

    public async Task ConnectAsync(string comPort, int baudRate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(comPort))
        {
            throw new ArgumentException("COM port không hợp lệ.", nameof(comPort));
        }

        if (_port.IsOpen)
        {
            await _port.CloseAsync(ct).ConfigureAwait(false);
        }

        var effectiveBaudRate = baudRate > 0 ? baudRate : DefaultG6tBaudRate;
        try
        {
            await _port.OpenAsync(comPort, effectiveBaudRate, ct).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException($"COM {comPort} đang bị chiếm. Hãy đóng ứng dụng khác đang sử dụng cổng.", ex);
        }
        catch (HalHardwareException ex) when (ex.InnerException is UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"COM {comPort} đang bị chiếm. Hãy đóng ứng dụng khác đang sử dụng cổng.", ex);
        }
        catch (HalHardwareException ex)
        {
            throw new InvalidOperationException($"Không mở được COM {comPort}. {ex.Message}", ex);
        }

        _connectedComPort = comPort;
        _logger.LogInformation("G6T connected on {ComPort} @ {BaudRate}", comPort, effectiveBaudRate);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_port.IsOpen)
        {
            await _port.CloseAsync(ct).ConfigureAwait(false);
            _logger.LogInformation("G6T disconnected.");
        }

        _connectedComPort = string.Empty;
    }

    private static readonly byte[] UART_ON_DATA = { 0x05, 0x01 };
    private static readonly byte[] UART_OFF_DATA = { 0x05, 0x00 };

    public Task<G6TResponse> UartOnAsync(CancellationToken ct = default)
    {
        var command = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = UART_ON_DATA
        };
        return SendCommandAsync(command, ct);
    }

    public Task<G6TResponse> UartOffAsync(CancellationToken ct = default)
    {
        var command = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = UART_OFF_DATA
        };
        return SendCommandAsync(command, ct);
    }

    /// <summary>
    /// Bật 3 button1 cùng lúc. Frame TX: 1F 2F 3F FF 01 0B E5
    /// </summary>
    public Task<G6TResponse> Button3OnAsync(CancellationToken ct = default)
    {
        var frame = BuildFrameWithDir(DirReceive, (byte)G6TCommandId.Button3On);
        return SendRawFrameAsync(G6TCommandId.Button3On, frame, ct);
    }

    /// <summary>
    /// Tắt 3 button1 cùng lúc. Frame TX: 1F 2F 3F FF 01 0C E2
    /// </summary>
    public Task<G6TResponse> Button3OffAsync(CancellationToken ct = default)
    {
        var frame = BuildFrameWithDir(DirReceive, (byte)G6TCommandId.Button3Off);
        return SendRawFrameAsync(G6TCommandId.Button3Off, frame, ct);
    }
    public async Task<G6TResponse> SendCommandAsync(G6TCommand command, CancellationToken ct = default)
    {
        var frame = BuildFrame(command);
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;

        Exception? lastException = null;
        for (var attempt = 1; attempt <= _frameRetryCount + 1; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            var txMessage = $"G6T TX [{portName}] attempt {attempt}: {BytesToHex(frame)}";
            _logger.LogInformation("{Message}", txMessage);
            Trace?.Invoke(this, new G6TTraceEventArgs(txMessage));
            // Ensure the TX is written even if the caller's timeout token is cancelled
            try
            {
                await _port.SendAsync(frame, CancellationToken.None).ConfigureAwait(false);
            }
            catch (HalHardwareException ex)
            {
                throw new DomainHardwareException($"G6T COM {portName} hardware error while sending frame.", ex);
            }

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attemptCts.CancelAfter(_frameAckTimeout);

            while (!attemptCts.IsCancellationRequested)
            {
                byte[] raw;
                try
                {
                    raw = await _port.ReceiveAsync(attemptCts.Token).ConfigureAwait(false);
                }
                catch (HalHardwareException ex)
                {
                    throw new DomainHardwareException($"G6T COM {portName} hardware error while receiving ACK.", ex);
                }
                catch (TimeoutException ex)
                {
                    if (ct.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(ct);
                    }

                    lastException = ex;
                    break;
                }

                _logger.LogDebug("G6T RX [{Port}] attempt {Attempt}: {Frame}", portName, attempt, BytesToHex(raw));

                if (raw.Length < 8)
                {
                    var errorMsg = $"Response quá ngắn: {raw.Length} bytes | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] {BytesToHex(raw)}";
                    _logger.LogWarning("G6T RX [{Port}] attempt {Attempt}: {Error}", portName, attempt, errorMsg);
                    lastException = new InvalidDataException(errorMsg);
                    continue;
                }

                G6TResponse parsed;
                try
                {
                    parsed = ParseResponse(raw, frame, portName);
                    _logger.LogDebug("G6T RX [{Port}] attempt {Attempt}: Parsed successfully - CommandId=0x{CommandId:X2}, Status=0x{Status:X2}", 
                        portName, attempt, (byte)parsed.CommandId, (byte)parsed.Status);
                }
                catch (InvalidDataException ex)
                {
                    _logger.LogWarning("G6T RX [{Port}] attempt {Attempt}: Parse failed - {Error}", portName, attempt, ex.Message);
                    lastException = ex;
                    continue;
                }

                if (parsed.CommandId != command.CommandId)
                {
                    var mismatchMsg = $"ACK command mismatch — expected 0x{(byte)command.CommandId:X2}, got 0x{(byte)parsed.CommandId:X2} | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] {BytesToHex(raw)}";
                    _logger.LogWarning("G6T RX [{Port}] attempt {Attempt}: {Error}", portName, attempt, mismatchMsg);
                    lastException = new InvalidDataException(mismatchMsg);
                    continue;
                }

                return new G6TResponse
                {
                    CommandId = parsed.CommandId,
                    Status = parsed.Status,
                    ComPort = portName,
                    IsOpen = _port.IsOpen,
                    TxFrame = frame,
                    RxFrame = raw,
                };
            }
        }

        var timeoutMsg = $"ACK timeout after {_frameRetryCount + 1} attempts | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] <empty>";
        _logger.LogError("G6T SendCommandAsync [{Port}]: {Error}", portName, timeoutMsg);
        if (lastException != null)
        {
            _logger.LogError("G6T SendCommandAsync [{Port}]: Last exception was: {Exception}", portName, lastException.Message);
        }
        throw lastException ?? new TimeoutException(timeoutMsg);
    }

    public async Task<G6TResponse> SendActivateTheButtonAsync(TimeSpan ackTimeout, CancellationToken ct = default)
    {
        var command = new G6TCommand
        {
            CommandId = G6TCommandId.ActivateTheButton,
            Data = new byte[] { 0x00 },
        };
        var frame = BuildFrame(command);
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;

        Exception? lastException = null;
        for (var attempt = 1; attempt <= _frameRetryCount + 1; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            var txMessage = $"G6T TX [{portName}] attempt {attempt}: {BytesToHex(frame)}";
            _logger.LogInformation("{Message}", txMessage);
            Trace?.Invoke(this, new G6TTraceEventArgs(txMessage));

            try
            {
                await _port.SendAsync(frame, CancellationToken.None).ConfigureAwait(false);
            }
            catch (HalHardwareException ex)
            {
                throw new DomainHardwareException($"G6T COM {portName} hardware error while sending activate_the_button frame.", ex);
            }

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attemptCts.CancelAfter(ackTimeout);

            while (!attemptCts.IsCancellationRequested)
            {
                byte[] raw;
                try
                {
                    raw = await _port.ReceiveAsync(attemptCts.Token).ConfigureAwait(false);
                }
                catch (HalHardwareException ex)
                {
                    throw new DomainHardwareException($"G6T COM {portName} hardware error while receiving activate_the_button ACK.", ex);
                }
                catch (TimeoutException ex)
                {
                    if (ct.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(ct);
                    }

                    lastException = ex;
                    break;
                }

                _logger.LogDebug("G6T RX [{Port}] attempt {Attempt}: {Frame}", portName, attempt, BytesToHex(raw));

                if (raw.Length < 8)
                {
                    lastException = new InvalidDataException($"Response quá ngắn: {raw.Length} bytes | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] {BytesToHex(raw)}");
                    continue;
                }

                G6TResponse parsed;
                try
                {
                    parsed = ParseActivateTheButtonResponse(raw, frame, portName);
                }
                catch (InvalidDataException ex)
                {
                    lastException = ex;
                    continue;
                }

                return new G6TResponse
                {
                    CommandId = parsed.CommandId,
                    Status = parsed.Status,
                    ComPort = portName,
                    IsOpen = _port.IsOpen,
                    TxFrame = frame,
                    RxFrame = raw,
                };
            }
        }

        throw lastException ?? new TimeoutException($"ACK timeout | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] <empty>");
    }

    /// <summary>
    /// Đọc 1 frame G6T gửi về mà không gửi lệnh trước (dùng cho WDI ACK polling).
    /// Trả về null nếu timeout hoặc frame không hợp lệ.
    /// </summary>
    public async Task<G6TResponse?> ReadRawFrameAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;
        using var timedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timedCts.CancelAfter(timeout);

        while (!timedCts.IsCancellationRequested)
        {
            byte[] raw;
            try
            {
                raw = await _port.ReceiveAsync(timedCts.Token).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested)
                    throw;
                return null; // timeout from timedCts
            }
            catch (HalHardwareException ex)
            {
                throw new DomainHardwareException($"G6T COM {portName} hardware error while reading WDI ACK.", ex);
            }

            if (raw.Length < 8)
                continue;

            // Validate header
            if (raw[0] != FrameHeader[0] || raw[1] != FrameHeader[1] ||
                raw[2] != FrameHeader[2] || raw[3] != FrameHeader[3])
                continue;

            // Validate BCC
            var bodyWithoutBcc = raw[..^1];
            var expectedBcc = CalcBcc(bodyWithoutBcc);
            if (expectedBcc != raw[^1])
                continue;

            var cmdId = (G6TCommandId)raw[5];
            var status = (G6TStatus)raw[6];

            _logger.LogDebug("G6T ReadRawFrame [{Port}]: CommandId=0x{Cmd:X2}, Status=0x{Status:X2}",
                portName, (byte)cmdId, (byte)status);

            return new G6TResponse
            {
                CommandId = cmdId,
                Status = status,
                ComPort = portName,
                IsOpen = _port.IsOpen,
                TxFrame = Array.Empty<byte>(),
                RxFrame = raw,
            };
        }

        return null;
    }

    public async Task SendCommandNoAckAsync(G6TCommand command, CancellationToken ct = default)
    {
        var frame = BuildFrame(command);
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;

        ct.ThrowIfCancellationRequested();
        _logger.LogInformation("G6T TX (no-ack) [{Port}]: {Frame}", portName, BytesToHex(frame));
        try
        {
            await _port.SendAsync(frame, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HalHardwareException ex)
        {
            throw new DomainHardwareException($"G6T COM {portName} hardware error while sending no-ack frame.", ex);
        }
    }

    public Task<G6TResponse> SetButtonServoAsync(
        bool pressed, CancellationToken ct = default, Action<string>? onDiagnostic = null)
    {
        var command = new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new byte[] { 0x01, pressed ? (byte)0x01 : (byte)0x00 },
        };
        return SendRawFrameAsync(command.CommandId, BuildFrame(command), ct, singleAttempt: true, onDiagnostic: onDiagnostic);
    }

    internal byte[] BuildFrame(G6TCommand command)
    {
        var body = new List<byte>();
        body.AddRange(FrameHeader);
        body.Add(DirSend);
        body.Add((byte)command.CommandId);
        // For RelayOutput command, include length/data as provided in command.Data
        body.AddRange(command.Data);

        var bcc = CalcBcc(body.ToArray());
        body.Add(bcc);

        return body.ToArray();
    }

    /// <summary>
    /// Build frame với direction byte tuỳ ý (dùng cho các command đặc biệt như Button3On/Off).
    /// </summary>
    internal byte[] BuildFrameWithDir(byte dir, byte commandId)
    {
        var body = new List<byte>();
        body.AddRange(FrameHeader);
        body.Add(dir);
        body.Add(commandId);

        var bcc = CalcBcc(body.ToArray());
        body.Add(bcc);

        return body.ToArray();
    }

    /// <summary>
    /// Gửi frame đã build sẵn và chờ ACK, dùng cho các command không đi qua BuildFrame tiêu chuẩn.
    /// </summary>
    private async Task<G6TResponse> SendRawFrameAsync(
        G6TCommandId expectedCommandId, byte[] frame, CancellationToken ct, bool singleAttempt = false,
        Action<string>? onDiagnostic = null)
    {
        var portName = string.IsNullOrWhiteSpace(_connectedComPort) ? "UNKNOWN" : _connectedComPort;
        Exception? lastException = null;
        var maxAttempts = singleAttempt ? 1 : _frameRetryCount + 1;
        var receivedBytes = 0;
        var rejectedFrames = 0;
        Action<byte[]>? onIncompleteFrame = onDiagnostic is null ? null : raw =>
        {
            receivedBytes += raw.Length;
            rejectedFrames++;
            ReportRx($"Incomplete ({raw.Length}/8 byte): {BytesToHex(raw)} - chua du 8 byte khi dung doc ACK.");
        };

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            var txMessage = $"G6T TX [{portName}] attempt {attempt}: {BytesToHex(frame)}";
            _logger.LogInformation("{Message}", txMessage);
            Trace?.Invoke(this, new G6TTraceEventArgs(txMessage));

            try
            {
                await _port.SendAsync(frame, singleAttempt ? ct : CancellationToken.None).ConfigureAwait(false);
            }
            catch (HalHardwareException ex)
            {
                throw new DomainHardwareException($"G6T COM {portName} hardware error while sending frame.", ex);
            }

            onDiagnostic?.Invoke($"[TRACE] Servo Down TX [{portName}] - Da ghi {frame.Length} byte: {BytesToHex(frame)}");
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attemptCts.CancelAfter(_frameAckTimeout);
            ReportRx($"Bat dau cho ACK 0x{(byte)expectedCommandId:X2}.");

            while (!attemptCts.IsCancellationRequested)
            {
                byte[] raw;
                try
                {
                    raw = await _port.ReceiveAsync(attemptCts.Token, onIncompleteFrame).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (attemptCts.IsCancellationRequested)
                {
                    ReportRxSummary();
                    throw;
                }
                catch (HalHardwareException ex)
                {
                    throw new DomainHardwareException($"G6T COM {portName} hardware error while receiving ACK.", ex);
                }
                catch (TimeoutException ex)
                {
                    if (ct.IsCancellationRequested)
                    {
                        ReportRxSummary();
                        throw new OperationCanceledException(ct);
                    }
                    lastException = ex;
                    break;
                }

                _logger.LogDebug("G6T RX [{Port}] attempt {Attempt}: {Frame}", portName, attempt, BytesToHex(raw));
                if (onDiagnostic is not null)
                {
                    receivedBytes += raw.Length;
                    ReportRx($"Raw ({raw.Length} byte): {BytesToHex(raw)}");
                }

                if (raw.Length < 8)
                {
                    lastException = new InvalidDataException($"Response quá ngắn: {raw.Length} bytes | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] {BytesToHex(raw)}");
                    ReportRejected(lastException);
                    continue;
                }

                G6TResponse parsed;
                try
                {
                    parsed = ParseResponse(raw, frame, portName);
                }
                catch (InvalidDataException ex)
                {
                    lastException = ex;
                    ReportRejected(ex);
                    continue;
                }

                if (parsed.CommandId != expectedCommandId)
                {
                    lastException = new InvalidDataException($"ACK command mismatch — expected 0x{(byte)expectedCommandId:X2}, got 0x{(byte)parsed.CommandId:X2} | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] {BytesToHex(raw)}");
                    ReportRejected(lastException);
                    continue;
                }

                ReportRx($"ACK hop le: cmd=0x{(byte)parsed.CommandId:X2}, status=0x{(byte)parsed.Status:X2}.");
                return new G6TResponse
                {
                    CommandId = parsed.CommandId,
                    Status = parsed.Status,
                    ComPort = portName,
                    IsOpen = _port.IsOpen,
                    TxFrame = frame,
                    RxFrame = raw,
                };
            }
        }

        var timeoutMsg = $"ACK timeout after {maxAttempts} attempts | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(frame)} | [RX][{portName}] <empty>";
        _logger.LogError("G6T SendRawFrameAsync [{Port}]: {Error}", portName, timeoutMsg);
        ReportRxSummary();
        throw lastException ?? new TimeoutException(timeoutMsg);

        void ReportRx(string message) => onDiagnostic?.Invoke($"[TRACE] Servo Down RX [{portName}] - {message}");

        void ReportRejected(Exception error)
        {
            if (onDiagnostic is null)
                return;
            rejectedFrames++;
            var frameDetails = error.Message.IndexOf(" | [PORT]", StringComparison.Ordinal);
            var reason = frameDetails < 0 ? error.Message : error.Message[..frameDetails];
            ReportRx($"Loai frame: {reason}");
        }

        void ReportRxSummary()
        {
            ReportRx(receivedBytes == 0
                ? "Ket thuc cho ACK: nhan 0 byte."
                : $"Ket thuc cho ACK: nhan {receivedBytes} byte, loai {rejectedFrames} frame, chua co ACK hop le.");
        }
    }

    internal static byte CalcBcc(byte[] frame)
    {
        byte bcc = 0;
        for (var i = 1; i < frame.Length; i++)
        {
            bcc ^= frame[i];
        }

        return bcc;
    }

    private G6TResponse ParseResponse(byte[] raw, byte[] txFrame, string portName)
    {
        _logger.LogDebug("G6T ParseResponse [{Port}]: Parsing {Length} bytes - {Frame}", portName, raw.Length, BytesToHex(raw));
        
        if (raw[0] != FrameHeader[0] || raw[1] != FrameHeader[1] || raw[2] != FrameHeader[2] || raw[3] != FrameHeader[3])
        {
            var errorMsg = $"Header response không hợp lệ (expected: 1F 2F 3F FF, got: {raw[0]:X2} {raw[1]:X2} {raw[2]:X2} {raw[3]:X2}) | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}";
            _logger.LogWarning("G6T ParseResponse [{Port}]: {Error}", portName, errorMsg);
            throw new InvalidDataException(errorMsg);
        }

        var bodyWithoutBcc = raw[..^1];
        var expectedBcc = CalcBcc(bodyWithoutBcc);
        var actualBcc = raw[^1];

        if (expectedBcc != actualBcc)
        {
            var errorMsg = $"BCC không khớp — expected 0x{expectedBcc:X2}, got 0x{actualBcc:X2} | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}";
            _logger.LogWarning("G6T ParseResponse [{Port}]: {Error}", portName, errorMsg);
            throw new InvalidDataException(errorMsg);
        }

        if (raw[4] != DirReceive)
        {
            var errorMsg = $"Direction byte không hợp lệ: 0x{raw[4]:X2} (expected: 0x{DirReceive:X2}) | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}";
            _logger.LogWarning("G6T ParseResponse [{Port}]: {Error}", portName, errorMsg);
            throw new InvalidDataException(errorMsg);
        }

        var cmdId = (G6TCommandId)raw[5];
        var status = (G6TStatus)raw[6];
        
        _logger.LogDebug("G6T ParseResponse [{Port}]: Success - CommandId=0x{CommandId:X2}, Status=0x{Status:X2}", 
            portName, (byte)cmdId, (byte)status);

        return new G6TResponse
        {
            CommandId = cmdId,
            Status = status,
        };
    }

    private G6TResponse ParseActivateTheButtonResponse(byte[] raw, byte[] txFrame, string portName)
    {
        if (raw[0] != FrameHeader[0] || raw[1] != FrameHeader[1] || raw[2] != FrameHeader[2] || raw[3] != FrameHeader[3])
        {
            throw new InvalidDataException($"Header response không hợp lệ | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}");
        }

        var bodyWithoutBcc = raw[..^1];
        var expectedBcc = CalcBcc(bodyWithoutBcc);
        var actualBcc = raw[^1];

        if (expectedBcc != actualBcc)
        {
            throw new InvalidDataException($"BCC không khớp — expected 0x{expectedBcc:X2}, got 0x{actualBcc:X2} | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}");
        }

        if (raw[4] != DirReceive)
        {
            throw new InvalidDataException($"activate_the_button ACK direction không hợp lệ: 0x{raw[4]:X2} | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}");
        }

        var cmdId = (G6TCommandId)raw[5];
        var status = (G6TStatus)raw[6];
        if (cmdId != G6TCommandId.ActivateTheButton || status != G6TStatus.Success)
        {
            throw new InvalidDataException($"activate_the_button ACK không hợp lệ: Command=0x{raw[5]:X2}, Status=0x{raw[6]:X2} | [PORT][{portName}] IsOpen={_port.IsOpen} | [TX][{portName}] {BytesToHex(txFrame)} | [RX][{portName}] {BytesToHex(raw)}");
        }

        return new G6TResponse
        {
            CommandId = cmdId,
            Status = status,
        };
    }

    private static string BytesToHex(byte[] data)
    {
        if (data is null || data.Length == 0)
        {
            return "<empty>";
        }

        return string.Join(" ", data.Select(b => $"{b:X2}"));
    }

    public void Dispose()
    {
        _connectedComPort = string.Empty;
        _port.Dispose();
    }
}

