# RFP Flash Automation - Updated Flow với Power Control

## 🔄 Complete Flow khi chọn Button và bấm START

```
User chọn Button → Bấm START
    ↓
╔═══════════════════════════════════════════════════════════╗
║  🆕 PHASE 1: RFP FLASH AUTOMATION (13-16s)               ║
╚═══════════════════════════════════════════════════════════╝
    ↓
┌─────────────────────────────────────────────────────────┐
│ Bước 0: Cấp nguồn G6T (Power ON)                       │
│ - Kết nối G6T COM nếu chưa kết nối                     │
│ - Gửi lệnh PowerOn tới G6T                             │
│ - Chờ ACK từ G6T                                       │
│ - Thời gian: ~1-2s                                     │
└─────────────────────────────────────────────────────────┘
    ↓
┌─────────────────────────────────────────────────────────┐
│ Bước 1: Tìm RFP Window                                 │
│ - Tìm process "Renesas Flash Programmer"               │
│ - Retry 2 lần nếu không tìm thấy                       │
│ - Thời gian: ~0.5-1s                                   │
│ - FAIL nếu: RFP chưa mở → Power OFF → Dừng            │
└─────────────────────────────────────────────────────────┘
    ↓
┌─────────────────────────────────────────────────────────┐
│ Bước 2: Bấm Start Button trong RFP                     │
│ - Focus vào RFP window                                 │
│ - Bấm TAB 1 lần (di chuyển đến Start button)          │
│ - Bấm ENTER (click Start)                             │
│ - Thời gian: ~0.5s                                     │
│ - FAIL nếu: Không bấm được → Power OFF → Dừng         │
└─────────────────────────────────────────────────────────┘
    ↓
┌─────────────────────────────────────────────────────────┐
│ Bước 3: Chờ nạp code + Detect LED                      │
│ - RFP bắt đầu nạp firmware vào thiết bị                │
│ - Đồng thời detect LED để biết khi nào nạp xong        │
│ - Timeout: 10s cho nạp code                            │
│ - Timeout: 3s cho detect LED                           │
│ - Button: Detect 3 ROI blink                           │
│ - Smoke/Heat: Detect ROI1 blue blink                   │
│ - Thời gian: ~10-12s                                   │
└─────────────────────────────────────────────────────────┘
    ↓
┌─────────────────────────────────────────────────────────┐
│ Bước 4: Tắt nguồn G6T (Power OFF) ← LUÔN THỰC HIỆN    │
│ - Gửi lệnh PowerOff tới G6T                           │
│ - Chờ ACK từ G6T                                       │
│ - Thời gian: ~1-2s                                     │
│ - NOTE: Luôn thực hiện dù PASS hay FAIL               │
└─────────────────────────────────────────────────────────┘
    ↓
    ├─ PASS → Tiếp tục Phase 2
    └─ FAIL → Dừng, hiển thị lỗi
    ↓
╔═══════════════════════════════════════════════════════════╗
║  ✅ PHASE 2: EXISTING TEST FLOW (19-29s)                ║
╚═══════════════════════════════════════════════════════════╝
    ↓
1. LED Test (Cấp nguồn + Detect LED 3 ROI)
2. Button Test (Activate + Detect ROI3 Red)
3. Calib Set ON
4. UART On
5. Lora Test
    ↓
PASS/FAIL
```

---

## 📋 Chi tiết Log Messages

### **✅ Success Flow:**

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

[STEP] Kết nối G6T COM: COM3
[STEP] Bật camera preview để detect ROI1
[STEP] Cấp nguồn: gửi frame tới G6T, chờ ACK 3s
...
=== TEST FLOW HOAN TAT ===
```

---

### **❌ Error Flow 1: RFP không mở**

```
=== START TEST: BUTTON ===

[RFP-FLASH] Bắt đầu nạp code RFP cho button...

[RFP-FLASH] Bước 0: Cấp nguồn G6T...
[RFP-FLASH] Đang cấp nguồn G6T...
[RFP-FLASH] Đã cấp nguồn G6T thành công.

[RFP-FLASH] Bước 1: Đang tìm Renesas Flash Programmer...
[RFP-FLASH] Chưa tìm thấy RFP, thử lại... (1/2)
[RFP-FLASH] Chưa tìm thấy RFP, thử lại... (2/2)
[RFP-FLASH][FAIL] Renesas Flash Programmer chưa chạy. Vui lòng mở RFP trước khi test.

[RFP-FLASH] Bước 4: Tắt nguồn G6T...
[RFP-FLASH] Đang tắt nguồn G6T...
[RFP-FLASH] Đã tắt nguồn G6T thành công.

=== TEST FLOW DUNG DO FAIL ===
```

---

### **❌ Error Flow 2: LED không detect**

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
[RFP-FLASH][FAIL] Button LED not detected - timeout 3.0s

[RFP-FLASH] Bước 4: Tắt nguồn G6T...
[RFP-FLASH] Đang tắt nguồn G6T...
[RFP-FLASH] Đã tắt nguồn G6T thành công.

[RFP-FLASH][FAIL] LED không được detect sau khi nạp code.

=== TEST FLOW DUNG DO FAIL ===
```

---

### **❌ Error Flow 3: User Cancel**

```
=== START TEST: BUTTON ===

[RFP-FLASH] Bắt đầu nạp code RFP cho button...

[RFP-FLASH] Bước 0: Cấp nguồn G6T...
[RFP-FLASH] Đang cấp nguồn G6T...
[RFP-FLASH] Đã cấp nguồn G6T thành công.

[RFP-FLASH] Bước 1: Đang tìm Renesas Flash Programmer...
[RFP-FLASH] Đã tìm thấy RFP, đang bấm Start...

[RFP-FLASH] Bước 2: Đã bấm Start, đang chờ nạp code... (timeout 10.0s)
[INFO] Test bi huy.

[RFP-FLASH] Bước 4: Tắt nguồn G6T...
[RFP-FLASH] Đang tắt nguồn G6T...
[RFP-FLASH] Đã tắt nguồn G6T thành công.

[RFP-FLASH][FAIL] User cancelled

=== TEST FLOW DUNG DO FAIL ===
```

---

## ⏱️ Timing Breakdown

| Step | Thời gian | Mô tả |
|------|-----------|-------|
| **Bước 0: Power ON** | ~1-2s | Cấp nguồn G6T |
| **Bước 1: Find RFP** | ~0.5-1s | Tìm RFP window |
| **Bước 2: Click Start** | ~0.5s | Bấm Start button |
| **Bước 3: Flash + LED** | ~10-12s | Nạp code + Detect LED |
| **Bước 4: Power OFF** | ~1-2s | Tắt nguồn G6T |
| **TỔNG PHASE 1** | **~13-18s** | RFP Flash Automation |
| **PHASE 2** | ~19-29s | Existing tests |
| **TỔNG CỘNG** | **~32-47s** | Toàn bộ test flow |

---

## 🔑 Key Points

### **1. Power Control**
- ✅ **Power ON** trước khi nạp code
- ✅ **Power OFF** sau khi detect LED (hoặc khi có lỗi)
- ✅ **Luôn Power OFF** dù PASS hay FAIL (cleanup)

### **2. Error Handling**
- ❌ Nếu Power ON fail → Dừng ngay
- ❌ Nếu RFP không tìm thấy → Power OFF → Dừng
- ❌ Nếu Click Start fail → Power OFF → Dừng
- ❌ Nếu LED không detect → Power OFF → Dừng
- ❌ Nếu User cancel → Power OFF → Dừng

### **3. Cleanup**
- 🧹 Power OFF được gọi trong `finally` block
- 🧹 Đảm bảo cleanup dù có exception
- 🧹 Sử dụng `CancellationToken.None` khi cleanup để tránh bị cancel

---

## 📝 Code Integration

### **Mainform.cs - btnStart_Click**

```csharp
// BEFORE running tests
if (_currentDeviceType is "button" or "smoke" or "heat")
{
    var g6tComPort = cbG6tCom.SelectedItem as string ?? string.Empty;
    var roi1 = ToRoiRegion(_cameraPreview.GetRoi1SourceRect());
    var buttonRois = _currentDeviceType.Equals("button", StringComparison.OrdinalIgnoreCase)
        ? _cameraPreview.GetButtonRoiSourceRects().Select(ToRoiRegion).ToList()
        : null;
    
    var flashResult = await _rfpFlashService.FlashAndVerifyAsync(
        _currentDeviceType,
        g6tComPort,        // ← G6T COM port
        roi1,
        buttonRois,
        progress,
        ct).ConfigureAwait(true);
    
    if (!flashResult.IsSuccess)
    {
        // Handle failure...
        return;
    }
}

// Continue with existing test flow...
```

---

**Last Updated**: 2026-05-18  
**Status**: Ready for integration
