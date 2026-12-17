using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace FCT.G6T.HAL.Serial;

public class SerialPortWrapper : ISerialPortWrapper
{
    private const int ResponseLength = 8;

    private SerialPort? _port;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public bool IsOpen => _port?.IsOpen ?? false;

    public SerialPortWrapper()
    {
    }

    public async Task OpenAsync(string portName, int baudRate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("COM port không hợp lệ.", nameof(portName));
        }

        SerialPort? port = null;
        Exception? openFailure = null;
        try
        {
            port = new SerialPort(portName, baudRate)
            {
                DataBits = 8,
                Parity = Parity.None,
                StopBits = StopBits.One,
                Handshake = Handshake.None,
            };

            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    port.Open();
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
                {
                    openFailure = ex;
                    return;
                }

                port.DiscardInBuffer();
                port.DiscardOutBuffer();

                port.Write(new byte[] { 0x00 }, 0, 1);
                port.BaseStream.Flush();
            }, ct).ConfigureAwait(false);

            if (openFailure is not null)
            {
                port.Dispose();
                var message = openFailure is UnauthorizedAccessException
                    ? $"COM {portName} dang bi chiem. Hay dong ung dung khac dang su dung cong."
                    : $"Khong mo duoc COM {portName}. {openFailure.Message}";
                throw new HardwareException(message, openFailure);
            }

            _port?.Dispose();
            _port = port;
        }
        catch (OperationCanceledException)
        {
            port?.Dispose();
            throw;
        }
        catch (HardwareException)
        {
            port?.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or InvalidOperationException)
        {
            port?.Dispose();
            throw new HardwareException($"SerialPort {portName} failed to open", ex);
        }
    }

    public async Task SendAsync(byte[] data, CancellationToken ct = default)
    {
        var port = _port ?? throw new InvalidOperationException("Serial port chưa được khởi tạo.");
        if (!port.IsOpen)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected");
        }

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await port.BaseStream.WriteAsync(data, 0, data.Length, ct).ConfigureAwait(false);
            await port.BaseStream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or IOException)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected", ex);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<byte[]> ReceiveAsync(byte startByte, byte endByte, CancellationToken ct = default)
    {
        var port = _port ?? throw new InvalidOperationException("Serial port chưa được khởi tạo.");
        if (!port.IsOpen)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected");
        }

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var buffer = new List<byte>();
            var started = false;
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (port.BytesToRead <= 0)
                {
                    await Task.Delay(5, ct).ConfigureAwait(false);
                    continue;
                }

                var current = (byte)port.ReadByte();
                if (!started)
                {
                    if (current == startByte)
                    {
                        started = true;
                        buffer.Add(current);
                    }

                    continue;
                }

                buffer.Add(current);
                if (current == endByte)
                {
                    while (port.BytesToRead <= 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Delay(5, ct).ConfigureAwait(false);
                    }

                    var bcc = (byte)port.ReadByte();
                    buffer.Add(bcc);
                    return buffer.ToArray();
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or IOException)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected", ex);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<byte[]> ReceiveAsync(CancellationToken ct = default, Action<byte[]>? onIncompleteFrame = null)
    {
        var port = _port ?? throw new InvalidOperationException("Serial port chưa được khởi tạo.");
        if (!port.IsOpen)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected");
        }

        var buffer = new byte[ResponseLength];
        var offset = 0;
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (offset < ResponseLength)
            {
                ct.ThrowIfCancellationRequested();

                if (port.BytesToRead <= 0)
                {
                    await Task.Delay(5, ct).ConfigureAwait(false);
                    continue;
                }

                buffer[offset] = (byte)port.ReadByte();
                offset++;
            }

            return buffer;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or IOException)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected", ex);
        }
        finally
        {
            _ioLock.Release();
            if (offset > 0 && offset < buffer.Length)
                onIncompleteFrame?.Invoke(buffer[..offset]);
        }
    }

    public async Task<byte[]> ReceiveUntilIdleAsync(TimeSpan idleTimeout, int minimumBytes, CancellationToken ct = default)
    {
        var port = _port ?? throw new InvalidOperationException("Serial port chua duoc khoi tao.");
        if (!port.IsOpen)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected");
        }

        if (idleTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(idleTimeout), "Idle timeout phai lon hon 0.");
        }

        if (minimumBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumBytes), "Minimum bytes phai lon hon 0.");
        }

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var buffer = new MemoryStream();
            var lastReadAt = DateTime.UtcNow;
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (port.BytesToRead > 0)
                {
                    buffer.WriteByte((byte)port.ReadByte());
                    lastReadAt = DateTime.UtcNow;
                    continue;
                }

                if (buffer.Length >= minimumBytes && DateTime.UtcNow - lastReadAt >= idleTimeout)
                {
                    return buffer.ToArray();
                }

                await Task.Delay(5, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or IOException)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected", ex);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<string> ReceiveLineAsync(CancellationToken ct = default)
    {
        var port = _port ?? throw new InvalidOperationException("Serial port chưa được khởi tạo.");
        if (!port.IsOpen)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected");
        }

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var buffer = new MemoryStream();
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (port.BytesToRead <= 0)
                {
                    await Task.Delay(5, ct).ConfigureAwait(false);
                    continue;
                }

                var current = (byte)port.ReadByte();
                if (current is (byte)'\r' or (byte)'\n')
                {
                    if (buffer.Length == 0)
                    {
                        continue;
                    }

                    return Encoding.UTF8.GetString(buffer.ToArray());
                }

                buffer.WriteByte(current);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or IOException)
        {
            throw new HardwareException($"SerialPort {port.PortName} disconnected", ex);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task CloseAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _port?.Close();
            _port?.Dispose();
            _port = null;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Dispose()
    {
        _port?.Close();
        _port?.Dispose();
        _port = null;
        _ioLock.Dispose();
    }

    private static async Task<byte> ReadByteAsync(SerialPort port, CancellationToken ct)
    {
        var buffer = new byte[1];
        var read = await port.BaseStream.ReadAsync(buffer, 0, 1, ct).ConfigureAwait(false);
        if (read == 0)
        {
            throw new IOException("Serial port closed.");
        }

        return buffer[0];
    }
}

