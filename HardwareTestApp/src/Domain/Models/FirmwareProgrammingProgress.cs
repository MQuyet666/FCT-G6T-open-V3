namespace FCT.G6T.Domain.Models;

public sealed class FirmwareProgrammingProgress
{
    public string StepName { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public int Percent { get; init; }
}
