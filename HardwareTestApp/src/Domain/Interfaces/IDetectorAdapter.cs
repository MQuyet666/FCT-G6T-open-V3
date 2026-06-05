using FCT.G6T.Domain.Models;

namespace FCT.G6T.Domain.Interfaces;

public interface IDetectorAdapter : IDisposable
{
    event EventHandler<DetectorTraceEventArgs>? Trace;
    bool IsConnected { get; }
    string ConnectedComPort { get; }
    Task ConnectAsync(string comPort, int baudRate, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<DetectorResponse> ReadTemperatureAsync(CancellationToken ct = default);
    Task<DetectorResponse> ReadSmokeAsync(CancellationToken ct = default);
    Task<DetectorResponse> ReadLoraAsync(CancellationToken ct = default);
    Task<DetectorResponse> WriteSerialAsync(CancellationToken ct = default);
    Task<DetectorResponse> WriteQrAsync(string qrValue, CancellationToken ct = default);
}

