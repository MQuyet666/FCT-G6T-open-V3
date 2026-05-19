using System;

namespace FCT.G6T.Domain.Models;

/// <summary>
/// Configuration for Renesas Flash Programmer (RFP) automation.
/// Used for Button, Smoke, and Heat devices.
/// </summary>
public class RfpAutomationConfig
{
    /// <summary>
    /// Process name or window title to search for RFP.
    /// Default: "Renesas Flash Programmer"
    /// </summary>
    public string RfpProcessName { get; set; } = "Renesas Flash Programmer";

    /// <summary>
    /// Path to RFP project file (.rpj) for Button device.
    /// Example: "C:\Users\DELL\Downloads\GS06_MCU_V1\GS06_MCU_V1\GS06_MCU_new.rpj"
    /// </summary>
    public string ButtonRpjFilePath { get; set; } = string.Empty;

    /// <summary>
    /// Path to RFP project file (.rpj) for Smoke device.
    /// </summary>
    public string SmokeRpjFilePath { get; set; } = string.Empty;

    /// <summary>
    /// Path to RFP project file (.rpj) for Heat device.
    /// </summary>
    public string HeatRpjFilePath { get; set; } = string.Empty;

    /// <summary>
    /// Delay after opening .rpj file before searching for RFP window (in milliseconds).
    /// Default: 5000ms (5 seconds)
    /// </summary>
    public int DelayAfterOpenRpj { get; set; } = 5000;

    /// <summary>
    /// Number of TAB key presses to reach the Start button.
    /// Default: 1
    /// </summary>
    public int TabCountToStartButton { get; set; } = 1;

    /// <summary>
    /// Timeout for the entire flash operation.
    /// Default: 10 seconds
    /// </summary>
    public TimeSpan FlashTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Timeout for LED detection after flashing.
    /// Default: 3 seconds
    /// </summary>
    public TimeSpan LedDetectTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Number of retry attempts if RFP window is not found immediately.
    /// Default: 2
    /// </summary>
    public int RetryAttempts { get; set; } = 2;

    /// <summary>
    /// Delay between key presses (in milliseconds).
    /// Default: 100ms
    /// </summary>
    public int DelayBetweenKeyPress { get; set; } = 100;

    /// <summary>
    /// Delay after focusing RFP window before sending keys (in milliseconds).
    /// Default: 500ms
    /// </summary>
    public int DelayAfterFocus { get; set; } = 500;

    /// <summary>
    /// Polling interval for LED detection (in milliseconds).
    /// Default: 100ms
    /// </summary>
    public int LedDetectPollInterval { get; set; } = 100;

    /// <summary>
    /// Gets the RFP project file path for the specified device type.
    /// </summary>
    public string GetRpjFilePathForDevice(string deviceType)
    {
        return deviceType.ToLowerInvariant() switch
        {
            "button" => ButtonRpjFilePath,
            "smoke" => SmokeRpjFilePath,
            "heat" => HeatRpjFilePath,
            _ => string.Empty,
        };
    }
}
