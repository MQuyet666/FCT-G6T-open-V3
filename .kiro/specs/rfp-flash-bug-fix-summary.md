# 🐛 RFP Flash Automation - Bug Fix Summary

## Vấn đề (Query 14)
Khi chọn thiết bị test là **Nút bấm** và bấm nút **Start**, chương trình **KHÔNG MỞ** file `.rpj` như mong đợi.

### Kịch bản mong muốn:
```
Phase 1: RFP Flash Automation
├─ 0. ⚡ Cấp nguồn G6T (Power ON)
├─ 1. 🔍 Kiểm tra RFP window
│   ├─ Nếu RFP đã mở → Dùng window hiện tại
│   └─ Nếu RFP chưa mở → Mở file .rpj
├─ 2. 🖱️ Bấm Start button
├─ 3. ⏳ Chờ nạp code + Detect LED
└─ 4. 🔌 Tắt nguồn G6T (Power OFF)
```

---

## 🔍 Root Cause Analysis

### Vấn đề phát hiện:
File `config/appsettings.json` **KHÔNG CÓ** section `RfpAutomation`!

### Tại sao lại xảy ra:
1. Config RFP được tạo trong file riêng: `config/rfp-automation-config.json`
2. Nhưng `Program.cs` load config từ `appsettings.json`:
   ```csharp
   var rfpConfig = configuration.GetSection("RfpAutomation").Get<RfpAutomationConfig>() 
                   ?? new RfpAutomationConfig();
   ```
3. Vì `appsettings.json` không có section `RfpAutomation` → Config trả về **default values**
4. Default `ButtonRpjFilePath = string.Empty` → File không được mở

---

## ✅ Solution Applied

### 1. Merge Config vào `appsettings.json`
**File**: `HardwareTestApp/config/appsettings.json`

**Thêm section mới**:
```json
{
  "Serial": { ... },
  "TestTimeouts": { ... },
  "CameraRuntime": { ... },
  "Logging": { ... },
  "RfpAutomation": {
    "RfpProcessName": "Renesas Flash Programmer",
    "ButtonRpjFilePath": "C:\\Users\\DELL\\Downloads\\GS06_MCU_V1\\GS06_MCU_V1\\GS06_MCU_new.rpj",
    "SmokeRpjFilePath": "",
    "HeatRpjFilePath": "",
    "DelayAfterOpenRpj": 5000,
    "TabCountToStartButton": 1,
    "FlashTimeout": "00:00:10",
    "LedDetectTimeout": "00:00:03",
    "RetryAttempts": 2,
    "DelayBetweenKeyPress": 100,
    "DelayAfterFocus": 500,
    "LedDetectPollInterval": 100
  }
}
```

### 2. Xóa file config cũ
**Deleted**: `config/rfp-automation-config.json` (không còn cần thiết)

---

## 🧪 Verification

### Build Status:
✅ **SUCCESS** - No compilation errors

```bash
dotnet build
# Build succeeded in 15.6s
```

### Expected Behavior (Sau khi fix):
1. Chọn device type = **Button**
2. Bấm nút **Start**
3. App sẽ:
   - Kiểm tra RFP có đang chạy không
   - Nếu chưa → Mở file `GS06_MCU_new.rpj`
   - Chờ 5 giây cho RFP load
   - Tìm RFP window
   - Bấm Start button
   - Detect LED
   - Power OFF G6T

---

## 📝 Files Changed

| File | Action | Description |
|------|--------|-------------|
| `config/appsettings.json` | ✏️ Modified | Added `RfpAutomation` section |
| `config/rfp-automation-config.json` | ❌ Deleted | Redundant config file |

---

## 🎯 Next Steps

### Testing Checklist:
- [ ] Test với device type = **Button**
- [ ] Verify file `.rpj` được mở tự động (nếu RFP chưa chạy)
- [ ] Verify sử dụng window hiện tại (nếu RFP đã chạy)
- [ ] Test với device type = **Smoke** (cần thêm `SmokeRpjFilePath`)
- [ ] Test với device type = **Heat** (cần thêm `HeatRpjFilePath`)

### Configuration Updates Needed:
```json
"SmokeRpjFilePath": "C:\\Path\\To\\Smoke\\Project.rpj",
"HeatRpjFilePath": "C:\\Path\\To\\Heat\\Project.rpj"
```

---

## 📚 Related Documentation
- Main Spec: `.kiro/specs/firmware-flash-automation.md`
- Implementation Status: `.kiro/specs/firmware-flash-automation-implementation-status.md`
- Mainform Integration: `.kiro/specs/mainform-integration-complete.md`
