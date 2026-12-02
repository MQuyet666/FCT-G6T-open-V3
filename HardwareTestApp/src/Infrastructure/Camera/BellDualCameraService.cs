using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Infrastructure.Camera;

/// <summary>
/// Service quản lý 2 camera đồng thời cho thiết bị Bell (Chuông Đèn).
/// Camera1 (trên): ROI2 (Blue+Red), ROI3 (Green+Orange)
/// Camera2 (dưới): ROI1 (Red)
/// </summary>
public sealed class BellDualCameraService : IBellDualCameraService, IDisposable
{
    private readonly ICameraPreviewAppService _camera1;
    private readonly ICameraPreviewAppService _camera2;
    private readonly ILogger<BellDualCameraService> _logger;
    private bool _disposed;

    public BellDualCameraService(
        ICameraPreviewAppService camera1,
        ICameraPreviewAppService camera2,
        ILogger<BellDualCameraService> logger)
    {
        _camera1 = camera1 ?? throw new ArgumentNullException(nameof(camera1));
        _camera2 = camera2 ?? throw new ArgumentNullException(nameof(camera2));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        // Subscribe to frame events
        _camera1.FrameReady += OnCamera1FrameReady;
        _camera2.FrameReady += OnCamera2FrameReady;

        _logger.LogInformation("BellDualCameraService initialized with 2 cameras.");
    }

    public event EventHandler<BitmapFrameReadyEventArgs>? Camera1FrameReady;
    public event EventHandler<BitmapFrameReadyEventArgs>? Camera2FrameReady;

    public event EventHandler<FrameReadyEventArgs> Camera1RawFrameReady
    {
        add => _camera1.RawFrameReady += value;
        remove => _camera1.RawFrameReady -= value;
    }

    public event EventHandler<FrameReadyEventArgs> Camera2RawFrameReady
    {
        add => _camera2.RawFrameReady += value;
        remove => _camera2.RawFrameReady -= value;
    }

    public bool IsCamera1Running => _camera1.IsRunning;
    public bool IsCamera2Running => _camera2.IsRunning;

    public void StartPreview()
    {
        ThrowIfDisposed();

        _logger.LogInformation("Starting preview for both Bell cameras...");

        try
        {
            _camera1.StartPreview();
            _logger.LogInformation("Camera 1 (top) started successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Camera 1 (top).");
            throw;
        }

        try
        {
            _camera2.StartPreview();
            _logger.LogInformation("Camera 2 (bottom) started successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Camera 2 (bottom). Stopping Camera 1...");
            
            // Rollback: stop camera 1 if camera 2 fails
            try
            {
                _camera1.StopPreview();
            }
            catch (Exception rollbackEx)
            {
                _logger.LogError(rollbackEx, "Failed to stop Camera 1 during rollback.");
            }

            throw;
        }

        _logger.LogInformation("Both Bell cameras started successfully.");
    }

    public void StopPreview()
    {
        if (_disposed)
        {
            // Already disposed, just return without throwing
            return;
        }

        _logger.LogInformation("Stopping preview for both Bell cameras...");

        Exception? camera1Exception = null;
        Exception? camera2Exception = null;

        // Try to stop both cameras even if one fails
        try
        {
            _camera1.StopPreview();
            _logger.LogInformation("Camera 1 (top) stopped successfully.");
        }
        catch (Exception ex)
        {
            camera1Exception = ex;
            _logger.LogError(ex, "Failed to stop Camera 1 (top).");
        }

        try
        {
            _camera2.StopPreview();
            _logger.LogInformation("Camera 2 (bottom) stopped successfully.");
        }
        catch (Exception ex)
        {
            camera2Exception = ex;
            _logger.LogError(ex, "Failed to stop Camera 2 (bottom).");
        }

        // Throw aggregate exception if any camera failed to stop
        if (camera1Exception is not null || camera2Exception is not null)
        {
            var exceptions = new List<Exception>();
            if (camera1Exception is not null) exceptions.Add(camera1Exception);
            if (camera2Exception is not null) exceptions.Add(camera2Exception);
            throw new AggregateException("Failed to stop one or more Bell cameras.", exceptions);
        }

        _logger.LogInformation("Both Bell cameras stopped successfully.");
    }

    public Task<Bitmap> CaptureCamera1FrameAsync()
    {
        ThrowIfDisposed();
        return _camera1.CaptureFrameAsync();
    }

    public Task<Bitmap> CaptureCamera2FrameAsync()
    {
        ThrowIfDisposed();
        return _camera2.CaptureFrameAsync();
    }

    private void OnCamera1FrameReady(object? sender, BitmapFrameReadyEventArgs e)
    {
        if (_disposed) return;

        try
        {
            Camera1FrameReady?.Invoke(this, e);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in Camera1FrameReady event handler.");
        }
    }

    private void OnCamera2FrameReady(object? sender, BitmapFrameReadyEventArgs e)
    {
        if (_disposed) return;

        try
        {
            Camera2FrameReady?.Invoke(this, e);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in Camera2FrameReady event handler.");
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(BellDualCameraService));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        _logger.LogInformation("Disposing BellDualCameraService...");

        // Unsubscribe from events
        _camera1.FrameReady -= OnCamera1FrameReady;
        _camera2.FrameReady -= OnCamera2FrameReady;

        // Stop cameras if running
        try
        {
            if (_camera1.IsRunning)
            {
                _camera1.StopPreview();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping Camera 1 during disposal.");
        }

        try
        {
            if (_camera2.IsRunning)
            {
                _camera2.StopPreview();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping Camera 2 during disposal.");
        }

        // Dispose camera services if they implement IDisposable
        if (_camera1 is IDisposable disposable1)
        {
            try
            {
                disposable1.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error disposing Camera 1.");
            }
        }

        if (_camera2 is IDisposable disposable2)
        {
            try
            {
                disposable2.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error disposing Camera 2.");
            }
        }

        _disposed = true;
        _logger.LogInformation("BellDualCameraService disposed successfully.");
    }
}
