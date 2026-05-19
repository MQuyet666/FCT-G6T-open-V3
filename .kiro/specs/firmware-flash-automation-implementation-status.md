# RFP Flash Automation - Implementation Status

## ✅ Completed Files (10/11)

### Domain Layer
- [x] `FirmwareFlashResult.cs` - Model kết quả nạp code
- [x] `RfpAutomationConfig.cs` - Configuration model
- [x] `IRfpWindowAutomation.cs` - Interface cho RFP automation

### Application Layer
- [x] `IRfpFlashAutomationService.cs` - Main service interface
- [x] `IRfpFlashLedDetectionService.cs` - LED detection interface
- [x] `RfpFlashAutomationService.cs` - Main orchestrator
- [x] `RfpFlashLedDetectionService.cs` - LED detection logic

### Infrastructure Layer
- [x] `WindowsApiWrapper.cs` - user32.dll wrapper (SHARED)
- [x] `RfpWindowAutomation.cs` - RFP Windows automation

### Configuration
- [x] `rfp-automation-config.json` - Configuration file

---

## ⏳ Remaining Tasks

### 1. Update Mainform.cs (Presentation Layer)
**File**: `src/Presentation/Forms/Mainform.cs`

**Changes needed:**
```csharp
// 1. Add field
private readonly IRfpFlashAutomationService _rfpFlashService;

// 2. Update constructor
public Mainform(
    // ... existing parameters ...
    IRfpFlashAutomationService rfpFlashService)  // ADD THIS
{
    // ... existing code ...
    _rfpFlashService = rfpFlashService;  // ADD THIS
}

// 3. Update btnStart_Click - ADD BEFORE running tests
if (_currentDeviceType is "button" or "smoke" or "heat")
{
    AppendLog($"[RFP-FLASH] Bắt đầu nạp code RFP cho {_currentDeviceType}...");
    
    var roi1 = ToRoiRegion(_cameraPreview.GetRoi1SourceRect());
    var buttonRois = _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase)
        ? _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList()
        : null;
    
    var flashResult = await _rfpFlashService.FlashAndVerifyAsync(
        _currentDeviceType,
        roi1,
        buttonRois,
        progress,
        ct).ConfigureAwait(true);
    
    if (!flashResult.IsSuccess)
    {
        AppendLog($"[RFP-FLASH][FAIL] {flashResult.ErrorMessage}");
        SetTestFlowStatus(TestFlowStatus.Fail);
        foreach (var testName in GetCurrentDeviceTestNames())
        {
            SetTestFailed(testName);
        }
        return;
    }
    
    AppendLog("[RFP-FLASH][PASS] Nạp code RFP thành công!");
}

// Continue with existing test flow...
```

---

### 2. Register Services in DI Container
**File**: `Program.cs` or `Startup.cs` or DI configuration file

**Add these registrations:**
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

---

### 3. Update Configuration Loading
**File**: `appsettings.json` or configuration loader

**Ensure config file is loaded:**
```csharp
// If using appsettings.json, merge rfp-automation-config.json
var configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile("config/rfp-automation-config.json", optional: true)  // ADD THIS
    .Build();
```

---

### 4. Fix LED Detection Logic (TODO in code)
**File**: `RfpFlashLedDetectionService.cs`

**Line ~200**: Method `CheckBlueLedInRoi` is a placeholder

**Action needed:**
- Integrate with existing `ILedDetectionService`
- Implement actual blue LED detection for Smoke/Heat
- Or reuse existing LED detection methods

---

### 5. Testing Checklist

#### Unit Testing (Optional)
- [ ] Test `WindowsApiWrapper` - Mock user32.dll calls
- [ ] Test `RfpWindowAutomation` - Mock window finding
- [ ] Test `RfpFlashAutomationService` - Mock dependencies

#### Integration Testing
- [ ] **Button device**: Flash → Detect 3 ROI blink → Run tests
- [ ] **Smoke device**: Flash → Detect ROI1 blue blink → Run tests
- [ ] **Heat device**: Flash → Detect ROI1 blue blink → Run tests
- [ ] **Bell device**: Skip flash → Run tests directly
- [ ] **Error case**: RFP not running
- [ ] **Error case**: Flash timeout (10s)
- [ ] **Error case**: LED not detected (3s)
- [ ] **Error case**: User cancellation

---

## 📝 Next Steps

1. **Find DI registration file**
   - Search for `services.AddSingleton` or `services.AddScoped`
   - Likely in `Program.cs`, `Startup.cs`, or `ServiceCollectionExtensions.cs`

2. **Update Mainform.cs**
   - Add `IRfpFlashAutomationService` injection
   - Add flash automation call in `btnStart_Click`

3. **Test with real hardware**
   - Open Renesas Flash Programmer
   - Load firmware file
   - Run test with Button/Smoke/Heat device
   - Verify LED detection works

4. **Fine-tune configuration**
   - Adjust `TabCountToStartButton` if needed
   - Adjust timeouts based on actual flash duration
   - Adjust polling intervals for LED detection

---

## 🐛 Known Issues / TODOs

1. **LED Detection for Smoke/Heat**
   - `CheckBlueLedInRoi` method is placeholder
   - Need to integrate with actual LED detection service
   - May need to add blue color detection to `ILedDetectionService`

2. **Configuration Loading**
   - Need to verify `rfp-automation-config.json` is loaded correctly
   - May need to update `appsettings.json` or config builder

3. **Error Handling**
   - Add more detailed error messages
   - Add retry logic for LED detection
   - Add logging for debugging

---

## 📊 Implementation Progress

| Phase | Status | Files |
|-------|--------|-------|
| Domain Layer | ✅ Complete | 3/3 |
| Infrastructure Layer | ✅ Complete | 2/2 |
| Application Layer | ✅ Complete | 4/4 |
| Configuration | ✅ Complete | 1/1 |
| Presentation Layer | ⏳ Pending | 0/1 |
| DI Registration | ⏳ Pending | 0/1 |
| Testing | ⏳ Pending | 0/8 |

**Overall Progress: 10/11 files created (91%)**

---

**Last Updated**: 2026-05-18  
**Status**: Ready for integration and testing
