namespace FCT.G6T.Application.Interfaces;

public interface IFlashComPortService
{
    Task CheckAvailableAsync(string portName, CancellationToken ct = default);
}
