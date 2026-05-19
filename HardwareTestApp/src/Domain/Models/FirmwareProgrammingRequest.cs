namespace FCT.G6T.Domain.Models;

public sealed class FirmwareProgrammingRequest
{
    public string DeviceType { get; init; } = string.Empty;
    public string FirmwarePath { get; init; } = string.Empty;
    public ProgrammerType ProgrammerType { get; init; } = ProgrammerType.Unknown;
    public string PortOrProbeId { get; init; } = string.Empty;
    public bool EraseBeforeProgram { get; init; } = true;
    public bool VerifyAfterProgram { get; init; } = true;
    public bool ResetAfterProgram { get; init; } = true;
}
