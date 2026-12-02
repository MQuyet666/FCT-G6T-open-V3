using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DVPCameraType;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Camera;

public class SdkCameraAdapter : ICameraService, IDisposable
{
    private readonly TimeSpan _cameraRetryInterval;
    private readonly int _frameBufferSize;

    public event EventHandler<FrameReadyEventArgs>? FrameReady;

    private readonly object _sync = new();
    private readonly ConcurrentQueue<FrameReadyEventArgs> _frameBuffer = new();
    private DVPCamera.dvpStreamCallback? _streamCallback;
    private CancellationTokenSource? _startPreviewCts;
    private Task? _startPreviewTask;

    private uint _handle;
    private FrameReadyEventArgs? _latestFrame;
    private CameraConfig? _currentConfig;
    private DateTime _lastFrameTime;

    public bool IsRunning { get; private set; }

    public SdkCameraAdapter(TimeSpan cameraRetryInterval, int frameBufferSize)
    {
        _cameraRetryInterval = cameraRetryInterval;
        _frameBufferSize = Math.Max(1, frameBufferSize);
    }

    public void StartPreview(CameraConfig config)
    {
        if (IsRunning || (_startPreviewTask is not null && !_startPreviewTask.IsCompleted))
        {
            return;
        }

        _currentConfig = config;
        _startPreviewCts = new CancellationTokenSource();
        _startPreviewTask = Task.Run(() => WaitForCameraAndStartAsync(config, _startPreviewCts.Token));
    }

    private async Task WaitForCameraAndStartAsync(CameraConfig config, CancellationToken ct)
    {
        try
        {
            uint cameraCount = 0;

            while (!ct.IsCancellationRequested)
            {
                var refreshStatus = DVPCamera.dvpRefresh(ref cameraCount);
                EnsureOk(refreshStatus, "Không thể refresh danh sách camera SDK.");

                if (cameraCount == 0)
                {
                    await Task.Delay(_cameraRetryInterval, ct).ConfigureAwait(false);
                    continue;
                }

                if (config.DeviceIndex < 0 || config.DeviceIndex >= cameraCount)
                {
                    throw new ArgumentOutOfRangeException(nameof(config.DeviceIndex), $"DeviceIndex hợp lệ từ 0..{cameraCount - 1}.");
                }

                ct.ThrowIfCancellationRequested();

                var openStatus = DVPCamera.dvpOpen((uint)config.DeviceIndex, dvpOpenMode.OPEN_NORMAL, ref _handle);
                EnsureOk(openStatus, $"Không thể mở camera SDK với DeviceIndex={config.DeviceIndex}.");

                var targetFormatStatus = DVPCamera.dvpSetTargetFormat(_handle, dvpStreamFormat.S_BGR24);
                EnsureOk(targetFormatStatus, "Không thể set target format BGR24.");

                _streamCallback = OnStreamArrived;
                var registerStatus = DVPCamera.dvpRegisterStreamCallback(_handle, _streamCallback, dvpStreamEvent.STREAM_EVENT_PROCESSED, IntPtr.Zero);
                EnsureOk(registerStatus, "Không thể đăng ký callback frame camera.");

                var startStatus = DVPCamera.dvpStart(_handle);
                EnsureOk(startStatus, "Không thể start luồng camera SDK.");

                IsRunning = true;
                _lastFrameTime = DateTime.Now;
                return;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void StopPreview()
    {
        var startPreviewCts = _startPreviewCts;
        _startPreviewCts = null;
        startPreviewCts?.Cancel();
        startPreviewCts?.Dispose();
        _startPreviewTask = null;

        if (_handle != 0)
        {
            if (_streamCallback is not null)
            {
                _ = DVPCamera.dvpUnregisterStreamCallback(_handle, _streamCallback, dvpStreamEvent.STREAM_EVENT_PROCESSED, IntPtr.Zero);
            }

            _ = DVPCamera.dvpStop(_handle);
            _ = DVPCamera.dvpClose(_handle);
            _handle = 0;
        }

        lock (_sync)
        {
            _latestFrame = null;
        }

        _frameBuffer.Clear();

        _streamCallback = null;
        IsRunning = false;
    }

    public Task<CameraFrame> CaptureFrameAsync()
    {
        lock (_sync)
        {
            if (_latestFrame is null)
            {
                throw new InvalidOperationException("Chưa có frame từ camera SDK.");
            }

            return Task.FromResult(_latestFrame.Frame);
        }
    }

    private int OnStreamArrived(uint handle, dvpStreamEvent streamEvent, IntPtr context, ref dvpFrame sourceFrame, IntPtr sourceBuffer)
    {
        if (streamEvent != dvpStreamEvent.STREAM_EVENT_PROCESSED || sourceBuffer == IntPtr.Zero)
        {
            return 0;
        }

        if (sourceFrame.iWidth <= 0 || sourceFrame.iHeight <= 0)
        {
            return 0;
        }

        var captureTimestamp = Stopwatch.GetTimestamp();
        var receivedAt = DateTime.Now;
        var stride = checked(sourceFrame.iWidth * 3);
        var data = new byte[checked(stride * sourceFrame.iHeight)];
        Marshal.Copy(sourceBuffer, data, 0, data.Length);

        EnqueueFrame(new FrameReadyEventArgs
        {
            Frame = new CameraFrame
            {
                Bgr24Data = data,
                Width = sourceFrame.iWidth,
                Height = sourceFrame.iHeight,
                Stride = stride,
                Timestamp = receivedAt,
            },
            Timestamp = receivedAt,
            CaptureTimestamp = captureTimestamp,
        });

        return 1;
    }

    private void EnqueueFrame(FrameReadyEventArgs frame)
    {
        _lastFrameTime = DateTime.Now; // Cập nhật thời gian frame mới nhất

        _frameBuffer.Enqueue(frame);
        while (_frameBuffer.Count > _frameBufferSize && _frameBuffer.TryDequeue(out _)) { }

        FrameReadyEventArgs? latest = null;
        while (_frameBuffer.TryDequeue(out var current))
        {
            if (latest is null || current.CaptureTimestamp > latest.CaptureTimestamp)
                latest = current;
        }

        if (latest is null)
        {
            return;
        }

        lock (_sync)
        {
            if (_latestFrame is not null && latest.CaptureTimestamp <= _latestFrame.CaptureTimestamp)
                return;
            _latestFrame = latest;
        }

        FrameReady?.Invoke(this, latest);
    }

    private static void EnsureOk(dvpStatus status, string message)
    {
        if (status != dvpStatus.DVP_STATUS_OK)
        {
            throw new InvalidOperationException($"{message} Status={status}");
        }
    }

    public void Dispose()
    {
        StopPreview();
    }
}

