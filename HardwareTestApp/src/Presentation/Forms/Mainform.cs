using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Exceptions;
using FCT.G6T.Domain.Models;
using FCT.G6T.Presentation.Controls;

namespace FCT.G6T.Presentation.Forms
{
    public partial class Mainform : Form
    {
        private readonly ICameraPreviewAppService _cameraPreviewService;
        private readonly IBellDualCameraService _bellDualCameraService;
        private readonly IComPortProvider _comPortProvider;
        private readonly ISmokeDeviceTestService _smokeDeviceTestService;
        private readonly IHeatDeviceTestService _heatDeviceTestService;
        private readonly IButtonDeviceTestService _buttonDeviceTestService;
        private readonly IBellDeviceTestService _bellDeviceTestService;
        private readonly ITestCaseProvider _testCaseProvider;
        private readonly IHardwareTraceService _hardwareTraceService;
        private readonly IQrCodeScanService _qrCodeScanService;
        private readonly IDeviceTestLogWriter _deviceTestLogWriter;
        private readonly IFirmwareProgrammingService _firmwareProgrammingService;
        private readonly IFlashComPortService _flashComPortService;
        private readonly IRoiSettingsService _roiSettingsService;
        private readonly ILedDetectionService _ledDetectionService;
        private readonly IRfpFlashAutomationService _rfpFlashService; // 🆕 RFP Flash Automation
        private CameraPreviewControl? _cameraPreview;
        private BellCameraPreviewControl? _bellCameraPreview;
        private readonly Dictionary<string, Label> _testStatusLabels = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> _testStatusLeds = new(StringComparer.OrdinalIgnoreCase);
        private string _currentDeviceType = "heat";
        private bool _isRunningTest;
        private bool _isFlashing;
        private bool _powerAckPassed;
        private TestFlowStatus? _testFlowStatus;
        private CancellationTokenSource? _testCts;
        private readonly System.Windows.Forms.Timer _comPortRefreshTimer = new();
        private bool _isButtonBell2On = false; // 🆕 Toggle state cho Button2
        private bool _isRfpFlashEnabled = false; // 🆕 Toggle state cho RFP Flash Automation

        private const int WmDeviceChange = 0x0219;
        private const int DbtDeviceArrival = 0x8000;
        private const int DbtDeviceRemoveComplete = 0x8004;

        private enum TestFlowStatus
        {
            Running,
            Pass,
            Fail,
        }

        public Mainform()
        {
            InitializeComponent();

            _cameraPreviewService = null!;
            _bellDualCameraService = null!;
            _comPortProvider = null!;
            _smokeDeviceTestService = null!;
            _heatDeviceTestService = null!;
            _buttonDeviceTestService = null!;
            _bellDeviceTestService = null!;
            _testCaseProvider = null!;
            _hardwareTraceService = null!;
            _qrCodeScanService = null!;
            _deviceTestLogWriter = null!;
            _firmwareProgrammingService = null!;
            _flashComPortService = null!;
            _roiSettingsService = null!;
            _ledDetectionService = null!;
            _rfpFlashService = null!; // 🆕 RFP Flash Automation
            _cameraPreview = null!;
            _bellCameraPreview = null!;
        }

        public Mainform(
            ICameraPreviewAppService cameraPreviewService,
            IBellDualCameraService bellDualCameraService,
            IComPortProvider comPortProvider,
            ISmokeDeviceTestService smokeDeviceTestService,
            IHeatDeviceTestService heatDeviceTestService,
            IButtonDeviceTestService buttonDeviceTestService,
            IBellDeviceTestService bellDeviceTestService,
            ITestCaseProvider testCaseProvider,
            IHardwareTraceService hardwareTraceService,
            IQrCodeScanService qrCodeScanService,
            IDeviceTestLogWriter deviceTestLogWriter,
            IFirmwareProgrammingService firmwareProgrammingService,
            IFlashComPortService flashComPortService,
            IRoiSettingsService roiSettingsService,
            ILedDetectionService ledDetectionService,
            IRfpFlashAutomationService rfpFlashService) // 🆕 RFP Flash Automation
        {
            InitializeComponent();

            _cameraPreviewService = cameraPreviewService;
            _bellDualCameraService = bellDualCameraService;
            _comPortProvider = comPortProvider;
            _smokeDeviceTestService = smokeDeviceTestService;
            _heatDeviceTestService = heatDeviceTestService;
            _buttonDeviceTestService = buttonDeviceTestService;
            _bellDeviceTestService = bellDeviceTestService;
            _testCaseProvider = testCaseProvider;
            _hardwareTraceService = hardwareTraceService;
            _qrCodeScanService = qrCodeScanService;
            _deviceTestLogWriter = deviceTestLogWriter;
            _firmwareProgrammingService = firmwareProgrammingService;
            _flashComPortService = flashComPortService;
            _roiSettingsService = roiSettingsService;
            _ledDetectionService = ledDetectionService;
            _rfpFlashService = rfpFlashService; // 🆕 RFP Flash Automation

            // Initialize camera controls
            InitializeCameraControls();

            KeyPreview = true;
            KeyDown += Mainform_KeyDown;

            _comPortRefreshTimer.Interval = 500;
            _comPortRefreshTimer.Tick += ComPortRefreshTimer_Tick;
            Shown += Mainform_Shown;
        }

        private void InitializeCameraControls()
        {
            // Create single camera preview control (for Smoke, Heat, Button)
            _cameraPreview = new CameraPreviewControl(_cameraPreviewService, _roiSettingsService, _ledDetectionService);
            _cameraPreview.Dock = DockStyle.Fill;
            _cameraPreview.Visible = true;
            pnlCamera.Controls.Add(_cameraPreview);

            // Create dual camera preview control (for Bell)
            _bellCameraPreview = new BellCameraPreviewControl(_bellDualCameraService, _roiSettingsService, _ledDetectionService);
            _bellCameraPreview.Dock = DockStyle.Fill;
            _bellCameraPreview.Visible = false;
            pnlCamera.Controls.Add(_bellCameraPreview);
        }

        /// <summary>
        /// DEPRECATED: Chỉ dùng cho Smoke/Heat/Button. KHÔNG dùng cho Bell.
        /// Bell có interface riêng và logic riêng biệt.
        /// </summary>
        private IDetectorDeviceTestService ActiveDeviceTestService =>
            _currentDeviceType.Equals("heat", StringComparison.OrdinalIgnoreCase)
                ? _heatDeviceTestService
                : _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase)
                    ? _buttonDeviceTestService
                    : _smokeDeviceTestService;

        /// <summary>
        /// Kiểm tra xem device hiện tại có phải Bell không.
        /// Bell có logic test riêng, không dùng chung với Smoke/Heat/Button.
        /// </summary>
        private bool IsBellDevice => _currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase);

        private void btnClear_Click(object sender, EventArgs e)
        {
            txtLog.Clear();
        }

        private void Mainform_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Space || _isRunningTest || !btnStart.Enabled)
            {
                return;
            }

            e.Handled = true;
            e.SuppressKeyPress = true;
            btnStart.PerformClick();
        }

        private QrScanMode CurrentQrScanMode => radioButton7.Checked ? QrScanMode.Use : QrScanMode.NoUse;

        private void UpdateSerialInputState()
        {
            var qrUse = CurrentQrScanMode == QrScanMode.Use;
            txtSerial.ReadOnly = true;
            txtSerial.Enabled = qrUse;
            if (!qrUse)
            {
                txtSerial.Clear();
            }
        }

        // ================= START BUTTON =================
        private async void btnStart_Click(object sender, EventArgs e)
        {



            try
            {
                if (_isRunningTest)
                {
                    return;
                }

                SyncCurrentDeviceTypeFromSelection();

                if (!_currentDeviceType.Equals("smoke", StringComparison.OrdinalIgnoreCase) &&
                    !_currentDeviceType.Equals("heat", StringComparison.OrdinalIgnoreCase) &&
                    !_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase) &&
                    !_currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog("Chi ho tro flow START cho dau bao khoi (Smoke), dau bao nhiet (Heat), chuong den (Bell) va nut bam (Button).");
                    return;
                }

                var isBellDevice = _currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase);
                var g6tComPort = cbG6tCom.SelectedItem as string ?? string.Empty;
                if (string.IsNullOrWhiteSpace(g6tComPort))
                {
                    AppendLog("Vui long chon G6T COM truoc khi chay test.");
                    return;
                }

                var detectorComPort = cbDiCom.SelectedItem as string ?? string.Empty;
                if (string.IsNullOrWhiteSpace(detectorComPort))
                {
                    AppendLog("Vui long chon DT COM truoc khi chay test.");
                    return;
                }

                if (radioButton7.Checked && (comboBox1.SelectedItem is not string qrComPort || string.IsNullOrWhiteSpace(qrComPort)))
                {
                    AppendLog("Vui long chon QR COM truoc khi chay test.");
                    return;
                }

                _isRunningTest = true;
                btnStart.Enabled = false;
                SetDeviceSelectionEnabled(false);
                SetTestFlowStatus(TestFlowStatus.Running);
                _testCts?.Cancel();
                _testCts?.Dispose();
                _testCts = new CancellationTokenSource();
                var ct = _testCts.Token;
                txtSerial.Clear();
                if (isBellDevice)
                    _bellCameraPreview?.SetLedTestMode(false);
                else
                    _cameraPreview?.SetRoi1Detected(false);

                foreach (var testName in GetCurrentDeviceTestNames())
                {
                    var waitingForButtonTest = _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase) &&
                        testName.Equals("Button Test", StringComparison.OrdinalIgnoreCase);
                    SetTestRunning(testName, pending: waitingForButtonTest);
                }

                // reset ACK trackers
                _powerAckPassed = false;

                AppendLog($"=== START TEST: {_currentDeviceType.ToUpperInvariant()} ===");
                if (!isBellDevice && radioButton7.Checked && comboBox1.SelectedItem is string selectedQrComPort)
                {
                    var qrPassed = await ScanQrToSerialAsync(selectedQrComPort, ct).ConfigureAwait(true);
                    if (!qrPassed)
                    {
                        var qrFailResults = BuildQrFailResults();
                        foreach (var testName in GetCurrentDeviceTestNames())
                        {
                            SetTestFailed(testName);
                        }

                        AppendLog("[RESULT][FAIL] QR Scan - Khong nhan duoc data QR trong 5s.");
                        AppendLog("=== TEST FLOW DUNG DO FAIL ===");
                        await WriteDeviceLogFileAsync(qrFailResults, Array.Empty<TestStepResult>(), allPassed: false, ct).ConfigureAwait(true);
                        SetTestFlowStatus(TestFlowStatus.Fail);
                        return;
                    }
                }

                // ========================================
                // RFP FLASH AUTOMATION (Smoke, Heat, Button) - controlled by button8 toggle
                // ========================================
                if (_isRfpFlashEnabled && (_currentDeviceType is "smoke" or "heat" or "button"))
                {
                    AppendLog($"[RFP-FLASH] Bắt đầu nạp code RFP cho {_currentDeviceType}...");

                    var roi1 = ToRoiRegion(_cameraPreview.GetRoi1SourceRect());
                    IReadOnlyList<RoiRegion>? buttonRoisForFlash = null;
                    
                    if (_currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase))
                    {
                        buttonRoisForFlash = _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList();
                    }

                    var progress = new Progress<string>(HandleProgressLog);

                    var flashResult = await _rfpFlashService.FlashAndVerifyAsync(
                        _currentDeviceType,
                        g6tComPort,
                        roi1,
                        buttonRoisForFlash,
                        progress,
                        ct).ConfigureAwait(true);

                    if (!flashResult.IsSuccess)
                    {
                        foreach (var testName in GetCurrentDeviceTestNames())
                        {
                            SetTestFailed(testName);
                        }

                        AppendLog($"[RESULT][FAIL] RFP Flash - {flashResult.ErrorMessage}");
                        AppendLog("=== TEST FLOW DUNG DO FAIL ===");
                        SetTestFlowStatus(TestFlowStatus.Fail);
                        return;
                    }

                    // ✅ RFP flash PASS - Mark LED Test as PASS
                    SetTestPassed("LED Test");
                    AppendLog("[RFP-FLASH][PASS] Nạp code RFP thành công! LED Test đã PASS.");
                    AppendLog("[RFP-FLASH] Tiếp tục chạy test...");

                    // Create LED Test result for logging
                    var ledTestResult = new TestStepResult
                    {
                        StepName = "LED Test",
                        IsPassed = true,
                        Message = "[RFP-FLASH][PASS] LED Test completed via RFP flash automation"
                    };
                    var rfpFlashResults = new List<TestStepResult> { ledTestResult };

                    // ========================================
                    // Run post-flash tests WITH FULL FLOW (same as RunStartSequenceAsync but skip LED Test):
                    //   UART On → Calib Set ON → Write Serial/QR → Lora Test → Read Value → UART/Calib Off → Button Test → WDI Test
                    // ========================================
                    var progressForFullFlow = new Progress<string>(HandleProgressLog);

                    // Bell device không support RFP Flash Automation
                    if (IsBellDevice)
                    {
                        AppendLog("[ERROR] Bell device khong ho tro RFP Flash Automation.");
                        return;
                    }

                    var fullFlowResults = await ActiveDeviceTestService.RunAfterRfpFlashAsync(
                        g6tComPort,
                        detectorComPort,
                        roi1,
                        _currentDeviceType,
                        buttonRoisForFlash,
                        progressForFullFlow,
                        ct,
                        txtSerial.Text).ConfigureAwait(true);

                    var rfpAllStepResults = rfpFlashResults.Concat(fullFlowResults).ToList();
                    var rfpFinalStepResults = rfpAllStepResults
                        .GroupBy(step => step.StepName, StringComparer.OrdinalIgnoreCase)
                        .Select(group => group.Last())
                        .ToList();

                    var rfpAllPassed = rfpFinalStepResults.All(step => step.IsPassed);
                    if (!rfpAllPassed)
                    {
                        var firstFailedStep = rfpFinalStepResults.FirstOrDefault(step => !step.IsPassed);
                        if (firstFailedStep is not null)
                        {
                            AppendLog($"[RESULT][FAIL] Buoc loi: {firstFailedStep.StepName} - {ExtractFailReason(firstFailedStep.Message)}");
                        }
                    }

                    AppendLog(rfpAllPassed ? "=== TEST FLOW HOAN TAT ===" : "=== TEST FLOW DUNG DO FAIL ===");
                    SetTestFlowStatus(rfpAllPassed ? TestFlowStatus.Pass : TestFlowStatus.Fail);

                    // Send reset sequence
                    IReadOnlyList<TestStepResult> rfpRestoreResults = Array.Empty<TestStepResult>();
                    try
                    {
                        await Task.Delay(200).ConfigureAwait(true);
                        
                        if (IsBellDevice)
                        {
                            rfpRestoreResults = await _bellDeviceTestService.SendResetAsync(g6tComPort, new Progress<string>(AppendLog), ct).ConfigureAwait(true);
                        }
                        else
                        {
                            rfpRestoreResults = await ActiveDeviceTestService.SendResetAsync(g6tComPort, new Progress<string>(AppendLog), ct).ConfigureAwait(true);
                        }
                    }
                    catch (TimeoutException ex)
                    {
                        AppendLog($"[ERROR] Gui reset that bai: {ex.Message}");
                    }
                    catch (InvalidOperationException ex)
                    {
                        AppendLog($"[ERROR] Gui reset that bai: {ex.Message}");
                    }
                    catch (InvalidDataException ex)
                    {
                        AppendLog($"[ERROR] Gui reset that bai: {ex.Message}");
                    }
                    catch (OperationCanceledException)
                    {
                        AppendLog("[INFO] Test bi huy.");
                    }

                    await WriteDeviceLogFileAsync(rfpFinalStepResults, rfpRestoreResults, rfpAllPassed, ct).ConfigureAwait(true);
                    return; // Exit - RFP flash flow complete
                }

                // ========================================
                // EXISTING TEST FLOW (for devices without flash automation)
                // ========================================
                RoiRegion roi1ForTest;
                IReadOnlyList<RoiRegion>? buttonRoisForTest = null;

                if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
                {
                    // Bell device: Get ROIs from Bell dual camera control
                    roi1ForTest = ToRoiRegion(_bellCameraPreview!.GetRoi1SourceRect());
                    buttonRoisForTest = new[]
                    {
                        ToRoiRegion(_bellCameraPreview.GetRoi1SourceRect()),  // ROI1 (Red) - Camera 2
                        ToRoiRegion(_bellCameraPreview.GetRoi2SourceRect()),  // ROI2 (Blue+Red) - Camera 1
                        ToRoiRegion(_bellCameraPreview.GetRoi3SourceRect())   // ROI3 (Green+Orange) - Camera 1
                    };
                }
                else if (_currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase))
                {
                    // Button device: Get ROIs from single camera control
                    roi1ForTest = ToRoiRegion(_cameraPreview!.GetRoi1SourceRect());
                    buttonRoisForTest = _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList();
                }
                else
                {
                    // Smoke/Heat device: Get single ROI from single camera control
                    roi1ForTest = ToRoiRegion(_cameraPreview!.GetRoi1SourceRect());
                }

                var progressForTest = new Progress<string>(HandleProgressLog);
                var stepResults = isBellDevice
                    ? await _bellDeviceTestService.RunStartSequenceWithQrAsync(
                        g6tComPort,
                        detectorComPort,
                        roi1ForTest,
                        _currentDeviceType,
                        buttonRoisForTest,
                        CurrentQrScanMode,
                        comboBox1.SelectedItem as string,
                        progressForTest,
                        ct).ConfigureAwait(true)
                    : IsBellDevice
                        ? await _bellDeviceTestService.RunStartSequenceAsync(
                            g6tComPort,
                            detectorComPort,
                            roi1ForTest,
                            _currentDeviceType,
                            buttonRoisForTest,
                            progressForTest,
                            ct).ConfigureAwait(true)
                        : await ActiveDeviceTestService.RunStartSequenceAsync(
                            g6tComPort,
                            detectorComPort,
                        roi1ForTest,
                        _currentDeviceType,
                        buttonRoisForTest,
                        progressForTest,
                        ct,
                        txtSerial.Text).ConfigureAwait(true);

                var finalStepResults = stepResults
                    .GroupBy(step => step.StepName, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.Last())
                    .ToList();

                // Log tất cả step để debug khi FAIL
                foreach (var step in finalStepResults)
                {
                    AppendLog($"[STEP-RESULT] {step.StepName}: {(step.IsPassed ? "PASS" : "FAIL")}");
                }

                var allPassed = finalStepResults.All(step => step.IsPassed);
                if (!allPassed)
                {
                    var firstFailedStep = finalStepResults.FirstOrDefault(step => !step.IsPassed);
                    if (firstFailedStep is not null)
                    {
                        AppendLog($"[RESULT][FAIL] Buoc loi: {firstFailedStep.StepName} - {ExtractFailReason(firstFailedStep.Message)}");
                    }
                }

                AppendLog(allPassed ? "=== TEST FLOW HOAN TAT ===" : "=== TEST FLOW DUNG DO FAIL ===");
                SetTestFlowStatus(allPassed ? TestFlowStatus.Pass : TestFlowStatus.Fail);
                IReadOnlyList<TestStepResult> restoreStepResults = Array.Empty<TestStepResult>();
                if (isBellDevice)
                {
                    AppendLog("[INFO] Bell: gui lenh tat cac nut ButtonBell sau khi ket thuc test.");
                    try
                    {
                        await Task.Delay(200).ConfigureAwait(true);
                        restoreStepResults = await _bellDeviceTestService.SendBellCleanupAsync(new Progress<string>(AppendLog), ct).ConfigureAwait(true);
                    }
                    catch (TimeoutException ex)
                    {
                        AppendLog($"[ERROR] Gui Bell cleanup that bai: {ex.Message}");
                    }
                    catch (InvalidOperationException ex)
                    {
                        AppendLog($"[ERROR] Gui Bell cleanup that bai: {ex.Message}");
                    }
                    catch (InvalidDataException ex)
                    {
                        AppendLog($"[ERROR] Gui Bell cleanup that bai: {ex.Message}");
                    }
                    catch (OperationCanceledException)
                    {
                        AppendLog("[INFO] Bell cleanup bi huy.");
                    }
                }
                else
                {
                    // After UI shows final result, explicitly call Reset sequence to ensure TX occurs after result.
                    try
                    {
                        await Task.Delay(200).ConfigureAwait(true); // give UI moment to render
                        
                        if (IsBellDevice)
                        {
                            restoreStepResults = await _bellDeviceTestService.SendResetAsync(g6tComPort, new Progress<string>(AppendLog), ct).ConfigureAwait(true);
                        }
                        else
                        {
                            restoreStepResults = await ActiveDeviceTestService.SendResetAsync(g6tComPort, new Progress<string>(AppendLog), ct).ConfigureAwait(true);
                        }
                    }
                    catch (TimeoutException ex)
                    {
                        AppendLog($"[ERROR] Gui reset that bai: {ex.Message}");
                    }
                    catch (InvalidOperationException ex)
                    {
                        AppendLog($"[ERROR] Gui reset that bai: {ex.Message}");
                    }
                    catch (InvalidDataException ex)
                    {
                        AppendLog($"[ERROR] Gui reset that bai: {ex.Message}");
                    }
                    catch (OperationCanceledException)
                    {
                        AppendLog("[INFO] Test bi huy.");
                    }
                }

                await WriteDeviceLogFileAsync(finalStepResults, restoreStepResults, allPassed, ct).ConfigureAwait(true);
            }
            catch (ArgumentException ex)
            {
                SetTestFlowStatus(TestFlowStatus.Fail);
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                SetTestFlowStatus(TestFlowStatus.Fail);
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (HardwareException ex)
            {
                SetTestFlowStatus(TestFlowStatus.Fail);
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (OperationCanceledException)
            {
                SetTestFlowStatus(TestFlowStatus.Fail);
                AppendLog("[INFO] Test bi huy.");
            }
            finally
            {
                _bellCameraPreview?.SetLedTestMode(false);
                _isRunningTest = false;
                btnStart.Enabled = true;
                SetDeviceSelectionEnabled(true);
                _testCts?.Dispose();
                _testCts = null;
            }
        }

        private void SetDeviceSelectionEnabled(bool enabled)
        {
            groupBox1.Enabled = enabled;
        }

        private void SyncCurrentDeviceTypeFromSelection()
        {
            _currentDeviceType =
                radioButton3.Checked ? "heat" :
                radioButton4.Checked ? "bell" :
                radioButton5.Checked ? "button" :
                "smoke";
        }

        private void SetTestFlowStatus(TestFlowStatus status)
        {
            _testFlowStatus = status;
            pnlStatus.Invalidate();
        }

        private void StartCameraPreview()
        {
            if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
            {
                if (_bellDualCameraService.IsCamera1Running && _bellDualCameraService.IsCamera2Running)
                {
                    return;
                }

                _bellCameraPreview?.StartPreview();
            }
            else
            {
                if (_cameraPreviewService.IsRunning)
                {
                    return;
                }

                _cameraPreview?.StartPreview();
            }
        }

        // ================= STOP (n?u c� btnStop) =================
        //private void btnStop_Click(object sender, EventArgs e)
        //{
        //    _cameraPreview.StopPreview();
        //    btnStart.Enabled = true;
        //    btnStop.Enabled = false;
        //}

        private void Mainform_Shown(object? sender, EventArgs e)
        {
            if (_cameraPreview is not null)
            {
                _cameraPreview.BringToFront();
            }

            if (!_cameraPreviewService.IsRunning)
            {
                StartCameraPreview();
            }
        }

        // ================= LOG =================
        private void txtLog_TextChanged(object sender, EventArgs e) { }

        private void lblStatus_Click(object sender, EventArgs e) { }

        private void lblSerial_Click(object sender, EventArgs e) { }

        private void cbDiCom_SelectedIndexChanged(object sender, EventArgs e) { }

        private void cbQrCom_SelectedIndexChanged(object sender, EventArgs e) { }

        private void label1_Click(object sender, EventArgs e) { }

        private void label3_Click(object sender, EventArgs e) { }

        private void radioButton1_CheckedChanged(object sender, EventArgs e) { }

        private async void radioButton2_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton2.Checked)
            {
                await DisconnectBellDtIfLeavingBellAsync().ConfigureAwait(true);
                _currentDeviceType = "smoke";
                SwitchToSingleCamera();
                ShowTestCasesForDevice(_currentDeviceType);
            }
        }

        private async void radioButton3_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton3.Checked)
            {
                await DisconnectBellDtIfLeavingBellAsync().ConfigureAwait(true);
                _currentDeviceType = "heat";
                SwitchToSingleCamera();
                ShowTestCasesForDevice(_currentDeviceType);
            }
        }

        private void radioButton4_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton4.Checked)
            {
                _currentDeviceType = "bell";
                SwitchToBellCamera();
                ShowTestCasesForDevice(_currentDeviceType);
            }
        }

        private void SwitchToBellCamera()
        {
            // Stop and hide single camera preview
            if (_cameraPreview is not null && _cameraPreview.Visible)
            {
                try
                {
                    _cameraPreview.StopPreview();
                }
                catch (Exception ex)
                {
                    AppendLog($"[WARNING] Failed to stop single camera: {ex.Message}");
                }
                _cameraPreview.Visible = false;
            }

            // Show and start Bell dual camera preview
            if (_bellCameraPreview is not null)
            {
                _bellCameraPreview.Visible = true;
                _bellCameraPreview.BringToFront();

                if (!_bellDualCameraService.IsCamera1Running || !_bellDualCameraService.IsCamera2Running)
                {
                    try
                    {
                        _bellCameraPreview.StartPreview();
                        AppendLog("[INFO] Bell dual camera started.");
                    }
                    catch (Exception ex)
                    {
                        AppendLog($"[ERROR] Failed to start Bell dual camera: {ex.Message}");
                    }
                }
            }
        }

        private void SwitchToSingleCamera()
        {
            // Stop and hide Bell dual camera preview
            if (_bellCameraPreview is not null && _bellCameraPreview.Visible)
            {
                try
                {
                    _bellCameraPreview.StopPreview();
                }
                catch (Exception ex)
                {
                    AppendLog($"[WARNING] Failed to stop Bell dual camera: {ex.Message}");
                }
                _bellCameraPreview.Visible = false;
            }

            // Show and start single camera preview
            if (_cameraPreview is not null)
            {
                _cameraPreview.Visible = true;
                _cameraPreview.BringToFront();

                if (!_cameraPreviewService.IsRunning)
                {
                    try
                    {
                        _cameraPreview.StartPreview();
                        AppendLog("[INFO] Single camera started.");
                    }
                    catch (Exception ex)
                    {
                        AppendLog($"[ERROR] Failed to start single camera: {ex.Message}");
                    }
                }

                _cameraPreview.ApplyDeviceRoiLayout(_currentDeviceType);
            }
        }

        private async void radioButton5_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton5.Checked)
            {
                await DisconnectBellDtIfLeavingBellAsync().ConfigureAwait(true);
                _currentDeviceType = "button";
                SwitchToSingleCamera();
                ShowTestCasesForDevice(_currentDeviceType);
            }
        }

        private async Task DisconnectBellDtIfLeavingBellAsync()
        {
            if (!_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase) ||
                !_bellDeviceTestService.IsDetectorConnected)
            {
                return;
            }

            try
            {
                await _bellDeviceTestService.DisconnectDetectorAsync().ConfigureAwait(true);
                AppendLog("[INFO] Bell DT COM da dong truoc khi chuyen sang thiet bi khac.");
            }
            catch (Exception ex) when (ex is InvalidOperationException or HardwareException)
            {
                AppendLog($"[WARNING] Khong dong duoc Bell DT COM: {ex.Message}");
            }
        }

        private void ShowTestCasesForDevice(string deviceType)
        {
            grpTest.Controls.Clear();
            _testStatusLabels.Clear();
            _testStatusLeds.Clear();
            grpTest.Text = $"Test Results - {deviceType.ToUpperInvariant()}";

            var testCases = _testCaseProvider.GetTestCasesForDevice(deviceType);
            int index = 0;
            const int maxRowsPerColumn = 5;
            const int rowStartY = 25;
            const int rowHeight = 28;
            const int leftColumnX = 20;
            const int rightColumnX = 310;
            const int ledOffsetX = 170;
            const int statusOffsetX = 200;

            foreach (var test in testCases)
            {
                var column = index / maxRowsPerColumn;
                var row = index % maxRowsPerColumn;
                var x = column == 0 ? leftColumnX : rightColumnX;
                var y = rowStartY + row * rowHeight;

                var nameLabel = new Label
                {
                    Text = test.Name,
                    Location = new Point(x, y),
                    AutoSize = true,
                };

                var led = new Panel
                {
                    BackColor = Color.Gray,
                    Size = new Size(15, 15),
                    Location = new Point(x + ledOffsetX, y),
                    Name = $"led_{index}",
                };

                var statusLabel = new Label
                {
                    Text = "PENDING",
                    ForeColor = Color.DimGray,
                    Location = new Point(x + statusOffsetX, y - 2),
                    AutoSize = true,
                    Name = $"lblStatus_{index}",
                };

                grpTest.Controls.Add(nameLabel);
                grpTest.Controls.Add(led);
                grpTest.Controls.Add(statusLabel);

                _testStatusLeds[test.Name] = led;
                _testStatusLabels[test.Name] = statusLabel;

                index++;
            }

            // Resize grpTest to fit all test rows
            var visibleRows = Math.Min(maxRowsPerColumn, Math.Max(1, testCases.Count));
            var requiredHeight = rowStartY + visibleRows * rowHeight + 15;
            grpTest.Size = new Size(grpTest.Width, Math.Max(154, requiredHeight));
        }

        private IReadOnlyList<string> GetCurrentDeviceTestNames()
        {
            return _testCaseProvider
                .GetTestCasesForDevice(_currentDeviceType)
                .Select(test => test.Name)
                .ToList();
        }

        // ================= CLEANUP =================
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Unsubscribe from events first to prevent new callbacks
            _hardwareTraceService.TraceReceived -= OnHardwareTrace;
            _hardwareTraceService.Stop();

            // Cancel all running async operations
            _testCts?.Cancel();

            // Give async operations a moment to respond to cancellation
            // This helps prevent queued Progress callbacks from executing after disposal
            System.Threading.Thread.Sleep(100);

            _testCts?.Dispose();
            _testCts = null;

            _comPortRefreshTimer.Stop();
            _comPortRefreshTimer.Dispose();

            // Stop and dispose camera previews
            _cameraPreview?.StopPreview();
            _bellCameraPreview?.StopPreview();

            (_cameraPreviewService as IDisposable)?.Dispose();
            (_bellDualCameraService as IDisposable)?.Dispose();

            base.OnFormClosing(e);
        }

        private void comboBox1_SelectedIndexChanged(object sender, EventArgs e)
        {

        }

        private void cbG6tCom_SelectedIndexChanged(object sender, EventArgs e)
        {

        }

        private void Mainform_Load(object sender, EventArgs e)
        {
            LoadComPorts();
            SyncCurrentDeviceTypeFromSelection();
            ShowTestCasesForDevice(_currentDeviceType);
            UpdateSerialInputState();
            UpdateConnectButtonText();
            UpdateDetectorConnectButtonText();
            UpdateQrConnectButtonText();
            _hardwareTraceService.TraceReceived += OnHardwareTrace;
            _hardwareTraceService.Start();
        }

        private void OnHardwareTrace(object? sender, string message)
        {
            AppendLog(message);
        }

        private void LoadComPorts()
        {
            var selectedQrPort = comboBox1.SelectedItem as string;
            var selectedDetectorPort = cbDiCom.SelectedItem as string;
            var selectedG6tPort = cbG6tCom.SelectedItem as string;
            var selectedFlashPort = comboBox2.SelectedItem as string;

            var ports = _comPortProvider.GetAvailableComPorts();

            comboBox1.Items.Clear();
            cbDiCom.Items.Clear();
            cbG6tCom.Items.Clear();
            comboBox2.Items.Clear();

            foreach (var port in ports)
            {
                comboBox1.Items.Add(port); // QR COM
                cbDiCom.Items.Add(port);   // DT COM
                cbG6tCom.Items.Add(port);  // G6T COM
                comboBox2.Items.Add(port);  // Flash COM
            }

            RestoreSelectedPort(comboBox1, selectedQrPort);
            RestoreSelectedPort(cbDiCom, selectedDetectorPort);
            RestoreSelectedPort(cbG6tCom, selectedG6tPort);
            RestoreSelectedPort(comboBox2, selectedFlashPort);
        }

        private static void RestoreSelectedPort(ComboBox comboBox, string? previousPort)
        {
            if (!string.IsNullOrWhiteSpace(previousPort) && comboBox.Items.Contains(previousPort))
            {
                comboBox.SelectedItem = previousPort;
                return;
            }

            comboBox.SelectedIndex = comboBox.Items.Count > 0 ? 0 : -1;
        }

        private static RoiRegion ToRoiRegion(Rectangle rectangle)
        {
            return new RoiRegion(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
        }

        private void ComPortRefreshTimer_Tick(object? sender, EventArgs e)
        {
            _comPortRefreshTimer.Stop();
            LoadComPorts();
            AppendLog("[INFO] Da cap nhat danh sach cong COM.");
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if (m.Msg != WmDeviceChange)
            {
                return;
            }

            var eventType = m.WParam.ToInt32();
            if (eventType is DbtDeviceArrival or DbtDeviceRemoveComplete)
            {
                _comPortRefreshTimer.Stop();
                _comPortRefreshTimer.Start();
            }
        }

        private void grpTest_Enter(object sender, EventArgs e)
        {

        }

        private void panel1_Paint(object sender, PaintEventArgs e)
        {

        }

        private void groupBox1_Enter(object sender, EventArgs e)
        {

        }

        private void radioButton4_CheckedChanged_1(object sender, EventArgs e)
        {
            radioButton4_CheckedChanged(sender, e);
        }

        private void radioButton5_CheckedChanged_1(object sender, EventArgs e)
        {
            radioButton5_CheckedChanged(sender, e);
        }

        private void pnlCamera_Paint(object sender, PaintEventArgs e)
        {

        }

        private void pnlStatus_Paint(object sender, PaintEventArgs e)
        {
            var status = _testFlowStatus;
            var backColor = status switch
            {
                TestFlowStatus.Running => Color.FromArgb(255, 193, 7),
                TestFlowStatus.Pass => Color.FromArgb(40, 167, 69),
                TestFlowStatus.Fail => Color.FromArgb(220, 53, 69),
                _ => Color.Gray,
            };
            var text = status switch
            {
                TestFlowStatus.Running => "RUNNING",
                TestFlowStatus.Pass => "PASS",
                TestFlowStatus.Fail => "FAIL",
                _ => string.Empty,
            };

            e.Graphics.Clear(backColor);

            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            using var font = new Font(Font.FontFamily, 28, FontStyle.Bold);
            using var brush = new SolidBrush(Color.White);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };

            e.Graphics.DrawString(text, font, brush, pnlStatus.ClientRectangle, format);
        }

        private void AppendLog(string message)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (txtLog.InvokeRequired)
            {
                // Use BeginInvoke to avoid blocking and check disposal again
                try
                {
                    txtLog.BeginInvoke(() => AppendLog(message));
                }
                catch (ObjectDisposedException)
                {
                    // Form was disposed while queuing the invoke - silently ignore
                }
                return;
            }

            // Double-check control state on UI thread
            if (txtLog.IsDisposed || !txtLog.IsHandleCreated)
                return;

            try
            {
                var lines = message.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
                foreach (var line in lines)
                {
                    txtLog.AppendText($"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
                }

                txtLog.ScrollToCaret();
            }
            catch (ObjectDisposedException)
            {
                // Control was disposed during operation - silently ignore
            }
        }

        private void HandleProgressLog(string message)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (message.Equals("[ROI1][RESET]", StringComparison.OrdinalIgnoreCase))
            {
                if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
                    _bellCameraPreview?.SetLedTestMode(false);
                else
                {
                    _cameraPreview.SetRoi1Detected(false);
                    _cameraPreview.SetRoi2Detected(false);
                    _cameraPreview.SetRoi3Detected(false);
                }
                return;
            }

            if (message.Equals("[ROI1][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
                {
                    _bellCameraPreview?.SetLedTestRoiPassed(1);
                }
                else
                {
                    _cameraPreview.SetRoi1Detected(true);
                }

                if (UsesMultiRoiLayout(_currentDeviceType))
                {
                    if (!_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
                    {
                        _cameraPreview.SetRoi2Detected(true);
                        _cameraPreview.SetRoi3Detected(true);
                    }
                }

                return;
            }

            if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase) &&
                message.Equals("[ROI2][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                _bellCameraPreview?.SetLedTestRoiPassed(2);
                return;
            }

            if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase) &&
                message.Equals("[ROI3][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                _bellCameraPreview?.SetLedTestRoiPassed(3);
                return;
            }

            if (UsesMultiRoiLayout(_currentDeviceType) &&
                message.StartsWith("[ROI]", StringComparison.OrdinalIgnoreCase))
            {
                UpdateButtonRoiIndicators(message);
            }

            // ========================================
            // PRIORITY 1: Kiểm tra kết quả cuối cùng của các test (PASS/FAIL) TRƯỚC
            // Phải xử lý trước để tránh bị ghi đè bởi SetTestRunning
            // ========================================

            // Track ACK status for prerequisite: Power
            if (message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                if (message.Contains("Cap nguon", StringComparison.OrdinalIgnoreCase) || message.Contains("PowerControl", StringComparison.OrdinalIgnoreCase))
                {
                    _powerAckPassed = true;
                }
            }

            if (message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
            {
                if (message.Contains("Cap nguon", StringComparison.OrdinalIgnoreCase) || message.Contains("PowerControl", StringComparison.OrdinalIgnoreCase))
                {
                    _powerAckPassed = false;
                }
            }

            // ========================================
            // LED Test - Ưu tiên kiểm tra message "LED Test" trước
            // ========================================
            if (IsBellDevice)
            {
                if (message.StartsWith("[STEP 2.3] LED Test -", StringComparison.OrdinalIgnoreCase))
                    _bellCameraPreview?.SetLedTestMode(true);
                else if (message.StartsWith("[ACK][PASS] LED Test -", StringComparison.OrdinalIgnoreCase) ||
                         message.StartsWith("[ACK][FAIL] LED Test -", StringComparison.OrdinalIgnoreCase))
                    _bellCameraPreview?.SetLedTestMode(false);

                UpdateAggregateStepIndicator(message, "LED Test", "[STEP 2.3]");
                UpdateAggregateStepIndicator(message, "Button Test", "[STEP 2.7]");
            }
            else if (message.Contains("LED Test", StringComparison.OrdinalIgnoreCase))
            {
                if (message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog($"[DEBUG-UI] Calling SetTestPassed('LED Test') from message: {message}");
                    SetTestPassed("LED Test");
                }
                else if (message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog($"[DEBUG-UI] Calling SetTestFailed('LED Test') from message: {message}");
                    SetTestFailed("LED Test");
                }
            }
            // Fallback: Nếu message không có "LED Test" nhưng có [ROI1][PASS] hoặc LED ROI Detect
            // và Power ACK đã PASS thì mới cập nhật (dùng cho flow cũ)
            else if ((message.Contains("[ROI1][PASS]", StringComparison.OrdinalIgnoreCase) || 
                     (message.Contains("LED ROI Detect", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase)))
                     && _powerAckPassed)
            {
                SetTestPassed("LED Test");
            }
            else if ((message.Contains("[ACK][FAIL] LED", StringComparison.OrdinalIgnoreCase) || 
                     (message.Contains("LED ROI Detect", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase)))
                     && _powerAckPassed)
            {
                SetTestFailed("LED Test");
            }

            if (_currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase))
            {
                UpdateAggregateStepIndicator(message, "Button Test", "[STEP]");
            }
            else if (!IsBellDevice && message.Contains("Button Test", StringComparison.OrdinalIgnoreCase))
            {
                if (message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
                    SetTestPassed("Button Test");
                if (message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
                    SetTestFailed("Button Test");
            }

            // Device Test
            if (message.Contains("Device Test", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestPassed("Device Test");
            }

            if (message.Contains("Device Test", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestFailed("Device Test");
            }

            // Lora Test
            if (message.Contains("[ACK][PASS] Lora", StringComparison.OrdinalIgnoreCase) || message.Contains("Lora Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]"))
            {
                SetTestPassed("Lora Test");
            }

            if (message.Contains("[ACK][FAIL] Lora", StringComparison.OrdinalIgnoreCase) || message.Contains("Lora Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]"))
            {
                SetTestFailed("Lora Test");
            }

            // Read Value Test
            if (message.Contains("[ACK][PASS] Read Value", StringComparison.OrdinalIgnoreCase) || message.Contains("Read Value Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]"))
            {
                SetTestPassed("Read Value Test");
            }

            if (message.Contains("[ACK][FAIL] Read Value", StringComparison.OrdinalIgnoreCase) || message.Contains("Read Value Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]"))
            {
                SetTestFailed("Read Value Test");
            }

            // WDI Test - for Smoke/Heat/Button
            if (message.Contains("WDI Test", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestPassed("WDI Test");
            }

            if (message.Contains("WDI Test", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestFailed("WDI Test");
            }

            // ========================================
            // PRIORITY 2: Cập nhật trạng thái RUNNING dựa trên [SENDING] hoặc [WAITING]
            // CHỈ set RUNNING nếu message KHÔNG PHẢI là kết quả cuối cùng (không có [ACK])
            // ========================================
            if ((message.StartsWith("[SENDING]", StringComparison.OrdinalIgnoreCase) ||
                message.StartsWith("[WAITING]", StringComparison.OrdinalIgnoreCase)) &&
                !message.Contains("[ACK]", StringComparison.OrdinalIgnoreCase))
            {
                // format: [SENDING] <StepName> -> <Port>
                // extract full step name between the bracket and '->' to support multi-word names
                var idx = message.IndexOf(']');
                if (idx >= 0 && idx + 1 < message.Length)
                {
                    var after = message[(idx + 1)..].Trim();
                    var arrowIdx = after.IndexOf("->", StringComparison.Ordinal);
                    var stepNameFull = arrowIdx >= 0 ? after.Substring(0, arrowIdx).Trim() : after;

                    AppendLog($"[DEBUG-UI] [SENDING/WAITING] stepNameFull='{stepNameFull}'");

                    // CHỈ kiểm tra stepNameFull, KHÔNG kiểm tra toàn bộ message để tránh false positive
                    if (stepNameFull.Equals("LED Test", StringComparison.OrdinalIgnoreCase) || 
                        stepNameFull.Contains("LED Test", StringComparison.OrdinalIgnoreCase) ||
                        stepNameFull.Contains("LED ROI", StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog($"[DEBUG-UI] Calling SetTestRunning('LED Test') from stepNameFull='{stepNameFull}'");
                        SetTestRunning("LED Test");
                    }
                    else if (stepNameFull.Equals("Button Test", StringComparison.OrdinalIgnoreCase) || 
                             stepNameFull.Contains("Button Test", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("Button Test");
                    }
                    else if (stepNameFull.Equals("Lora Test", StringComparison.OrdinalIgnoreCase) || 
                             stepNameFull.Contains("Lora", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("Lora Test");
                    }
                    else if (stepNameFull.Equals("Read Value Test", StringComparison.OrdinalIgnoreCase) || 
                             stepNameFull.Contains("Read Value", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("Read Value Test");
                    }
                    // Bell device test steps - set running based on step name
                    else if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning(stepNameFull);
                    }
                }
            }

            // ========================================
            // Bell device test step indicators
            // CHỈ cập nhật nếu đang test Bell device
            // ========================================
            if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
            {
                UpdateQrSerialFromProgress(message);
                UpdateBellTestStepIndicator(message, "Device ID");
                UpdateBellTestStepIndicator(message, "Chip ID");
                UpdateBellTestStepIndicator(message, "Firmware Version");
                UpdateBellTestStepIndicator(message, "Server Config");
                UpdateBellTestStepIndicator(message, "Time Valid");
                UpdateBellTestStepIndicator(message, "Buzzer Self Test");
                // UpdateBellTestStepIndicator(message, "Buzzer Test"); // ❌ REMOVED - TC_BELL_02 đã bị xóa
                UpdateBellTestStepIndicator(message, "Relay Self Test");
                UpdateBellTestStepIndicator(message, "Button Idle");
                UpdateBellTestStepIndicator(message, "Power Source");
                UpdateBellTestStepIndicator(message, "NTC Test");
                UpdateBellTestStepIndicator(message, "WiFi Link Test");
                UpdateBellButtonStepIndicator(message, "Button Test 1", "Button 1");
                UpdateBellButtonStepIndicator(message, "Button Test 2", "Button 2");
                UpdateBellButtonStepIndicator(message, "Button Test 3", "Button 3");
                UpdateBellTestStepIndicator(message, "Relay Test"); // 🆕 Main Relay Test (TC_BELL_08)
                UpdateBellTestStepIndicator(message, "Relay1 Test");
                UpdateBellTestStepIndicator(message, "Relay2 Test");
                UpdateBellTestStepIndicator(message, "WDI Test");
                UpdateBellTestStepIndicator(message, "Relay ON");
                UpdateBellTestStepIndicator(message, "Relay OFF");
            }

            AppendLog(message);
        }

        private void UpdateQrSerialFromProgress(string message)
        {
            const string bellQrPrefix = "[ACK][PASS] QR Scan - QR=";
            var qrIndex = message.IndexOf(bellQrPrefix, StringComparison.OrdinalIgnoreCase);
            if (qrIndex < 0)
            {
                return;
            }

            var qrValue = message[(qrIndex + bellQrPrefix.Length)..].Trim();
            if (!string.IsNullOrWhiteSpace(qrValue))
            {
                txtSerial.Text = qrValue;
            }
        }

        private void UpdateAggregateStepIndicator(string message, string stepName, string stepStartMarker)
        {
            if (message.StartsWith($"[ACK][PASS] {stepName} -", StringComparison.OrdinalIgnoreCase))
                SetTestPassed(stepName);
            else if (message.StartsWith($"[ACK][FAIL] {stepName} -", StringComparison.OrdinalIgnoreCase))
                SetTestFailed(stepName);
            else if (message.StartsWith($"{stepStartMarker} {stepName} -", StringComparison.OrdinalIgnoreCase))
                SetTestRunning(stepName);
        }

        private void UpdateBellTestStepIndicator(string message, string stepName)
        {
            if (message.Contains($"[ACK][PASS] {stepName}", StringComparison.OrdinalIgnoreCase))
            {
                SetTestPassed(stepName);
            }
            else if (message.Contains($"[ACK][FAIL] {stepName}", StringComparison.OrdinalIgnoreCase))
            {
                SetTestFailed(stepName);
            }
            else if (message.Contains($"[SENDING] {stepName}", StringComparison.OrdinalIgnoreCase))
            {
                SetTestRunning(stepName);
            }
            else if (message.Contains("[STEP", StringComparison.OrdinalIgnoreCase) &&
                     message.Contains(stepName, StringComparison.OrdinalIgnoreCase))
            {
                SetTestRunning(stepName);
            }
        }

        private void UpdateBellButtonStepIndicator(string message, string logStepName, string uiStepName)
        {
            if (message.Contains($"[ACK][PASS] {logStepName} -", StringComparison.OrdinalIgnoreCase))
            {
                SetTestPassed(uiStepName);
            }
            else if (message.Contains($"[ACK][FAIL] {logStepName} -", StringComparison.OrdinalIgnoreCase))
            {
                SetTestFailed(uiStepName);
            }
            else if (message.Contains($"[STEP] {logStepName}:", StringComparison.OrdinalIgnoreCase))
            {
                SetTestRunning(uiStepName);
            }
        }

        private void UpdateButtonRoiIndicators(string message)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated || _cameraPreview == null)
                return;

            if (_currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase))
                return;

            if (IsRoiColorDetected(message, "ROI1", "Blue"))
            {
                _cameraPreview.SetRoi1Detected(true);
            }

            if (IsRoiColorDetected(message, "ROI2", "Yellow"))
            {
                _cameraPreview.SetRoi2Detected(true);
            }

            if (IsRoiColorDetected(message, "ROI3", "Red"))
            {
                _cameraPreview.SetRoi3Detected(true);
            }
        }

        private static bool IsRoiColorDetected(string message, string roiName, string expectedColor)
        {
            var token = $"{roiName}=";
            var start = message.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                return false;
            }

            start += token.Length;
            var end = message.IndexOf(',', start);
            var value = end >= 0 ? message[start..end] : message[start..];
            return value
                .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(color => color.Equals(expectedColor, StringComparison.OrdinalIgnoreCase));
        }

        private static bool UsesMultiRoiLayout(string deviceType)
        {
            return deviceType.Equals("button", StringComparison.OrdinalIgnoreCase) ||
                deviceType.Equals("bell", StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateConnectButtonText()
        {
            var isConnected = IsBellDevice 
                ? _bellDeviceTestService.IsConnected 
                : ActiveDeviceTestService.IsConnected;
            button2.Text = isConnected ? "G6T Disconnect" : "G6T Connect";
        }

        private void UpdateDetectorConnectButtonText()
        {
            var isConnected = IsBellDevice 
                ? _bellDeviceTestService.IsDetectorConnected 
                : ActiveDeviceTestService.IsDetectorConnected;
            button3.Text = isConnected ? "DT Disconnect" : "DT Connect";
        }
        private void UpdateQrConnectButtonText()
        {
            button1.Text = _qrCodeScanService.IsConnected ? "QR Disconnect" : "QR Connect";
        }
        private static string ExtractFailReason(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return "Kh�ng c� th�ng tin chi ti?t.";
            }

            var lines = message.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            var ackFailLine = lines.FirstOrDefault(line => line.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase));
            return ackFailLine ?? lines[^1];
        }

        private async Task WriteDeviceLogFileAsync(
            IReadOnlyList<TestStepResult> finalStepResults,
            IReadOnlyList<TestStepResult> restoreStepResults,
            bool allPassed,
            CancellationToken ct)
        {
            var request = new DeviceTestLogRequest
            {
                DeviceType = _currentDeviceType,
                Serial = txtSerial.Text,
                Timestamp = DateTime.Now,
                FinalStepResults = finalStepResults,
                RestoreStepResults = restoreStepResults,
                AllPassed = allPassed,
            };

            var resultPath = await _deviceTestLogWriter.WriteAsync(request, ct).ConfigureAwait(true);
            AppendLog($"[INFO] Da ghi log thiet bi vao {resultPath}");
        }

        private IReadOnlyList<TestStepResult> BuildQrFailResults()
        {
            const string message = "[ACK][FAIL] QR Scan - Khong nhan duoc data QR trong 5s.";
            var results = new List<TestStepResult>
            {
                new()
                {
                    StepName = "QR Scan",
                    IsPassed = false,
                    Message = message,
                }
            };

            results.AddRange(GetCurrentDeviceTestNames().Select(testName => new TestStepResult
            {
                StepName = testName,
                IsPassed = false,
                Message = message,
            }));

            return results;
        }


        private static (string ComPort, string Frame) ExtractFrame(string message, string marker)
        {
            var line = message
                .Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault(x => x.TrimStart().StartsWith(marker, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(line))
            {
                return (string.Empty, string.Empty);
            }

            var trimmed = line.Trim();
            var portStart = trimmed.IndexOf('[', marker.Length);
            var portEnd = portStart >= 0 ? trimmed.IndexOf(']', portStart + 1) : -1;
            if (portStart < 0 || portEnd <= portStart)
            {
                return (string.Empty, trimmed);
            }

            var comPort = trimmed.Substring(portStart + 1, portEnd - portStart - 1);
            var frame = portEnd + 1 < trimmed.Length ? trimmed[(portEnd + 1)..].Trim() : string.Empty;
            return (comPort, frame);
        }

        private static string ExtractValue(string message)
        {
            const string marker = "Value=";
            var index = message.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return "N/A";
            }

            var value = message[(index + marker.Length)..].Trim();
            var lineBreak = value.IndexOfAny(new[] { '\r', '\n' });
            return lineBreak >= 0 ? value[..lineBreak].Trim() : value;
        }

        private static IReadOnlyList<string> ExtractDetectorRxTraceLines(string message)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return message
                .Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("[TRACE] DT RX", StringComparison.OrdinalIgnoreCase))
                .Select(FormatDetectorRxTraceLine)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Where(line => seen.Add(line))
                .ToList();
        }

        private static string FormatDetectorRxTraceLine(string traceLine)
        {
            var attemptMarker = "attempt ";
            var attemptIndex = traceLine.IndexOf(attemptMarker, StringComparison.OrdinalIgnoreCase);
            var colonIndex = traceLine.IndexOf(':');
            if (attemptIndex < 0 || colonIndex <= attemptIndex)
            {
                return string.Empty;
            }

            var attempt = traceLine.Substring(attemptIndex + attemptMarker.Length, colonIndex - attemptIndex - attemptMarker.Length).Trim();
            var payload = colonIndex + 1 < traceLine.Length ? traceLine[(colonIndex + 1)..].Trim() : string.Empty;

            if (payload.StartsWith("timeout", StringComparison.OrdinalIgnoreCase))
            {
                return $"timeout (attempt {attempt})";
            }

            if (payload.StartsWith("invalid frame", StringComparison.OrdinalIgnoreCase))
            {
                return $"invalid frame (attempt {attempt})";
            }

            return $"{payload} (attempt {attempt})";
        }

        private static string NormalizeDeviceType(string deviceType)
        {
            return deviceType.ToLowerInvariant() switch
            {
                "smoke" => "smoke",
                "heat" => "heat",
                "bell" => "bell",
                "button" => "button",
                _ => string.IsNullOrWhiteSpace(deviceType) ? "unknown" : deviceType.Trim().ToLowerInvariant(),
            };
        }

        private static string GetDeviceLogName(string deviceType)
        {
            return deviceType.ToLowerInvariant() switch
            {
                "smoke" => "Đầu báo khói",
                "heat" => "Đầu báo nhiệt",
                "bell" => "Chuông đèn",
                "button" => "Nút bấm",
                _ => deviceType,
            };
        }

        private static string ExtractTxFrameLog(TestStepResult stepResult)
        {
            if (string.IsNullOrWhiteSpace(stepResult.Message))
            {
                return string.Empty;
            }

            var lines = stepResult.Message.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            var txLine = lines.LastOrDefault(line => line.TrimStart().StartsWith("[TX]", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(txLine))
            {
                return string.Empty;
            }

            var line = txLine.Trim();
            var payloadStart = line.IndexOf(']');
            if (payloadStart < 0 || payloadStart + 1 >= line.Length)
            {
                return line;
            }

            var destination = "UNKNOWN";
            var secondBracketStart = line.IndexOf('[', payloadStart + 1);
            var secondBracketEnd = secondBracketStart >= 0 ? line.IndexOf(']', secondBracketStart + 1) : -1;
            if (secondBracketStart >= 0 && secondBracketEnd > secondBracketStart)
            {
                destination = line.Substring(secondBracketStart + 1, secondBracketEnd - secondBracketStart - 1);
                payloadStart = secondBracketEnd;
            }

            var frame = line[(payloadStart + 1)..].Trim();
            return $"{stepResult.StepName} -> {destination}: {frame}";
        }

        private void SetTestRunning(string testName, bool pending = false)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(() => SetTestRunning(testName, pending));
                }
                catch (ObjectDisposedException)
                {
                    // Form was disposed - silently ignore
                }
                return;
            }

            if (_testStatusLeds.TryGetValue(testName, out var led))
            {
                if (!led.IsDisposed && led.IsHandleCreated)
                {
                    led.BackColor = Color.Gray;
                    AppendLog($"[DEBUG-UI] SetTestRunning('{testName}') - LED BackColor set to Gray");
                }
            }

            if (_testStatusLabels.TryGetValue(testName, out var status))
            {
                if (!status.IsDisposed && status.IsHandleCreated)
                {
                    status.Text = pending ? "PENDING" : "RUNNING";
                    status.ForeColor = Color.DimGray;
                }
            }
        }

        private async void button3_Click(object sender, EventArgs e)
        {
            if (cbDiCom.SelectedItem is not string detectorComPort || string.IsNullOrWhiteSpace(detectorComPort))
            {
                AppendLog("Vui lòng chọn DT COM trước khi connect.");
                return;
            }

            try
            {
                button3.Enabled = false;

                var isBellMode = _currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase);
                var busLabel = isBellMode ? "UART" : "UART";

                if (IsBellDevice)
                {
                    if (_bellDeviceTestService.IsDetectorConnected)
                    {
                        await _bellDeviceTestService.DisconnectDetectorAsync().ConfigureAwait(true);
                        AppendLog($"Disconnect DT COM ({busLabel}): {detectorComPort}");
                    }
                    else
                    {
                        await _bellDeviceTestService.ConnectDetectorAsync(detectorComPort).ConfigureAwait(true);
                        AppendLog($"Connect DT COM ({busLabel}): {detectorComPort} @ 9600");
                    }
                }
                else
                {
                    if (ActiveDeviceTestService.IsDetectorConnected)
                    {
                        await ActiveDeviceTestService.DisconnectDetectorAsync().ConfigureAwait(true);
                        AppendLog($"Disconnect DT COM ({busLabel}): {detectorComPort}");
                    }
                    else
                    {
                        await ActiveDeviceTestService.ConnectDetectorAsync(detectorComPort).ConfigureAwait(true);
                        AppendLog($"Connect DT COM ({busLabel}): {detectorComPort} @ 9600");
                    }
                }

                UpdateDetectorConnectButtonText();
            }
            catch (ArgumentException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (HardwareException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (UnauthorizedAccessException)
            {
                AppendLog($"[ERROR] COM {detectorComPort} dang bi chiem. Hay dong ung dung khac dang su dung cong.");
            }
            catch (Exception ex)
            {
                AppendLog($"[ERROR] Connect DT COM that bai: {ex.Message}");
            }
            finally
            {
                button3.Enabled = true;
                UpdateDetectorConnectButtonText();
            }
        }

        private void SetTestPassed(string testName)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(() => SetTestPassed(testName));
                }
                catch (ObjectDisposedException)
                {
                    // Form was disposed - silently ignore
                }
                return;
            }

            if (_testStatusLeds.TryGetValue(testName, out var led))
            {
                if (!led.IsDisposed && led.IsHandleCreated)
                {
                    led.BackColor = Color.Lime;
                    AppendLog($"[DEBUG-UI] SetTestPassed('{testName}') - LED BackColor set to Lime");
                }
                else
                {
                    AppendLog($"[DEBUG-UI] SetTestPassed('{testName}') - LED control is disposed or handle not created");
                }
            }
            else
            {
                AppendLog($"[DEBUG-UI] SetTestPassed('{testName}') - LED control NOT FOUND in _testStatusLeds dictionary. Available keys: {string.Join(", ", _testStatusLeds.Keys)}");
            }

            if (_testStatusLabels.TryGetValue(testName, out var status))
            {
                if (!status.IsDisposed && status.IsHandleCreated)
                {
                    status.Text = "PASS";
                    status.ForeColor = Color.Green;
                }
            }
        }

        private void SetTestFailed(string testName)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(() => SetTestFailed(testName));
                }
                catch (ObjectDisposedException)
                {
                    // Form was disposed - silently ignore
                }
                return;
            }

            if (_testStatusLeds.TryGetValue(testName, out var led))
            {
                if (!led.IsDisposed && led.IsHandleCreated)
                    led.BackColor = Color.Red;
            }

            if (_testStatusLabels.TryGetValue(testName, out var status))
            {
                if (!status.IsDisposed && status.IsHandleCreated)
                {
                    status.Text = "FAIL";
                    status.ForeColor = Color.Red;
                }
            }
        }

        private void txtSerial_TextChanged(object sender, EventArgs e)
        {

        }

        private async void button1_Click(object sender, EventArgs e)
        {
            if (CurrentQrScanMode == QrScanMode.NoUse)
            {
                AppendLog("[INFO] QR No use: khong cho phep ket noi.");
                return;
            }
            if (comboBox1.SelectedItem is not string qrComPort || string.IsNullOrWhiteSpace(qrComPort))
            {
                AppendLog("Vui lòng chọn QR COM trước khi connect.");
                return;
            }

            try
            {
                button1.Enabled = false;

                if (_qrCodeScanService.IsConnected)
                {
                    await _qrCodeScanService.StopScanAsync().ConfigureAwait(true);
                    await _qrCodeScanService.DisconnectAsync().ConfigureAwait(true);
                    AppendLog($"Disconnect QR COM: {qrComPort}");
                }
                else
                {
                    await _qrCodeScanService.ConnectAsync(qrComPort).ConfigureAwait(true);
                    AppendLog($"Connect QR COM: {qrComPort} @ 9600");
                }
            }
            catch (ArgumentException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (HardwareException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (UnauthorizedAccessException)
            {
                AppendLog($"[ERROR] COM {qrComPort} dang bi chiem. Hay dong ung dung khac dang su dung cong.");
            }
            finally
            {
                button1.Enabled = true;
                UpdateQrConnectButtonText();
            }
        }

        private async void button2_Click(object sender, EventArgs e)
        {
            try
            {
                if (cbG6tCom.SelectedItem is not string g6tComPort || string.IsNullOrWhiteSpace(g6tComPort))
                {
                    AppendLog("Vui long chon G6T COM truoc khi connect.");
                    return;
                }

                if (IsBellDevice)
                {
                    if (_bellDeviceTestService.IsConnected)
                    {
                        await _bellDeviceTestService.DisconnectAsync().ConfigureAwait(true);
                        AppendLog($"Disconnect G6T COM: {g6tComPort}");
                    }
                    else
                    {
                        await _bellDeviceTestService.ConnectAsync(g6tComPort).ConfigureAwait(true);
                        AppendLog($"Connect G6T COM: {g6tComPort}");
                        using var connectCts = new CancellationTokenSource();
                        await _bellDeviceTestService.PrepareOnConnectAsync(g6tComPort, new Progress<string>(HandleProgressLog), connectCts.Token).ConfigureAwait(true);
                    }
                }
                else
                {
                    if (ActiveDeviceTestService.IsConnected)
                    {
                        await ActiveDeviceTestService.DisconnectAsync().ConfigureAwait(true);
                        AppendLog($"Disconnect G6T COM: {g6tComPort}");
                    }
                    else
                    {
                        await ActiveDeviceTestService.ConnectAsync(g6tComPort).ConfigureAwait(true);
                        AppendLog($"Connect G6T COM: {g6tComPort}");
                        using var connectCts = new CancellationTokenSource();
                        await ActiveDeviceTestService.PrepareOnConnectAsync(g6tComPort, new Progress<string>(HandleProgressLog), connectCts.Token).ConfigureAwait(true);
                    }
                }

                UpdateConnectButtonText();
            }
            catch (ArgumentException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (HardwareException ex)
            {
                AppendLog($"[ERROR] {ex.Message}");
            }
            catch (OperationCanceledException)
            {
                AppendLog("[INFO] Connect bi huy.");
            }
        }

        private async void button7_Click(object sender, EventArgs e)
        {
            // Toggle Button2 (ButtonBell2) ON/OFF for manual testing
            try
            {
                if (_bellDeviceTestService == null || !_bellDeviceTestService.IsConnected)
                {
                    AppendLog("[ERROR] Vui long ket noi G6T COM (Bell device) truoc khi su dung Button2.");
                    return;
                }

                // Sử dụng reflection để truy cập TestOrchestrator (internal)
                var testOrchestratorField = _bellDeviceTestService.GetType()
                    .GetField("_testOrchestrator", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                
                if (testOrchestratorField == null)
                {
                    AppendLog("[ERROR] Khong the truy cap TestOrchestrator.");
                    return;
                }

                var testOrchestrator = testOrchestratorField.GetValue(_bellDeviceTestService);
                if (testOrchestrator == null)
                {
                    AppendLog("[ERROR] TestOrchestrator null.");
                    return;
                }

                var testOrchestratorType = testOrchestrator.GetType();

                if (_isButtonBell2On)
                {
                    // Đang ON → Chuyển sang OFF
                    AppendLog("[MANUAL] Gui ButtonBell2 OFF (0x08 02 00)...");
                    
                    var buttonBell2OffMethod = testOrchestratorType.GetMethod("ButtonBell2OffAsync");
                    if (buttonBell2OffMethod == null)
                    {
                        AppendLog("[ERROR] Khong tim thay ButtonBell2OffAsync method.");
                        return;
                    }

                    var task = buttonBell2OffMethod.Invoke(testOrchestrator, new object[] { CancellationToken.None });
                    if (task == null)
                    {
                        AppendLog("[ERROR] ButtonBell2OffAsync tra ve null.");
                        return;
                    }

                    await ((System.Threading.Tasks.Task)task).ConfigureAwait(true);
                    var response = ((dynamic)task).Result;

                    AppendLog($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
                    AppendLog($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");

                    if (response.IsSuccess)
                    {
                        _isButtonBell2On = false;
                        button7.Text = "Button2 OFF";
                        button7.BackColor = SystemColors.Control;
                        AppendLog("[ACK][PASS] ButtonBell2 OFF - G6T ACK OK");
                    }
                    else
                    {
                        AppendLog($"[ACK][FAIL] ButtonBell2 OFF - Status=0x{(byte)response.Status:X2}");
                    }
                }
                else
                {
                    // Đang OFF → Chuyển sang ON
                    AppendLog("[MANUAL] Gui ButtonBell2 ON (0x08 02 01)...");
                    
                    var buttonBell2AsyncMethod = testOrchestratorType.GetMethod("ButtonBell2Async");
                    if (buttonBell2AsyncMethod == null)
                    {
                        AppendLog("[ERROR] Khong tim thay ButtonBell2Async method.");
                        return;
                    }

                    var task = buttonBell2AsyncMethod.Invoke(testOrchestrator, new object[] { CancellationToken.None });
                    if (task == null)
                    {
                        AppendLog("[ERROR] ButtonBell2Async tra ve null.");
                        return;
                    }

                    await ((System.Threading.Tasks.Task)task).ConfigureAwait(true);
                    var response = ((dynamic)task).Result;

                    AppendLog($"[TX][G6T] {BitConverter.ToString(response.TxFrame).Replace("-", " ")}");
                    AppendLog($"[RX][G6T] {BitConverter.ToString(response.RxFrame).Replace("-", " ")}");

                    if (response.IsSuccess)
                    {
                        _isButtonBell2On = true;
                        button7.Text = "Button2 ON";
                        button7.BackColor = Color.LightGreen;
                        AppendLog("[ACK][PASS] ButtonBell2 ON - G6T ACK OK");
                    }
                    else
                    {
                        AppendLog($"[ACK][FAIL] ButtonBell2 ON - Status=0x{(byte)response.Status:X2}");
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[ERROR] Button2 toggle that bai: {ex.Message}");
            }
        }

        private async Task<bool> ScanQrToSerialAsync(string qrComPort, CancellationToken ct)
        {
            if (!_qrCodeScanService.IsConnected ||
                !string.Equals(_qrCodeScanService.ConnectedComPort, qrComPort, StringComparison.OrdinalIgnoreCase))
            {
                await _qrCodeScanService.ConnectAsync(qrComPort, ct).ConfigureAwait(true);
                AppendLog($"Connect QR COM: {qrComPort} @ 9600");
            }

            AppendLog("[STEP] QR: gui trigger quet, timeout 5s");
            using var qrCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            qrCts.CancelAfter(TimeSpan.FromSeconds(5));

            try
            {
                var qrData = await _qrCodeScanService.ScanAsync(qrCts.Token).ConfigureAwait(true);
                txtSerial.Text = qrData.Value;
                AppendLog($"[QR][PASS] Serial={qrData.Value}");
                return true;
            }
            catch (TimeoutException ex)
            {
                AppendLog($"[QR][FAIL] Khong nhan duoc data QR trong 5s: {ex.Message}");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                AppendLog("[QR][FAIL] Khong nhan duoc data QR trong 5s.");
            }
            finally
            {
                try
                {
                    await _qrCodeScanService.StopScanAsync(ct).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or HardwareException)
                {
                    AppendLog($"[ERROR] QR stop scan that bai: {ex.Message}");
                }

                UpdateQrConnectButtonText();
            }

            return false;
        }

        private void radioButton8_CheckedChanged(object sender, EventArgs e)
        {

        }

        private void groupBox2_Enter(object sender, EventArgs e)
        {

        }

        private void radioButton7_CheckedChanged(object sender, EventArgs e)
        {
            UpdateSerialInputState();
        }

        private void groupBox4_Enter(object sender, EventArgs e)
        {

        }

        private void button4_Click(object sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Chon file flash_args.txt",
                Filter = "Flash args (flash_args.txt)|flash_args.txt|Text files (*.txt)|*.txt|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };

            if (!string.IsNullOrWhiteSpace(textBox1.Text))
            {
                var currentPath = textBox1.Text.Trim();
                var currentDirectory = Path.GetDirectoryName(currentPath);
                if (!string.IsNullOrWhiteSpace(currentDirectory) && Directory.Exists(currentDirectory))
                {
                    dialog.InitialDirectory = currentDirectory;
                }
            }

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            textBox1.Text = dialog.FileName;
            AppendLog($"[FLASH] Da chon file: {dialog.FileName}");
        }

        private async void button5_Click(object sender, EventArgs e)
        {
            if (_isFlashing)
            {
                return;
            }

            if (_isRunningTest)
            {
                AppendLog("[FLASH][ERROR] Dang chay test, khong the flash firmware.");
                return;
            }

            if (comboBox2.SelectedItem is not string flashComPort || string.IsNullOrWhiteSpace(flashComPort))
            {
                AppendLog("[FLASH][ERROR] Vui long chon Flash COM truoc khi nap code.");
                return;
            }

            var flashArgsPath = textBox1.Text.Trim();
            if (string.IsNullOrWhiteSpace(flashArgsPath))
            {
                AppendLog("[FLASH][ERROR] Vui long chon file flash_args.txt.");
                return;
            }

            if (!File.Exists(flashArgsPath))
            {
                AppendLog("[FLASH][ERROR] File flash_args.txt khong ton tai.");
                return;
            }

            try
            {
                _isFlashing = true;
                button5.Enabled = false;
                button4.Enabled = false;
                button6.Enabled = false;
                btnStart.Enabled = false;
                SetDeviceSelectionEnabled(false);

                AppendLog($"[FLASH] Bat dau nap code qua {flashComPort}.");
                AppendLog("[FLASH] Erase flash truoc khi nap code...");
                var request = new FirmwareProgrammingRequest
                {
                    DeviceType = _currentDeviceType,
                    FirmwarePath = flashArgsPath,
                    ProgrammerType = ProgrammerType.UartBootloader,
                    PortOrProbeId = flashComPort,
                    EraseBeforeProgram = true,  // ✅ Xóa flash trước khi nạp
                    VerifyAfterProgram = false, // ⚠️ Skip verify với ESPToolSharp (conflict với reset)
                    ResetAfterProgram = true,   // ✅ Reset sau khi flash
                };

                var progress = new Progress<FirmwareProgrammingProgress>(item =>
                {
                    if (string.IsNullOrWhiteSpace(item.Message))
                    {
                        return;
                    }

                    AppendLog(item.Percent >= 0
                        ? $"[FLASH][{item.Percent}%] {item.Message}"
                        : $"[FLASH] {item.Message}");
                });

                using var flashCts = new CancellationTokenSource();
                var result = await _firmwareProgrammingService
                    .ProgramAsync(request, progress, flashCts.Token)
                    .ConfigureAwait(true);

                AppendLog(result.IsPassed
                    ? "[FLASH][PASS] Nap code thanh cong."
                    : $"[FLASH][FAIL] {result.Message}");

                if (!result.IsPassed)
                {
                    foreach (var line in result.LogLines.TakeLast(20))
                    {
                        AppendLog($"[FLASH][LOG] {line}");
                    }
                }
            }
            catch (ArgumentException ex)
            {
                AppendLog($"[FLASH][ERROR] {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                AppendLog($"[FLASH][ERROR] {ex.Message}");
            }
            catch (IOException ex)
            {
                AppendLog($"[FLASH][ERROR] {ex.Message}");
            }
            finally
            {
                _isFlashing = false;
                button5.Enabled = true;
                button4.Enabled = true;
                button6.Enabled = true;
                btnStart.Enabled = true;
                SetDeviceSelectionEnabled(true);
            }
        }

        private async void button6_Click(object sender, EventArgs e)
        {
            try
            {
                if (comboBox2.SelectedItem is not string flashComPort || string.IsNullOrWhiteSpace(flashComPort))
                {
                    AppendLog("[FLASH][ERROR] Vui long chon Flash COM.");
                    return;
                }

                button6.Enabled = false;
                AppendLog($"[FLASH] Kiem tra Flash COM: {flashComPort}");
                await _flashComPortService.CheckAvailableAsync(flashComPort).ConfigureAwait(true);
                AppendLog($"[FLASH] Flash COM san sang: {flashComPort}");
            }
            catch (ArgumentException ex)
            {
                AppendLog($"[FLASH][ERROR] {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                AppendLog($"[FLASH][ERROR] {ex.Message}");
            }
            catch (OperationCanceledException)
            {
                AppendLog("[FLASH] Kiem tra Flash COM bi huy.");
            }
            finally
            {
                button6.Enabled = true;
            }
        }

        private void label1_Click_1(object sender, EventArgs e)
        {

        }

        private void pnlCamera_Paint_1(object sender, PaintEventArgs e)
        {

        }

        // ================= BUTTON 8: RFP FLASH TOGGLE =================
        private void button8_Click(object sender, EventArgs e)
        {
            // Toggle RFP Flash Automation state
            _isRfpFlashEnabled = !_isRfpFlashEnabled;

            // Update button appearance based on state
            if (_isRfpFlashEnabled)
            {
                button8.BackColor = Color.LimeGreen;
                button8.Text = "RFP Flash (ON)";
                AppendLog("[RFP] RFP Flash Automation đã BẬT - Sẽ nạp code tự động trước khi test.");
            }
            else
            {
                button8.BackColor = SystemColors.Control;
                button8.Text = "RFP Flash (OFF)";
                AppendLog("[RFP] RFP Flash Automation đã TẮT - Sẽ chạy flow test bình thường.");
            }
        }
    }
}
