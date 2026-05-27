using FCT.G6T.Domain.Models;

namespace FCT.G6T.Domain.Interfaces;

public interface ILightBellAdapter : IDisposable
{
    bool IsConnected { get; }
    string ConnectedComPort { get; }
    Task ConnectAsync(string comPort, int baudRate, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<Gl302AResponse> HandshakeAsync(CancellationToken ct = default);
    Task<Gl302AResponse> ClearDataAsync(CancellationToken ct = default);
    Task<Gl302AResponse> SetDeviceIdAsync(string serial, CancellationToken ct = default);
    Task<Gl302AResponse> RebootAsync(CancellationToken ct = default);
    Task<Gl302AResponse> SetLogEnableAsync(bool enabled, byte logLevel, CancellationToken ct = default);
    Task<Gl302AResponse> GetDeviceIdAsync(string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> GetBatvolAsync(string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> GetTemperatureAsync(string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> GetTestManifestAsync(string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> GetLastTestReportAsync(string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> RunAllTestsAsync(byte profileId, string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> RunSingleTestAsync(Gl302AProductionTestId testId, byte[]? extraConfig = null, string? gatewaySerial = null, CancellationToken ct = default);
    Task<Gl302AResponse> RelayOnAsync(CancellationToken ct = default);
    Task<Gl302AResponse> RelayOffAsync(CancellationToken ct = default);
    Task SendFrameNoAckAsync(Gl302AProductionTestId testId, CancellationToken ct = default);
    
    /// <summary>
    /// Send Device Test frame to check LoRa, Battery, and 5V status.
    /// Frame: 1F 2F 3F FF 00 07 00 <BCC>
    /// </summary>
    Task<Gl302AResponse> DeviceTestAsync(CancellationToken ct = default);
}
