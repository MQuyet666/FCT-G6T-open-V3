using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace FCT.G6T.Infrastructure.Automation;

/// <summary>
/// Wrapper for Windows API (user32.dll) P/Invoke calls.
/// Shared by both RFP and Bell automation (future).
/// </summary>
public class WindowsApiWrapper
{
    // ==================== P/Invoke Declarations ====================

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, int dwFlags, int dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    // ==================== Constants ====================

    private const int KEYEVENTF_KEYUP = 0x0002;

    private const byte VK_TAB = 0x09;
    private const byte VK_RETURN = 0x0D;
    private const byte VK_ESCAPE = 0x1B;
    private const byte VK_CONTROL = 0x11;
    private const byte VK_MENU = 0x12; // ALT key
    private const byte VK_F4 = 0x73;
    private const byte VK_A = 0x41;
    private const byte VK_V = 0x56;

    // ==================== Public Methods ====================

    /// <summary>
    /// Finds a window by its title (partial match).
    /// </summary>
    public IntPtr FindWindowByTitle(string titleContains)
    {
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(process.MainWindowTitle) &&
                    process.MainWindowTitle.Contains(titleContains, StringComparison.OrdinalIgnoreCase))
                {
                    return process.MainWindowHandle;
                }
            }
            catch
            {
                // Ignore processes we can't access
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Brings a window to the foreground.
    /// </summary>
    public bool FocusWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return false;
        }

        return SetForegroundWindow(hWnd);
    }

    /// <summary>
    /// Checks if a window handle is still valid.
    /// </summary>
    public bool IsWindowValid(IntPtr hWnd)
    {
        return hWnd != IntPtr.Zero && IsWindow(hWnd);
    }

    /// <summary>
    /// Gets the currently focused window.
    /// </summary>
    public IntPtr GetFocusedWindow()
    {
        return GetForegroundWindow();
    }

    /// <summary>
    /// Presses a single key.
    /// </summary>
    public void PressKey(byte virtualKey, int delayMs = 50)
    {
        keybd_event(virtualKey, 0, 0, 0);
        Thread.Sleep(delayMs);
        keybd_event(virtualKey, 0, KEYEVENTF_KEYUP, 0);
        Thread.Sleep(delayMs);
    }

    /// <summary>
    /// Presses TAB key.
    /// </summary>
    public void PressTab(int delayMs = 100)
    {
        PressKey(VK_TAB, delayMs);
    }

    /// <summary>
    /// Presses ENTER key.
    /// </summary>
    public void PressEnter(int delayMs = 100)
    {
        PressKey(VK_RETURN, delayMs);
    }

    /// <summary>
    /// Presses ESCAPE key.
    /// </summary>
    public void PressEscape(int delayMs = 100)
    {
        PressKey(VK_ESCAPE, delayMs);
    }

    /// <summary>
    /// Presses CTRL + key combination.
    /// </summary>
    public void PressCtrlCombo(byte key, int delayMs = 50)
    {
        keybd_event(VK_CONTROL, 0, 0, 0);
        keybd_event(key, 0, 0, 0);
        Thread.Sleep(delayMs);
        keybd_event(key, 0, KEYEVENTF_KEYUP, 0);
        keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, 0);
        Thread.Sleep(delayMs);
    }

    /// <summary>
    /// Presses CTRL + A (Select All).
    /// </summary>
    public void PressCtrlA(int delayMs = 100)
    {
        PressCtrlCombo(VK_A, delayMs);
    }

    /// <summary>
    /// Presses CTRL + V (Paste).
    /// </summary>
    public void PressCtrlV(int delayMs = 100)
    {
        PressCtrlCombo(VK_V, delayMs);
    }

    /// <summary>
    /// Presses ALT + F4 (Close Window).
    /// </summary>
    public void PressAltF4(int delayMs = 100)
    {
        keybd_event(VK_MENU, 0, 0, 0);
        keybd_event(VK_F4, 0, 0, 0);
        Thread.Sleep(delayMs);
        keybd_event(VK_F4, 0, KEYEVENTF_KEYUP, 0);
        keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, 0);
        Thread.Sleep(delayMs);
    }
}
