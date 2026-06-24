using System;
using System.Threading;
using System.Threading.Tasks;

namespace FCT.G6T.Domain.Interfaces;

/// <summary>
/// Interface for Renesas Flash Programmer (RFP) window automation.
/// Handles UI automation to click the Start button in RFP.
/// </summary>
public interface IRfpWindowAutomation
{
    /// <summary>
    /// Opens RFP with the specified project file (.rpj).
    /// If RFP is already running, this method does nothing.
    /// </summary>
    /// <param name="rpjFilePath">Path to .rpj file.</param>
    /// <param name="delayAfterOpen">Delay after opening file (in milliseconds).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if RFP was opened or already running, false otherwise.</returns>
    Task<bool> OpenRfpWithFileAsync(string rpjFilePath, int delayAfterOpen, CancellationToken ct = default);

    /// <summary>
    /// Finds the RFP window by process name or window title.
    /// </summary>
    /// <param name="processName">Process name or window title to search for.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Window handle (IntPtr) if found, IntPtr.Zero if not found.</returns>
    Task<IntPtr> FindRfpWindowAsync(string processName, CancellationToken ct = default);

    /// <summary>
    /// Focuses the RFP window and clicks the Start button using keyboard automation.
    /// </summary>
    /// <param name="windowHandle">Window handle of the RFP window.</param>
    /// <param name="tabCount">Number of TAB key presses to reach the Start button.</param>
    /// <param name="delayBetweenKeyPress">Delay between key presses in milliseconds.</param>
    /// <param name="delayAfterFocus">Delay after focusing window before sending keys in milliseconds.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if successful, false otherwise.</returns>
    Task<bool> ClickStartButtonAsync(
        IntPtr windowHandle,
        int tabCount,
        int delayBetweenKeyPress,
        int delayAfterFocus,
        CancellationToken ct = default);

    /// <summary>
    /// Checks if the RFP window is still running.
    /// </summary>
    /// <param name="windowHandle">Window handle to check.</param>
    /// <returns>True if window is still valid, false otherwise.</returns>
    bool IsWindowValid(IntPtr windowHandle);

    /// <summary>
    /// Closes the RFP application by sending ALT+F4 to the window.
    /// </summary>
    /// <param name="windowHandle">Window handle of the RFP window.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if successful, false otherwise.</returns>
    Task<bool> CloseRfpAsync(IntPtr windowHandle, CancellationToken ct = default);

    /// <summary>
    /// Waits for RFP flashing to complete by monitoring OK button color (green = success).
    /// This is more reliable than fixed delay because flash time varies by firmware size.
    /// </summary>
    /// <param name="windowHandle">Window handle of the RFP window.</param>
    /// <param name="timeout">Maximum time to wait for completion.</param>
    /// <param name="checkIntervalMs">Interval between checks in milliseconds (default: 500ms).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if flash completed successfully (OK button green), false if timeout or error.</returns>
    Task<bool> WaitForFlashCompleteAsync(
        IntPtr windowHandle,
        TimeSpan timeout,
        int checkIntervalMs = 500,
        CancellationToken ct = default);
}
