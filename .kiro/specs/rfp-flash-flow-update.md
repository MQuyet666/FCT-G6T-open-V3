# 🔄 RFP Flash Flow Update - Keep Power ON

## Thay đổi Flow (Query 15)

### Flow CŨ:
```
0. ⚡ Cấp nguồn G6T
1. 🔍 Kiểm tra RFP → Mở file nếu cần
2. 🖱️ Bấm Start button
3. ⏳ Chờ nạp code + Detect LED
4. 🔌 Tắt nguồn G6T ← LUÔN LUÔN TẮT
5. ✅ Return result
```

### Flow MỚI:
```
0. ⚡ Cấp nguồn G6T (nếu fail → warning, vẫn tiếp tục)
1. 🔍 Kiểm tra RFP → Mở file nếu cần
2. 🖱️ Bấm Start button
3. ⏳ Chờ nạp code + Detect LED (timeout 30s, LED detect 25s)
4. ✅ PASS bài test LED Test
5. 🔌 GIỮ NGUỒN G6T → Tiếp tục test flow Button test
```

---

## 🎯 Mục đích thay đổi

**Trước đây:**
- Sau khi nạp code xong → Tắt nguồn G6T
- Phải cấp nguồn lại trong test flow tiếp theo
- Mất thời gian và không cần thiết

**Bây giờ:**
- Sau khi nạp code xong → **GIỮ NGUỒN** G6T
- Test flow tiếp theo sử dụng luôn nguồn đang bật
- Tiết kiệm thời gian, flow mượt mà hơn

---

## 📝 Chi tiết thay đổi

### 1. Success Case (LED detected)
```csharp
if (ledResult.IsPassed)
{
    progress?.Report($"[RFP-FLASH][PASS] Nạp code RFP thành công! LED test PASS.");
    progress?.Report("[RFP-FLASH] Giữ nguồn G6T để tiếp tục test flow...");
    // NO Power OFF - keep power for next tests
    return FirmwareFlashResult.Success(...);
}
```

### 2. Failure Cases (Power OFF only on error)

**LED detection failed:**
```csharp
else
{
    progress?.Report($"[RFP-FLASH][FAIL] LED không được detect...");
    progress?.Report("[RFP-FLASH] Tắt nguồn G6T do nạp code thất bại...");
    await PowerOffG6TAsync(progress, ct);
    return FirmwareFlashResult.Failure(...);
}
```

**Exception/Cancellation:**
```csharp
catch (OperationCanceledException)
{
    progress?.Report("[RFP-FLASH] Tắt nguồn G6T do bị hủy...");
    await PowerOffG6TAsync(progress, CancellationToken.None);
    return FirmwareFlashResult.Failure(...);
}
```

**Other errors (file open, window not found, click failed):**
```csharp
progress?.Report("[RFP-FLASH] Tắt nguồn G6T do lỗi...");
await PowerOffG6TAsync(progress, ct);
return FirmwareFlashResult.Failure(...);
```

---

## 🔍 Logic Summary

| Scenario | Power OFF? | Reason |
|----------|-----------|--------|
| ✅ LED detected (SUCCESS) | ❌ NO | Giữ nguồn cho test flow tiếp theo |
| ❌ LED not detected (FAIL) | ✅ YES | Nạp code thất bại, cần reset |
| ❌ RFP file open failed | ✅ YES | Lỗi setup, cần cleanup |
| ❌ RFP window not found | ✅ YES | Lỗi setup, cần cleanup |
| ❌ Click Start failed | ✅ YES | Lỗi automation, cần cleanup |
| ❌ User cancelled | ✅ YES | User hủy, cần cleanup |
| ❌ Exception | ✅ YES | Lỗi không mong đợi, cần cleanup |

---

## 🧪 Expected Behavior

### Test thành công:
```
11:34:10 [RFP-FLASH] Bắt đầu nạp code RFP cho button...
11:34:10 [RFP-FLASH] Bước 0: Cấp nguồn G6T...
11:34:10 [RFP-FLASH] Đã cấp nguồn G6T thành công.
11:34:10 [RFP-FLASH] Bước 1a: Kiểm tra RFP...
11:34:10 [RFP-FLASH] RFP đã mở sẵn, sử dụng window hiện tại.
11:34:10 [RFP-FLASH] Bước 2: Đang tìm Renesas Flash Programmer...
11:34:10 [RFP-FLASH] Đã tìm thấy RFP, đang bấm Start...
11:34:11 [RFP-FLASH] Bước 3: Đã bấm Start, đang chờ nạp code... (timeout 30s)
11:34:11 [RFP-FLASH] Detecting LED for button... (timeout 25s)
11:34:15 [RFP-FLASH][PASS] Nạp code RFP thành công! LED test PASS. (thời gian: 5s)
11:34:15 [RFP-FLASH] Giữ nguồn G6T để tiếp tục test flow...
11:34:15 [STEP] Power ACK: Bắt đầu test Button...  ← Tiếp tục test flow
```

### Test thất bại:
```
11:34:28 [ACK][FAIL] LED ROI Detect - không thấy đúng ROI...
11:34:28 [RFP-FLASH][FAIL] LED không được detect sau khi nạp code.
11:34:28 [RFP-FLASH] Tắt nguồn G6T do nạp code thất bại...
11:34:28 [RFP-FLASH] Đang tắt nguồn G6T...
11:34:28 [RFP-FLASH] Đã tắt nguồn G6T thành công.
11:34:28 [RESULT][FAIL] RFP Flash - LED không được detect...
11:34:28 === TEST FLOW DUNG DO FAIL ===
```

---

## 📚 Files Changed

| File | Lines Changed | Description |
|------|---------------|-------------|
| `RfpFlashAutomationService.cs` | ~50 lines | Removed Power OFF from success path, added to error paths |

---

## ✅ Testing Checklist

- [ ] Test Button device - RFP flash success → Verify power stays ON
- [ ] Test Button device - RFP flash fail → Verify power turns OFF
- [ ] Test Smoke device - RFP flash success → Verify power stays ON
- [ ] Test Heat device - RFP flash success → Verify power stays ON
- [ ] Test cancellation → Verify power turns OFF
- [ ] Verify existing test flow continues after RFP flash

---

## 🔗 Related Documents

- Main Spec: `.kiro/specs/firmware-flash-automation.md`
- Bug Fix Summary: `.kiro/specs/rfp-flash-bug-fix-summary.md`
- Mainform Integration: `.kiro/specs/mainform-integration-complete.md`
