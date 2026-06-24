using System;

namespace FCT.G6T.Application.Interfaces;

/// <summary>
/// Interface cho việc ghi log test vào file log.txt
/// </summary>
public interface ITestLogService
{
    /// <summary>
    /// Ghi log WDI Test vào file
    /// </summary>
    void LogWdiTest(string txFrame, string rxFrame, bool isPassed);
    
    /// <summary>
    /// Ghi log bất kỳ step test nào vào file
    /// </summary>
    void LogTestStep(string stepName, string txFrame, string rxFrame, bool isPassed, string? additionalInfo = null);
    
    /// <summary>
    /// Ghi log tổng quát vào file
    /// </summary>
    void LogMessage(string message);
    
    /// <summary>
    /// Bắt đầu một test session mới
    /// </summary>
    void StartTestSession(string deviceType, string serialNumber = "");
}
