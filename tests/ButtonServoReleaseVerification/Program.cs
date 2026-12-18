using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Application.Services;
using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using FCT.G6T.HAL.Serial;
using FCT.G6T.Infrastructure.Serial;
using Microsoft.Extensions.Logging.Abstractions;

await VerifyAsync("normal", expectedPass: true, expectedReleases: 1);
await VerifyAsync("no-blink", expectedPass: false, expectedReleases: 1);
await VerifyAsync("press-failed", expectedPass: false, expectedReleases: 1);
await VerifyAsync("press-timeout", expectedPass: false, expectedReleases: 1);
await VerifyAsync("release-timeout-once", expectedPass: true, expectedReleases: 2);
await VerifyAsync("release-failed-once", expectedPass: true, expectedReleases: 2);
await VerifyAsync("release-always-fails", expectedPass: false, expectedReleases: 2);
await VerifyAsync("canceled", expectedPass: false, expectedReleases: 1);
await VerifyAsync("camera-failed", expectedPass: false, expectedReleases: 1);
await VerifyServoFramesAsync();

static async Task VerifyServoFramesAsync()
{
    var sent = new List<string>();
    var diagnostics = new List<string>();
    var serial = Proxy<ISerialPortWrapper>((method, arguments) =>
    {
        if (method.Name == nameof(ISerialPortWrapper.SendAsync))
        {
            sent.Add(Convert.ToHexString((byte[])arguments[0]!));
            return Task.CompletedTask;
        }
        if (method.Name == nameof(ISerialPortWrapper.ReceiveAsync))
            return Task.FromResult(Convert.FromHexString("1F2F3FFF010806E0"));
        return DefaultResult(method);
    });
    using var adapter = new G6TAdapter(serial, NullLogger<G6TAdapter>.Instance, TimeSpan.FromSeconds(3), 0);
    await adapter.SetButtonServoAsync(true, onDiagnostic: diagnostics.Add);
    await adapter.SetButtonServoAsync(false, onDiagnostic: diagnostics.Add);
    if (!sent.SequenceEqual(new[] { "1F2F3FFF00080101E7", "1F2F3FFF00080100E6" }))
        throw new Exception("Servo TX frame regression");
    if (diagnostics.Count(line => line.Contains("Servo TX")) != 2)
        throw new Exception("Both servo commands must have TX diagnostics");
    Console.WriteLine("OK: real adapter emits the documented Down/Up frames and diagnostics");
}

static async Task VerifyAsync(string scenario, bool expectedPass, int expectedReleases)
{
    using var stop = new CancellationTokenSource();
    var calls = new List<string>();
    var logs = new List<string>();
    var releaseCount = 0;
    var cleanup = false;
    var g6t = Proxy<IG6TAdapter>((method, arguments) =>
    {
        if (method.Name == nameof(IG6TAdapter.SetButtonServoAsync))
        {
            var pressed = (bool)arguments[0]!;
            var token = (CancellationToken)arguments[1]!;
            calls.Add(pressed ? "Down" : "Up");
            if (!pressed)
            {
                releaseCount++;
                if (token.IsCancellationRequested)
                    throw new Exception("Release inherited the canceled test token");
                if (scenario == "release-always-fails" && !cleanup)
                    return Task.FromResult(Response(G6TCommandId.RelayOutput, false));
                if (releaseCount == 1 && scenario == "release-timeout-once")
                    return Task.FromException<G6TResponse>(new TimeoutException("Missing release ACK"));
                if (releaseCount == 1 && scenario == "release-failed-once")
                    return Task.FromResult(Response(G6TCommandId.RelayOutput, false));
            }
            if (pressed && scenario == "press-timeout")
                return Task.FromException<G6TResponse>(new TimeoutException("Missing press ACK"));
            if (pressed && scenario == "canceled")
            {
                stop.Cancel();
                return Task.FromCanceled<G6TResponse>(token);
            }
            return Task.FromResult(Response(G6TCommandId.RelayOutput, !(pressed && scenario == "press-failed")));
        }
        if (method.Name == nameof(IG6TAdapter.SendCommandAsync))
        {
            var command = (G6TCommand)arguments[0]!;
            calls.Add(command.CommandId.ToString());
            return Task.FromResult(Response(command.CommandId, true));
        }
        return DefaultResult(method);
    });
    var detector = Proxy<IDetectorAdapter>((method, _) => DefaultResult(method));
    var camera = Proxy<ICameraPreviewAppService>((method, _) => DefaultResult(method));
    var led = Proxy<ILedDetectionService>((method, _) =>
        method.Name == nameof(ILedDetectionService.CountButtonRoi3RedBlinksAsync)
            ? scenario == "camera-failed"
                ? Task.FromException<int?>(new IOException("Camera failed"))
                : Task.FromResult<int?>(scenario == "no-blink" ? 0 : 1)
            : DefaultResult(method));
    var service = new ButtonDeviceTestService(
        new TestOrchestrator(g6t, NullLogger<TestOrchestrator>.Instance),
        g6t, detector, camera, led, NullLogger<ButtonDeviceTestService>.Instance,
        9600, 9600, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1.5),
        TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(100));
    var method = typeof(ButtonDeviceTestService).GetMethod("RunButtonTestAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var results = new List<TestStepResult>();
    var progress = new InlineProgress(logs.Add);
    try
    {
        var task = (Task<TestStepResult>)method.Invoke(service,
            new object?[] { new RoiRegion(0, 0, 20, 20), null, results, progress, stop.Token })!;
        var result = await task;
        if (result.IsPassed != expectedPass)
            throw new Exception($"{scenario}: unexpected result {result.Message}");
    }
    catch (OperationCanceledException) when (scenario == "canceled") { }
    catch (IOException) when (scenario == "camera-failed") { }

    if (calls.FirstOrDefault() != "Down" || releaseCount != expectedReleases)
        throw new Exception($"{scenario}: unexpected sequence {string.Join(",", calls)}");

    if (scenario == "release-always-fails")
    {
        cleanup = true;
        var cleanupMethod = typeof(ButtonDeviceTestService).GetMethod("SendFinalCleanupNoAckAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)cleanupMethod.Invoke(service, new object?[] { progress, stop.Token, false })!;
        if (!calls.Take(4).SequenceEqual(new[] { "Down", "Up", "Up", "Up" }) || releaseCount != 3)
            throw new Exception("Cleanup must retry servo release before power OFF");
        if ((bool)typeof(ButtonDeviceTestService).GetField("_buttonServoNeedsRelease", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!)
            throw new Exception("Successful cleanup release did not clear pending state");
    }
    Console.WriteLine($"OK: {scenario} releases={releaseCount}");
}

static G6TResponse Response(G6TCommandId command, bool success) => new()
{
    CommandId = command,
    Status = success ? G6TStatus.Success : G6TStatus.Failed,
};

static T Proxy<T>(Func<MethodInfo, object?[], object?> handler) where T : class
{
    var instance = DispatchProxy.Create<T, InterfaceProxy>();
    ((InterfaceProxy)(object)instance).Handler = handler;
    return instance;
}

static object? DefaultResult(MethodInfo method)
{
    if (method.ReturnType == typeof(bool)) return true;
    if (method.ReturnType == typeof(string)) return "TEST";
    if (method.ReturnType == typeof(void)) return null;
    throw new NotSupportedException(method.Name);
}

public class InterfaceProxy : DispatchProxy
{
    public Func<MethodInfo, object?[], object?> Handler { get; set; } = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? arguments) => Handler(method!, arguments ?? Array.Empty<object?>());
}

sealed class InlineProgress(Action<string> report) : IProgress<string>
{
    public void Report(string message) => report(message);
}
