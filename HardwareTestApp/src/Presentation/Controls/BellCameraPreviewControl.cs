using System.Collections.Concurrent;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Presentation.Controls;

/// <summary>
/// Control hiển thị 2 camera cho thiết bị Bell (Chuông Đèn).
/// Camera 1 (trên): ROI2 (Blue+Red), ROI3 (Green+Orange)
/// Camera 2 (dưới): ROI1 (Red)
/// </summary>
public partial class BellCameraPreviewControl : UserControl
{
    private readonly IBellDualCameraService _dualCamera;
    private readonly IRoiSettingsService _roiSettingsService;
    private readonly ILedColorThresholdProvider _thresholdProvider;
    
    private readonly ConcurrentQueue<Bitmap> _camera1FrameBuffer = new();
    private readonly ConcurrentQueue<Bitmap> _camera2FrameBuffer = new();
    
    private Bitmap? _previousCamera1Frame;
    private Bitmap? _previousCamera2Frame;
    
    private PictureBox _pictureBox1 = null!;  // Camera 1 (top)
    private PictureBox _pictureBox2 = null!;  // Camera 2 (bottom)
    private Panel _separatorPanel = null!;     // Separator line
    
    private Size _camera1FrameSize;
    private Size _camera2FrameSize;
    
    // Camera 1 ROIs (top)
    private Rectangle _roi2SourceRect;  // Blue + Red
    private Rectangle _roi3SourceRect;  // Green + Orange
    private Color _roi2Color = Color.Red;
    private Color _roi3Color = Color.Red;
    
    // Camera 2 ROIs (bottom)
    private Rectangle _roi1SourceRect;  // Red
    private Color _roi1Color = Color.Red;
    private bool _roi1PassedByTest;
    
    private bool _roi2Customized;
    private bool _roi3Customized;
    private bool _roi1Customized;
    
    private bool _camera1RoiLoaded;
    private bool _camera2RoiLoaded;
    
    // LED color threshold profile for Bell device
    private LedColorThresholdProfile? _bellThresholdProfile;
    
    // Drag & Drop state for Camera 1
    private int _draggedCamera1RoiIndex = -1;  // 0=ROI2, 1=ROI3
    private Point _dragOffsetCamera1;
    private bool _isDraggingCamera1;
    
    // Resize state for Camera 1
    private int _resizingCamera1RoiIndex = -1;
    private Point _resizeStartPoint;
    private Rectangle _resizeStartRect;
    private ResizeHandle _activeResizeHandle = ResizeHandle.None;
    
    // Drag & Drop state for Camera 2
    private bool _isDraggingCamera2;
    private Point _dragOffsetCamera2;
    
    // Resize state for Camera 2
    private bool _isResizingCamera2;
    private Point _resizeStartPointCamera2;
    private Rectangle _resizeStartRectCamera2;
    private ResizeHandle _activeResizeHandleCamera2 = ResizeHandle.None;
    
    private enum ResizeHandle
    {
        None,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
        Left,
        Right,
        Top,
        Bottom
    }

    public BellCameraPreviewControl(
        IBellDualCameraService dualCamera,
        IRoiSettingsService roiSettingsService,
        ILedColorThresholdProvider thresholdProvider)
    {
        _dualCamera = dualCamera ?? throw new ArgumentNullException(nameof(dualCamera));
        _roiSettingsService = roiSettingsService ?? throw new ArgumentNullException(nameof(roiSettingsService));
        _thresholdProvider = thresholdProvider ?? throw new ArgumentNullException(nameof(thresholdProvider));
        
        InitializeComponent();
        ApplyBellRoiLayout();
        LoadBellThresholdProfile();
    }

    private void LoadBellThresholdProfile()
    {
        try
        {
            _bellThresholdProfile = _thresholdProvider.GetProfile("bell");
            
            // Keep ROI1 red strict. ROI2/ROI3 are temporarily relaxed while they are ignored by production test.
            RelaxGreenAndOrangeThresholds();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load Bell threshold profile: {ex.Message}");
            // Will use default profile if loading fails
        }
    }

    private void RelaxGreenAndOrangeThresholds()
    {
        if (_bellThresholdProfile == null)
        {
            return;
        }

        // Relax Green threshold: lower minimum green value and ratio requirements
        _bellThresholdProfile.Green.GreenMin = 120;  // Was 170, now 120
        _bellThresholdProfile.Green.RedMax = 200;    // Was 160, now 200
        _bellThresholdProfile.Green.BlueMax = 200;   // Was 160, now 200
        _bellThresholdProfile.Green.GreenToRedMin = 1.0;   // Was 1.25, now 1.0
        _bellThresholdProfile.Green.GreenToBlueMin = 1.0;  // Was 1.25, now 1.0

        // Relax Orange threshold: lower minimum values
        _bellThresholdProfile.Orange.RedMin = 150;    // Was 200, now 150
        _bellThresholdProfile.Orange.GreenMin = 80;   // Was 100, now 80
        _bellThresholdProfile.Orange.GreenMax = 200;  // Was 180, now 200
        _bellThresholdProfile.Orange.BlueMax = 120;   // Was 100, now 120
        _bellThresholdProfile.Orange.RedToGreenMin = 1.1;  // Was 1.3, now 1.1
        _bellThresholdProfile.Orange.RedToBlueMin = 1.5;   // Was 2.0, now 1.5
        _bellThresholdProfile.Orange.GreenToBlueMin = 1.0; // Was 1.2, now 1.0
    }

    private void InitializeComponent()
    {
        SuspendLayout();

        // PictureBox 1 - Top half (Camera 1)
        _pictureBox1 = new PictureBox
        {
            Name = "pictureBox1",
            Dock = DockStyle.Top,
            SizeMode = PictureBoxSizeMode.StretchImage,
            TabStop = false,
        };
        _pictureBox1.Paint += PictureBox1_Paint;
        _pictureBox1.MouseDown += PictureBox1_MouseDown;
        _pictureBox1.MouseMove += PictureBox1_MouseMove;
        _pictureBox1.MouseUp += PictureBox1_MouseUp;

        // Separator panel (visual divider)
        _separatorPanel = new Panel
        {
            Name = "separatorPanel",
            Dock = DockStyle.Top,
            Height = 2,
            BackColor = Color.Yellow,
        };

        // PictureBox 2 - Bottom half (Camera 2)
        _pictureBox2 = new PictureBox
        {
            Name = "pictureBox2",
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.StretchImage,
            TabStop = false,
        };
        _pictureBox2.Paint += PictureBox2_Paint;
        _pictureBox2.MouseDown += PictureBox2_MouseDown;
        _pictureBox2.MouseMove += PictureBox2_MouseMove;
        _pictureBox2.MouseUp += PictureBox2_MouseUp;

        // Add controls (order matters for docking)
        Controls.Add(_pictureBox2);      // Fill remaining space
        Controls.Add(_separatorPanel);   // Separator line
        Controls.Add(_pictureBox1);      // Top half

        Name = "BellCameraPreviewControl";
        
        // Set initial height for pictureBox1 (will be adjusted on resize)
        Resize += OnResize;

        ResumeLayout(false);
    }

    private void OnResize(object? sender, EventArgs e)
    {
        // Split 50/50 between two cameras
        var halfHeight = (Height - _separatorPanel.Height) / 2;
        _pictureBox1.Height = halfHeight;
    }

    private void ApplyBellRoiLayout()
    {
        // Set default ROI positions first
        // These will be updated when first frame arrives with correct frame size
        SetDefaultRoiPositions();
    }

    private void SetDefaultRoiPositions()
    {
        // Default ROI positions (absolute pixels for 1280x720 resolution)
        // These will be replaced by config values when frames arrive
        _roi1SourceRect = new Rectangle(448, 468, 74, 55);   // Camera 2 - Red LED (center-bottom)
        _roi2SourceRect = new Rectangle(320, 360, 100, 80);  // Camera 1 - Blue+Red (left)
        _roi3SourceRect = new Rectangle(860, 360, 100, 80);  // Camera 1 - Green+Orange (right)
    }

    private void LoadRoiFromConfig(Size frameSize)
    {
        if (frameSize.Width <= 0 || frameSize.Height <= 0)
        {
            return;
        }

        try
        {
            var layout = _roiSettingsService.GetLayout("bell", frameSize);
            
            if (layout.IsMultiRoi && layout.MultiRois.Count >= 3)
            {
                // ROI order in config: [0]=ROI1-RED (Camera2), [1]=ROI2-BLUE-RED (Camera1), [2]=ROI3-GREEN-ORANGE (Camera1)
                _roi1SourceRect = layout.MultiRois[0];  // Camera 2 (bottom)
                _roi2SourceRect = layout.MultiRois[1];  // Camera 1 (top)
                _roi3SourceRect = layout.MultiRois[2];  // Camera 1 (top)
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load ROI from config: {ex.Message}");
            // Keep default positions if loading fails
        }
    }

    public void SetRoi2(Rectangle sourceRect)
    {
        ValidateRoi(sourceRect, "ROI2");
        _roi2SourceRect = sourceRect;
        _roi2Customized = true;
        _pictureBox1.Invalidate();
    }

    public void SetRoi3(Rectangle sourceRect)
    {
        ValidateRoi(sourceRect, "ROI3");
        _roi3SourceRect = sourceRect;
        _roi3Customized = true;
        _pictureBox1.Invalidate();
    }

    public void SetRoi1(Rectangle sourceRect)
    {
        ValidateRoi(sourceRect, "ROI1");
        _roi1SourceRect = sourceRect;
        _roi1Customized = true;
        _pictureBox2.Invalidate();
    }

    public void SetRoi2Detected(bool detected)
    {
        _roi2Color = detected ? Color.Lime : Color.Red;
        _pictureBox1.Invalidate();
    }

    public void SetRoi3Detected(bool detected)
    {
        _roi3Color = detected ? Color.Lime : Color.Red;
        _pictureBox1.Invalidate();
    }

    public void SetRoi1Detected(bool detected)
    {
        _roi1PassedByTest = detected;
        _roi1Color = detected ? Color.Lime : Color.Red;
        _pictureBox2.Invalidate();
    }

    public Rectangle GetRoi2SourceRect() => _roi2SourceRect;
    public Rectangle GetRoi3SourceRect() => _roi3SourceRect;
    public Rectangle GetRoi1SourceRect() => _roi1SourceRect;

    public void StartPreview()
    {
        _dualCamera.Camera1FrameReady += OnCamera1FrameReady;
        _dualCamera.Camera2FrameReady += OnCamera2FrameReady;
        _dualCamera.StartPreview();
    }

    public void StopPreview()
    {
        _dualCamera.Camera1FrameReady -= OnCamera1FrameReady;
        _dualCamera.Camera2FrameReady -= OnCamera2FrameReady;
        _dualCamera.StopPreview();
    }

    private void OnCamera1FrameReady(object? sender, BitmapFrameReadyEventArgs e)
    {
        _camera1FrameBuffer.Enqueue((Bitmap)e.Frame.Clone());
        while (_camera1FrameBuffer.Count > 3 && _camera1FrameBuffer.TryDequeue(out var overflowFrame))
        {
            overflowFrame.Dispose();
        }

        if (_pictureBox1.InvokeRequired)
        {
            _pictureBox1.BeginInvoke(DrainCamera1FrameBuffer);
        }
        else
        {
            DrainCamera1FrameBuffer();
        }
    }

    private void OnCamera2FrameReady(object? sender, BitmapFrameReadyEventArgs e)
    {
        _camera2FrameBuffer.Enqueue((Bitmap)e.Frame.Clone());
        while (_camera2FrameBuffer.Count > 3 && _camera2FrameBuffer.TryDequeue(out var overflowFrame))
        {
            overflowFrame.Dispose();
        }

        if (_pictureBox2.InvokeRequired)
        {
            _pictureBox2.BeginInvoke(DrainCamera2FrameBuffer);
        }
        else
        {
            DrainCamera2FrameBuffer();
        }
    }

    private void DrainCamera1FrameBuffer()
    {
        Bitmap? latestFrame = null;
        while (_camera1FrameBuffer.TryDequeue(out var frame))
        {
            latestFrame?.Dispose();
            latestFrame = frame;
        }

        if (latestFrame is not null)
        {
            UpdateCamera1Frame(latestFrame);
        }
    }

    private void DrainCamera2FrameBuffer()
    {
        Bitmap? latestFrame = null;
        while (_camera2FrameBuffer.TryDequeue(out var frame))
        {
            latestFrame?.Dispose();
            latestFrame = frame;
        }

        if (latestFrame is not null)
        {
            UpdateCamera2Frame(latestFrame);
        }
    }

    private void UpdateCamera1Frame(Bitmap newFrame)
    {
        _camera1FrameSize = newFrame.Size;

        // Load ROI from config on first frame
        if (!_camera1RoiLoaded)
        {
            LoadRoiFromConfig(_camera1FrameSize);
            _camera1RoiLoaded = true;
        }

        // Auto-detect LED colors in ROI2 and ROI3
        var roi2Detected = IsMultiColorDetectedInRoi(newFrame, _roi2SourceRect, ExpectedLedColor.Blue, ExpectedLedColor.Red);
        var roi3Detected = IsMultiColorDetectedInRoi(newFrame, _roi3SourceRect, ExpectedLedColor.Green, ExpectedLedColor.Orange);
        
        _roi2Color = roi2Detected ? Color.Lime : Color.Red;
        _roi3Color = roi3Detected ? Color.Lime : Color.Red;

        // Debug: ALWAYS log to compare with ROI1
        LogRoi2DebugInfo(newFrame, roi2Detected);
        
        if (!roi3Detected)
        {
            LogRoi3DebugInfo(newFrame);
        }

        _pictureBox1.Image = newFrame;
        _pictureBox1.Invalidate();

        _previousCamera1Frame?.Dispose();
        _previousCamera1Frame = newFrame;
    }

    private void LogRoi3DebugInfo(Bitmap frame)
    {
        try
        {
            var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), _roi3SourceRect);
            if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
            {
                System.Diagnostics.Debug.WriteLine($"[ROI3] Invalid ROI bounds: {_roi3SourceRect}");
                return;
            }

            // Sample center pixel
            var centerX = boundedRoi.X + boundedRoi.Width / 2;
            var centerY = boundedRoi.Y + boundedRoi.Height / 2;
            var centerPixel = frame.GetPixel(centerX, centerY);

            var hue = centerPixel.GetHue();
            var saturation = centerPixel.GetSaturation();
            var value = Math.Max(centerPixel.R, Math.Max(centerPixel.G, centerPixel.B)) / 255.0;
            var isGreen = IsBellHsvColor(centerPixel, ExpectedLedColor.Green);
            var isOrange = IsBellHsvColor(centerPixel, ExpectedLedColor.Orange);

            System.Diagnostics.Debug.WriteLine(
                $"[ROI3] Center({centerX},{centerY}) RGB=({centerPixel.R},{centerPixel.G},{centerPixel.B}) " +
                $"HSV=({hue:0.#},{saturation:0.##},{value:0.##}) Green={isGreen} Orange={isOrange}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ROI3] Debug logging failed: {ex.Message}");
        }
    }

    private void UpdateCamera2Frame(Bitmap newFrame)
    {
        _camera2FrameSize = newFrame.Size;

        // Load ROI from config on first frame
        if (!_camera2RoiLoaded)
        {
            LoadRoiFromConfig(_camera2FrameSize);
            _camera2RoiLoaded = true;
        }

        // ROI1 is validated by the production LED test using baseline brightness.
        // Do not auto-pass it from static red lens color in live preview.
        _roi1Color = _roi1PassedByTest ? Color.Lime : Color.Red;
        LogRoi1DebugInfo(newFrame, detected: false);

        _pictureBox2.Image = newFrame;
        _pictureBox2.Invalidate();

        _previousCamera2Frame?.Dispose();
        _previousCamera2Frame = newFrame;
    }

    private void LogRoi1DebugInfo(Bitmap frame, bool detected)
    {
        try
        {
            var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), _roi1SourceRect);
            if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
            {
                System.Diagnostics.Debug.WriteLine($"[ROI1] Invalid ROI bounds: {_roi1SourceRect}");
                return;
            }

            // Sample center pixel
            var centerX = boundedRoi.X + boundedRoi.Width / 2;
            var centerY = boundedRoi.Y + boundedRoi.Height / 2;
            var centerPixel = frame.GetPixel(centerX, centerY);

            var hue = centerPixel.GetHue();
            var saturation = centerPixel.GetSaturation();
            var value = Math.Max(centerPixel.R, Math.Max(centerPixel.G, centerPixel.B)) / 255.0;
            var isRed = IsBellHsvColor(centerPixel, ExpectedLedColor.Red);

            // Sample 4 corner pixels to see variation
            var topLeft = frame.GetPixel(boundedRoi.Left, boundedRoi.Top);
            var topRight = frame.GetPixel(Math.Min(frame.Width - 1, boundedRoi.Right - 1), boundedRoi.Top);
            var bottomLeft = frame.GetPixel(boundedRoi.Left, Math.Min(frame.Height - 1, boundedRoi.Bottom - 1));
            var bottomRight = frame.GetPixel(Math.Min(frame.Width - 1, boundedRoi.Right - 1), Math.Min(frame.Height - 1, boundedRoi.Bottom - 1));

            System.Diagnostics.Debug.WriteLine(
                $"[ROI1] DETECTED={detected} Center({centerX},{centerY}) RGB=({centerPixel.R},{centerPixel.G},{centerPixel.B}) " +
                $"HSV=({hue:0.#},{saturation:0.##},{value:0.##}) Red={isRed}");
            System.Diagnostics.Debug.WriteLine(
                $"[ROI1] TL=({topLeft.R},{topLeft.G},{topLeft.B}) TR=({topRight.R},{topRight.G},{topRight.B}) " +
                $"BL=({bottomLeft.R},{bottomLeft.G},{bottomLeft.B}) BR=({bottomRight.R},{bottomRight.G},{bottomRight.B})");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ROI1] Debug logging failed: {ex.Message}");
        }
    }

    private void LogRoi2DebugInfo(Bitmap frame, bool detected)
    {
        try
        {
            var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), _roi2SourceRect);
            if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
            {
                System.Diagnostics.Debug.WriteLine($"[ROI2] Invalid ROI bounds: {_roi2SourceRect}");
                return;
            }

            // Sample center pixel
            var centerX = boundedRoi.X + boundedRoi.Width / 2;
            var centerY = boundedRoi.Y + boundedRoi.Height / 2;
            var centerPixel = frame.GetPixel(centerX, centerY);

            var hue = centerPixel.GetHue();
            var saturation = centerPixel.GetSaturation();
            var value = Math.Max(centerPixel.R, Math.Max(centerPixel.G, centerPixel.B)) / 255.0;
            var isBlue = IsBellHsvColor(centerPixel, ExpectedLedColor.Blue);
            var isRed = IsBellHsvColor(centerPixel, ExpectedLedColor.Red);

            System.Diagnostics.Debug.WriteLine(
                $"[ROI2] DETECTED={detected} Center({centerX},{centerY}) RGB=({centerPixel.R},{centerPixel.G},{centerPixel.B}) " +
                $"HSV=({hue:0.#},{saturation:0.##},{value:0.##}) Blue={isBlue} Red={isRed}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ROI2] Debug logging failed: {ex.Message}");
        }
    }

    private void PictureBox1_Paint(object? sender, PaintEventArgs e)
    {
        if (_camera1FrameSize.Width <= 0 || _camera1FrameSize.Height <= 0)
        {
            return;
        }

        var scaleX = _pictureBox1.ClientSize.Width / (float)_camera1FrameSize.Width;
        var scaleY = _pictureBox1.ClientSize.Height / (float)_camera1FrameSize.Height;

        var roi2OnView = ScaleRoi(_roi2SourceRect, scaleX, scaleY);
        var roi3OnView = ScaleRoi(_roi3SourceRect, scaleX, scaleY);

        DrawRoiWithHandles(e.Graphics, roi2OnView, _roi2Color, "ROI2-BLUE+RED");
        DrawRoiWithHandles(e.Graphics, roi3OnView, _roi3Color, "ROI3-GREEN+ORANGE");
    }

    private void PictureBox2_Paint(object? sender, PaintEventArgs e)
    {
        if (_camera2FrameSize.Width <= 0 || _camera2FrameSize.Height <= 0)
        {
            return;
        }

        var scaleX = _pictureBox2.ClientSize.Width / (float)_camera2FrameSize.Width;
        var scaleY = _pictureBox2.ClientSize.Height / (float)_camera2FrameSize.Height;

        var roi1OnView = ScaleRoi(_roi1SourceRect, scaleX, scaleY);

        DrawRoiWithHandles(e.Graphics, roi1OnView, _roi1Color, "ROI1-RED");
    }

    private void PictureBox2_MouseDown(object? sender, MouseEventArgs e)
    {
        if (_camera2FrameSize.Width <= 0 || _camera2FrameSize.Height <= 0)
        {
            return;
        }

        if (!TryGetCamera2SourcePoint(e.Location, out var sourcePoint))
        {
            return;
        }

        var scaleX = _pictureBox2.ClientSize.Width / (float)_camera2FrameSize.Width;
        var scaleY = _pictureBox2.ClientSize.Height / (float)_camera2FrameSize.Height;

        // Check if clicking on resize handle
        var roi1OnView = ScaleRoi(_roi1SourceRect, scaleX, scaleY);
        var handle = GetResizeHandle(e.Location, roi1OnView);

        if (handle != ResizeHandle.None)
        {
            // Start resizing ROI1
            _isResizingCamera2 = true;
            _activeResizeHandleCamera2 = handle;
            _resizeStartPointCamera2 = sourcePoint;
            _resizeStartRectCamera2 = _roi1SourceRect;
            _pictureBox2.Capture = true;
            return;
        }

        // Check if clicking inside ROI (for dragging)
        if (_roi1SourceRect.Contains(sourcePoint))
        {
            _isDraggingCamera2 = true;
            _dragOffsetCamera2 = new Point(sourcePoint.X - _roi1SourceRect.X, sourcePoint.Y - _roi1SourceRect.Y);
            _pictureBox2.Capture = true;
            _pictureBox2.Cursor = Cursors.SizeAll;
        }
    }

    private void PictureBox2_MouseMove(object? sender, MouseEventArgs e)
    {
        if (_camera2FrameSize.Width <= 0 || _camera2FrameSize.Height <= 0)
        {
            return;
        }

        var scaleX = _pictureBox2.ClientSize.Width / (float)_camera2FrameSize.Width;
        var scaleY = _pictureBox2.ClientSize.Height / (float)_camera2FrameSize.Height;

        // Update cursor based on hover position
        if (!_isResizingCamera2 && !_isDraggingCamera2)
        {
            var roi1OnView = ScaleRoi(_roi1SourceRect, scaleX, scaleY);
            var handle = GetResizeHandle(e.Location, roi1OnView);

            if (handle != ResizeHandle.None)
            {
                _pictureBox2.Cursor = GetResizeCursor(handle);
            }
            else if (TryGetCamera2SourcePoint(e.Location, out var hoverPoint) && _roi1SourceRect.Contains(hoverPoint))
            {
                _pictureBox2.Cursor = Cursors.SizeAll;
            }
            else
            {
                _pictureBox2.Cursor = Cursors.Default;
            }
            return;
        }

        if (!TryGetCamera2SourcePoint(e.Location, out var sourcePoint))
        {
            return;
        }

        // Handle resizing
        if (_isResizingCamera2)
        {
            var deltaX = sourcePoint.X - _resizeStartPointCamera2.X;
            var deltaY = sourcePoint.Y - _resizeStartPointCamera2.Y;

            var newRect = _resizeStartRectCamera2;

            switch (_activeResizeHandleCamera2)
            {
                case ResizeHandle.TopLeft:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X + deltaX,
                        _resizeStartRectCamera2.Y + deltaY,
                        _resizeStartRectCamera2.Width - deltaX,
                        _resizeStartRectCamera2.Height - deltaY);
                    break;
                case ResizeHandle.TopRight:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X,
                        _resizeStartRectCamera2.Y + deltaY,
                        _resizeStartRectCamera2.Width + deltaX,
                        _resizeStartRectCamera2.Height - deltaY);
                    break;
                case ResizeHandle.BottomLeft:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X + deltaX,
                        _resizeStartRectCamera2.Y,
                        _resizeStartRectCamera2.Width - deltaX,
                        _resizeStartRectCamera2.Height + deltaY);
                    break;
                case ResizeHandle.BottomRight:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X,
                        _resizeStartRectCamera2.Y,
                        _resizeStartRectCamera2.Width + deltaX,
                        _resizeStartRectCamera2.Height + deltaY);
                    break;
                case ResizeHandle.Left:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X + deltaX,
                        _resizeStartRectCamera2.Y,
                        _resizeStartRectCamera2.Width - deltaX,
                        _resizeStartRectCamera2.Height);
                    break;
                case ResizeHandle.Right:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X,
                        _resizeStartRectCamera2.Y,
                        _resizeStartRectCamera2.Width + deltaX,
                        _resizeStartRectCamera2.Height);
                    break;
                case ResizeHandle.Top:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X,
                        _resizeStartRectCamera2.Y + deltaY,
                        _resizeStartRectCamera2.Width,
                        _resizeStartRectCamera2.Height - deltaY);
                    break;
                case ResizeHandle.Bottom:
                    newRect = new Rectangle(
                        _resizeStartRectCamera2.X,
                        _resizeStartRectCamera2.Y,
                        _resizeStartRectCamera2.Width,
                        _resizeStartRectCamera2.Height + deltaY);
                    break;
            }

            // Enforce minimum size
            if (newRect.Width < 20) newRect.Width = 20;
            if (newRect.Height < 20) newRect.Height = 20;

            newRect = ClampRoiToFrame(newRect, _camera2FrameSize);
            _roi1SourceRect = newRect;
            _pictureBox2.Invalidate();
            return;
        }

        // Handle dragging
        if (_isDraggingCamera2)
        {
            var next = new Rectangle(
                sourcePoint.X - _dragOffsetCamera2.X,
                sourcePoint.Y - _dragOffsetCamera2.Y,
                _roi1SourceRect.Width,
                _roi1SourceRect.Height);

            next = ClampRoiToFrame(next, _camera2FrameSize);
            _roi1SourceRect = next;
            _pictureBox2.Invalidate();
        }
    }

    private void PictureBox2_MouseUp(object? sender, MouseEventArgs e)
    {
        if (_isResizingCamera2 || _isDraggingCamera2)
        {
            // Save ROI1 position
            SaveCamera2Roi();
        }

        _isResizingCamera2 = false;
        _isDraggingCamera2 = false;
        _activeResizeHandleCamera2 = ResizeHandle.None;
        _pictureBox2.Capture = false;
        _pictureBox2.Cursor = Cursors.Default;
    }

    private bool TryGetCamera2SourcePoint(Point viewPoint, out Point sourcePoint)
    {
        sourcePoint = Point.Empty;
        if (_camera2FrameSize.Width <= 0 || _camera2FrameSize.Height <= 0 || 
            _pictureBox2.ClientSize.Width <= 0 || _pictureBox2.ClientSize.Height <= 0)
        {
            return false;
        }

        var scaleX = _camera2FrameSize.Width / (float)_pictureBox2.ClientSize.Width;
        var scaleY = _camera2FrameSize.Height / (float)_pictureBox2.ClientSize.Height;
        sourcePoint = new Point(
            (int)Math.Round(viewPoint.X * scaleX),
            (int)Math.Round(viewPoint.Y * scaleY));
        return true;
    }

    private void PictureBox1_MouseDown(object? sender, MouseEventArgs e)
    {
        if (_camera1FrameSize.Width <= 0 || _camera1FrameSize.Height <= 0)
        {
            return;
        }

        if (!TryGetCamera1SourcePoint(e.Location, out var sourcePoint))
        {
            return;
        }

        var scaleX = _pictureBox1.ClientSize.Width / (float)_camera1FrameSize.Width;
        var scaleY = _pictureBox1.ClientSize.Height / (float)_camera1FrameSize.Height;

        // Check if clicking on resize handle (corners or edges)
        var roi2OnView = ScaleRoi(_roi2SourceRect, scaleX, scaleY);
        var roi3OnView = ScaleRoi(_roi3SourceRect, scaleX, scaleY);

        var handle2 = GetResizeHandle(e.Location, roi2OnView);
        var handle3 = GetResizeHandle(e.Location, roi3OnView);

        if (handle2 != ResizeHandle.None)
        {
            // Start resizing ROI2
            _resizingCamera1RoiIndex = 0;
            _activeResizeHandle = handle2;
            _resizeStartPoint = sourcePoint;
            _resizeStartRect = _roi2SourceRect;
            _pictureBox1.Capture = true;
            return;
        }

        if (handle3 != ResizeHandle.None)
        {
            // Start resizing ROI3
            _resizingCamera1RoiIndex = 1;
            _activeResizeHandle = handle3;
            _resizeStartPoint = sourcePoint;
            _resizeStartRect = _roi3SourceRect;
            _pictureBox1.Capture = true;
            return;
        }

        // Check if clicking inside ROI (for dragging)
        if (_roi2SourceRect.Contains(sourcePoint))
        {
            _draggedCamera1RoiIndex = 0;
            _dragOffsetCamera1 = new Point(sourcePoint.X - _roi2SourceRect.X, sourcePoint.Y - _roi2SourceRect.Y);
            _isDraggingCamera1 = true;
            _pictureBox1.Capture = true;
            _pictureBox1.Cursor = Cursors.SizeAll;
            return;
        }

        if (_roi3SourceRect.Contains(sourcePoint))
        {
            _draggedCamera1RoiIndex = 1;
            _dragOffsetCamera1 = new Point(sourcePoint.X - _roi3SourceRect.X, sourcePoint.Y - _roi3SourceRect.Y);
            _isDraggingCamera1 = true;
            _pictureBox1.Capture = true;
            _pictureBox1.Cursor = Cursors.SizeAll;
            return;
        }
    }

    private void PictureBox1_MouseMove(object? sender, MouseEventArgs e)
    {
        if (_camera1FrameSize.Width <= 0 || _camera1FrameSize.Height <= 0)
        {
            return;
        }

        var scaleX = _pictureBox1.ClientSize.Width / (float)_camera1FrameSize.Width;
        var scaleY = _pictureBox1.ClientSize.Height / (float)_camera1FrameSize.Height;

        // Update cursor based on hover position
        if (_resizingCamera1RoiIndex < 0 && _draggedCamera1RoiIndex < 0)
        {
            var roi2OnView = ScaleRoi(_roi2SourceRect, scaleX, scaleY);
            var roi3OnView = ScaleRoi(_roi3SourceRect, scaleX, scaleY);

            var handle2 = GetResizeHandle(e.Location, roi2OnView);
            var handle3 = GetResizeHandle(e.Location, roi3OnView);

            if (handle2 != ResizeHandle.None || handle3 != ResizeHandle.None)
            {
                _pictureBox1.Cursor = GetResizeCursor(handle2 != ResizeHandle.None ? handle2 : handle3);
            }
            else if (TryGetCamera1SourcePoint(e.Location, out var hoverPoint) && 
                     (_roi2SourceRect.Contains(hoverPoint) || _roi3SourceRect.Contains(hoverPoint)))
            {
                _pictureBox1.Cursor = Cursors.SizeAll;
            }
            else
            {
                _pictureBox1.Cursor = Cursors.Default;
            }
            return;
        }

        if (!TryGetCamera1SourcePoint(e.Location, out var sourcePoint))
        {
            return;
        }

        // Handle resizing
        if (_resizingCamera1RoiIndex >= 0)
        {
            var deltaX = sourcePoint.X - _resizeStartPoint.X;
            var deltaY = sourcePoint.Y - _resizeStartPoint.Y;

            var newRect = _resizeStartRect;

            switch (_activeResizeHandle)
            {
                case ResizeHandle.TopLeft:
                    newRect = new Rectangle(
                        _resizeStartRect.X + deltaX,
                        _resizeStartRect.Y + deltaY,
                        _resizeStartRect.Width - deltaX,
                        _resizeStartRect.Height - deltaY);
                    break;
                case ResizeHandle.TopRight:
                    newRect = new Rectangle(
                        _resizeStartRect.X,
                        _resizeStartRect.Y + deltaY,
                        _resizeStartRect.Width + deltaX,
                        _resizeStartRect.Height - deltaY);
                    break;
                case ResizeHandle.BottomLeft:
                    newRect = new Rectangle(
                        _resizeStartRect.X + deltaX,
                        _resizeStartRect.Y,
                        _resizeStartRect.Width - deltaX,
                        _resizeStartRect.Height + deltaY);
                    break;
                case ResizeHandle.BottomRight:
                    newRect = new Rectangle(
                        _resizeStartRect.X,
                        _resizeStartRect.Y,
                        _resizeStartRect.Width + deltaX,
                        _resizeStartRect.Height + deltaY);
                    break;
                case ResizeHandle.Left:
                    newRect = new Rectangle(
                        _resizeStartRect.X + deltaX,
                        _resizeStartRect.Y,
                        _resizeStartRect.Width - deltaX,
                        _resizeStartRect.Height);
                    break;
                case ResizeHandle.Right:
                    newRect = new Rectangle(
                        _resizeStartRect.X,
                        _resizeStartRect.Y,
                        _resizeStartRect.Width + deltaX,
                        _resizeStartRect.Height);
                    break;
                case ResizeHandle.Top:
                    newRect = new Rectangle(
                        _resizeStartRect.X,
                        _resizeStartRect.Y + deltaY,
                        _resizeStartRect.Width,
                        _resizeStartRect.Height - deltaY);
                    break;
                case ResizeHandle.Bottom:
                    newRect = new Rectangle(
                        _resizeStartRect.X,
                        _resizeStartRect.Y,
                        _resizeStartRect.Width,
                        _resizeStartRect.Height + deltaY);
                    break;
            }

            // Enforce minimum size
            if (newRect.Width < 20) newRect.Width = 20;
            if (newRect.Height < 20) newRect.Height = 20;

            newRect = ClampRoiToFrame(newRect, _camera1FrameSize);

            if (_resizingCamera1RoiIndex == 0)
            {
                _roi2SourceRect = newRect;
            }
            else
            {
                _roi3SourceRect = newRect;
            }

            _pictureBox1.Invalidate();
            return;
        }

        // Handle dragging
        if (_isDraggingCamera1 && _draggedCamera1RoiIndex >= 0)
        {
            var current = _draggedCamera1RoiIndex == 0 ? _roi2SourceRect : _roi3SourceRect;
            var next = new Rectangle(
                sourcePoint.X - _dragOffsetCamera1.X,
                sourcePoint.Y - _dragOffsetCamera1.Y,
                current.Width,
                current.Height);

            next = ClampRoiToFrame(next, _camera1FrameSize);

            if (_draggedCamera1RoiIndex == 0)
            {
                _roi2SourceRect = next;
            }
            else
            {
                _roi3SourceRect = next;
            }

            _pictureBox1.Invalidate();
        }
    }

    private void PictureBox1_MouseUp(object? sender, MouseEventArgs e)
    {
        if (_resizingCamera1RoiIndex >= 0 || _draggedCamera1RoiIndex >= 0)
        {
            // Save ROI positions
            SaveCamera1Rois();
        }

        _resizingCamera1RoiIndex = -1;
        _draggedCamera1RoiIndex = -1;
        _isDraggingCamera1 = false;
        _activeResizeHandle = ResizeHandle.None;
        _pictureBox1.Capture = false;
        _pictureBox1.Cursor = Cursors.Default;
    }

    private bool TryGetCamera1SourcePoint(Point viewPoint, out Point sourcePoint)
    {
        sourcePoint = Point.Empty;
        if (_camera1FrameSize.Width <= 0 || _camera1FrameSize.Height <= 0 || 
            _pictureBox1.ClientSize.Width <= 0 || _pictureBox1.ClientSize.Height <= 0)
        {
            return false;
        }

        var scaleX = _camera1FrameSize.Width / (float)_pictureBox1.ClientSize.Width;
        var scaleY = _camera1FrameSize.Height / (float)_pictureBox1.ClientSize.Height;
        sourcePoint = new Point(
            (int)Math.Round(viewPoint.X * scaleX),
            (int)Math.Round(viewPoint.Y * scaleY));
        return true;
    }

    private ResizeHandle GetResizeHandle(Point viewPoint, Rectangle roiOnView)
    {
        const int handleSize = 8;

        // Check corners first
        if (IsPointNear(viewPoint, new Point(roiOnView.Left, roiOnView.Top), handleSize))
            return ResizeHandle.TopLeft;
        if (IsPointNear(viewPoint, new Point(roiOnView.Right, roiOnView.Top), handleSize))
            return ResizeHandle.TopRight;
        if (IsPointNear(viewPoint, new Point(roiOnView.Left, roiOnView.Bottom), handleSize))
            return ResizeHandle.BottomLeft;
        if (IsPointNear(viewPoint, new Point(roiOnView.Right, roiOnView.Bottom), handleSize))
            return ResizeHandle.BottomRight;

        // Check edges
        if (Math.Abs(viewPoint.X - roiOnView.Left) < handleSize && 
            viewPoint.Y >= roiOnView.Top && viewPoint.Y <= roiOnView.Bottom)
            return ResizeHandle.Left;
        if (Math.Abs(viewPoint.X - roiOnView.Right) < handleSize && 
            viewPoint.Y >= roiOnView.Top && viewPoint.Y <= roiOnView.Bottom)
            return ResizeHandle.Right;
        if (Math.Abs(viewPoint.Y - roiOnView.Top) < handleSize && 
            viewPoint.X >= roiOnView.Left && viewPoint.X <= roiOnView.Right)
            return ResizeHandle.Top;
        if (Math.Abs(viewPoint.Y - roiOnView.Bottom) < handleSize && 
            viewPoint.X >= roiOnView.Left && viewPoint.X <= roiOnView.Right)
            return ResizeHandle.Bottom;

        return ResizeHandle.None;
    }

    private static bool IsPointNear(Point p1, Point p2, int threshold)
    {
        return Math.Abs(p1.X - p2.X) < threshold && Math.Abs(p1.Y - p2.Y) < threshold;
    }

    private static Cursor GetResizeCursor(ResizeHandle handle)
    {
        return handle switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => Cursors.SizeNWSE,
            ResizeHandle.TopRight or ResizeHandle.BottomLeft => Cursors.SizeNESW,
            ResizeHandle.Left or ResizeHandle.Right => Cursors.SizeWE,
            ResizeHandle.Top or ResizeHandle.Bottom => Cursors.SizeNS,
            _ => Cursors.Default
        };
    }

    private void SaveCamera1Rois()
    {
        if (_camera1FrameSize.Width <= 0 || _camera1FrameSize.Height <= 0)
        {
            return;
        }

        try
        {
            // Save all 3 ROIs for Bell device
            // Order: [0]=ROI1-RED (Camera2), [1]=ROI2-BLUE-RED (Camera1), [2]=ROI3-GREEN-ORANGE (Camera1)
            var allRois = new List<Rectangle>
            {
                _roi1SourceRect,  // Keep Camera2 ROI unchanged
                _roi2SourceRect,  // Camera1 ROI2 (updated)
                _roi3SourceRect   // Camera1 ROI3 (updated)
            };

            _roiSettingsService.SaveMultiRois("bell", allRois, _camera1FrameSize);
            
            _roi2Customized = true;
            _roi3Customized = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save Camera1 ROIs: {ex.Message}");
        }
    }

    private void SaveCamera2Roi()
    {
        if (_camera2FrameSize.Width <= 0 || _camera2FrameSize.Height <= 0)
        {
            return;
        }

        try
        {
            // Save all 3 ROIs for Bell device
            // Order: [0]=ROI1-RED (Camera2), [1]=ROI2-BLUE-RED (Camera1), [2]=ROI3-GREEN-ORANGE (Camera1)
            var allRois = new List<Rectangle>
            {
                _roi1SourceRect,  // Camera2 ROI1 (updated)
                _roi2SourceRect,  // Keep Camera1 ROI2 unchanged
                _roi3SourceRect   // Keep Camera1 ROI3 unchanged
            };

            _roiSettingsService.SaveMultiRois("bell", allRois, _camera2FrameSize);
            
            _roi1Customized = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save Camera2 ROI: {ex.Message}");
        }
    }

    private void PictureBox2_MouseClick(object? sender, MouseEventArgs e)
    {
        // Allow user to reposition ROI1 by clicking
        if (_camera2FrameSize.Width <= 0 || _camera2FrameSize.Height <= 0)
        {
            return;
        }

        var scaleX = _camera2FrameSize.Width / (float)_pictureBox2.ClientSize.Width;
        var scaleY = _camera2FrameSize.Height / (float)_pictureBox2.ClientSize.Height;

        var sourceX = (int)Math.Round(e.X * scaleX);
        var sourceY = (int)Math.Round(e.Y * scaleY);

        MoveRoi1ToSourceCenter(sourceX, sourceY);
    }

    private void MoveRoi2ToSourceCenter(int centerX, int centerY)
    {
        var roiX = centerX - (_roi2SourceRect.Width / 2);
        var roiY = centerY - (_roi2SourceRect.Height / 2);
        var boundedRoi = ClampRoiToFrame(new Rectangle(roiX, roiY, _roi2SourceRect.Width, _roi2SourceRect.Height), _camera1FrameSize);

        _roi2SourceRect = boundedRoi;
        _roi2Customized = true;
        _pictureBox1.Invalidate();
    }

    private void MoveRoi1ToSourceCenter(int centerX, int centerY)
    {
        var roiX = centerX - (_roi1SourceRect.Width / 2);
        var roiY = centerY - (_roi1SourceRect.Height / 2);
        var boundedRoi = ClampRoiToFrame(new Rectangle(roiX, roiY, _roi1SourceRect.Width, _roi1SourceRect.Height), _camera2FrameSize);

        _roi1SourceRect = boundedRoi;
        _roi1Customized = true;
        _pictureBox2.Invalidate();
    }

    private bool IsExpectedLedDetectedInRoi(Bitmap frame, Rectangle roi, ExpectedLedColor expectedColor)
    {
        var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), roi);
        if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
        {
            return false;
        }

        const int sampleStep = 4;
        for (var y = boundedRoi.Top; y < boundedRoi.Bottom; y += sampleStep)
        {
            for (var x = boundedRoi.Left; x < boundedRoi.Right; x += sampleStep)
            {
                if (IsExpectedLedColor(frame.GetPixel(x, y), expectedColor))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsExpectedLedColor(Color color, ExpectedLedColor expectedColor)
    {
        return expectedColor switch
        {
            ExpectedLedColor.Blue => IsBellHsvColor(color, ExpectedLedColor.Blue),
            ExpectedLedColor.Red => IsBellHsvColor(color, ExpectedLedColor.Red),
            ExpectedLedColor.Green => IsBellHsvColor(color, ExpectedLedColor.Green),
            ExpectedLedColor.Orange => IsBellHsvColor(color, ExpectedLedColor.Orange),
            _ => false,
        };
    }

    private static bool IsBellHsvColor(Color color, ExpectedLedColor expectedColor)
    {
        var hue = color.GetHue();
        var saturation = color.GetSaturation();
        var value = Math.Max(color.R, Math.Max(color.G, color.B)) / 255.0;

        if (saturation < 0.40 || value < 0.60)
        {
            return false;
        }

        return expectedColor switch
        {
            ExpectedLedColor.Red => IsHueInRange(hue, 350, 360) || IsHueInRange(hue, 0, 18),
            ExpectedLedColor.Green => IsHueInRange(hue, 95, 160),
            ExpectedLedColor.Blue => IsHueInRange(hue, 185, 230),
            ExpectedLedColor.Orange => IsHueInRange(hue, 20, 38),
            _ => false,
        };
    }

    private static bool IsHueInRange(float hue, float min, float max)
    {
        return hue >= min && hue <= max;
    }

    private bool IsMultiColorDetectedInRoi(Bitmap frame, Rectangle roi, ExpectedLedColor color1, ExpectedLedColor? color2 = null)
    {
        var boundedRoi = Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size), roi);
        if (boundedRoi.Width <= 0 || boundedRoi.Height <= 0)
        {
            return false;
        }

        const int sampleStep = 4;

        if (color2 is null)
        {
            for (var y = boundedRoi.Top; y < boundedRoi.Bottom; y += sampleStep)
            {
                for (var x = boundedRoi.Left; x < boundedRoi.Right; x += sampleStep)
                {
                    if (IsExpectedLedColor(frame.GetPixel(x, y), color1))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // Check for either color1 OR color2
        for (var y = boundedRoi.Top; y < boundedRoi.Bottom; y += sampleStep)
        {
            for (var x = boundedRoi.Left; x < boundedRoi.Right; x += sampleStep)
            {
                var pixel = frame.GetPixel(x, y);
                if (IsExpectedLedColor(pixel, color1) || IsExpectedLedColor(pixel, color2.Value))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static Rectangle ScaleRoi(Rectangle roi, float scaleX, float scaleY)
    {
        return new Rectangle(
            (int)Math.Round(roi.X * scaleX),
            (int)Math.Round(roi.Y * scaleY),
            Math.Max(1, (int)Math.Round(roi.Width * scaleX)),
            Math.Max(1, (int)Math.Round(roi.Height * scaleY)));
    }

    private static void DrawRoi(Graphics graphics, Rectangle roiOnView, Color color, string label)
    {
        using var roiPen = new Pen(color, 2);
        using var roiBrush = new SolidBrush(color);
        graphics.DrawRectangle(roiPen, roiOnView);
        var labelSize = graphics.MeasureString(label, SystemFonts.DefaultFont);
        var labelX = Math.Max(0, roiOnView.X - (int)Math.Ceiling(labelSize.Width) - 4);
        var labelY = Math.Max(0, roiOnView.Y + (roiOnView.Height - (int)Math.Ceiling(labelSize.Height)) / 2);
        graphics.DrawString(label, SystemFonts.DefaultFont, roiBrush, labelX, labelY);
    }

    private static void DrawRoiWithHandles(Graphics graphics, Rectangle roiOnView, Color color, string label)
    {
        // Draw ROI rectangle
        using var roiPen = new Pen(color, 2);
        using var roiBrush = new SolidBrush(color);
        graphics.DrawRectangle(roiPen, roiOnView);

        // Draw label
        var labelSize = graphics.MeasureString(label, SystemFonts.DefaultFont);
        var labelX = Math.Max(0, roiOnView.X - (int)Math.Ceiling(labelSize.Width) - 4);
        var labelY = Math.Max(0, roiOnView.Y + (roiOnView.Height - (int)Math.Ceiling(labelSize.Height)) / 2);
        graphics.DrawString(label, SystemFonts.DefaultFont, roiBrush, labelX, labelY);

        // Draw resize handles (small squares at corners and edges)
        const int handleSize = 6;
        using var handleBrush = new SolidBrush(Color.White);
        using var handlePen = new Pen(color, 1);

        // Corners
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Left, roiOnView.Top, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Right, roiOnView.Top, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Left, roiOnView.Bottom, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Right, roiOnView.Bottom, handleSize);

        // Edges (middle points)
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Left, roiOnView.Top + roiOnView.Height / 2, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Right, roiOnView.Top + roiOnView.Height / 2, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Left + roiOnView.Width / 2, roiOnView.Top, handleSize);
        DrawHandle(graphics, handleBrush, handlePen, roiOnView.Left + roiOnView.Width / 2, roiOnView.Bottom, handleSize);
    }

    private static void DrawHandle(Graphics graphics, Brush brush, Pen pen, int x, int y, int size)
    {
        var halfSize = size / 2;
        var rect = new Rectangle(x - halfSize, y - halfSize, size, size);
        graphics.FillRectangle(brush, rect);
        graphics.DrawRectangle(pen, rect);
    }

    private static Rectangle ClampRoiToFrame(Rectangle roi, Size frameSize)
    {
        var maxX = Math.Max(0, frameSize.Width - roi.Width);
        var maxY = Math.Max(0, frameSize.Height - roi.Height);

        var clampedX = Math.Clamp(roi.X, 0, maxX);
        var clampedY = Math.Clamp(roi.Y, 0, maxY);

        return new Rectangle(clampedX, clampedY, roi.Width, roi.Height);
    }

    private static void ValidateRoi(Rectangle roi, string name)
    {
        if (roi.Width <= 0 || roi.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(roi), $"{name} must have positive size.");
        }
    }

    private enum ExpectedLedColor
    {
        Blue,
        Red,
        Green,
        Orange,
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        try
        {
            StopPreview();
        }
        catch (Exception ex)
        {
            // Log but don't throw during disposal
            System.Diagnostics.Debug.WriteLine($"Error stopping preview during disposal: {ex.Message}");
        }

        while (_camera1FrameBuffer.TryDequeue(out var frame))
        {
            frame.Dispose();
        }

        while (_camera2FrameBuffer.TryDequeue(out var frame))
        {
            frame.Dispose();
        }

        _previousCamera1Frame?.Dispose();
        _previousCamera1Frame = null;

        _previousCamera2Frame?.Dispose();
        _previousCamera2Frame = null;

        base.OnHandleDestroyed(e);
    }
}
