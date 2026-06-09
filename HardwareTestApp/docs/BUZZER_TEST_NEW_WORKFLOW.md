# BUZZER TEST - NEW WORKFLOW

## 📋 MỤC ĐÍCH
Kiểm tra buzzer (còi) trên thiết bị chuông đèn có hoạt động đúng bằng cách:
1. Kích hoạt buzzer qua G6T ButtonBell2
2. Gửi lệnh test buzzer qua RS485
3. Kiểm tra G6T nhận được tín hiệu buzzer kêu qua ReadSensorSignal

---

## 🔄 QUY TRÌNH 3 BƯỚC

### **BƯỚC 1: Kích hoạt ButtonBell2**
**Mô tả:** Gửi lệnh ButtonBell2 ON cho G6T để chuẩn bị kích hoạt buzzer

**PC Send:**
```text
1F 2F 3F FF 00 08 02 01 E4
```
- CMD: `0x08` (RelayOutput / ButtonBell)
- Data: `0x02 0x01` (ButtonBell2 ON)

**G6T Response (expect):**
```text
1F 2F 3F FF 01 08 06 E2  (Status=0x06: SUCCESS)
```

**Timeout:** 3 giây

**Logic:**
- Gửi ButtonBell2 ON
- Chờ ACK từ G6T (timeout 3s)
- Nếu nhận được ACK SUCCESS → Delay 3s
- Nếu TIMEOUT hoặc FAIL → Retry (tối đa 3 lần)

---

### **BƯỚC 2: Gửi RS485 buzzer_self_test (Song song với Bước 3)**
**Mô tả:** Gửi lệnh test buzzer đến Gateway qua RS485 để kích hoạt buzzer

**RS485 Command:**
- Test ID: `0x11` (buzzer_self_test)
- Category: SELF (0x00)

**Logic:**
- Gửi frame RS485 buzzer_self_test (0x11)
- **KHÔNG chờ response từ RS485** (no-ack)
- Timeout: 5 giây (cho toàn bộ Bước 2+3)

---

### **BƯỚC 3: Gửi ReadSensorSignal (Song song với Bước 2)**
**Mô tả:** Đọc tín hiệu từ sensor (buzzer) qua ReadSensorSignal để xác định buzzer có kêu hay không

**PC Send:**
```text
1F 2F 3F FF 00 0A 00 E5
```
- CMD: `0x0A` (ReadSensorSignal)
- Data: `0x00`

**G6T Response (expect):**
```text
Success: 1F 2F 3F FF 01 02 06 EA  (CommandId=0x02, Status=0x06: SUCCESS)
Failed:  1F 2F 3F FF 01 02 15 FE  (CommandId=0x02, Status=0x15: FAILED)
```

**⚠️ LƯU Ý:**
- Response trả về với **CommandId=0x02 (TestButton)**, không phải 0x0A
- Đây là đặc điểm của G6T firmware

**Timeout:** 5 giây

**Logic:**
1. Gửi ReadSensorSignal (0x0A)
2. Delay 150ms để lệnh được gửi trước
3. Gửi RS485 buzzer_self_test (0x11) ngay sau đó
4. Đợi response từ ReadSensorSignal (timeout 5s)
5. Kiểm tra response:
   - CommandId phải là `0x02` (TestButton)
   - Status=`0x06` → **PASS** (Buzzer kêu, G6T nghe được)
   - Status=`0x15` → **FAIL** (Buzzer không kêu hoặc G6T không nghe được)
   - Status khác → **FAIL** (Invalid response)

---

## ⚙️ RETRY LOGIC

**Số lần retry tối đa:** 3 lần

**Retry khi nào:**
- ButtonBell2 ON timeout 3s
- ButtonBell2 ON Status != 0x06
- RS485 buzzer_self_test gửi thất bại
- ReadSensorSignal timeout 5s
- ReadSensorSignal CommandId != 0x02
- ReadSensorSignal Status = 0x15 (FAIL)
- ReadSensorSignal Status invalid

**Delay giữa các retry:** 2 giây

---

## 🧹 CLEANUP (TEARDOWN)

**Luôn thực hiện dù PASS hay FAIL:**
- Gửi ButtonBell2 OFF (0x08 02 00) để cleanup

**PC Send:**
```text
1F 2F 3F FF 00 08 02 00 E5
```

**G6T Response (expect):**
```text
1F 2F 3F FF 01 08 06 E2  (Status=0x06: SUCCESS)
```

---

## 📊 TIMELINE MỘT ATTEMPT HOÀN CHỈNH

```
T+0s     : Gửi ButtonBell2 ON (0x08 02 01)
T+0s-3s  : Chờ ACK từ G6T (timeout 3s)
T+3s     : Delay 3s sau khi nhận ACK
T+6s     : Gửi ReadSensorSignal (0x0A) → Background task chờ response
T+6.15s  : Gửi RS485 buzzer_self_test (0x11) no-ack
T+6s-11s : Đợi ReadSensorSignal response (timeout 5s kể từ T+6s)
T+11s    : Kiểm tra response → PASS/FAIL
T+11s    : Cleanup: ButtonBell2 OFF (0x08 02 00)
```

**Tổng thời gian tối đa mỗi attempt:** ~12 giây
**Tổng thời gian tối đa cả 3 attempts:** ~38 giây (12s × 3 + 2s delay × 2)

---

## ✅ ĐIỀU KIỆN PASS

```csharp
// Test PASS khi:
1. ButtonBell2 ON nhận ACK SUCCESS (Status=0x06)
2. RS485 buzzer_self_test gửi thành công (no exception)
3. ReadSensorSignal nhận response:
   - CommandId = 0x02 (TestButton)
   - Status = 0x06 (SUCCESS)
4. ButtonBell2 OFF cleanup thành công (optional)
```

---

## ❌ ĐIỀU KIỆN FAIL

Test FAIL khi một trong các trường hợp sau xảy ra sau 3 lần retry:
- ButtonBell2 ON timeout hoặc Status != 0x06
- RS485 buzzer_self_test gửi thất bại
- ReadSensorSignal timeout 5s
- ReadSensorSignal CommandId != 0x02
- ReadSensorSignal Status = 0x15 (FAILED)
- ReadSensorSignal Status invalid

---

## 🔍 SO SÁNH VỚI WORKFLOW CŨ

| **Tiêu chí** | **Workflow Cũ** | **Workflow Mới** |
|--------------|------------------|------------------|
| **G6T Command** | TestButton (0x02) | ButtonBell2 ON (0x08 02 01) |
| **RS485 Command** | buzzer_self_test (0x11) × 3 lần | buzzer_self_test (0x11) × 1 lần |
| **G6T Response** | Chờ ACK TestButton (0x02) | Chờ ReadSensorSignal (0x0A) response |
| **Timeout** | 5s cho G6T TestButton | 3s cho ButtonBell2, 5s cho ReadSensorSignal |
| **Retry Logic** | 3 attempts, 3 RS485/attempt | 3 attempts, 1 RS485/attempt |
| **Cleanup** | Không có | ButtonBell2 OFF |
| **Tổng RS485 tối đa** | 9 lần (3×3) | 3 lần (1×3) |

**Ưu điểm Workflow Mới:**
- ✅ Rõ ràng hơn: ButtonBell2 kích hoạt buzzer
- ✅ Ít RS485 hơn: 3 lần thay vì 9 lần
- ✅ Cleanup đầy đủ: ButtonBell2 OFF sau test
- ✅ Sử dụng ReadSensorSignal chuyên dụng thay vì TestButton
- ✅ Parallel execution: RS485 + ReadSensorSignal chạy song song

---

## 🔧 CODE IMPLEMENTATION

**Method chính:** `RunNewBuzzerTestAsync()`

**Location:** `BellDeviceTestService.cs`

**Dependencies:**
- `_testOrchestrator.ButtonBell2Async()` - Gửi ButtonBell2 ON
- `_testOrchestrator.ButtonBell2OffAsync()` - Gửi ButtonBell2 OFF
- `_testOrchestrator.ReadSensorSignalAsync()` - Gửi ReadSensorSignal
- `_rs485Service.SendBuzzerSelfTestNoAckAsync()` - Gửi RS485 buzzer test

**Error Handling:**
- Try-catch cho mỗi bước
- Cleanup trong finally block
- Retry logic với delay 2s giữa các lần

---

## 📝 LOG EXAMPLE

```
[STEP] Buzzer Test (Attempt 1/3) - Buoc 1: gui ButtonBell2 ON (0x08 02 01) toi G6T, cho ACK 3s.
[TX][G6T] 1F 2F 3F FF 00 08 02 01 E4
[RX][G6T] 1F 2F 3F FF 01 08 06 E2
[ACK][PASS] ButtonBell2 ON - G6T ACK OK
[INFO] Buzzer Test: delay 3s sau ButtonBell2 ON truoc khi chay Buoc 2 va 3.
[STEP] Buzzer Test - Buoc 2+3: Song song gui RS485 buzzer_self_test (0x11) + ReadSensorSignal (0x0A)
[INFO] Buzzer Test: gui RS485 buzzer_self_test (0x11) toi DT COM (no-ack).
[INFO] Buzzer Test: RS485 buzzer_self_test da gui thanh cong.
[INFO] Buzzer Test: cho ReadSensorSignal (0x0A) response tu G6T (timeout 5s)...
[TX][G6T] ReadSensorSignal: 1F 2F 3F FF 00 0A 00 E5
[RX][G6T] ReadSensorSignal: 1F 2F 3F FF 01 02 06 EA
[INFO] Buzzer Test: ReadSensorSignal response - CommandId=0x02, Status=0x06
[ACK][PASS] Buzzer Test - ReadSensorSignal Status=0x06 (SUCCESS) - Buzzer hoat dong tot!
[CLEANUP] Buzzer Test: gui ButtonBell2 OFF (0x08 02 00) de cleanup.
[TX][G6T] ButtonBell2 OFF: 1F 2F 3F FF 00 08 02 00 E5
[RX][G6T] ButtonBell2 OFF: 1F 2F 3F FF 01 08 06 E2
[CLEANUP] ButtonBell2 OFF thanh cong.
```

---

## 🎯 TÓM TẮT

**Buzzer Test Mới = 3 bước đơn giản:**
1. **ButtonBell2 ON** → Kích hoạt buzzer
2. **RS485 + ReadSensorSignal** → Test buzzer + Đọc tín hiệu
3. **ButtonBell2 OFF** → Cleanup

**Kết quả:**
- ✅ PASS nếu ReadSensorSignal Status=0x06
- ❌ FAIL nếu ReadSensorSignal Status=0x15 hoặc timeout
- 🔄 Retry tối đa 3 lần nếu FAIL
