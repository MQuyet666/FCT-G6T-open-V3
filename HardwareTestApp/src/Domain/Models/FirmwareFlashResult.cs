using System;

namespace FCT.G6T.Domain.Models;

/// <summary>
/// Represents the result of a firmware flash operation.
/// Used by both RFP (Renesas Flash Programmer) and Bell flash automation.
/// </summary>
public class FirmwareFlashResult
{
    /// <summary>
    /// Indicates whether the flash operation was successful.
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// Error message if the flash operation failed.
    /// </summary>
    public string ErrorMessage { get; init; } = string.Empty;

    /// <summary>
    /// Device type that was flashed (button, smoke, heat, bell).
    /// </summary>
    public string DeviceType { get; init; } = string.Empty;

    /// <summary>
    /// Timestamp when the flash operation started.
    /// </summary>
    public DateTime StartTime { get; init; }

    /// <summary>
    /// Timestamp when the flash operation completed.
    /// </summary>
    public DateTime EndTime { get; init; }

    /// <summary>
    /// Duration of the flash operation.
    /// </summary>
    public TimeSpan Duration => EndTime - StartTime;

    /// <summary>
    /// Indicates whether LED was detected after flashing.
    /// </summary>
    public bool LedDetected { get; init; }

    /// <summary>
    /// Additional details or log messages.
    /// </summary>
    public string Details { get; init; } = string.Empty;

    /// <summary>
    /// Creates a successful flash result.
    /// </summary>
    public static FirmwareFlashResult Success(string deviceType, DateTime startTime, DateTime endTime, bool ledDetected, string details = "")
    {
        return new FirmwareFlashResult
        {
            IsSuccess = true,
            DeviceType = deviceType,
            StartTime = startTime,
            EndTime = endTime,
            LedDetected = ledDetected,
            Details = details,
        };
    }

    /// <summary>
    /// Creates a failed flash result.
    /// </summary>
    public static FirmwareFlashResult Failure(string deviceType, string errorMessage, DateTime startTime, DateTime endTime, string details = "")
    {
        return new FirmwareFlashResult
        {
            IsSuccess = false,
            DeviceType = deviceType,
            ErrorMessage = errorMessage,
            StartTime = startTime,
            EndTime = endTime,
            LedDetected = false,
            Details = details,
        };
    }
}
