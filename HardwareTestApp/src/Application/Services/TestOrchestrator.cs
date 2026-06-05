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

    public async Task<G6TResponse> ReadSensorSignalAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Send ReadSensorSignal (0x0A) command to G6T for WDI Test.");
        
        // ReadSensorSignal đặc biệt: response trả về với CommandId=0x02 thay vì 0x0A
        // Vì vậy không dùng SendCommandAsync (vì nó check CommandId phải match)
        // Mà dùng SendCommandNoAckAsync + đợi response riêng
        
        var command = new G6TCommand
        {
            CommandId = G6TCommandId.ReadSensorSignal,
            Data = new byte[] { 0x00 },
        };
        
        // Gửi lệnh không đợi ACK
        await _g6t.SendCommandNoAckAsync(command, ct).ConfigureAwait(false);
        
        // Đợi response trong 5s
        using var responseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        responseCts.CancelAfter(TimeSpan.FromSeconds(5));
        
        var startTime = DateTime.UtcNow;
        var timeout = TimeSpan.FromSeconds(5);
        
        while (DateTime.UtcNow - startTime < timeout)
        {
            ct.ThrowIfCancellationRequested();
            
            var response = await _g6t.ReadRawFrameAsync(TimeSpan.FromMilliseconds(500), responseCts.Token).ConfigureAwait(false);
            
            if (response == null)
                continue; // Timeout 500ms, thử lại
            
            // Response của ReadSensorSignal có CommandId=0x02 (TestButton)
            if (response.CommandId == G6TCommandId.TestButton) // 0x02
            {
                _logger.LogInformation("ReadSensorSignal response received: CommandId=0x{CommandId:X2}, Status=0x{Status:X2}",
                    (byte)response.CommandId, (byte)response.Status);
                return response;
            }
            
            // Frame khác → bỏ qua, đợi tiếp
            _logger.LogDebug("ReadSensorSignal: Skipping frame with CommandId=0x{CommandId:X2}", (byte)response.CommandId);
        }
        
        // Timeout 5s
        throw new TimeoutException("ReadSensorSignal timeout - no response with CommandId=0x02 received within 5s.");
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

