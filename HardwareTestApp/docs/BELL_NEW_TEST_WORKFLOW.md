# Luồng Test Mới Cho Thiết Bị Chuông Đèn (Bell Device)

| Thuộc tính    | Giá trị                                                |
| ------------- | ------------------------------------------------------ |
| Mã tài liệu   | BELL-NEW-WORKFLOW                                      |
| Phiên bản     | 1.0.0                                                  |
| Ngày tạo      | 02/06/2026                                             |
| Phạm vi       | Luồng test mới: Power On + WiFi Config qua RS485      |

## 1. Tổng Quan Thay Đổi

### 1.1 Test Cũ (Đã Xóa)
- ✗ DT COM (UART) Connection
- ✗ Camera Preview
- ✗ LED Test (Camera ROI detect)
- ✗ Button Test (0x02)
- ✗ Device Test (LoRa/Battery/5V - 0x07)

### 1.2 Test Mới (Hiện Tại)
- ✓ G6T Power On
- ✓ RS485 Handshake
- ✓ WiFi Config (SET_WIFIINFO 0x0D)
- ✓ Server Config (SET_SERVERINFO 0x09) - Optional

## 2. Luồng Hoạt Động Mới

```
START
  ↓
[STEP 1/2] Kết nối G6T COM và Power On
  ├─ Kết nối G6T COM (nếu chưa kết nối)
  ├─ Gửi lệnh Power On
  ├─ Chờ ACK từ G6T (timeout 3s)
  └─ Delay 1s cho chuông đèn khởi động
  ↓
  PASS? → NO → STOP
  ↓ YES
[STEP 2/2] Cấu hình WiFi qua RS485
  ├─ Kết nối DT COM (RS485) @ 9600 baud
  ├─ RS485 Handshake → Lấy Gateway Serial
  ├─ Derive AES Key từ Serial
  ├─ Gửi SET_WIFIINFO (SSID + Password)
  ├─ Delay 2s cho Gateway xử lý
  └─ [Optional] Gửi SET_SERVERINFO (MQTT URI)
  ↓
END - Hiển thị kết quả
```

## 3. Log Output Mẫu

### 3.1 Log Thành Công

```
========================================
   CHUONG DEN (BELL) - BAI TEST MOI
========================================

[STEP 1/2] Ket noi G6T COM va Power On
----------------------------------------
[INFO] Ket noi G6T COM thanh cong: COM3 @ 115200 baud
[SENDING] Gui lenh Power On toi G6T...
[TX][G6T] 1F 2F 3F FF 00 01 01 XX XX
[RX][G6T] 1F 2F 3F FF 01 01 00 XX
[ACK][PASS] Power On - G6T ACK OK, chuong den da duoc cap nguon
[INFO] Delay 1s de cho chuong den khoi dong...

[STEP 2/2] Cau hinh WiFi qua RS485
----------------------------------------
[STEP] ========== CAU HINH WIFI QUA RS485 ==========
[INFO] RS485 ket noi thanh cong: COM5 @ 9600 baud
[STEP] RS485 Handshake: gửi 0x01 để lấy Gateway Serial
[TX][RS485] 1F 2F 3F FF 01 09 2A
[RX][RS485] 1F 2F 3F FF 02 30 30 32 30 32 32 30 39 30 30 30 32 XX XX
[ACK][PASS] RS485 Handshake - Gateway Serial: 002022090002
[INFO] AES Key derived từ serial: 2B 7E 15 16 29 AE D2 A6 AB F7 15 99 09 CF XX XX
[STEP] Cau hinh WiFi: SSID='EMIC-FACTORY'
[SENDING] Gui lenh SET_WIFIINFO toi Gateway...
[TX][RS485] 1F 2F 3F FF 05 0D 45 4D 49 43 2D 46 41 43 54 4F 52 59 00 66 61 63 74 6F 72 79 32 30 32 34 00 XX XX
[RX][RS485] 1F 2F 3F 00 04 XX XX
[ACK][PASS] WiFi Config - SSID: EMIC-FACTORY
[INFO] WiFi Profile: Factory WiFi Default - Cấu hình WiFi mặc định cho line sản xuất
[INFO] Delay 2s de cho Gateway xu ly WiFi config...
[STEP] ========== HOAN THANH CAU HINH WIFI ==========

========================================
   HOAN THANH BAI TEST CHUONG DEN
========================================
Tong so buoc: 3
PASS: 3 | FAIL: 0
========================================
```

### 3.2 Log Lỗi - Power On Fail

```
========================================
   CHUONG DEN (BELL) - BAI TEST MOI
========================================

[STEP 1/2] Ket noi G6T COM va Power On
----------------------------------------
[INFO] Ket noi G6T COM thanh cong: COM3 @ 115200 baud
[SENDING] Gui lenh Power On toi G6T...
[TX][G6T] 1F 2F 3F FF 00 01 01 XX XX
[ACK][FAIL] Power On - timeout

[STOP] Dung flow vi G6T Power On that bai.
========================================
```

### 3.3 Log Lỗi - WiFi Config Fail

```
[STEP 2/2] Cau hinh WiFi qua RS485
----------------------------------------
[STEP] ========== CAU HINH WIFI QUA RS485 ==========
[INFO] RS485 ket noi thanh cong: COM5 @ 9600 baud
[ACK][FAIL] RS485 Handshake - Không nhận được dữ liệu từ Gateway
```

## 4. Test Steps Chi Tiết

### 4.1 Step 1: G6T Power On

**Mục đích:** Cấp nguồn cho chuông đèn thông qua G6T adapter.

**Thông số:**
- Port: G6T COM (ví dụ: COM3)
- BaudRate: 115200
- Timeout: 3 giây
- Retry: 0 (không retry)

**Kết quả:**
- `StepName`: "G6T Power On"
- `IsPassed`: true/false
- `Message`: Log chi tiết TX/RX frames

### 4.2 Step 2.1: RS485 Handshake

**Mục đích:** Lấy Gateway Serial để derive AES key.

**Frame:**
- TX: `1F 2F 3F FF 01 [CRC_low] [CRC_high]`
- RX: `1F 2F 3F FF 02 [serial_12_ascii] [CRC_high] [CRC_low]`

**Thông số:**
- Port: DT COM (ví dụ: COM5)
- BaudRate: 9600
- Timeout: 3 giây

**Kết quả:**
- `StepName`: "RS485 Handshake"
- `IsPassed`: true/false
- `Message`: Gateway Serial (12 ký tự ASCII)

### 4.3 Step 2.2: WiFi Config

**Mục đích:** Cấu hình SSID và Password WiFi cho Gateway.

**Frame:**
- TX: `1F 2F 3F FF 05 0D [ssid\0password\0] [CRC_low] [CRC_high]`
- RX: `1F 2F 3F [status] 04 [CRC_high] [CRC_low]`

**Thông số:**
- Function Code: 0x0D (SET_WIFIINFO)
- Timeout: 5 giây
- Delay sau khi thành công: 2 giây

**Kết quả:**
- `StepName`: "WiFi Config"
- `IsPassed`: true (status=0x00) / false (status!=0x00)
- `Message`: SSID đã cấu hình

### 4.4 Step 2.3: Server Config (Optional)

**Mục đích:** Cấu hình MQTT broker URI.

**Frame:**
- TX: `1F 2F 3F FF 05 09 [padded_payload] [CRC_low] [CRC_high]`
- RX: `1F 2F 3F [status] 04 [CRC_high] [CRC_low]`

**Thông số:**
- Function Code: 0x09 (SET_SERVERINFO)
- Payload: `uri\0[username\0][password\0]` (pad đến bội số 16)
- Timeout: 5 giây

**Enable/Disable:**
- Controlled by `bell-wifi-config.json`: `testSequence.enableServerConfig`

## 5. File Cấu Hình

### 5.1 bell-wifi-config.json

**Vị trí:** `HardwareTestApp/config/bell-wifi-config.json`

**Cấu trúc chính:**

```json
{
  "wifiProfiles": [
    {
      "id": "default",
      "ssid": "EMIC-FACTORY",
      "password": "factory2024",
      "isDefault": true
    }
  ],
  "rs485Settings": {
    "baudRate": 9600,
    "handshakeTimeout": 3000,
    "ackTimeout": 3000
  },
  "testSequence": {
    "enableWifiConfig": true,
    "enableServerConfig": true
  },
  "logging": {
    "logRs485Frames": true,
    "logWifiConfig": true
  }
}
```

## 6. Service Architecture

### 6.1 BellDeviceTestService

**Dependencies:**
- `TestOrchestrator`: Điều phối lệnh G6T
- `IG6TAdapter`: Giao tiếp G6T COM
- `BellRS485Service`: Giao tiếp RS485
- `BellWifiConfig`: Cấu hình WiFi

**Constructor:**
```csharp
public BellDeviceTestService(
    TestOrchestrator testOrchestrator,
    IG6TAdapter g6tAdapter,
    IDetectorAdapter detectorAdapter,
    ICameraPreviewAppService cameraPreview,
    ILedDetectionService ledDetectionService,
    ILogger<BellDeviceTestService> logger,
    int g6tBaudRate,
    int detectorBaudRate,
    TimeSpan ackTimeout,
    TimeSpan detectorAckTimeout,
    TimeSpan ledDetectTimeout,
    TimeSpan ledDetectPollDelay,
    BellRS485Service? rs485Service = null,    // NEW
    BellWifiConfig? wifiConfig = null)        // NEW
```

### 6.2 BellRS485Service

**Methods:**
- `ConnectAsync()`: Kết nối RS485 port
- `HandshakeAsync()`: Lấy Gateway Serial
- `SetWifiInfoAsync()`: Cấu hình WiFi
- `SetServerInfoAsync()`: Cấu hình Server

**Đặc điểm:**
- Tự động tính CRC16 theo đặc tả GL302A
- Tự động derive AES key từ Gateway Serial
- Log chi tiết TX/RX frames

## 7. Điểm Khác Biệt Với Test Cũ

| Aspect | Test Cũ | Test Mới |
|--------|---------|----------|
| **Số bước** | 5 steps | 2-4 steps (tùy config) |
| **DT COM** | Kết nối TRƯỚC camera | Kết nối cho RS485 |
| **Camera** | Bắt buộc | Không cần |
| **LED Test** | Có (ROI detect) | Không có |
| **Button Test** | Có (0x02) | Không có |
| **Device Test** | Có (0x07) | Không có |
| **WiFi Config** | Không có | Có (qua RS485) |
| **RS485 Protocol** | Không có | GL302A chuẩn |
| **Total Time** | ~30-45s | ~5-10s |

## 8. Tích Hợp Với Mainform

### 8.1 Khởi Tạo

```csharp
// Load WiFi config
var wifiConfigJson = File.ReadAllText("config/bell-wifi-config.json");
var wifiConfig = JsonSerializer.Deserialize<BellWifiConfig>(wifiConfigJson);

// Khởi tạo RS485 service
var rs485Service = new BellRS485Service(logger);

// Khởi tạo Bell service
var bellService = new BellDeviceTestService(
    testOrchestrator,
    g6tAdapter,
    detectorAdapter,
    cameraPreview,
    ledDetectionService,
    logger,
    g6tBaudRate: 115200,
    detectorBaudRate: 9600,
    ackTimeout: TimeSpan.FromSeconds(3),
    detectorAckTimeout: TimeSpan.FromSeconds(2),
    ledDetectTimeout: TimeSpan.FromSeconds(5),
    ledDetectPollDelay: TimeSpan.FromMilliseconds(100),
    rs485Service: rs485Service,     // Truyền vào RS485 service
    wifiConfig: wifiConfig           // Truyền vào WiFi config
);
```

### 8.2 Chạy Test

```csharp
var results = await bellService.RunStartSequenceAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: null,                      // Không cần ROI
    deviceType: "Bell",
    buttonRois: null,                // Không cần button ROIs
    progress: progressReporter,
    ct: cancellationToken,
    qrValue: null
);
```

## 9. Troubleshooting

### 9.1 Power On Timeout

**Triệu chứng:** `[ACK][FAIL] Power On - timeout`

**Nguyên nhân:**
- G6T COM không kết nối đúng
- Dây nối bị lỏng
- G6T adapter không hoạt động

**Giải pháp:**
- Kiểm tra lại G6T COM port
- Kiểm tra dây kết nối
- Thử lại kết nối G6T

### 9.2 RS485 Handshake Fail

**Triệu chứng:** `[ACK][FAIL] RS485 Handshake - Không nhận được dữ liệu từ Gateway`

**Nguyên nhân:**
- DT COM không đúng
- Baudrate không đúng (phải là 9600)
- Gateway chưa được cấp nguồn
- Kết nối RS485 bị lỗi

**Giải pháp:**
- Kiểm tra DT COM port
- Đảm bảo baudrate = 9600
- Đảm bảo đã Power On G6T thành công
- Kiểm tra kết nối vật lý RS485

### 9.3 WiFi Config Fail

**Triệu chứng:** `[ACK][FAIL] WiFi Config - Gateway khong nhan cau hinh`

**Nguyên nhân:**
- SSID/Password sai format
- Payload CRC không đúng
- Gateway không phản hồi

**Giải pháp:**
- Kiểm tra SSID và Password trong config
- Kiểm tra log TX frame
- Thử lại với WiFi profile khác

## 10. Tài Liệu Tham Khảo

- `RS485_TOOL_PROTOCOL_STANDARD.md` - Đặc tả giao thức RS485
- `RS485_PRODUCTION_TEST_SPEC.md` - Đặc tả production test
- `RS485_EXAMPLES.md` - Ví dụ RS485 frames
- `BELL_WIFI_RS485_GUIDE.md` - Hướng dẫn WiFi config chi tiết
- `BELL_DEVICE_WORKFLOW.md` - Luồng test cũ (deprecated)

## 11. Kế Hoạch Tương Lai

Các bước test có thể thêm sau:

1. **LED Test** - Kiểm tra đèn LED
2. **Button Test** - Test nút nhấn
3. **WiFi Verify** - Kiểm tra WiFi đã kết nối
4. **MQTT Verify** - Kiểm tra MQTT đã connected
5. **LoRa RF Test** - Test truyền LoRa

*Hiện tại chỉ implement Power On + WiFi Config để test cơ bản nhất.*

---

## Tổng Kết

Luồng test mới cho Bell device đã được đơn giản hóa:

✅ **Nhanh hơn**: ~5-10s thay vì ~30-45s
✅ **Đơn giản hơn**: 2-4 steps thay vì 5 steps
✅ **Tự động WiFi**: Cấu hình WiFi tự động qua RS485
✅ **Log chi tiết**: Ghi log đầy đủ TX/RX frames
✅ **Tuân thủ chuẩn**: Theo đặc tả RS485 GL302A
✅ **Dễ mở rộng**: Có thể thêm test sau này

