namespace FCT.G6T.Domain.Models;

public sealed class FirmwareProgrammingResult
{
    public bool IsPassed { get; init; }
    public string Message { get; init; } = string.Empty;
    public string DeviceType { get; init; } = string.Empty;
    public string FirmwarePath { get; init; } = string.Empty;
    public IReadOnlyList<string> LogLines { get; init; } = Array.Empty<string>();
}
