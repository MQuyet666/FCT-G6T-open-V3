namespace FCT.G6T.Domain.Models;

public enum Gl302AProductionTestId : byte
{
    DeviceId = 0x01,
    ChipId = 0x02,
    FirmwareVersion = 0x03,
    ServerConfig = 0x04,
    TimeValid = 0x05,
    LedSelfTest = 0x10,
    BuzzerSelfTest = 0x11,
    RelaySelfTest = 0x12,
    ButtonIdle = 0x13,
    PowerSource = 0x14,
    NtcTest = 0x15,
    RelayOn = 0x16,
    RelayOff = 0x17,
    WifiLink = 0x20,
    MqttLink = 0x21,
    LoraRfPeer = 0x40,
    FactoryReset = 0xF0,
}
