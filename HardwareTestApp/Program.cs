using System;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Application.Services;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using FCT.G6T.HAL.Serial;
using FCT.G6T.Infrastructure.Camera;
using FCT.G6T.Infrastructure.Configuration;
using FCT.G6T.Infrastructure.Logging;
using FCT.G6T.Infrastructure.Programming;
using FCT.G6T.Infrastructure.Serial;
using FCT.G6T.Infrastructure.Automation; // 🆕 RFP Automation
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FCT.G6T
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

            var baseDirectory = AppContext.BaseDirectory;
            var configuration = BuildConfiguration(baseDirectory);

            var serialSettings = configuration.GetSection("Serial").Get<SerialSettings>() ?? new SerialSettings();
            var testTimeouts = configuration.GetSection("TestTimeouts").Get<TestTimeoutSettings>() ?? new TestTimeoutSettings();
            var cameraRuntime = configuration.GetSection("CameraRuntime").Get<CameraRuntimeSettings>() ?? new CameraRuntimeSettings();

            var cameraConfig = LoadCameraConfig(baseDirectory);
            var bellCameraConfig = LoadBellCameraConfig(baseDirectory);
            var bellWifiConfig = LoadBellWifiConfig(baseDirectory);
            var services = new ServiceCollection();

            services.AddLogging(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Information);
            });

            services.AddSingleton(cameraConfig);
            services.AddSingleton(bellCameraConfig);
            services.AddSingleton(bellWifiConfig);
            services.AddSingleton<IComPortProvider, ComPortProvider>();
            
            // Camera service cho Smoke, Heat, Button (single camera)
            services.AddSingleton<ICameraService>(sp =>
            {
                var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
                var logger = loggerFactory.CreateLogger("CameraServiceFactory");
                return CameraServiceFactory.Create(cameraConfig, cameraRuntime, logger);
            });
            services.AddSingleton<ICameraPreviewAppService, CameraPreviewAppService>();
            
            // Bell Dual Camera Service (2 cameras)
            services.AddSingleton<IBellDualCameraService>(sp =>
            {
                var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
                var logger = sp.GetRequiredService<ILogger<BellDualCameraService>>();
                
                // Create 2 separate camera services for Bell
                var camera1Logger = loggerFactory.CreateLogger("BellCamera1");
                var camera2Logger = loggerFactory.CreateLogger("BellCamera2");
                
                var camera1Service = CameraServiceFactory.Create(bellCameraConfig.Camera1, cameraRuntime, camera1Logger);
                var camera2Service = CameraServiceFactory.Create(bellCameraConfig.Camera2, cameraRuntime, camera2Logger);
                
                var camera1Preview = new CameraPreviewAppService(camera1Service, bellCameraConfig.Camera1);
                var camera2Preview = new CameraPreviewAppService(camera2Service, bellCameraConfig.Camera2);
                
                return new BellDualCameraService(camera1Preview, camera2Preview, logger);
            });
            
            services.AddSingleton<ILedDetectionService, LedDetectionService>();

            services.AddTransient<ISerialPortWrapper>(_ =>
                new SerialPortWrapper());
            services.AddSingleton<ISerialPortProbe, SerialPortProbe>();
            services.AddSingleton<IFlashComPortService, FlashComPortService>();
            services.AddSingleton<IG6TAdapter>(sp =>
                new G6TAdapter(
                    sp.GetRequiredService<ISerialPortWrapper>(),
                    sp.GetRequiredService<ILogger<G6TAdapter>>(),
                    TimeSpan.FromSeconds(serialSettings.FrameAckTimeoutSeconds),
                    serialSettings.FrameRetryCount));
            services.AddSingleton<IDetectorAdapter>(sp =>
                new DetectorAdapter(
                    sp.GetRequiredService<ISerialPortWrapper>(),
                    sp.GetRequiredService<ILogger<DetectorAdapter>>(),
                    TimeSpan.FromSeconds(serialSettings.DetectorAckTimeoutSeconds),
                    serialSettings.DetectorRetryCount));
            services.AddSingleton<ILightBellAdapter>(sp =>
                new LightBellAdapter(
                    sp.GetRequiredService<ISerialPortWrapper>(),
                    sp.GetRequiredService<ILogger<LightBellAdapter>>(),
                    TimeSpan.FromSeconds(serialSettings.BellAckTimeoutSeconds),
                    serialSettings.DetectorRetryCount));
            services.AddSingleton<IQrCodeReaderAdapter>(sp =>
                new QrCodeReaderAdapter(
                    sp.GetRequiredService<ISerialPortWrapper>(),
                    sp.GetRequiredService<ILogger<QrCodeReaderAdapter>>(),
                    TimeSpan.FromSeconds(serialSettings.QrReadTimeoutSeconds),
                    serialSettings.QrBaudRate));
            services.AddSingleton<IQrCodeScanService, QrCodeScanService>();
            services.AddSingleton<BellRS485Service>();
            services.AddSingleton<IHardwareTraceService, HardwareTraceService>();
            services.AddSingleton<IFirmwareProgrammer, StLinkProgrammer>();
            services.AddSingleton<IFirmwareProgrammer, JLinkProgrammer>();
            services.AddSingleton<IFirmwareProgrammer, UartBootloaderProgrammer>();
            services.AddSingleton<IFirmwareProgrammer, UsbDfuProgrammer>();
            services.AddSingleton<IFirmwareProgrammingService, FirmwareProgrammingService>();
            services.AddSingleton<IFirmwareProfileProvider>(_ =>
                new JsonFirmwareProfileProvider(Path.Combine(baseDirectory, "config", "firmware-programming.json")));
            services.AddSingleton<IRoiSettingsService>(_ =>
                new JsonRoiSettingsService(Path.Combine(baseDirectory, "config", "roi-settings.json")));
            services.AddSingleton<ILedColorThresholdProvider>(_ =>
                new JsonLedColorThresholdProvider(Path.Combine(baseDirectory, "config", "led-color-thresholds.json")));
            services.AddSingleton<TestOrchestrator>();
            services.AddSingleton<ISmokeDeviceTestService>(sp =>
                new SmokeDeviceTestService(
                    sp.GetRequiredService<TestOrchestrator>(),
                    sp.GetRequiredService<IG6TAdapter>(),
                    sp.GetRequiredService<IDetectorAdapter>(),
                    sp.GetRequiredService<ICameraPreviewAppService>(),
                    sp.GetRequiredService<ILedDetectionService>(),
                    sp.GetRequiredService<ILogger<SmokeDeviceTestService>>(),
                    serialSettings.G6tBaudRate,
                    serialSettings.DetectorBaudRate,
                    TimeSpan.FromSeconds(testTimeouts.CommandAckTimeoutSeconds),
                    TimeSpan.FromSeconds(serialSettings.DetectorAckTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.LedDetectTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.ButtonTestTimeoutSeconds),
                    TimeSpan.FromMilliseconds(testTimeouts.LedDetectPollDelayMs),
                    sp.GetRequiredService<ITestLogService>()));
            services.AddSingleton<IHeatDeviceTestService>(sp =>
                new HeatDeviceTestService(
                    sp.GetRequiredService<TestOrchestrator>(),
                    sp.GetRequiredService<IG6TAdapter>(),
                    sp.GetRequiredService<IDetectorAdapter>(),
                    sp.GetRequiredService<ICameraPreviewAppService>(),
                    sp.GetRequiredService<ILedDetectionService>(),
                    sp.GetRequiredService<ILogger<SmokeDeviceTestService>>(),
                    serialSettings.G6tBaudRate,
                    serialSettings.DetectorBaudRate,
                    TimeSpan.FromSeconds(testTimeouts.CommandAckTimeoutSeconds),
                    TimeSpan.FromSeconds(serialSettings.DetectorAckTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.LedDetectTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.ButtonTestTimeoutSeconds),
                    TimeSpan.FromMilliseconds(testTimeouts.LedDetectPollDelayMs),
                    sp.GetRequiredService<ITestLogService>()));
            services.AddSingleton<IButtonDeviceTestService>(sp =>
                new ButtonDeviceTestService(
                    sp.GetRequiredService<TestOrchestrator>(),
                    sp.GetRequiredService<IG6TAdapter>(),
                    sp.GetRequiredService<IDetectorAdapter>(),
                    sp.GetRequiredService<ICameraPreviewAppService>(),
                    sp.GetRequiredService<ILedDetectionService>(),
                    sp.GetRequiredService<ILogger<ButtonDeviceTestService>>(),
                    serialSettings.G6tBaudRate,
                    serialSettings.DetectorBaudRate,
                    TimeSpan.FromSeconds(testTimeouts.CommandAckTimeoutSeconds),
                    TimeSpan.FromSeconds(serialSettings.DetectorAckTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.LedDetectTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.ButtonTestTimeoutSeconds),
                    TimeSpan.FromMilliseconds(testTimeouts.LedDetectPollDelayMs),
                    sp.GetRequiredService<ITestLogService>()));
            services.AddSingleton<IBellDeviceTestService>(sp =>
                new BellDeviceTestService(
                    sp.GetRequiredService<TestOrchestrator>(),
                    sp.GetRequiredService<IG6TAdapter>(),
                    sp.GetRequiredService<IDetectorAdapter>(),
                    sp.GetRequiredService<ICameraPreviewAppService>(),
                    sp.GetRequiredService<ILedDetectionService>(),
                    sp.GetRequiredService<IQrCodeScanService>(),
                    sp.GetRequiredService<ILogger<BellDeviceTestService>>(),
                    serialSettings.G6tBaudRate,
                    serialSettings.DetectorBaudRate,
                    TimeSpan.FromSeconds(testTimeouts.BellCommandAckTimeoutSeconds),
                    TimeSpan.FromSeconds(serialSettings.BellAckTimeoutSeconds),
                    TimeSpan.FromSeconds(testTimeouts.LedDetectTimeoutSeconds),
                    TimeSpan.FromMilliseconds(testTimeouts.LedDetectPollDelayMs),
                    sp.GetRequiredService<BellRS485Service>(),
                    sp.GetRequiredService<BellWifiConfig>()));

            services.AddSingleton<ITestCaseProvider>(_ =>
                new JsonTestCaseProvider(Path.Combine(baseDirectory, "config")));
            services.AddSingleton<IDeviceTestLogWriter, DeviceTestLogWriter>();
            
            // ========================================
            // 🆕 Test Log Service - ghi log vào file log.txt
            // ========================================
            services.AddSingleton<ITestLogService>(_ =>
                new TestLogService(Path.Combine(baseDirectory, "logs")));

            // ========================================
            // 🆕 RFP Flash Automation Services (Button, Smoke, Heat)
            // ========================================
            services.AddSingleton<FCT.G6T.Infrastructure.Automation.WindowsApiWrapper>();
            services.AddSingleton<IRfpWindowAutomation, FCT.G6T.Infrastructure.Automation.RfpWindowAutomation>();
            services.AddSingleton<IRfpFlashLedDetectionService, RfpFlashLedDetectionService>();
            services.AddSingleton<IRfpFlashAutomationService, RfpFlashAutomationService>();

            // Load RFP configuration
            var rfpConfig = configuration.GetSection("RfpAutomation").Get<RfpAutomationConfig>() ?? new RfpAutomationConfig();
            services.AddSingleton(Microsoft.Extensions.Options.Options.Create(rfpConfig));

            services.AddSingleton<Presentation.Forms.Mainform>();

            using var serviceProvider = services.BuildServiceProvider();
            var mainForm = serviceProvider.GetRequiredService<Presentation.Forms.Mainform>();
            System.Windows.Forms.Application.Run(mainForm);
        }

        private static IConfiguration BuildConfiguration(string baseDirectory)
        {
            return new ConfigurationBuilder()
                .SetBasePath(baseDirectory)
                .AddJsonFile(Path.Combine("config", "appsettings.json"), optional: false, reloadOnChange: false)
                .Build();
        }

        private static CameraConfig LoadCameraConfig(string baseDirectory)
        {
            var configPath = Path.Combine(baseDirectory, "config", "camera.json");
            if (!File.Exists(configPath))
            {
                throw new FileNotFoundException($"Không tìm thấy file cấu hình camera: {configPath}");
            }

            var json = File.ReadAllText(configPath);
            var cameraConfig = JsonSerializer.Deserialize<CameraConfig>(json);
            if (cameraConfig is null)
            {
                throw new InvalidOperationException("File cấu hình camera không hợp lệ.");
            }

            return cameraConfig;
        }

        private static BellCameraConfig LoadBellCameraConfig(string baseDirectory)
        {
            var configPath = Path.Combine(baseDirectory, "config", "bell-camera.json");
            if (!File.Exists(configPath))
            {
                throw new FileNotFoundException($"Không tìm thấy file cấu hình Bell camera: {configPath}");
            }

            var json = File.ReadAllText(configPath);
            var bellCameraConfig = JsonSerializer.Deserialize<BellCameraConfig>(json);
            if (bellCameraConfig is null)
            {
                throw new InvalidOperationException("File cấu hình Bell camera không hợp lệ.");
            }

            return bellCameraConfig;
        }

        private static BellWifiConfig LoadBellWifiConfig(string baseDirectory)
        {
            var configPath = Path.Combine(baseDirectory, "config", "bell-wifi-config.json");
            if (!File.Exists(configPath))
            {
                throw new FileNotFoundException($"Khong tim thay file cau hinh Bell WiFi: {configPath}");
            }

            var json = File.ReadAllText(configPath);
            var bellWifiConfig = JsonSerializer.Deserialize<BellWifiConfig>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (bellWifiConfig is null)
            {
                throw new InvalidOperationException("File cau hinh Bell WiFi khong hop le.");
            }

            return bellWifiConfig;
        }
    }
}

