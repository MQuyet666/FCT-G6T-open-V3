namespace FCT.G6T.Domain.Models;

public class Gl302AResponse
{
    public string ComPort { get; init; } = string.Empty;
    public byte[] TxFrame { get; init; } = Array.Empty<byte>();
    public byte[] RxFrame { get; init; } = Array.Empty<byte>();
    public Gl302AResponseStatus Status { get; init; }
    public Gl302ACommandCode Command { get; init; }
    public byte[] EncryptedPayload { get; init; } = Array.Empty<byte>();
    public byte[] Payload { get; init; } = Array.Empty<byte>();
    public Gl302ATestReport? TestReport { get; init; }
    public IReadOnlyList<string> TraceLines { get; init; } = Array.Empty<string>();
}
