using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Exceptions;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FCT.G6T.Application.Services;

public class BellDeviceTestService : IBellDeviceTestService
{
    private readonly int _detectorBaudRate;
    private readonly TimeSpan _detectorAckTimeout;
    private readonly ILightBellAdapter _lightBellAdapter;
    private readonly ILogger<BellDeviceTestService> _logger;

    public BellDeviceTestService(
        ILightBellAdapter lightBellAdapter,
        ILogger<BellDeviceTestService> logger,
        int detectorBaudRate,
        TimeSpan detectorAckTimeout)
    {
        _lightBellAdapter = lightBellAdapter;
        _logger = logger;
        _detectorBaudRate = detectorBaudRate;
        _detectorAckTimeout = detectorAckTimeout;
    }

    public bool IsConnected => false;
    public bool IsDetectorConnected => _lightBellAdapter.IsConnected;

    public Task ConnectAsync(string g6tComPort, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }

    public Task ConnectDetectorAsync(string detectorComPort, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chua chon DT COM.", nameof(detectorComPort));
        }

        return _lightBellAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct);
    }

    public Task DisconnectDetectorAsync(CancellationToken ct = default)
    {
        return _lightBellAdapter.DisconnectAsync(ct);
    }

    public async Task<IReadOnlyList<TestStepResult>> RunStartSequenceAsync(
        string g6tComPort,
        string detectorComPort,
        RoiRegion roi1,
        string deviceType,
        IReadOnlyList<RoiRegion>? buttonRois = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var results = new List<TestStepResult>();

        if (string.IsNullOrWhiteSpace(detectorComPort))
        {
            throw new ArgumentException("Chua chon DT COM.", nameof(detectorComPort));
        }

        if (!_lightBellAdapter.IsConnected)
        {
            try
            {
                await _lightBellAdapter.ConnectAsync(detectorComPort, _detectorBaudRate, ct).ConfigureAwait(false);
                progress?.Report($"[STEP] Ket noi DT COM: {detectorComPort}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or HardwareException or UnauthorizedAccessException or IOException)
            {
                var message = $"[ACK][FAIL] DT COM - Khong mo duoc {detectorComPort}: {ex.Message}";
                progress?.Report(message);
                results.Add(new TestStepResult
                {
                    StepName = "DT COM",
                    IsPassed = false,
                    Message = message,
                });
                return results;
            }
        }
        else
        {
            progress?.Report($"[STEP] DT COM da ket noi: {_lightBellAdapter.ConnectedComPort}");
        }

        progress?.Report($"[STEP] Lora Test: gui GL302A RUN_SINGLE_TEST 0x40 toi chuong den, cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s moi lan");
        var loraResult = await ExecuteDetectorReadStepAsync(
            stepName: "Lora Test",
            readFunc: token => _lightBellAdapter.RunSingleTestAsync(Gl302AProductionTestId.LoraRfPeer, null, null, token),
            validateFunc: ValidateLightBellTestResponse,
            progress: progress,
            ct: ct).ConfigureAwait(false);
        results.Add(loraResult);

        return results;
    }

    public Task<IReadOnlyList<TestStepResult>> SendResetAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        IReadOnlyList<TestStepResult> results = Array.Empty<TestStepResult>();
        return Task.FromResult(results);
    }

    public Task PrepareOnConnectAsync(string g6tComPort, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }

    private async Task<TestStepResult> ExecuteDetectorReadStepAsync(
        string stepName,
        Func<CancellationToken, Task<Gl302AResponse>> readFunc,
        Func<Gl302AResponse, bool>? validateFunc,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report($"[SENDING] {stepName} -> {_lightBellAdapter.ConnectedComPort}");
            progress?.Report($"[WAITING] {stepName} - cho phan hoi {_detectorAckTimeout.TotalSeconds:0.#}s");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_detectorAckTimeout);

            var response = await readFunc(timeoutCts.Token).ConfigureAwait(false);
            var passed = validateFunc?.Invoke(response) ?? true;
            var statusText = passed ? "PASS" : "FAIL";
            var message =
                $"[PORT][{response.ComPort}] IsOpen={_lightBellAdapter.IsConnected}{Environment.NewLine}" +
                $"[TX][{response.ComPort}] {ToHex(response.TxFrame)}{Environment.NewLine}" +
                $"[RX][{response.ComPort}] {ToHex(response.RxFrame)}{Environment.NewLine}" +
                $"[ACK][{statusText}] {stepName} - Status={response.Status}, Command={response.Command}{FormatLightBellReport(response)}";
            if (response.TraceLines.Count > 0)
            {
                message += Environment.NewLine + string.Join(
                    Environment.NewLine,
                    response.TraceLines.Select(line => $"[TRACE] {line}"));
            }

            _logger.LogInformation("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = passed,
                Message = message,
            };
        }
        catch (OperationCanceledException)
        {
            var message = ct.IsCancellationRequested
                ? $"[ACK][FAIL] {stepName} - canceled"
                : $"[ACK][FAIL] {stepName} - timeout";
            _logger.LogWarning("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
        catch (Exception ex) when (ex is TimeoutException || ex is InvalidDataException || ex is InvalidOperationException)
        {
            var message = BuildInvalidFrameLog(stepName, ex.Message);
            _logger.LogWarning("{Message}", message);
            progress?.Report(message);
            return new TestStepResult
            {
                StepName = stepName,
                IsPassed = false,
                Message = message,
            };
        }
    }

    private static bool ValidateLightBellTestResponse(Gl302AResponse response)
    {
        if (response.Status != Gl302AResponseStatus.Success)
        {
            return false;
        }

        return response.TestReport is null || response.TestReport.Status == Gl302ATestResultStatus.Pass;
    }

    private static string ToHex(byte[] data)
    {
        if (data is null || data.Length == 0)
        {
            return "<empty>";
        }

        return string.Join(" ", data.Select(x => x.ToString("X2")));
    }

    private static string FormatDetectorValue(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "<empty>";
        }

        var builder = new System.Text.StringBuilder();
        foreach (var ch in value)
        {
            builder.Append(ch == (char)1 ? "<SOH>" : ch);
        }

        return builder.ToString();
    }

    private static string FormatLightBellReport(Gl302AResponse response)
    {
        if (response.TestReport is null)
        {
            return response.EncryptedPayload.Length > 0 && response.Payload.Length == 0
                ? ", Report=<encrypted>"
                : string.Empty;
        }

        var report = response.TestReport;
        return $", TestId=0x{report.TestId:X2}, Result={report.Status}, Name={report.Name}, Detail={report.Detail}";
    }

    private static string BuildInvalidFrameLog(string stepName, string rawError)
    {
        var parts = rawError.Split(" | ", StringSplitOptions.RemoveEmptyEntries);

        var tx = parts.FirstOrDefault(x => x.TrimStart().StartsWith("[TX]", StringComparison.OrdinalIgnoreCase));
        var rx = parts.FirstOrDefault(x => x.TrimStart().StartsWith("[RX]", StringComparison.OrdinalIgnoreCase));
        var portState = parts.FirstOrDefault(x => x.TrimStart().StartsWith("[PORT]", StringComparison.OrdinalIgnoreCase));

        var reasonParts = parts.Where(x =>
            !x.TrimStart().StartsWith("[TX]", StringComparison.OrdinalIgnoreCase) &&
            !x.TrimStart().StartsWith("[RX]", StringComparison.OrdinalIgnoreCase) &&
            !x.TrimStart().StartsWith("[PORT]", StringComparison.OrdinalIgnoreCase));

        var reason = string.Join(" | ", reasonParts);
        if (string.IsNullOrWhiteSpace(reason))
        {
            reason = "Frame khong hop le.";
        }

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(tx))
        {
            lines.Add(tx.Trim());
        }

        if (!string.IsNullOrWhiteSpace(portState))
        {
            lines.Add(portState.Trim());
        }

        if (!string.IsNullOrWhiteSpace(rx))
        {
            lines.Add(rx.Trim());
        }

        lines.Add($"[ACK][FAIL] {stepName} - {reason.Trim()}");
        return string.Join(Environment.NewLine, lines);
    }
}
