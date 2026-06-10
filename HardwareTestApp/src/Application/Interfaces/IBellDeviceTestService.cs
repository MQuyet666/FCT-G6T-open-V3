using FCT.G6T.Domain.Models;

namespace FCT.G6T.Application.Interfaces;

/// <summary>
/// Interface cho Bell Device Test Service - HOÀN TOÀN ĐỘC LẬP.
/// Không kế thừa từ ISmokeDeviceTestService để tránh phụ thuộc logic.
/// </summary>
public interface IBellDeviceTestService
{
    // ========================================
    // CONNECTION MANAGEMENT
    // ========================================
    
    /// <summary>
    /// Trạng thái kết nối G6T COM.
    /// </summary>
    bool IsConnected { get; }
    
    /// <summary>
    /// Trạng thái kết nối DT COM (RS485 hoặc UART).
    /// </summary>
    bool IsDetectorConnected { get; }
    
    /// <summary>
    /// Kết nối G6T COM port.
    /// </summary>
    Task ConnectAsync(string g6tComPort, CancellationToken ct = default);
    
    /// <summary>
    /// Ngắt kết nối G6T COM port.
    /// </summary>
    Task DisconnectAsync(CancellationToken ct = default);
    
    /// <summary>
    /// Kết nối DT COM port (RS485 cho Bell device).
    /// </summary>
    Task ConnectDetectorAsync(string detectorComPort, CancellationToken ct = default);
    
    /// <summary>
    /// Ngắt kết nối DT COM port.
    /// </summary>
    Task DisconnectDetectorAsync(CancellationToken ct = default);

    // ========================================
    // BELL-SPECIFIC TEST SEQUENCES
    // ========================================
    
    /// <summary>
    /// Chạy luồng test Bell device KHÔNG có QR Code.
    /// Flow: G6T Connect → DT Connect → Power ON → LED Test → Button Test → WiFi Config → RS485 Tests
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> RunStartSequenceAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        string? qrValue = null);

    /// <summary>
    /// Chạy luồng test Bell device CÓ QR Code scan.
    /// Flow: QR Scan → G6T Connect → DT Connect → Power ON → LED Test → Button Test → SET_QRCODE → WiFi Config → RS485 Tests
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> RunStartSequenceWithQrAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois,
        QrScanMode qrScanMode,
        string? qrComPort,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Gửi cleanup commands để tắt tất cả ButtonBell (1, 2, 3) và Close WDI.
    /// Sử dụng sau khi kết thúc test để đưa Bell về trạng thái ban đầu.
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> SendBellCleanupAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    // ========================================
    // INITIALIZATION
    // ========================================
    
    /// <summary>
    /// Chuẩn bị kết nối ban đầu (nếu cần) - tương thích với Mainform flow.
    /// </summary>
    Task PrepareOnConnectAsync(
        string g6tComPort, 
        IProgress<string>? progress = null, 
        CancellationToken ct = default);

    /// <summary>
    /// Gửi lệnh Reset G6T board.
    /// </summary>
    Task<IReadOnlyList<TestStepResult>> SendResetAsync(
        string g6tComPort, 
        IProgress<string>? progress = null, 
        CancellationToken ct = default);
}
