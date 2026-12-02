using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using OpenCvSharp;

namespace FCT.G6T.Infrastructure.Camera;

// Infrastructure/Camera/OpenCvCameraAdapter.cs
public class OpenCvCameraAdapter : ICameraService, IDisposable
{
    public event EventHandler<FrameReadyEventArgs>? FrameReady;

    private VideoCapture? _capture;
    private CancellationTokenSource? _cts;
    private readonly ConcurrentQueue<FrameReadyEventArgs> _frameBuffer = new();
    private readonly int _frameDelayMs;
    private readonly int _frameBufferSize;

    /// <summary>
    /// Index USB camera được xác định tại thời điểm khởi tạo (do factory detect).
    /// Nếu = -1 thì fallback sang UsbDeviceIndex trong CameraConfig lúc StartPreview.
    /// </summary>
    private readonly int _fixedDeviceIndex;

    private CameraConfig? _currentConfig;
    private DateTime _lastFrameTime;

    public bool IsRunning { get; private set; }

    /// <summary>
    /// Khởi tạo với device index cố định (được factory detect sẵn).
    /// </summary>
    public OpenCvCameraAdapter(int fixedDeviceIndex, int frameDelayMs, int frameBufferSize)
    {
        _fixedDeviceIndex = fixedDeviceIndex;
        _frameDelayMs = frameDelayMs;
        _frameBufferSize = Math.Max(1, frameBufferSize);
    }

    /// <summary>
    /// Khởi tạo không có index cố định — sẽ dùng UsbDeviceIndex từ CameraConfig khi StartPreview.
    /// </summary>
    public OpenCvCameraAdapter(int frameDelayMs, int frameBufferSize)
        : this(-1, frameDelayMs, frameBufferSize)
    {
    }

    public void StartPreview(CameraConfig config)
    {
        if (IsRunning) return;

        _currentConfig = config;

        // Nếu factory đã xác định index cố định thì dùng, ngược lại lấy từ config.
        var deviceIndex = _fixedDeviceIndex >= 0 ? _fixedDeviceIndex : config.UsbDeviceIndex;

        _capture?.Dispose();
        _capture = new VideoCapture(deviceIndex, VideoCaptureAPIs.DSHOW);
        if (!_capture.IsOpened())
        {
            _capture.Dispose();
            _capture = null;
            throw new InvalidOperationException($"Kh�ng th? m? camera v?i UsbDeviceIndex={deviceIndex}.");
        }

        _capture.Set(VideoCaptureProperties.FrameWidth, config.Width);
        _capture.Set(VideoCaptureProperties.FrameHeight, config.Height);
        _capture.Set(VideoCaptureProperties.Fps, config.TargetFps);

        ApplyImageSettings(_capture, config.UsbCamera);

        _cts = new CancellationTokenSource();
        IsRunning = true;
        _lastFrameTime = DateTime.Now;

        // Ch?y loop tr�n background thread
        _ = Task.Run(() => CaptureLoop(_cts.Token));
    }

    private async Task CaptureLoop(CancellationToken ct)
    {
        using var mat = new Mat();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_capture is null || !_capture.Read(mat) || mat.Empty())
                {
                    continue;
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            var captureTimestamp = Stopwatch.GetTimestamp();
            var receivedAt = DateTime.Now;
            EnqueueFrame(new FrameReadyEventArgs
            {
                Frame = ToCameraFrame(mat, receivedAt),
                Timestamp = receivedAt,
                CaptureTimestamp = captureTimestamp,
            });

            // Gi?i h?n ~30fps
            try
            {
                await Task.Delay(_frameDelayMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void EnqueueFrame(FrameReadyEventArgs frame)
    {
        _lastFrameTime = DateTime.Now; // Cập nhật thời gian frame mới nhất

        _frameBuffer.Enqueue(frame);
        while (_frameBuffer.Count > _frameBufferSize && _frameBuffer.TryDequeue(out _)) { }

        FrameReadyEventArgs? latest = null;
        while (_frameBuffer.TryDequeue(out var current))
            latest = current;

        if (latest is not null)
            FrameReady?.Invoke(this, latest);
    }

    public void StopPreview()
    {
        var cts = _cts;

        _cts = null;

        cts?.Cancel();

        cts?.Dispose();
        _capture?.Dispose();
        _capture = null;
        _frameBuffer.Clear();
        IsRunning = false;
    }

    public async Task<CameraFrame> CaptureFrameAsync()
    {
        if (_capture is null || !_capture.IsOpened())
        {
            throw new InvalidOperationException("Camera chua du?c kh?i d?ng.");
        }

        using var mat = new Mat();
        await Task.Run(() => _capture.Read(mat)).ConfigureAwait(false);

        // Guard: nếu Read() trả về empty frame (camera ngắt hoặc buffer chưa sẵn sàng),
        // retry 1 lần sau 50ms thay vì xử lý bitmap rỗng gây false-positive LED detection.
        if (mat.Empty())
        {
            await Task.Delay(50).ConfigureAwait(false);
            await Task.Run(() => _capture.Read(mat)).ConfigureAwait(false);
        }

        if (mat.Empty())
        {
            throw new InvalidOperationException("Camera tra ve frame rong - kiem tra ket noi camera.");
        }

        return ToCameraFrame(mat, DateTime.Now);
    }

    private static CameraFrame ToCameraFrame(Mat mat, DateTime timestamp)
    {
        if (mat.Type() != MatType.CV_8UC3)
        {
            var conversion = mat.Channels() switch
            {
                1 => ColorConversionCodes.GRAY2BGR,
                4 => ColorConversionCodes.BGRA2BGR,
                _ => throw new InvalidOperationException($"Dinh dang anh USB camera khong duoc ho tro: {mat.Type()}."),
            };
            using var converted = new Mat();
            Cv2.CvtColor(mat, converted, conversion);
            mat = converted;
            if (mat.Type() != MatType.CV_8UC3)
                throw new InvalidOperationException($"USB camera khong tra ve du lieu BGR 8 bit: {mat.Type()}.");
            return CopyBgr24(mat, timestamp);
        }

        return CopyBgr24(mat, timestamp);
    }

    private static CameraFrame CopyBgr24(Mat mat, DateTime timestamp)
    {
        var stride = checked(mat.Width * 3);
        var data = new byte[checked(stride * mat.Height)];
        for (var row = 0; row < mat.Height; row++)
            Marshal.Copy(mat.Ptr(row), data, row * stride, stride);

        return new CameraFrame
        {
            Bgr24Data = data,
            Width = mat.Width,
            Height = mat.Height,
            Stride = stride,
            Timestamp = timestamp,
        };
    }

    public void Dispose() => StopPreview();

    /// <summary>
    /// Áp dụng các thông số ảnh (brightness, contrast...) vào VideoCapture.
    /// Bỏ qua những thuộc tính = null. Driver có thể không hỗ trợ tất cả thuộc tính.
    /// </summary>
    private static void ApplyImageSettings(VideoCapture capture, UsbCameraImageSettings? settings)
    {
        if (settings is null)
        {
            return;
        }

        // Auto modes phải set TRƯỚC manual values, vì một số driver sẽ override
        // manual exposure/WB nếu auto đang bật.
        TrySet(capture, VideoCaptureProperties.AutoExposure, settings.AutoExposure);
        TrySet(capture, VideoCaptureProperties.AutoWB, settings.AutoWhiteBalance);

        TrySet(capture, VideoCaptureProperties.Brightness, settings.Brightness);
        TrySet(capture, VideoCaptureProperties.Contrast, settings.Contrast);
        TrySet(capture, VideoCaptureProperties.Saturation, settings.Saturation);
        TrySet(capture, VideoCaptureProperties.Hue, settings.Hue);
        TrySet(capture, VideoCaptureProperties.Sharpness, settings.Sharpness);
        TrySet(capture, VideoCaptureProperties.Gamma, settings.Gamma);
        TrySet(capture, VideoCaptureProperties.WhiteBalanceBlueU, settings.WhiteBalance);
        TrySet(capture, VideoCaptureProperties.Exposure, settings.Exposure);
        TrySet(capture, VideoCaptureProperties.Gain, settings.Gain);
    }

    private static void TrySet(VideoCapture capture, VideoCaptureProperties property, double? value)
    {
        if (value is null)
        {
            return;
        }

        try
        {
            capture.Set(property, value.Value);
        }
        catch
        {
            // Driver không hỗ trợ thuộc tính này → bỏ qua, không phá luồng preview.
        }
    }

    private static void TrySet(VideoCapture capture, VideoCaptureProperties property, int? value)
    {
        if (value is null)
        {
            return;
        }

        TrySet(capture, property, (double)value.Value);
    }
}
