using FCT.G6T.Application.Interfaces;
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FCT.G6T.Infrastructure.Logging;

/// <summary>
/// Service ghi log test vào file log.txt
/// Mỗi device type sẽ có file log riêng: button_log.txt, smoke_log.txt, heat_log.txt, bell_log.txt
/// </summary>
public class TestLogService : ITestLogService
{
    private readonly string _logDirectory;
    private readonly object _syncLock = new();
    private string? _currentLogFilePath;

    public TestLogService(string logDirectory)
    {
        _logDirectory = logDirectory;
        
        // Tạo thư mục log nếu chưa tồn tại
        if (!Directory.Exists(_logDirectory))
        {
            Directory.CreateDirectory(_logDirectory);
        }
    }

    public void StartTestSession(string deviceType, string serialNumber = "")
    {
        lock (_syncLock)
        {
            // Tạo tên file log theo device type
            var fileName = $"{deviceType.ToLowerInvariant()}_log.txt";
            _currentLogFilePath = Path.Combine(_logDirectory, fileName);
            
            // Ghi header cho session mới
            var header = new StringBuilder();
            header.AppendLine("=".PadRight(80, '='));
            header.AppendLine($"TEST SESSION STARTED: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            header.AppendLine($"Device Type: {deviceType}");
            if (!string.IsNullOrWhiteSpace(serialNumber))
            {
                header.AppendLine($"Serial Number: {serialNumber}");
            }
            header.AppendLine("=".PadRight(80, '='));
            
            File.AppendAllText(_currentLogFilePath, header.ToString(), Encoding.UTF8);
        }
    }

    public void LogWdiTest(string txFrame, string rxFrame, bool isPassed)
    {
        lock (_syncLock)
        {
            if (string.IsNullOrEmpty(_currentLogFilePath))
            {
                return; // Chưa start session
            }

            var logEntry = new StringBuilder();
            logEntry.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] WDI Test");
            logEntry.AppendLine($"TX: {txFrame}");
            logEntry.AppendLine($"RX: {rxFrame}");
            logEntry.AppendLine($"WDI: {(isPassed ? "PASS" : "FAIL")}");
            logEntry.AppendLine();

            File.AppendAllText(_currentLogFilePath, logEntry.ToString(), Encoding.UTF8);
        }
    }

    public void LogTestStep(string stepName, string txFrame, string rxFrame, bool isPassed, string? additionalInfo = null)
    {
        lock (_syncLock)
        {
            if (string.IsNullOrEmpty(_currentLogFilePath))
            {
                return; // Chưa start session
            }

            var logEntry = new StringBuilder();
            logEntry.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {stepName}");
            
            if (!string.IsNullOrWhiteSpace(txFrame))
            {
                logEntry.AppendLine($"TX: {txFrame}");
            }
            
            if (!string.IsNullOrWhiteSpace(rxFrame))
            {
                logEntry.AppendLine($"RX: {rxFrame}");
            }
            
            logEntry.AppendLine($"{stepName}: {(isPassed ? "PASS" : "FAIL")}");
            
            if (!string.IsNullOrWhiteSpace(additionalInfo))
            {
                logEntry.AppendLine($"Info: {additionalInfo}");
            }
            
            logEntry.AppendLine();

            File.AppendAllText(_currentLogFilePath, logEntry.ToString(), Encoding.UTF8);
        }
    }

    public void LogMessage(string message)
    {
        lock (_syncLock)
        {
            if (string.IsNullOrEmpty(_currentLogFilePath))
            {
                return; // Chưa start session
            }

            var logEntry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}";
            File.AppendAllText(_currentLogFilePath, logEntry, Encoding.UTF8);
        }
    }
}
