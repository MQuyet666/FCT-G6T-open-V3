namespace FCT.G6T.HAL.Serial;

public interface ISerialPortProbe
{
    Task ProbeOpenAsync(string portName, int baudRate, CancellationToken ct = default);
}
