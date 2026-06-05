using FCT.G6T.Domain.Models;

namespace FCT.G6T.Domain.Interfaces;

public interface IG6TAdapter : IDisposable
{
    event EventHandler<G6TTraceEventArgs>? Trace;
    Task ConnectAsync(string comPort, int baudRate, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<G6TResponse> SendCommandAsync(G6TCommand command, CancellationToken ct = default);
    Task<G6TResponse> SendActivateTheButtonAsync(TimeSpan ackTimeout, CancellationToken ct = default);
    Task SendCommandNoAckAsync(G6TCommand command, CancellationToken ct = default);

    /// <summary>
    /// Đọc 1 frame G6T gửi về mà không gửi lệnh trước.
    /// Trả về null nếu timeout hoặc frame không hợp lệ.
    /// </summary>
    Task<G6TResponse?> ReadRawFrameAsync(TimeSpan timeout, CancellationToken ct = default);

    bool IsConnected { get; }
    string ConnectedComPort { get; }
}
