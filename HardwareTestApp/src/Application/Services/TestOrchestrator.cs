using FCT.G6T.Domain.Interfaces;
using FCT.G6T.Domain.Models;
using Microsoft.Extensions.Logging;

namespace FCT.G6T.Application.Services;

public class TestOrchestrator
{
    private readonly IG6TAdapter _g6t;
    private readonly ILogger<TestOrchestrator> _logger;

    public TestOrchestrator(IG6TAdapter g6t, ILogger<TestOrchestrator> logger)
    {
        _g6t = g6t;
        _logger = logger;
    }

    public Task<G6TResponse> PowerOnAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Send PowerOn command to G6T.");
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.PowerControl,
            Data = new byte[] { (byte)G6TPowerState.On },
        }, ct);
    }

    public Task<G6TResponse> PowerOffAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Send PowerOff command to G6T.");
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.PowerControl,
            Data = new byte[] { (byte)G6TPowerState.Off },
        }, ct);
    }

    public Task<G6TResponse> TestButtonBuzzerAsync(CancellationToken ct = default)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.TestButton,
            Data = new byte[] { 0x00 },
        }, ct);
    }

    public Task<G6TResponse> TestButtonAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Send TestButton (0x02) command to G6T for WDI Test.");
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.TestButton,
            Data = new byte[] { 0x00 },
        }, ct);
    }

    public async Task<G6TResponse> ReadSensorSignalAsync(CancellationToken ct = default, IProgress<string>? progress = null)
    {
        _logger.LogInformation("Send ReadSensorSignal (0x0A) command to G6T for WDI Test.");
        
        // ReadSensorSignal (chuông đèn): response trả về với CommandId=0x0A, Status=0x06 là PASS
        // Khác firmware button/smoke (trả về CommandId=0x02)
        // Dùng SendCommandNoAckAsync + poll ReadRawFrameAsync vì SendCommandAsync check CommandId match
        
        var command = new G6TCommand
        {
            CommandId = G6TCommandId.ReadSensorSignal,
            Data = new byte[] { 0x00 },
        };

        // Gửi lệnh không đợi ACK
        await _g6t.SendCommandNoAckAsync(command, ct).ConfigureAwait(false);
        
        // Đợi response — poll 500ms/lần trong tổng timeout do caller truyền vào qua ct
        var startTime = DateTime.UtcNow;
        var timeout = TimeSpan.FromSeconds(5); // fallback nếu caller không set ct timeout
        
        while (DateTime.UtcNow - startTime < timeout)
        {
            ct.ThrowIfCancellationRequested();
            
            var response = await _g6t.ReadRawFrameAsync(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
            
            if (response == null)
                continue; // poll 500ms không có dữ liệu, thử lại

            _logger.LogInformation("ReadSensorSignal: received CommandId=0x{Cmd:X2}, Status=0x{Status:X2}",
                (byte)response.CommandId, (byte)response.Status);

            // Chuông đèn reply CommandId=0x0A (ReadSensorSignal) — khác button/smoke reply 0x02
            if (response.CommandId == G6TCommandId.ReadSensorSignal) // 0x0A
            {
                return response;
            }
            
            // Frame khác (ví dụ echo hoặc frame tồn đọng) → bỏ qua, đợi tiếp
            _logger.LogDebug("ReadSensorSignal: bỏ qua frame CommandId=0x{Cmd:X2}", (byte)response.CommandId);
        }
        
        throw new TimeoutException("ReadSensorSignal timeout - khong nhan duoc response CommandId=0x0A trong 5s.");
    }

    public Task<G6TResponse> SetCalibPinAsync(bool set, CancellationToken ct = default)
    {
        var calibPinState = set ? G6TCalibPinState.Set : G6TCalibPinState.Unset;
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.SetCalibPin,
            Data = new[] { (byte)calibPinState },
        }, ct);
    }

    public Task<G6TResponse> SetWdiAsync(bool set, CancellationToken ct = default)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.CloseWdi,
            Data = new[] { set ? (byte)0x01 : (byte)0x00 },
        }, ct);
    }

    public Task<G6TResponse> TestButton2Relay1Async(CancellationToken ct = default)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.TestButton2,
            Data = new byte[] { 0x00 },
        }, ct);
    }

    public Task<G6TResponse> TestButton3Relay2Async(CancellationToken ct = default)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.TestButton3,
            Data = new byte[] { 0x00 },
        }, ct);
    }

    public Task<G6TResponse> TriggerEmergencyAsync(CancellationToken ct = default)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.EmergencyButton,
            Data = new byte[] { 0x00 },
        }, ct);
    }

    public Task<G6TResponse> ButtonBell1Async(CancellationToken ct = default)
    {
        return SendButtonBellAsync(0x01, true, ct);
    }

    public Task<G6TResponse> ButtonBell2Async(CancellationToken ct = default)
    {
        return SendButtonBellAsync(0x02, true, ct);
    }

    public Task<G6TResponse> ButtonBell3Async(CancellationToken ct = default)
    {
        return SendButtonBellAsync(0x04, true, ct);
    }

    public Task<G6TResponse> ButtonBell1OffAsync(CancellationToken ct = default)
    {
        return SendButtonBellAsync(0x01, false, ct);
    }

    public Task<G6TResponse> ButtonBell2OffAsync(CancellationToken ct = default)
    {
        return SendButtonBellAsync(0x02, false, ct);
    }

    public Task<G6TResponse> ButtonBell3OffAsync(CancellationToken ct = default)
    {
        return SendButtonBellAsync(0x04, false, ct);
    }

    /// <summary>Bật 3 button cùng lúc. Frame TX: 1F 2F 3F FF 01 0B &lt;BCC&gt;</summary>
    public Task<G6TResponse> Button3OnAsync(CancellationToken ct = default)
    {
        return _g6t.Button3OnAsync(ct);
    }

    /// <summary>Tắt 3 button cùng lúc. Frame TX: 1F 2F 3F FF 01 0C &lt;BCC&gt;</summary>
    public Task<G6TResponse> Button3OffAsync(CancellationToken ct = default)
    {
        return _g6t.Button3OffAsync(ct);
    }

    public Task<G6TResponse> ReadInput1Async(CancellationToken ct = default)
    {
        return ReadInputStatusAsync(0x02, ct);
    }

    public Task<G6TResponse> ReadInput2Async(CancellationToken ct = default)
    {
        return ReadInputStatusAsync(0x03, ct);
    }

    private Task<G6TResponse> ReadInputStatusAsync(byte inputIndex, CancellationToken ct)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.ReadInputStatus,
            Data = new[] { inputIndex },
        }, ct);
    }

    private Task<G6TResponse> SendButtonBellAsync(byte buttonIndex, bool active, CancellationToken ct)
    {
        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new[] { buttonIndex, active ? (byte)0x01 : (byte)0x00 },
        }, ct);
    }

    public Task<G6TResponse> ActivateTheButtonAsync(TimeSpan ackTimeout, CancellationToken ct = default)
    {
        return _g6t.SendActivateTheButtonAsync(ackTimeout, ct);
    }

    public Task<G6TResponse> SetRelayAsync(byte relayId, bool active, CancellationToken ct = default)
    {
        if (relayId < 1 || relayId > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(relayId), "Relay id phải từ 1 đến 5");
        }

        return _g6t.SendCommandAsync(new G6TCommand
        {
            CommandId = G6TCommandId.RelayOutput,
            Data = new[] { relayId, active ? (byte)0x01 : (byte)0x00 },
        }, ct);
    }
}

