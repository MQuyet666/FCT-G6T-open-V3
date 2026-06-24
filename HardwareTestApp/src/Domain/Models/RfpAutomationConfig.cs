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
    /// Overall timeout for the flash phase, started the moment the RFP window is found
    /// (i.e. when the Start button becomes reachable). It is the budget shared by the
    /// post-Start delay AND the LED detection. Default: 50 seconds.
    /// </summary>
    public TimeSpan FlashTimeout { get; set; } = TimeSpan.FromSeconds(50);

    /// <summary>
    /// Timeout for LED detection after the post-Start delay completes.
    /// Default: 20 seconds.
    /// </summary>
    public TimeSpan LedDetectTimeout { get; set; } = TimeSpan.FromSeconds(20);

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
    /// Delay (seconds) AFTER pressing Start in RFP and BEFORE starting LED detection
    /// for Smoke/Heat devices. Gives the firmware time to boot and start blinking.
    /// Default: 30 seconds. Not used for Button device.
    /// </summary>
    public TimeSpan SmokeHeatLedDetectDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Fixed delay (seconds) to wait for RFP flash operation to complete after pressing Start.
    /// This is the time RFP takes to erase, program, and verify the firmware.
    /// Default: 25 seconds. Adjust based on your firmware size and flash speed.
    /// Typical range: 15-30 seconds for small to medium firmware.
    /// </summary>
    public TimeSpan RfpFlashWaitTime { get; set; } = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Gets the RFP project file path for the specified device type.
    /// Smoke/Heat fallback to ButtonRpjFilePath when their dedicated path is empty,
    /// so all three device types share the same .rpj file by default.
    /// </summary>
    public string GetRpjFilePathForDevice(string deviceType)
    {
        return deviceType.ToLowerInvariant() switch
        {
            "button" => ButtonRpjFilePath,
            "smoke" => string.IsNullOrWhiteSpace(SmokeRpjFilePath) ? ButtonRpjFilePath : SmokeRpjFilePath,
            "heat" => string.IsNullOrWhiteSpace(HeatRpjFilePath) ? ButtonRpjFilePath : HeatRpjFilePath,
            _ => string.Empty,
        };
    }
}
