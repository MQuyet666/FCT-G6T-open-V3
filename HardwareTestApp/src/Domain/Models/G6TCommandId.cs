namespace FCT.G6T.Domain.Models;

public enum G6TCommandId : byte
{
    PowerControl = 0x01,
    TestButton = 0x02,
    SetCalibPin = 0x03,
    CloseWdi = 0x04,
    TestButton2 = 0x05,
    TestButton3 = 0x06,
    ActivateTheButton = 0x07,
    EmergencyButton = 0x07,
    RelayOutput = 0x08,
    ReadInputStatus = 0x09,
    ReadSensorSignal = 0x0A,
    Button3On = 0x0B, // bật 3 button cùng 1 lúc
    Button3Off = 0x0C, // tắt 3 buttn cùng 1 lúc 
}

