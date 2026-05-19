using DVPCameraType;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Infrastructure.Camera;

/// <summary>
/// Factory tạo <see cref="ICameraService"/> với cơ chế ưu tiên:
/// 1. DVP Camera (Daheng SDK) — nếu phát hiện thấy ít nhất 1 camera DVP đang cắm.
/// 2. USB Camera (DirectShow qua OpenCV) — fallback khi không có DVP.
/// </summary>
public static class CameraServiceFactory
{
    /// <summary>
    /// Tạo camera service phù hợp dựa trên phần cứng đang cắm.
    /// </summary>
    /// <param name="runtime">Cấu hình runtime (retry interval, frame buffer size...).</param>
    /// <param name="logger">Logger để ghi lại adapter nào được chọn (tùy chọn).</param>
    /// <returns>
    /// <see cref="SdkCameraAdapter"/> nếu có DVP camera; ngược lại <see cref="OpenCvCameraAdapter"/>.
    /// </returns>
    public static ICameraService Create(CameraRuntimeSettings runtime, ILogger? logger = null)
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

        logger?.LogWarning(
            "Không phát hiện DVP camera. Fallback sang USB Camera (OpenCvCameraAdapter / DirectShow).");

        return new OpenCvCameraAdapter(
            runtime.OpenCvFrameDelayMs,
            runtime.FrameBufferSize);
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
