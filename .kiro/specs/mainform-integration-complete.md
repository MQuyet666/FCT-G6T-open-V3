# Mainform.cs Integration - Complete ✅

## 📝 Changes Made

### 1. Added Field
```csharp
private readonly IRfpFlashAutomationService _rfpFlashService; // 🆕 RFP Flash Automation
```

### 2. Updated Default Constructor
```csharp
public Mainform()
{
    // ... existing code ...
    _rfpFlashService = null!; // 🆕 RFP Flash Automation
    _cameraPreview = null!;
}
```

### 3. Updated DI Constructor
```csharp
public Mainform(
    // ... existing parameters ...
    IRfpFlashAutomationService rfpFlashService) // 🆕 RFP Flash Automation
{
    // ... existing code ...
    _rfpFlashService = rfpFlashService; // 🆕 RFP Flash Automation
    // ... rest of code ...
}
```

### 4. Updated btnStart_Click Method

**Added RFP Flash Automation BEFORE existing test flow:**

```csharp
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
    
    AppendLog("[RFP-FLASH][PASS] Nạp code RFP thành công! Tiếp tục test...");
}

// ========================================
// EXISTING TEST FLOW (continues as before)
// ========================================
```

---

## 🔄 Complete Flow in btnStart_Click

```
User bấm START
    ↓
1. Validate inputs (COM ports, device type)
    ↓
2. Setup (Running state, CancellationToken, etc.)
    ↓
3. QR Scan (if enabled)
    ↓ FAIL → Return
    ↓ PASS
    ↓
4. 🆕 RFP FLASH AUTOMATION (if Button/Smoke/Heat)
   ├─ Power ON G6T
   ├─ Find RFP window
   ├─ Click Start button
   ├─ Detect LED
   └─ Power OFF G6T
    ↓ FAIL → Return
    ↓ PASS
    ↓
5. EXISTING TEST FLOW
   ├─ LED Test
   ├─ Button Test (if Button)
   ├─ Calib Set ON
   ├─ UART On
   └─ Lora Test
    ↓
6. Write log file
    ↓
7. Show result (PASS/FAIL)
```

---

## 📋 Device Type Behavior

| Device Type | RFP Flash | Existing Tests |
|-------------|-----------|----------------|
| **Button** | ✅ Yes | ✅ Yes |
| **Smoke** | ✅ Yes | ✅ Yes |
| **Heat** | ✅ Yes | ✅ Yes |
| **Bell** | ❌ No | ✅ Yes |

---

## 🖥️ Expected Log Output

### **Button Device (with RFP Flash):**

```
=== START TEST: BUTTON ===

[RFP-FLASH] Bắt đầu nạp code RFP cho button...
[RFP-FLASH] Bước 0: Cấp nguồn G6T...
[RFP-FLASH] Đang cấp nguồn G6T...
[RFP-FLASH] Đã cấp nguồn G6T thành công.
[RFP-FLASH] Bước 1: Đang tìm Renesas Flash Programmer...
[RFP-FLASH] Đã tìm thấy RFP, đang bấm Start...
[RFP-FLASH] Bước 2: Đã bấm Start, đang chờ nạp code... (timeout 10.0s)
[RFP-FLASH] Detecting LED for button... (timeout 3.0s)
[RFP-FLASH][PASS] Button LED detected - All 3 ROIs blink (elapsed: 2.8s)
[RFP-FLASH] Bước 4: Tắt nguồn G6T...
[RFP-FLASH] Đang tắt nguồn G6T...
[RFP-FLASH] Đã tắt nguồn G6T thành công.
[RFP-FLASH][PASS] Nạp code RFP thành công! (thời gian: 14.5s)
[RFP-FLASH][PASS] Nạp code RFP thành công! Tiếp tục test...

[STEP] Kết nối G6T COM: COM3
[STEP] Bật camera preview để detect ROI1
[STEP] Cấp nguồn: gửi frame tới G6T, chờ ACK 3s
[STEP] LED ROI Detect: chờ detect đủ màu đỏ + xanh + vàng và trạng thái blink
[ROI1][RESET]
[ACK][PASS] LED Test - ACK G6T PASS, LED ROI PASS
[STEP] Button Test: gui activate_the_button toi G6T...
[ACK][PASS] Button Test - Activate ACK=PASS, ROI3 Red=PASS
[STEP] Calib Set ON: gui frame toi G6T, cho ACK 3s
[ACK][PASS] Calib Set ON
[STEP] UART On: gui frame toi G6T, cho ACK 3s
[ACK][PASS] UART On
[STEP] Lora Test: gui frame toi DT COM, cho phan hoi 3s
[ACK][PASS] Lora Test - Value=1.0.H(<SOH>)

=== TEST FLOW HOAN TAT ===
```

### **Bell Device (NO RFP Flash):**

```
=== START TEST: BELL ===

[STEP] Kết nối DT COM: COM4
[STEP] Bật camera preview để detect ROI1
[STEP] Cấp nguồn: gửi frame tới DT, chờ ACK 3s
...
=== TEST FLOW HOAN TAT ===
```

---

## ⚠️ Error Handling

### **RFP Flash Fails:**
```csharp
if (!flashResult.IsSuccess)
{
    // Mark all tests as FAILED
    foreach (var testName in GetCurrentDeviceTestNames())
    {
        SetTestFailed(testName);
    }
    
    // Log error
    AppendLog($"[RESULT][FAIL] RFP Flash - {flashResult.ErrorMessage}");
    AppendLog("=== TEST FLOW DUNG DO FAIL ===");
    
    // Set UI status
    SetTestFlowStatus(TestFlowStatus.Fail);
    
    // STOP - Do not continue to existing tests
    return;
}
```

---

## ✅ Integration Checklist

- [x] Added `IRfpFlashAutomationService` field
- [x] Updated default constructor
- [x] Updated DI constructor with new parameter
- [x] Added RFP Flash call in `btnStart_Click`
- [x] Added error handling for flash failure
- [x] Added success log message
- [x] Preserved existing test flow
- [x] Device type filtering (Button/Smoke/Heat only)

---

## 🎯 Next Steps

### **1. Register Services in DI Container**

Find the DI registration file (likely `Program.cs` or `Startup.cs`) and add:

```csharp
// RFP Flash Automation Services
services.AddSingleton<WindowsApiWrapper>();
services.AddSingleton<IRfpWindowAutomation, RfpWindowAutomation>();
services.AddSingleton<IRfpFlashLedDetectionService, RfpFlashLedDetectionService>();
services.AddSingleton<IRfpFlashAutomationService, RfpFlashAutomationService>();

// Load RFP configuration
services.Configure<RfpAutomationConfig>(
    configuration.GetSection("RfpAutomation"));
```

### **2. Test with Real Hardware**

1. Open Renesas Flash Programmer
2. Load firmware file
3. Select Button device
4. Click START
5. Verify:
   - RFP window is found
   - Start button is clicked
   - LED is detected
   - Power ON/OFF works
   - Existing tests run after flash

### **3. Fine-tune Configuration**

Adjust `config/rfp-automation-config.json`:
- `TabCountToStartButton`: Number of TABs to reach Start button
- `FlashTimeout`: Timeout for flash operation
- `LedDetectTimeout`: Timeout for LED detection
- `RetryAttempts`: Number of retries for finding RFP

---

**Status**: ✅ Mainform.cs integration complete  
**Last Updated**: 2026-05-18  
**Ready for**: DI registration and testing
