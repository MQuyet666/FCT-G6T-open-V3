using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

public interface ILedColorThresholdProvider
{
    LedColorThresholdProfile GetProfile(string deviceType);
}
