using System;
using System.Diagnostics;
using System.IO;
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
}
