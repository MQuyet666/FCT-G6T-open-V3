using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FCT.G6T.Domain.Models;

/// <summary>
/// Cấu hình WiFi cho thiết bị chuông đèn
/// </summary>
public class BellWifiConfig
{
    public List<WifiProfile> WifiProfiles { get; set; } = new();
    public Rs485Settings Rs485Settings { get; set; } = new();
    public WifiTestSettings WifiTestSettings { get; set; } = new();
    public BellTestSettings TestSettings { get; set; } = new();
    public BellLedColorThresholds LedColorThresholds { get; set; } = new();
    public TestDelays TestDelays { get; set; } = new();
    public ServerConfig ServerConfig { get; set; } = new();
    public DeviceConfig DeviceConfig { get; set; } = new();
    public TestSequence TestSequence { get; set; } = new();
    public LoggingConfig Logging { get; set; } = new();
}

/// <summary>
/// Profile WiFi
/// </summary>
public class WifiProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Ssid { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}

/// <summary>
/// Cấu hình RS485
/// </summary>
public class Rs485Settings
{
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public string Parity { get; set; } = "None";
    public int StopBits { get; set; } = 1;
    public int ReadTimeoutMs { get; set; } = 10000;
    public int WriteTimeoutMs { get; set; } = 1000;
    public int HandshakeResponseDelayMs { get; set; } = 100;
    public int CommandResponseDelayMs { get; set; } = 200;
    public int CertificateChunkResponseDelayMs { get; set; } = 300;
    public int FrameIdleTimeoutMs { get; set; } = 40;
    public int FramePollIntervalMs { get; set; } = 5;
}

/// <summary>
/// Cấu hình test WiFi
/// </summary>
public class WifiTestSettings
{
    public int MinRssi { get; set; } = -75;
    public int WaitForConnectionTimeout { get; set; } = 30000;
    public int VerifyConnectionRetry { get; set; } = 3;
    public int VerifyConnectionDelay { get; set; } = 2000;
    public int InitialWaitBeforeVerify { get; set; } = 2000;
    public int WifiLinkMaxAttempts { get; set; } = 4;
}

public class BellTestSettings
{
    // Khi khóa chưa có trong cấu hình Bell cũ, dùng cấu hình chung của ứng dụng.
    public int? G6tCommandAckTimeoutMs { get; set; }
    public int? LedDetectTimeoutMs { get; set; }
    public int? LedDetectPollDelayMs { get; set; }
    public int Roi3OrangeTimeoutMs { get; set; } = 100;
    public int Roi3GreenStartupGraceMs { get; set; } = 750;
    public int LedPhaseOffTimeoutMs { get; set; } = 400;
    public int Roi1BeforeOffTimeoutMs { get; set; } = 1000;
    public int LedRestoreSettleMs { get; set; } = 200;
    public int LedRestoreTimeoutMs { get; set; } = 600;

    public int NtcMinTemperatureC { get; set; } = 15;
    public int NtcMaxTemperatureC { get; set; } = 45;
    public int RelayInputTimeoutMs { get; set; } = 3000;
    public int RelayInput3ActiveTimeoutMs { get; set; } = 2000;
    public int WdiSensorMaxAttempts { get; set; } = 7;
    public int WdiSensorTimeoutMs { get; set; } = 2000;
    public int CleanupAckTimeoutMs { get; set; } = 3000;
}

public sealed class BellLedColorThresholds
{
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public BellLedColorThreshold Roi1Red { get; } = new() { MinHue = 350, MaxHue = 18 };

    public Dictionary<string, BellRoi1LedThreshold> Roi1RedLeds { get; set; } = new();

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public BellRoi1WhiteCenterThreshold Roi1WhiteCenter { get; } = new();

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public BellLedColorThreshold Roi2Blue { get; } = new() { MinHue = 185, MaxHue = 230 };

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public BellLedColorThreshold Roi2Red { get; } = new() { MinHue = 350, MaxHue = 18 };

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public BellLedColorThreshold Roi3Green { get; } = new() { MinHue = 95, MaxHue = 160 };

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public BellLedColorThreshold Roi3Orange { get; } = new() { MinHue = 20, MaxHue = 38 };
}

public sealed class BellLedColorThreshold
{
    public float MinHue { get; set; }
    public float MaxHue { get; set; }
    public double MinSaturation { get; set; } = 0.40;
    public double MinValue { get; set; } = 0.60;
}

/// <summary>
/// Cấu hình các delay times trong test sequence (ms)
/// </summary>
public class TestDelays
{
    // Delays sau các bước config
    public int AfterPowerOn { get; set; } = 500;
    public int AfterWifiConfig { get; set; } = 500;
    public int AfterServerConfig { get; set; } = 500;
    public int CleanupCommandInterval { get; set; } = 500;
    
    // Delays trong test sequence
    public int BeforeLedTest { get; set; } = 150;
    public int AfterLedTest { get; set; } = 300;
    public int AfterNtcTest { get; set; } = 300;
    public int AfterWifiLinkTest { get; set; } = 300;
    public int AfterButtonTest { get; set; } = 500;
    public int AfterRelayTest { get; set; } = 300;
    public int AfterWdiTest { get; set; } = 300;
    
    // Button Test delays
    public int ButtonTestAfterButton3On { get; set; } = 1000;
    public int ButtonTestBeforeIdle { get; set; } = 2000;
    public int ButtonTestAfterCloseWdiOff { get; set; } = 1000;
    public int ButtonTestAfterButtonOff { get; set; } = 3000;
    public int ButtonTestButton3RetryDelay { get; set; } = 5000;
    public int ButtonTestFinalIdleRetry { get; set; } = 1000;
    public int ButtonTestBeforeButton3On { get; set; } = 500;
    public int ButtonTestBeforeButton3Off { get; set; } = 500;
    public int ButtonTestAfterButton3Off { get; set; } = 500;
    
    // Relay Test delays
    public int RelayTestBetweenInputReads { get; set; } = 200;
    public int RelayTestAfterRelayOn { get; set; } = 1500;
    public int RelayTestAfterRelayOff { get; set; } = 200;
    
    // WDI Test delays
    public int WdiTestBeforeCleanup { get; set; } = 2000;
    
    // WiFi Link Test
    public int WifiLinkTestRetryDelay { get; set; } = 1000;
}

/// <summary>
/// Cấu hình Server/MQTT
/// </summary>
public class ServerConfig
{
    public string DefaultUri { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    
    // Certificate paths for MQTTS (SSL/TLS)
    public string CaCertPath { get; set; } = string.Empty;      // CA certificate file path
    public string ClientCertPath { get; set; } = string.Empty;  // Client certificate file path (optional)
    public string ClientKeyPath { get; set; } = string.Empty;   // Client private key file path (optional)
}

/// <summary>
/// Cấu hình thiết bị
/// </summary>
public class DeviceConfig
{
    public bool AutoSetDeviceId { get; set; }
    public string DeviceIdPrefix { get; set; } = string.Empty;
    public bool AutoSetMacAddress { get; set; }
}

/// <summary>
/// Trình tự test
/// </summary>
public class TestSequence
{
    public bool EnableWifiConfig { get; set; }
    public bool EnableServerConfig { get; set; }
    public bool VerifyAfterConfig { get; set; } = true;
    public bool ClearDataAfterTest { get; set; }
}

/// <summary>
/// Cấu hình logging
/// </summary>
public class LoggingConfig
{
    public bool LogRs485Frames { get; set; } = true;
    public bool LogWifiConfig { get; set; } = true;
    public bool LogDetailedErrors { get; set; } = true;
    public bool SaveLogToFile { get; set; }
    public string LogFilePath { get; set; } = string.Empty;
}
