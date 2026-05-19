namespace FCT.G6T.Domain.Models;

public enum Gl302AResponseStatus : byte
{
    Success = 0x00,
    Fail = 0x01,
    Buffover = 0x02,
    UnknownCommand = 0x0F,
}
