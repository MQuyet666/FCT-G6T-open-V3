using FCT.G6T.Application.Interfaces;
using FCT.G6T.HAL.Serial;
using HalHardwareException = FCT.G6T.HAL.Serial.HardwareException;

namespace FCT.G6T.Infrastructure.Serial;

public sealed class FlashComPortService : IFlashComPortService
{
    private const int FlashBaudRate = 460800;
    private readonly ISerialPortProbe _serialPortProbe;

    public FlashComPortService(ISerialPortProbe serialPortProbe)
    {
        _serialPortProbe = serialPortProbe;
    }

    public async Task CheckAvailableAsync(string portName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("Chua chon Flash COM.", nameof(portName));
        }

        try
        {
            await _serialPortProbe.ProbeOpenAsync(portName, FlashBaudRate, ct).ConfigureAwait(false);
        }
        catch (HalHardwareException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }
}
