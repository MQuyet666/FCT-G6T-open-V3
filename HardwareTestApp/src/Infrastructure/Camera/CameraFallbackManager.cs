using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using FCT.G6T.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Infrastructure.Camera;

/// <summary>
/// Quản lý việc chuyển đổi giữa các camera khi bị mất kết nối.
/// Khi một camera bị mất kết nối, sẽ tự động chuyển sang camera tiếp theo trong danh sách fallback.
/// </summary>
public class CameraFallbackManager : ICameraService, IDisposable
{
    public event EventHandler<FrameReadyEventArgs>? FrameReady;

    private readonly CameraConfig _config;
    private readonly CameraRuntimeSettings _runtime;
    private readonly ILogger? _logger;
    private readonly object _sync = new();

    private ICameraService? _currentCamera;
    private int _currentFallbackIndex;
    private CancellationTokenSource? _monitorCts;
    private Task? _monitorTask;
    private DateTime _lastFrameTime;

    public bool IsRunning { get; private set; }

    public CameraFallbackManager(CameraConfig config, CameraRuntimeSettings runtime, ILogger? logger = null)
    {
        _config = config;
        _runtime = runtime;
        _logger = logger;
        _currentFallbackIndex = 0;
    }

    public void StartPreview(CameraConfig config)
    {
        if (IsRunning)
        {
            return;
        }

        _currentFallbackIndex = 0;
        _monitorCts = new CancellationTokenSource();

        // Thử tất cả các camera trong danh sách fallback cho đến khi tìm được camera hoạt động
        bool cameraStarted = false;
        for (int i = 0; i < _config.FallbackCameras.Count; i++)
        {
            if (TryStartCamera(i))
            {
                _currentFallbackIndex = i;
                cameraStarted = true;
                break;
            }
        }

        if (!cameraStarted)
        {
            throw new InvalidOperationException(
                $"Không thể khởi động bất kỳ camera nào trong danh sách fallback: {string.Join(", ", _config.FallbackCameras)}. " +
                "Vui lòng kiểm tra kết nối camera và driver.");
        }

        IsRunning = true;
        _lastFrameTime = DateTime.Now;

        // Bật monitor để theo dõi kết nối
        if (config.EnableAutoReconnect)
        {
            _monitorTask = Task.Run(() => MonitorCameraConnectionAsync(_monitorCts.Token));
        }
    }

    public void StopPreview()
    {
        IsRunning = false;

        _monitorCts?.Cancel();
        _monitorCts?.Dispose();
        _monitorCts = null;

        lock (_sync)
        {
            if (_currentCamera != null)
            {
                _currentCamera.FrameReady -= OnFrameReady;
                _currentCamera.StopPreview();
                (_currentCamera as IDisposable)?.Dispose();
                _currentCamera = null;
            }
        }
    }

    public Task<CameraFrame> CaptureFrameAsync()
    {
        lock (_sync)
        {
            if (_currentCamera == null || !_currentCamera.IsRunning)
            {
                throw new InvalidOperationException("Camera chưa được khởi động hoặc đã ngừng hoạt động.");
            }

            return _currentCamera.CaptureFrameAsync();
        }
    }

    private bool TryStartCamera(int fallbackIndex)
    {
        if (fallbackIndex >= _config.FallbackCameras.Count)
        {
            return false;
        }

        var cameraType = _config.FallbackCameras[fallbackIndex];
        _logger?.LogInformation("Đang thử khởi động camera: {CameraType}", cameraType);

        try
        {
            ICameraService? newCamera = null;

            // Tạo config riêng với auto-reconnect tắt (vì CameraFallbackManager đã quản lý)
            var adapterConfig = new CameraConfig
            {
                DeviceIndex = _config.DeviceIndex,
                UsbDeviceIndex = _config.UsbDeviceIndex,
                Width = _config.Width,
                Height = _config.Height,
                TargetFps = _config.TargetFps,
                UsbCamera = _config.UsbCamera,
                EnableAutoReconnect = false, // Tắt auto-reconnect ở adapter level
                MaxReconnectAttempts = 0,
                ReconnectDelayMs = _config.ReconnectDelayMs,
                FallbackCameras = _config.FallbackCameras
            };

            if (cameraType.Equals("sdk", StringComparison.OrdinalIgnoreCase))
            {
                // Thử DVP Camera
                newCamera = new SdkCameraAdapter(
                    TimeSpan.FromSeconds(_runtime.CameraRetryIntervalSeconds),
                    _runtime.FrameBufferSize);
            }
            else if (int.TryParse(cameraType, out var usbIndex))
            {
                // Thử USB Camera với index cụ thể
                adapterConfig.UsbDeviceIndex = usbIndex;
                newCamera = new OpenCvCameraAdapter(
                    usbIndex,
                    _runtime.OpenCvFrameDelayMs,
                    _runtime.FrameBufferSize);
            }

            if (newCamera != null)
            {
                // Đăng ký event trước khi start
                newCamera.FrameReady += OnFrameReady;

                // Thử start camera với config đã tắt auto-reconnect
                newCamera.StartPreview(adapterConfig);

                // Chờ một chút để kiểm tra xem camera có thực sự hoạt động không
                Thread.Sleep(1000);

                if (newCamera.IsRunning)
                {
                    lock (_sync)
                    {
                        // Dừng camera cũ nếu có
                        if (_currentCamera != null)
                        {
                            _currentCamera.FrameReady -= OnFrameReady;
                            _currentCamera.StopPreview();
                            (_currentCamera as IDisposable)?.Dispose();
                        }

                        _currentCamera = newCamera;
                    }

                    _logger?.LogInformation("Đã khởi động thành công camera: {CameraType}", cameraType);
                    return true;
                }
                else
                {
                    // Camera không chạy được
                    newCamera.FrameReady -= OnFrameReady;
                    newCamera.StopPreview();
                    (newCamera as IDisposable)?.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Không thể khởi động camera {CameraType}", cameraType);
        }

        return false;
    }

    private async Task MonitorCameraConnectionAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsRunning)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);

                // Kiểm tra xem có frame mới không (timeout 5 giây)
                var timeSinceLastFrame = DateTime.Now - _lastFrameTime;
                if (timeSinceLastFrame.TotalSeconds > 5)
                {
                    _logger?.LogWarning(
                        "Camera {CameraType} bị mất kết nối (không nhận frame trong {Seconds}s). Đang chuyển sang camera tiếp theo...",
                        _config.FallbackCameras[_currentFallbackIndex],
                        timeSinceLastFrame.TotalSeconds);

                    // Thử chuyển sang camera tiếp theo
                    if (!await TryFallbackToNextCameraAsync(ct))
                    {
                        _logger?.LogError("Đã thử tất cả các camera trong danh sách fallback nhưng không thành công.");
                        IsRunning = false;
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Monitor bị hủy - bình thường
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Lỗi trong quá trình monitor camera connection");
        }
    }

    private async Task<bool> TryFallbackToNextCameraAsync(CancellationToken ct)
    {
        // Thử tất cả các camera còn lại trong danh sách
        var startIndex = _currentFallbackIndex;
        var totalCameras = _config.FallbackCameras.Count;

        for (var i = 1; i < totalCameras; i++)
        {
            if (ct.IsCancellationRequested)
            {
                return false;
            }

            var nextIndex = (startIndex + i) % totalCameras;

            _logger?.LogInformation(
                "Đang thử chuyển sang camera: {CameraType} (index {Index}/{Total})",
                _config.FallbackCameras[nextIndex],
                nextIndex + 1,
                totalCameras);

            // Chờ một chút trước khi thử camera tiếp theo
            await Task.Delay(_config.ReconnectDelayMs, ct).ConfigureAwait(false);

            if (TryStartCamera(nextIndex))
            {
                _currentFallbackIndex = nextIndex;
                _lastFrameTime = DateTime.Now;
                _logger?.LogInformation("Đã chuyển thành công sang camera: {CameraType}", _config.FallbackCameras[nextIndex]);
                return true;
            }
        }

        return false;
    }

    private void OnFrameReady(object? sender, FrameReadyEventArgs e)
    {
        _lastFrameTime = DateTime.Now;
        FrameReady?.Invoke(this, e);
    }

    public void Dispose()
    {
        StopPreview();
    }
}
