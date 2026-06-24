# Thay Đổi Relay Test - Gộp TC_BELL_08 và TC_BELL_09

## Tóm Tắt
Gộp 2 bài test Relay1 và Relay2 thành 1 bài test "Relay Test" duy nhất với logic mới.

## Logic Mới

### Phần 1: Kiểm tra Relay IDLE (không có relay_on từ DT)
**Bước 1:** PC → G6T: Read Input2 (index 0x02)
- TX: `1F 2F 3F FF 00 09 02 E4`
- RX Pass: `1F 2F 3F FF 01 09 01 E6` (Input2 = 0x01 = HIGH = relay idle)
- RX Fail: `1F 2F 3F FF 01 09 00 E7` (Input2 = 0x00 = LOW)
- Delay: 0.5s

**Bước 2:** PC → G6T: Read Input3 (index 0x03)
- TX: `1F 2F 3F FF 00 09 03 E5`
- RX Pass: `1F 2F 3F FF 01 09 01 E6` (Input3 = 0x01 = HIGH = relay idle)
- RX Fail: `1F 2F 3F FF 01 09 00 E7` (Input3 = 0x00 = LOW)
- Delay: 0.5s

### Phần 2: Kiểm tra Relay ON (sau khi gửi relay_on từ DT)
**Bước 3:** PC → DT COM: RS485 `relay_on` (0x16)
- Kích hoạt relay trên Gateway

**Bước 4:** PC → G6T: Read Input2 (index 0x02)
- TX: `1F 2F 3F FF 00 09 02 E4`
- RX Pass: `1F 2F 3F FF 01 09 00 E7` (Input2 = 0x00 = LOW = relay active)
- RX Fail: `1F 2F 3F FF 01 09 01 E6` (Input2 = 0x01 = HIGH)
- Delay: 0.5s

**Bước 5:** PC → G6T: Read Input3 (index 0x03)
- TX: `1F 2F 3F FF 00 09 03 E5`
- RX Pass: `1F 2F 3F FF 01 09 00 E7` (Input3 = 0x00 = LOW = relay active)
- RX Fail: `1F 2F 3F FF 01 09 01 E6` (Input3 = 0x01 = HIGH)

**Bước 6 (Cleanup):** PC → DT COM: RS485 `relay_off` (0x17)

---

## Các File Cần Cập Nhật

### 1. `bell-test-cases.json`
Xóa TC_BELL_08 và TC_BELL_09, thay bằng 1 test case mới:

```json
{
  "id": "TC_BELL_08",
  "name": "Relay Test",
  "deviceType": "BELL",
  "steps": [
    {
      "order": 1,
      "description": "Step 1: Check Relay IDLE - Read Input2/3 (expect HIGH = 0x01)",
      "command": "G6T_READ_INPUT2_EXPECT_HIGH; G6T_READ_INPUT3_EXPECT_HIGH",
      "timeout": 2000,
      "maxRetry": 0
    },
    {
      "order": 2,
      "description": "Step 2: RS485 relay_on 0x16",
      "command": "RS485_RELAY_ON",
      "timeout": 3000,
      "maxRetry": 0
    },
    {
      "order": 3,
      "description": "Step 3: Check Relay ACTIVE - Read Input2/3 (expect LOW = 0x00)",
      "command": "G6T_READ_INPUT2_EXPECT_LOW; G6T_READ_INPUT3_EXPECT_LOW",
      "timeout": 2000,
      "maxRetry": 0
    }
  ],
  "teardown": [
    {
      "order": 1,
      "description": "RS485 relay_off 0x17 cleanup",
      "command": "RS485_RELAY_OFF"
    }
  ]
}
```

### 2. `BellDeviceTestService.cs`

#### Xóa methods cũ:
- `RunRelay1TestAsync()`
- `RunRelay2TestAsync()`
- `SendRelayOffAsync()`

#### Thêm method mới:

```csharp
/// <summary>
/// 🆕 NEW: Gộp Relay1 và Relay2 test thành 1 test duy nhất.
/// Logic:
/// 1. Check Input2/3 IDLE (expect HIGH = 0x01)
/// 2. RS485 relay_on (0x16)
/// 3. Check Input2/3 ACTIVE (expect LOW = 0x00)
/// 4. RS485 relay_off (0x17) cleanup
/// </summary>
private async Task<TestStepResult> RunRelayTestAsync(
    IProgress<string>? progress,
    CancellationToken ct)
{
    const string stepName = "Relay Test";
    
    // Frame definitions
    byte[] txReadInput2 = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x00, 0x09, 0x02, 0xE4 };
    byte[] txReadInput3 = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x00, 0x09, 0x03, 0xE5 };
    byte[] rxInputHigh = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x01, 0xE6 }; // HIGH = idle
    byte[] rxInputLow = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x00, 0xE7 };  // LOW = active

    try
    {
        // ========================================
        // PHẦN 1: Kiểm tra Relay IDLE (không có relay_on)
        // ========================================
        progress?.Report($"[STEP 1/3] {stepName}: Kiem tra Input2/3 IDLE (expect HIGH = 0x01)");

        // 1.1: Read Input2 - expect HIGH
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input2 (index 0x02), expect HIGH");
        var input2IdleResponse = await _testOrchestrator.ReadInputAsync(2, ct).ConfigureAwait(false);
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input2IdleResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input2IdleResponse.RxFrame).Replace("-", " ")}");

        if (!input2IdleResponse.RxFrame.SequenceEqual(rxInputHigh))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input2 IDLE khong PASS. Expected HIGH: {BitConverter.ToString(rxInputHigh).Replace("-", " ")}, Got: {BitConverter.ToString(input2IdleResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input2 IDLE = HIGH (relay chua active)");
        await Task.Delay(500, ct).ConfigureAwait(false);

        // 1.2: Read Input3 - expect HIGH
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input3 (index 0x03), expect HIGH");
        var input3IdleResponse = await _testOrchestrator.ReadInputAsync(3, ct).ConfigureAwait(false);
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input3IdleResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input3IdleResponse.RxFrame).Replace("-", " ")}");

        if (!input3IdleResponse.RxFrame.SequenceEqual(rxInputHigh))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input3 IDLE khong PASS. Expected HIGH: {BitConverter.ToString(rxInputHigh).Replace("-", " ")}, Got: {BitConverter.ToString(input3IdleResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input3 IDLE = HIGH (relay chua active)");
        await Task.Delay(500, ct).ConfigureAwait(false);

        // ========================================
        // PHẦN 2: RS485 relay_on
        // ========================================
        progress?.Report($"[STEP 2/3] {stepName}: Gui RS485 relay_on (0x16) toi DT COM");
        var relayOnResult = await _rs485Service!.RunRelayOnTestAsync(stepName, progress, ct).ConfigureAwait(false);
        
        if (!relayOnResult.IsPassed)
        {
            var failMessage = $"[ACK][FAIL] {stepName} - RS485 relay_on FAIL. {relayOnResult.Message}";
            progress?.Report(failMessage);
            // Cleanup
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - RS485 relay_on thanh cong");
        await Task.Delay(500, ct).ConfigureAwait(false);

        // ========================================
        // PHẦN 3: Kiểm tra Relay ACTIVE (sau relay_on)
        // ========================================
        progress?.Report($"[STEP 3/3] {stepName}: Kiem tra Input2/3 ACTIVE (expect LOW = 0x00)");

        // 3.1: Read Input2 - expect LOW
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input2 (index 0x02), expect LOW");
        var input2ActiveResponse = await _testOrchestrator.ReadInputAsync(2, ct).ConfigureAwait(false);
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input2ActiveResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input2ActiveResponse.RxFrame).Replace("-", " ")}");

        if (!input2ActiveResponse.RxFrame.SequenceEqual(rxInputLow))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input2 ACTIVE khong PASS. Expected LOW: {BitConverter.ToString(rxInputLow).Replace("-", " ")}, Got: {BitConverter.ToString(input2ActiveResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input2 ACTIVE = LOW (relay da active)");
        await Task.Delay(500, ct).ConfigureAwait(false);

        // 3.2: Read Input3 - expect LOW
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input3 (index 0x03), expect LOW");
        var input3ActiveResponse = await _testOrchestrator.ReadInputAsync(3, ct).ConfigureAwait(false);
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input3ActiveResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input3ActiveResponse.RxFrame).Replace("-", " ")}");

        if (!input3ActiveResponse.RxFrame.SequenceEqual(rxInputLow))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input3 ACTIVE khong PASS. Expected LOW: {BitConverter.ToString(rxInputLow).Replace("-", " ")}, Got: {BitConverter.ToString(input3ActiveResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input3 ACTIVE = LOW (relay da active)");

        // ========================================
        // CLEANUP: relay_off
        // ========================================
        await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);

        var passMessage = $"[ACK][PASS] {stepName} - Tat ca cac buoc PASS: Input2/3 IDLE=HIGH, relay_on OK, Input2/3 ACTIVE=LOW";
        progress?.Report(passMessage);

        return new TestStepResult
        {
            StepName = stepName,
            IsPassed = true,
            Message = passMessage,
        };
    }
    catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or InvalidDataException or InvalidOperationException or HardwareException)
    {
        var failMessage = $"[ACK][FAIL] {stepName} - Exception: {ex.Message}";
        progress?.Report(failMessage);
        
        // Cleanup
        try
        {
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
        }
        catch { }

        return new TestStepResult
        {
            StepName = stepName,
            IsPassed = false,
            Message = failMessage,
        };
    }
}

private async Task SendRelayOffCleanupAsync(string context, IProgress<string>? progress, CancellationToken ct)
{
    try
    {
        progress?.Report($"[CLEANUP] {context}: gui RS485 relay_off (0x17) den DT COM.");
        var relayOffResult = await _rs485Service!.RunRelayOffTestAsync(context, progress, ct).ConfigureAwait(false);
        
        if (relayOffResult.IsPassed)
        {
            progress?.Report($"[INFO] {context}: RS485 relay_off thanh cong.");
        }
        else
        {
            progress?.Report($"[WARN] {context}: RS485 relay_off FAIL nhung tiep tuc flow. {relayOffResult.Message}");
        }
    }
    catch (Exception ex)
    {
        progress?.Report($"[WARN] {context}: relay_off cleanup loi: {ex.Message}");
    }
}
```

#### Cập nhật method gọi trong `RunFullTestSequenceAsync()`:

**Cũ:**
```csharp
progress?.Report("[STEP 2.8] Relay1 Test - RS485 relay_on (0x16) + delay 1s + G6T Read Input1 Status");
var relay1Result = await RunRelay1TestAsync(progress, ct).ConfigureAwait(false);
results.Add(relay1Result);

if (!relay1Result.IsPassed)
{
    progress?.Report("[ACK][FAIL] Dung flow vi Relay1 Test that bai.");
    return results;
}

progress?.Report("[STEP 2.9] Relay2 Test - delay 1s + G6T Read Input2 Status (khong gui relay_on)");
var relay2Result = await RunRelay2TestAsync(progress, ct).ConfigureAwait(false);
results.Add(relay2Result);

if (!relay2Result.IsPassed)
{
    progress?.Report("[ACK][FAIL] Dung flow vi Relay2 Test that bai.");
    return results;
}
```

**Mới:**
```csharp
progress?.Report("[STEP 2.8] Relay Test - Check Input2/3 IDLE + RS485 relay_on + Check Input2/3 ACTIVE");
var relayResult = await RunRelayTestAsync(progress, ct).ConfigureAwait(false);
results.Add(relayResult);

if (!relayResult.IsPassed)
{
    progress?.Report("[ACK][FAIL] Dung flow vi Relay Test that bai.");
    return results;
}
```

### 3. `TestOrchestrator.cs` hoặc `IG6TAdapter.cs`

Cần thêm method đọc Input với index động:

```csharp
public async Task<G6TResponse> ReadInputAsync(int inputIndex, CancellationToken ct = default)
{
    if (inputIndex < 0 || inputIndex > 255)
    {
        throw new ArgumentOutOfRangeException(nameof(inputIndex), "Input index must be 0-255");
    }

    byte[] frame = new byte[]
    {
        0x1F, 0x2F, 0x3F, 0xFF,
        0x00,  // Sender ID
        0x09,  // Read Input command
        (byte)inputIndex,  // Input index (0x02 or 0x03)
        0x00   // CRC placeholder
    };

    // Calculate CRC
    frame[7] = CalculateCrc(frame, 0, 7);

    return await SendAndReceiveAsync(frame, ct).ConfigureAwait(false);
}
```

---

## Tóm Tắt Thay Đổi

✅ **Gộp 2 test thành 1:** TC_BELL_08 + TC_BELL_09 → "Relay Test"
✅ **Giảm thời gian:** Delay 0.5s thay vì 1s
✅ **Logic rõ ràng hơn:** 
- Check IDLE trước (Input HIGH)
- Gửi relay_on
- Check ACTIVE sau (Input LOW)
✅ **Cleanup tự động:** Luôn gửi relay_off kể cả khi FAIL

**Tổng thời gian:** ~3-4s (nhanh hơn ~50% so với cũ)
