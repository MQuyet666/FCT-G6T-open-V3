using System.Collections.Generic;

namespace FCT.G6T.Domain.Models;

/// <summary>
/// Cấu hình WiFi cho thiết bị chuông đèn
/// </summary>
public class BellWifiConfig
{
    public List<WifiProfile> WifiProfiles { get; set; } = new();
    public Rs485Settings Rs485Settings { get; set; } = new();
    public WifiTestSettings WifiTestSettings { get; set; } = new();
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
    public int HandshakeTimeout { get; set; } = 3000;
    public int AckTimeout { get; set; } = 3000;
    public int CommandTimeout { get; set; } = 5000;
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
    public bool VerifyAfterConfig { get; set; }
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
