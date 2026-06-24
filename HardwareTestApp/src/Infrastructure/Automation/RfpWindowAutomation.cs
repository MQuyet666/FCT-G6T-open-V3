using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FCT.G6T.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Infrastructure.Automation;

/// <summary>
/// Implementation of RFP (Renesas Flash Programmer) window automation.
/// Handles finding RFP window and clicking the Start button.
/// </summary>
public class RfpWindowAutomation : IRfpWindowAutomation
{
    private readonly WindowsApiWrapper _windowsApi;
    private readonly ILogger<RfpWindowAutomation> _logger;

    // Additional P/Invoke for screenshot
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public RfpWindowAutomation(
        WindowsApiWrapper windowsApi,
        ILogger<RfpWindowAutomation> logger)
    {
        _windowsApi = windowsApi;
        _logger = logger;
    }

    /// <inheritdoc/>
    public Task<bool> OpenRfpWithFileAsync(string rpjFilePath, int delayAfterOpen, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                // Check if file exists
                if (string.IsNullOrWhiteSpace(rpjFilePath))
                {
                    _logger.LogWarning("RFP project file path is empty. Skipping file open.");
                    return true; // Continue anyway, maybe RFP is already open
                }

                if (!File.Exists(rpjFilePath))
                {
                    _logger.LogError("RFP project file not found: {FilePath}", rpjFilePath);
                    return false;
                }

                _logger.LogInformation("Opening RFP project file: {FilePath}", rpjFilePath);

                // Start process with .rpj file
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = rpjFilePath,
                    UseShellExecute = true,
                };

                Process.Start(processStartInfo);

                _logger.LogInformation("Waiting {Delay}ms for RFP to load...", delayAfterOpen);
                Thread.Sleep(delayAfterOpen);
                
                // After opening, close any file dialogs that might be open
                _logger.LogInformation("Closing any open dialogs by pressing ESC...");
                _windowsApi.PressEscape(100);
                Thread.Sleep(300);

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to open RFP project file: {FilePath}", rpjFilePath);
                return false;
            }
        }, ct);
    }

    /// <inheritdoc/>
    public Task<IntPtr> FindRfpWindowAsync(string processName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            _logger.LogInformation("Searching for RFP window with title containing: {ProcessName}", processName);

            var windowHandle = _windowsApi.FindWindowByTitle(processName);

            if (windowHandle == IntPtr.Zero)
            {
                _logger.LogWarning("RFP window not found.");
                return IntPtr.Zero;
            }

            _logger.LogInformation("RFP window found: Handle={WindowHandle}", windowHandle);
            return windowHandle;
        }, ct);
    }

    /// <inheritdoc/>
    public Task<bool> ClickStartButtonAsync(
        IntPtr windowHandle,
        int tabCount,
        int delayBetweenKeyPress,
        int delayAfterFocus,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                if (!_windowsApi.IsWindowValid(windowHandle))
                {
                    _logger.LogError("Invalid window handle: {WindowHandle}", windowHandle);
                    return false;
                }

                // Focus the RFP window
                _logger.LogInformation("Focusing RFP window...");
                if (!_windowsApi.FocusWindow(windowHandle))
                {
                    _logger.LogError("Failed to focus RFP window.");
                    return false;
                }

                // Wait for window to be ready
                Thread.Sleep(delayAfterFocus);

                // Press TAB to navigate to Start button
                _logger.LogInformation("Pressing TAB {TabCount} time(s) to reach Start button...", tabCount);
                for (int i = 0; i < tabCount; i++)
                {
                    if (ct.IsCancellationRequested)
                    {
                        _logger.LogWarning("Operation cancelled during TAB navigation.");
                        return false;
                    }

                    _windowsApi.PressTab(delayBetweenKeyPress);
                }

                // Press ENTER to click Start button
                _logger.LogInformation("Pressing ENTER to click Start button...");
                _windowsApi.PressEnter(delayBetweenKeyPress);

                _logger.LogInformation("Successfully clicked Start button in RFP.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while clicking Start button in RFP.");
                return false;
            }
        }, ct);
    }

    /// <inheritdoc/>
    public bool IsWindowValid(IntPtr windowHandle)
    {
        return _windowsApi.IsWindowValid(windowHandle);
    }

    /// <inheritdoc/>
    public Task<bool> CloseRfpAsync(IntPtr windowHandle, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                // Kill all processes matching the RFP process name (most reliable way).
                // ALT+F4 is unreliable because SetForegroundWindow can be blocked on Win10/11.
                var killed = false;
                foreach (var process in Process.GetProcesses())
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(process.MainWindowTitle) &&
                            process.MainWindowTitle.Contains("Renesas Flash Programmer", StringComparison.OrdinalIgnoreCase))
                        {
                            _logger.LogInformation("Killing RFP process: {ProcessName} (PID={Pid})", process.ProcessName, process.Id);
                            process.Kill();
                            killed = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not kill process {ProcessName}", process.ProcessName);
                    }
                }

                if (!killed)
                {
                    // Fallback: try by window handle with ALT+F4
                    _logger.LogWarning("No RFP process found by title, falling back to ALT+F4 on window handle.");
                    if (_windowsApi.IsWindowValid(windowHandle) && _windowsApi.FocusWindow(windowHandle))
                    {
                        Thread.Sleep(300);
                        _windowsApi.PressAltF4(100);
                        Thread.Sleep(500);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while closing RFP window.");
                return false;
            }
        }, ct);
    }

    /// <summary>
    /// Wait for RFP flashing to complete by monitoring OK button color (green = success).
    /// This is more reliable than fixed delay because flash time varies.
    /// </summary>
    public Task<bool> WaitForFlashCompleteAsync(
        IntPtr windowHandle,
        TimeSpan timeout,
        int checkIntervalMs = 500,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                var startTime = DateTime.Now;
                _logger.LogInformation("Waiting for RFP flash to complete (monitoring OK button)...");

                while ((DateTime.Now - startTime) < timeout)
                {
                    if (ct.IsCancellationRequested)
                    {
                        _logger.LogWarning("Flash wait cancelled.");
                        return false;
                    }

                    // Check if OK button is green (flash completed)
                    if (IsOkButtonGreen(windowHandle))
                    {
                        var elapsed = (DateTime.Now - startTime).TotalSeconds;
                        _logger.LogInformation("RFP flash completed after {Elapsed:0.#}s (OK button is green).", elapsed);
                        return true;
                    }

                    Thread.Sleep(checkIntervalMs);
                }

                _logger.LogWarning("RFP flash timeout after {Timeout:0.#}s - OK button not green.", timeout.TotalSeconds);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while waiting for flash complete.");
                return false;
            }
        }, ct);
    }

    /// <summary>
    /// Check if OK button is green by capturing window area and analyzing pixel colors.
    /// OK button location: Look at entire bottom area for green button.
    /// </summary>
    private bool IsOkButtonGreen(IntPtr windowHandle)
    {
        try
        {
            if (!GetWindowRect(windowHandle, out var rect))
            {
                _logger.LogWarning("Could not get RFP window rect.");
                return false;
            }

            var windowWidth = rect.Right - rect.Left;
            var windowHeight = rect.Bottom - rect.Top;

            _logger.LogInformation("RFP window size: {Width}x{Height}", windowWidth, windowHeight);

            // Strategy: Scan the bottom-right quadrant (right 40%, bottom 30% of window)
            // to find any region with high concentration of green pixels
            var scanStartX = (int)(windowWidth * 0.6); // Right 40%
            var scanStartY = (int)(windowHeight * 0.7); // Bottom 30%
            var scanWidth = windowWidth - scanStartX;
            var scanHeight = windowHeight - scanStartY;

            using (var bmp = new Bitmap(scanWidth, scanHeight))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    // Capture bottom-right quadrant
                    g.CopyFromScreen(
                        rect.Left + scanStartX,
                        rect.Top + scanStartY,
                        0, 0,
                        new Size(scanWidth, scanHeight));
                }

                // Count green pixels across the entire captured region
                var greenPixelCount = 0;
                var totalPixels = scanWidth * scanHeight;

                for (int x = 0; x < scanWidth; x++)
                {
                    for (int y = 0; y < scanHeight; y++)
                    {
                        var pixel = bmp.GetPixel(x, y);
                        
                        // OK button green in your screenshot appears to be RGB(0, 128, 0) or similar
                        // More lenient: G > 80, R < 100, B < 100
                        if (pixel.G > 80 && pixel.R < 100 && pixel.B < 100)
                        {
                            greenPixelCount++;
                        }
                    }
                }

                var greenRatio = (double)greenPixelCount / totalPixels;
                _logger.LogInformation("Green pixel ratio in bottom-right area: {GreenRatio:P2} ({GreenCount}/{TotalPixels})", 
                    greenRatio, greenPixelCount, totalPixels);

                // If more than 2% of pixels are green in this region, button is likely green
                // (OK button is about 100x50 = 5000 pixels out of ~100K pixels scanned)
                var isGreen = greenRatio > 0.02;
                
                if (isGreen)
                {
                    _logger.LogInformation("OK button detected as GREEN (flash completed).");
                }

                return isGreen;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check OK button color.");
            return false;
        }
    }
}
