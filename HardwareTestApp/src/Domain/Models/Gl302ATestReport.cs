namespace FCT.G6T.Domain.Models;

public class Gl302ATestReport
{
    public byte ReportType { get; init; }
    public byte Version { get; init; }
    public byte TestId { get; init; }
    public Gl302ATestResultStatus Status { get; init; }
    public Gl302ATestCategory Category { get; init; }
    public byte Flags { get; init; }
    public int DurationMs { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
}
