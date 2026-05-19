using System.IO.Ports;

namespace FCT.G6T.HAL.Serial;

public sealed class SerialPortProbe : ISerialPortProbe
{
    public async Task ProbeOpenAsync(string portName, int baudRate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("COM port khong hop le.", nameof(portName));
        }

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                using var port = new SerialPort(portName, baudRate)
                {
                    DataBits = 8,
                    Parity = Parity.None,
                    StopBits = StopBits.One,
                    Handshake = Handshake.None,
                };

                port.Open();
                port.Close();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
            {
                var message = ex is UnauthorizedAccessException
                    ? $"COM {portName} dang bi chiem. Hay dong ung dung khac dang su dung cong."
                    : $"Khong mo duoc COM {portName}. {ex.Message}";
                throw new HardwareException(message, ex);
            }
        }, ct).ConfigureAwait(false);
    }
}
