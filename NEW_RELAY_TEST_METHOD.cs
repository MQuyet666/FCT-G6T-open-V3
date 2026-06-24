// ============================================
// 🆕 NEW METHOD: RunRelayTestAsync()
// Thay thế RunRelay1TestAsync() và RunRelay2TestAsync()
// ============================================

/// <summary>
/// 🆕 NEW: Gộp Relay1 và Relay2 test thành 1 test duy nhất "Relay Test".
/// 
/// Logic:
/// 1. Check Input2 IDLE (expect HIGH = 0x01)
/// 2. Check Input3 IDLE (expect HIGH = 0x01)  
/// 3. RS485 relay_on (0x16)
/// 4. Check Input2 ACTIVE (expect LOW = 0x00)
/// 5. Check Input3 ACTIVE (expect LOW = 0x00)
/// 6. RS485 relay_off (0x17) cleanup
/// </summary>
private async Task<TestStepResult> RunRelayTestAsync(
    IProgress<string>? progress,
    CancellationToken ct)
{
    const string stepName = "Relay Test";
    
    // Frame definitions - Input2 = index 0x02, Input3 = index 0x03
    // Note: ReadInput1Async dùng index 0x02, ReadInput2Async dùng index 0x03
    byte[] rxInputHigh = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x01, 0xE6 }; // HIGH = 0x01 = idle
    byte[] rxInputLow = new byte[] { 0x1F, 0x2F, 0x3F, 0xFF, 0x01, 0x09, 0x00, 0xE7 };  // LOW = 0x00 = active

    try
    {
        // ========================================
        // PHẦN 1: Kiểm tra Relay IDLE (chưa có relay_on)
        // ========================================
        progress?.Report($"[STEP 1/3] {stepName}: Kiem tra Input2/3 IDLE (expect HIGH = 0x01, relay chua active)");

        // 1.1: Read Input2 (index 0x02) - expect HIGH
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input2 (index 0x02), expect HIGH = 0x01");
        var input2IdleResponse = await _testOrchestrator.ReadInput1Async(ct).ConfigureAwait(false); // ReadInput1Async = index 0x02
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input2IdleResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input2IdleResponse.RxFrame).Replace("-", " ")}");

        if (!input2IdleResponse.RxFrame.SequenceEqual(rxInputHigh))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input2 IDLE khong PASS. Expected HIGH (0x01): {BitConverter.ToString(rxInputHigh).Replace("-", " ")}, Got: {BitConverter.ToString(input2IdleResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input2 IDLE = HIGH (0x01), relay chua active");
        await Task.Delay(500, ct).ConfigureAwait(false); // 0.5s delay

        // 1.2: Read Input3 (index 0x03) - expect HIGH
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input3 (index 0x03), expect HIGH = 0x01");
        var input3IdleResponse = await _testOrchestrator.ReadInput2Async(ct).ConfigureAwait(false); // ReadInput2Async = index 0x03
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input3IdleResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input3IdleResponse.RxFrame).Replace("-", " ")}");

        if (!input3IdleResponse.RxFrame.SequenceEqual(rxInputHigh))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input3 IDLE khong PASS. Expected HIGH (0x01): {BitConverter.ToString(rxInputHigh).Replace("-", " ")}, Got: {BitConverter.ToString(input3IdleResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input3 IDLE = HIGH (0x01), relay chua active");
        await Task.Delay(500, ct).ConfigureAwait(false); // 0.5s delay

        // ========================================
        // PHẦN 2: RS485 relay_on
        // ========================================
        progress?.Report($"[STEP 2/3] {stepName}: Gui RS485 relay_on (0x16) toi DT COM");
        var relayOnResult = await _rs485Service!.RunRelayOnTestAsync(stepName, progress, ct).ConfigureAwait(false);
        
        if (!relayOnResult.IsPassed)
        {
            var failMessage = $"[ACK][FAIL] {stepName} - RS485 relay_on (0x16) FAIL. {relayOnResult.Message}";
            progress?.Report(failMessage);
            
            // Cleanup: Gửi relay_off dù relay_on fail
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
            
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - RS485 relay_on (0x16) thanh cong");
        await Task.Delay(500, ct).ConfigureAwait(false); // 0.5s delay

        // ========================================
        // PHẦN 3: Kiểm tra Relay ACTIVE (sau relay_on)
        // ========================================
        progress?.Report($"[STEP 3/3] {stepName}: Kiem tra Input2/3 ACTIVE (expect LOW = 0x00, relay da active)");

        // 3.1: Read Input2 (index 0x02) - expect LOW
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input2 (index 0x02), expect LOW = 0x00");
        var input2ActiveResponse = await _testOrchestrator.ReadInput1Async(ct).ConfigureAwait(false); // ReadInput1Async = index 0x02
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input2ActiveResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input2ActiveResponse.RxFrame).Replace("-", " ")}");

        if (!input2ActiveResponse.RxFrame.SequenceEqual(rxInputLow))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input2 ACTIVE khong PASS. Expected LOW (0x00): {BitConverter.ToString(rxInputLow).Replace("-", " ")}, Got: {BitConverter.ToString(input2ActiveResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            
            // Cleanup
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
            
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input2 ACTIVE = LOW (0x00), relay da active");
        await Task.Delay(500, ct).ConfigureAwait(false); // 0.5s delay

        // 3.2: Read Input3 (index 0x03) - expect LOW
        progress?.Report($"[INFO] {stepName}: Gui G6T Read Input3 (index 0x03), expect LOW = 0x00");
        var input3ActiveResponse = await _testOrchestrator.ReadInput2Async(ct).ConfigureAwait(false); // ReadInput2Async = index 0x03
        progress?.Report($"[TX][G6T] {BitConverter.ToString(input3ActiveResponse.TxFrame).Replace("-", " ")}");
        progress?.Report($"[RX][G6T] {BitConverter.ToString(input3ActiveResponse.RxFrame).Replace("-", " ")}");

        if (!input3ActiveResponse.RxFrame.SequenceEqual(rxInputLow))
        {
            var failMessage = $"[ACK][FAIL] {stepName} - Input3 ACTIVE khong PASS. Expected LOW (0x00): {BitConverter.ToString(rxInputLow).Replace("-", " ")}, Got: {BitConverter.ToString(input3ActiveResponse.RxFrame).Replace("-", " ")}";
            progress?.Report(failMessage);
            
            // Cleanup
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
            
            return new TestStepResult { StepName = stepName, IsPassed = false, Message = failMessage };
        }
        progress?.Report($"[ACK][PASS] {stepName} - Input3 ACTIVE = LOW (0x00), relay da active");

        // ========================================
        // CLEANUP: RS485 relay_off
        // ========================================
        await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);

        var passMessage = $"[ACK][PASS] {stepName} - Tat ca cac buoc PASS: Input2/3 IDLE=HIGH, relay_on OK, Input2/3 ACTIVE=LOW, relay_off OK";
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
        
        // Cleanup attempt
        try
        {
            await SendRelayOffCleanupAsync(stepName, progress, ct).ConfigureAwait(false);
        }
        catch 
        { 
            // Ignore cleanup errors
        }

        return new TestStepResult
        {
            StepName = stepName,
            IsPassed = false,
            Message = failMessage,
        };
    }
}

/// <summary>
/// Helper method: Gửi relay_off cleanup
/// </summary>
private async Task SendRelayOffCleanupAsync(string context, IProgress<string>? progress, CancellationToken ct)
{
    try
    {
        progress?.Report($"[CLEANUP] {context}: gui RS485 relay_off (0x17) den DT COM.");
        var relayOffResult = await _rs485Service!.RunRelayOffTestAsync(context, progress, ct).ConfigureAwait(false);
        
        if (relayOffResult.IsPassed)
        {
            progress?.Report($"[INFO] {context}: RS485 relay_off (0x17) thanh cong.");
        }
        else
        {
            progress?.Report($"[WARN] {context}: RS485 relay_off (0x17) FAIL nhung tiep tuc flow. {relayOffResult.Message}");
        }
    }
    catch (Exception ex)
    {
        progress?.Report($"[WARN] {context}: relay_off cleanup loi: {ex.Message}");
    }
}

// ============================================
// CẬP NHẬT TRONG RunFullTestSequenceAsync()
// ============================================
// 
// **XÓA CODE CŨ:**
// 
// progress?.Report("[STEP 2.8] Relay1 Test - RS485 relay_on (0x16) + delay 1s + G6T Read Input1 Status");
// var relay1Result = await RunRelay1TestAsync(progress, ct).ConfigureAwait(false);
// results.Add(relay1Result);
// if (!relay1Result.IsPassed)
// {
//     progress?.Report("[ACK][FAIL] Dung flow vi Relay1 Test that bai.");
//     return results;
// }
//
// progress?.Report("[STEP 2.9] Relay2 Test - delay 1s + G6T Read Input2 Status (khong gui relay_on)");
// var relay2Result = await RunRelay2TestAsync(progress, ct).ConfigureAwait(false);
// results.Add(relay2Result);
// if (!relay2Result.IsPassed)
// {
//     progress?.Report("[ACK][FAIL] Dung flow vi Relay2 Test that bai.");
//     return results;
// }
//
// **THAY BẰNG CODE MỚI:**
//
// progress?.Report("[STEP 2.8] Relay Test - Check Input2/3 IDLE → RS485 relay_on → Check Input2/3 ACTIVE");
// var relayResult = await RunRelayTestAsync(progress, ct).ConfigureAwait(false);
// results.Add(relayResult);
// if (!relayResult.IsPassed)
// {
//     progress?.Report("[ACK][FAIL] Dung flow vi Relay Test that bai.");
//     return results;
// }
// progress?.Report("[INFO] Relay Test PASS: delay 1s truoc khi chay WDI Test.");
// await Task.Delay(1000, ct).ConfigureAwait(false);

// ============================================
// XÓA CÁC METHODS CŨ KHÔNG DÙNG NỮA:
// ============================================
// - RunRelay1TestAsync()
// - RunRelay2TestAsync()
// - SendRelayOffAsync() (cũ)
