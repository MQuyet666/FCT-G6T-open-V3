using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.IO;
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
    private readonly ConcurrentQueue<Bitmap> _frameBuffer = new();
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

            // Convert Mat ? Bitmap r?i raise event
            var bitmap = ConvertMatToBitmap(mat);
            EnqueueFrame(bitmap);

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

    private void EnqueueFrame(Bitmap frame)
    {
        _lastFrameTime = DateTime.Now; // Cập nhật thời gian frame mới nhất

        _frameBuffer.Enqueue(frame);
        while (_frameBuffer.Count > _frameBufferSize && _frameBuffer.TryDequeue(out var overflow))
        {
            overflow.Dispose();
        }

        Bitmap? latest = null;
        while (_frameBuffer.TryDequeue(out var current))
        {
            latest?.Dispose();
            latest = current;
        }

        if (latest is not null)
        {
            FrameReady?.Invoke(this, new FrameReadyEventArgs
            {
                Frame = ToCameraFrame(latest, DateTime.Now),
                Timestamp = DateTime.Now
            });
            latest.Dispose();
        }
    }

    public void StopPreview()
    {
        var cts = _cts;

        _cts = null;

        cts?.Cancel();

        cts?.Dispose();
        _capture?.Dispose();
        _capture = null;
        while (_frameBuffer.TryDequeue(out var frame))
        {
            frame.Dispose();
        }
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

        using var bitmap = ConvertMatToBitmap(mat);
        return ToCameraFrame(bitmap, DateTime.Now);
    }

    private static Bitmap ConvertMatToBitmap(Mat mat)
    {
        Cv2.ImEncode(".bmp", mat, out var imageBytes);
        using var ms = new MemoryStream(imageBytes);
        using var temp = new Bitmap(ms);
        return new Bitmap(temp);
    }

    private static CameraFrame ToCameraFrame(Bitmap bitmap, DateTime timestamp)
    {
        var stride = bitmap.Width * 3;
        var data = new byte[stride * bitmap.Height];
        var bitmapData = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);

        try
        {
            for (var row = 0; row < bitmap.Height; row++)
            {
                var source = IntPtr.Add(bitmapData.Scan0, row * bitmapData.Stride);
                Marshal.Copy(source, data, row * stride, stride);
            }
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }

        return new CameraFrame
        {
            Bgr24Data = data,
            Width = bitmap.Width,
            Height = bitmap.Height,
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
