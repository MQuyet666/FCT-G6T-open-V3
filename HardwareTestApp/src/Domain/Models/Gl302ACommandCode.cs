namespace FCT.G6T.Domain.Models;

public enum Gl302ACommandCode : byte
{
    Handshake = 0x01,
    Ack = 0x02,
    Carrier = 0x03,
    Return = 0x04,
    Simple = 0x05,
}
