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
        private readonly IRfpFlashAutomationService _rfpFlashService; // 🆕 RFP Flash Automation
        private CameraPreviewControl _cameraPreview;
        private readonly Dictionary<string, Label> _testStatusLabels = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> _testStatusLeds = new(StringComparer.OrdinalIgnoreCase);
        private string _currentDeviceType = "smoke";
        private bool _isRunningTest;
        private bool _isFlashing;
        private bool _powerAckPassed;
        private TestFlowStatus? _testFlowStatus;
        private CancellationTokenSource? _testCts;
        private readonly System.Windows.Forms.Timer _comPortRefreshTimer = new();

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
            _rfpFlashService = null!; // 🆕 RFP Flash Automation
            _cameraPreview = null!;
        }

        public Mainform(
            ICameraPreviewAppService cameraPreviewService,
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
            IRfpFlashAutomationService rfpFlashService) // 🆕 RFP Flash Automation
        {
            InitializeComponent();

            _cameraPreviewService = cameraPreviewService;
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
            _rfpFlashService = rfpFlashService; // 🆕 RFP Flash Automation

            _cameraPreview = new CameraPreviewControl(_cameraPreviewService, _roiSettingsService);
            _cameraPreview.Dock = DockStyle.Fill;
            pnlCamera.Controls.Add(_cameraPreview);

            KeyPreview = true;
            KeyDown += Mainform_KeyDown;

            _comPortRefreshTimer.Interval = 500;
            _comPortRefreshTimer.Tick += ComPortRefreshTimer_Tick;
            Shown += Mainform_Shown;
        }

        private ISmokeDeviceTestService ActiveDeviceTestService =>
            _currentDeviceType.Equals("heat", StringComparison.OrdinalIgnoreCase)
                ? _heatDeviceTestService
                : _currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase)
                    ? _bellDeviceTestService
                    : _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase)
                        ? _buttonDeviceTestService
                        : _smokeDeviceTestService;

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
                _cameraPreview.SetRoi1Detected(false);
                foreach (var testName in GetCurrentDeviceTestNames())
                {
                    SetTestRunning(testName);
                }

                // reset ACK trackers
                _powerAckPassed = false;

                AppendLog($"=== START TEST: {_currentDeviceType.ToUpperInvariant()} ===");
                if (radioButton7.Checked && comboBox1.SelectedItem is string selectedQrComPort)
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
                // 🆕 RFP FLASH AUTOMATION (Button, Smoke, Heat)
                // ========================================
                if (_currentDeviceType is "button" or "smoke" or "heat")
                {
                    AppendLog($"[RFP-FLASH] Bắt đầu nạp code RFP cho {_currentDeviceType}...");

                    var roi1 = ToRoiRegion(_cameraPreview.GetRoi1SourceRect());
                    var buttonRois = _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase)
                        ? _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList()
                        : null;
                    var progress = new Progress<string>(HandleProgressLog);

                    var flashResult = await _rfpFlashService.FlashAndVerifyAsync(
                        _currentDeviceType,
                        g6tComPort,
                        roi1,
                        buttonRois,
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
                    // Run post-flash tests:
                    //   Button  → RunButtonAndLoraTestsAsync  (ActivateTheButton 0x07 + Lora)
                    //   Smoke/Heat → RunAfterFlashAsync       (TestButton 0x02 + UART + Calib + Lora + ReadValue)
                    // ========================================
                    var roi1ForButton = ToRoiRegion(_cameraPreview.GetRoi1SourceRect());
                    var buttonRoisForButton = _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList();
                    var progressForButton = new Progress<string>(HandleProgressLog);

                    IReadOnlyList<TestStepResult> buttonLoraResults;
                    if (_currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase))
                    {
                        buttonLoraResults = await _buttonDeviceTestService.RunButtonAndLoraTestsAsync(
                            g6tComPort,
                            detectorComPort,
                            roi1ForButton,
                            buttonRoisForButton,
                            progressForButton,
                            ct).ConfigureAwait(true);
                    }
                    else
                    {
                        // smoke / heat: skip ActivateTheButton, run TestButton(0x02) → UART → Calib → Lora → ReadValue
                        buttonLoraResults = await ActiveDeviceTestService.RunAfterFlashAsync(
                            g6tComPort,
                            detectorComPort,
                            _currentDeviceType,
                            progressForButton,
                            ct).ConfigureAwait(true);
                    }

                    var rfpAllStepResults = rfpFlashResults.Concat(buttonLoraResults).ToList();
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
                        rfpRestoreResults = await ActiveDeviceTestService.SendResetAsync(g6tComPort, new Progress<string>(AppendLog), ct).ConfigureAwait(true);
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
                var roi1ForTest = ToRoiRegion(_cameraPreview.GetRoi1SourceRect());
                var buttonRoisForTest = _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase) ||
                    _currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase)
                    ? _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList()
                    : null;
                var progressForTest = new Progress<string>(HandleProgressLog);
                var stepResults = await ActiveDeviceTestService.RunStartSequenceAsync(g6tComPort, detectorComPort, roi1ForTest, _currentDeviceType, buttonRoisForTest, progressForTest, ct).ConfigureAwait(true);

                var finalStepResults = stepResults
                    .GroupBy(step => step.StepName, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.Last())
                    .ToList();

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
                // After UI shows final result, explicitly call Reset sequence to ensure TX occurs after result
                try
                {
                    await Task.Delay(200).ConfigureAwait(true); // give UI moment to render
                    restoreStepResults = await ActiveDeviceTestService.SendResetAsync(g6tComPort, new Progress<string>(AppendLog), ct).ConfigureAwait(true);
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

        private void SetTestFlowStatus(TestFlowStatus status)
        {
            _testFlowStatus = status;
            pnlStatus.Invalidate();
        }

        private void StartCameraPreview()
        {
            if (_cameraPreviewService.IsRunning) return;

            _cameraPreview.StartPreview();
            //btnStart.Enabled = false;
            //btnStop.Enabled = true;   // n?u c� btnStop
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

        private void radioButton2_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton2.Checked)
            {
                _currentDeviceType = "smoke";
                _cameraPreview.ApplyDeviceRoiLayout(_currentDeviceType);
                ShowTestCasesForDevice(_currentDeviceType);
            }
        }

        private void radioButton3_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton3.Checked)
            {
                _currentDeviceType = "heat";
                _cameraPreview.ApplyDeviceRoiLayout(_currentDeviceType);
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
                _cameraPreview.ApplyDeviceRoiLayout(_currentDeviceType);
                ShowTestCasesForDevice(_currentDeviceType);
            }
        }

        private void radioButton5_CheckedChanged(object sender, EventArgs e)
        {
            if (_isRunningTest)
            {
                return;
            }

            if (radioButton5.Checked)
            {
                _currentDeviceType = "button";
                _cameraPreview.ApplyDeviceRoiLayout(_currentDeviceType);
                ShowTestCasesForDevice(_currentDeviceType);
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
            foreach (var test in testCases)
            {
                var y = 25 + index * 28;

                var nameLabel = new Label
                {
                    Text = test.Name,
                    Location = new Point(20, y),
                    AutoSize = true,
                };

                var led = new Panel
                {
                    BackColor = Color.Gray,
                    Size = new Size(15, 15),
                    Location = new Point(250, y),
                    Name = $"led_{index}",
                };

                var statusLabel = new Label
                {
                    Text = "PENDING",
                    ForeColor = Color.DimGray,
                    Location = new Point(280, y - 2),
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
            var requiredHeight = 25 + testCases.Count * 28 + 15;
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

            _cameraPreview?.StopPreview();
            (_cameraPreviewService as IDisposable)?.Dispose();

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
                _cameraPreview.SetRoi1Detected(false);
                _cameraPreview.SetRoi2Detected(false);
                _cameraPreview.SetRoi3Detected(false);
                return;
            }

            if (message.Equals("[ROI1][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                _cameraPreview.SetRoi1Detected(true);
                if (UsesMultiRoiLayout(_currentDeviceType))
                {
                    _cameraPreview.SetRoi2Detected(true);
                    _cameraPreview.SetRoi3Detected(true);
                }

                return;
            }

            if (UsesMultiRoiLayout(_currentDeviceType) &&
                message.StartsWith("[ROI]", StringComparison.OrdinalIgnoreCase))
            {
                UpdateButtonRoiIndicators(message);
            }

            // Update test result indicators based on realtime progress messages
            if (message.StartsWith("[SENDING]", StringComparison.OrdinalIgnoreCase) ||
                message.StartsWith("[WAITING]", StringComparison.OrdinalIgnoreCase))
            {
                // format: [SENDING] <StepName> -> <Port>
                // extract full step name between the bracket and '->' to support multi-word names
                var idx = message.IndexOf(']');
                if (idx >= 0 && idx + 1 < message.Length)
                {
                    var after = message[(idx + 1)..].Trim();
                    var arrowIdx = after.IndexOf("->", StringComparison.Ordinal);
                    var stepNameFull = arrowIdx >= 0 ? after.Substring(0, arrowIdx).Trim() : after;

                    if (stepNameFull.IndexOf("LED", StringComparison.OrdinalIgnoreCase) >= 0 || message.Contains("LED", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("LED Test");
                    }

                    if (stepNameFull.IndexOf("Button", StringComparison.OrdinalIgnoreCase) >= 0 || message.Contains("Button", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("Button Test");
                    }

                    if (stepNameFull.IndexOf("Lora", StringComparison.OrdinalIgnoreCase) >= 0 || message.Contains("Lora", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("Lora Test");
                    }

                    if (stepNameFull.IndexOf("Read Value", StringComparison.OrdinalIgnoreCase) >= 0 || message.Contains("Read Value", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning("Read Value Test");
                    }

                    // Bell device test steps - set running based on step name
                    if (_currentDeviceType.Equals("bell", StringComparison.OrdinalIgnoreCase))
                    {
                        SetTestRunning(stepNameFull);
                    }
                }
            }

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

            if (message.Contains("LED Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestPassed("LED Test");
            }

            if (message.Contains("LED Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestFailed("LED Test");
            }

            // LED Test result: only change indicator if Power ACK is successful
            if ((message.Contains("[ROI1][PASS]", StringComparison.OrdinalIgnoreCase) || (message.Contains("LED ROI Detect", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase)))
                && _powerAckPassed)
            {
                SetTestPassed("LED Test");
            }

            if ((message.Contains("[ACK][FAIL] LED", StringComparison.OrdinalIgnoreCase) || (message.Contains("LED ROI Detect", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase)))
                && _powerAckPassed)
            {
                SetTestFailed("LED Test");
            }

            if (message.Contains("Button Test", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("[ACK][PASS]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestPassed("Button Test");
            }

            if (message.Contains("Button Test", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("[ACK][FAIL]", StringComparison.OrdinalIgnoreCase))
            {
                SetTestFailed("Button Test");
            }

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

            if (message.Contains("[ACK][PASS] Lora", StringComparison.OrdinalIgnoreCase) || message.Contains("Lora Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]"))
            {
                SetTestPassed("Lora Test");
            }

            if (message.Contains("[ACK][FAIL] Lora", StringComparison.OrdinalIgnoreCase) || message.Contains("Lora Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]"))
            {
                SetTestFailed("Lora Test");
            }

            if (message.Contains("[ACK][PASS] Read Value", StringComparison.OrdinalIgnoreCase) || message.Contains("Read Value Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][PASS]"))
            {
                SetTestPassed("Read Value Test");
            }

            if (message.Contains("[ACK][FAIL] Read Value", StringComparison.OrdinalIgnoreCase) || message.Contains("Read Value Test", StringComparison.OrdinalIgnoreCase) && message.Contains("[ACK][FAIL]"))
            {
                SetTestFailed("Read Value Test");
            }

            // ========================================
            // Bell device test step indicators
            // ========================================
            UpdateBellTestStepIndicator(message, "Device ID");
            UpdateBellTestStepIndicator(message, "Chip ID");
            UpdateBellTestStepIndicator(message, "Firmware Version");
            UpdateBellTestStepIndicator(message, "Server Config");
            UpdateBellTestStepIndicator(message, "Time Valid");
            UpdateBellTestStepIndicator(message, "Buzzer Self Test");
            UpdateBellTestStepIndicator(message, "Buzzer Test");
            UpdateBellTestStepIndicator(message, "Relay Self Test");
            UpdateBellTestStepIndicator(message, "Button Idle");
            UpdateBellTestStepIndicator(message, "Power Source");
            UpdateBellTestStepIndicator(message, "NTC Test");
            UpdateBellTestStepIndicator(message, "Relay ON");
            UpdateBellTestStepIndicator(message, "Relay OFF");

            AppendLog(message);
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
        }

        private void UpdateButtonRoiIndicators(string message)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated || _cameraPreview == null)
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
            button2.Text = ActiveDeviceTestService.IsConnected ? "G6T Disconnect" : "G6T Connect";
        }

        private void UpdateDetectorConnectButtonText()
        {
            button3.Text = ActiveDeviceTestService.IsDetectorConnected ? "DT Disconnect" : "DT Connect";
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

        private void SetTestRunning(string testName)
        {
            // Guard against disposed or closing form
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(() => SetTestRunning(testName));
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
                    led.BackColor = Color.Gray;
            }

            if (_testStatusLabels.TryGetValue(testName, out var status))
            {
                if (!status.IsDisposed && status.IsHandleCreated)
                {
                    status.Text = "RUNNING";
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
                    led.BackColor = Color.Lime;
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
                var request = new FirmwareProgrammingRequest
                {
                    DeviceType = _currentDeviceType,
                    FirmwarePath = flashArgsPath,
                    ProgrammerType = ProgrammerType.UartBootloader,
                    PortOrProbeId = flashComPort,
                    EraseBeforeProgram = false,
                    VerifyAfterProgram = true,
                    ResetAfterProgram = true,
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
    }
}
