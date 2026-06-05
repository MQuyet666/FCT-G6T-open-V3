namespace FCT.G6T.Domain.Models;

public enum Gl302AFunctionCode : byte
{
    ClearData = 0x01,
    SetDeviceId = 0x04,
    SetServerInfo = 0x09,
    SetWifiInfo = 0x0D,
    Reboot = 0x10,
    SetLogEnable = 0x18,
    SetQrCode = 0x19,
    GetDeviceId = 0x82,
    GetBatvol = 0x8C,
    GetTemperature = 0x8D,
    GetServerInfo = 0x94,
    GetApInfo = 0x98,
    GetWifiInfo = 0x9A,
    GetLogEnable = 0x9D,
    GetQrCode = 0x9E,
    RunSingleTest = 0xC0,
    RunAllTests = 0xC1,
    GetTestManifest = 0xC2,
    GetLastTestReport = 0xC3,
}
