using DVPCameraType;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace FCT.G6T.Infrastructure.Camera;

/// <summary>
/// Factory tạo <see cref="ICameraService"/> với cơ chế fallback tự động.
/// Khi một camera bị mất kết nối, hệ thống sẽ tự động chuyển sang camera tiếp theo
/// trong danh sách FallbackCameras (ví dụ: SDK → Camera 1 → Camera 2 → Camera 0).
/// </summary>
public static class CameraServiceFactory
{
    /// <summary>
    /// Tạo camera service với cơ chế fallback tự động.
    /// </summary>
    /// <param name="config">Cấu hình camera bao gồm danh sách fallback.</param>
    /// <param name="runtime">Cấu hình runtime (retry interval, frame buffer size...).</param>
    /// <param name="logger">Logger để ghi lại quá trình chuyển đổi camera (tùy chọn).</param>
    /// <returns>
    /// <see cref="CameraFallbackManager"/> quản lý việc chuyển đổi giữa các camera.
    /// </returns>
    public static ICameraService Create(Domain.Models.CameraConfig config, CameraRuntimeSettings runtime, ILogger? logger = null)
    {
        logger?.LogInformation(
            "Khởi tạo CameraFallbackManager với danh sách fallback: {Cameras}",
            string.Join(" → ", config.FallbackCameras));

        return new CameraFallbackManager(config, runtime, logger);
    }

    /// <summary>
    /// Tạo camera service phù hợp dựa trên phần cứng đang cắm (phương thức cũ - deprecated).
    /// Khuyến nghị sử dụng phương thức Create mới với CameraConfig để có cơ chế fallback tự động.
    /// </summary>
    /// <param name="runtime">Cấu hình runtime (retry interval, frame buffer size...).</param>
    /// <param name="usbDeviceIndex">Index USB camera ưu tiên (lấy từ CameraConfig.UsbDeviceIndex).</param>
    /// <param name="logger">Logger để ghi lại adapter nào được chọn (tùy chọn).</param>
    /// <returns>
    /// <see cref="SdkCameraAdapter"/> nếu có DVP camera;
    /// ngược lại <see cref="OpenCvCameraAdapter"/> với index USB khả dụng đầu tiên.
    /// </returns>
    [Obsolete("Sử dụng Create(CameraConfig, CameraRuntimeSettings, ILogger) để có cơ chế fallback tự động.")]
    public static ICameraService CreateLegacy(CameraRuntimeSettings runtime, int usbDeviceIndex = 1, ILogger? logger = null)
    {
        if (TryDetectDvpCamera(out var dvpCount))
        {
            logger?.LogInformation(
                "Phát hiện {Count} DVP camera. Sử dụng SdkCameraAdapter (ưu tiên DVP).",
                dvpCount);

            return new SdkCameraAdapter(
                TimeSpan.FromSeconds(runtime.CameraRetryIntervalSeconds),
                runtime.FrameBufferSize);
        }

        // Ưu tiên 2: thử USB camera tại usbDeviceIndex (từ config, mặc định = 1)
        if (usbDeviceIndex != 0 && TryOpenUsbCamera(usbDeviceIndex))
        {
            logger?.LogInformation(
                "Không có DVP camera. Sử dụng USB Camera tại index {Index} (OpenCvCameraAdapter).",
                usbDeviceIndex);

            return new OpenCvCameraAdapter(usbDeviceIndex, runtime.OpenCvFrameDelayMs, runtime.FrameBufferSize);
        }

        if (usbDeviceIndex != 0)
        {
            logger?.LogWarning(
                "Không mở được USB Camera tại index {Index}. Thử fallback sang index 0.",
                usbDeviceIndex);
        }

        // Ưu tiên 3: fallback sang USB camera index 0
        logger?.LogInformation("Sử dụng USB Camera tại index 0 (OpenCvCameraAdapter).");
        return new OpenCvCameraAdapter(0, runtime.OpenCvFrameDelayMs, runtime.FrameBufferSize);
    }

    /// <summary>
    /// Thử mở USB camera tại index chỉ định để kiểm tra khả dụng, rồi đóng ngay.
    /// </summary>
    private static bool TryOpenUsbCamera(int deviceIndex)
    {
        try
        {
            using var cap = new VideoCapture(deviceIndex, VideoCaptureAPIs.DSHOW);
            return cap.IsOpened();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Gọi DVP SDK để đếm số camera DVP đang cắm.
    /// </summary>
    /// <returns>
    /// True nếu có ít nhất 1 DVP camera; False nếu không có hoặc SDK lỗi
    /// (ví dụ thiếu DLL, driver chưa cài).
    /// </returns>
    private static bool TryDetectDvpCamera(out uint cameraCount)
    {
        cameraCount = 0;

        try
        {
            var status = DVPCamera.dvpRefresh(ref cameraCount);
            return status == dvpStatus.DVP_STATUS_OK && cameraCount > 0;
        }
        catch
        {
            // SDK không sẵn sàng (thiếu native DLL, driver chưa cài...) → coi như không có DVP.
            return false;
        }
    }
}
