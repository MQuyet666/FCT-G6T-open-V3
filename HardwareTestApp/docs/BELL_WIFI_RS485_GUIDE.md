# Hướng Dẫn Cấu Hình WiFi Cho Thiết Bị Chuông Đèn Qua RS485

| Thuộc tính    | Giá trị                                                      |
| ------------- | ------------------------------------------------------------ |
| Mã tài liệu   | BELL-WIFI-RS485-CONFIG                                       |
| Phiên bản     | 1.0.0                                                        |
| Ngày tạo      | 02/06/2026                                                   |
| Phạm vi       | Hướng dẫn cấu hình WiFi cho Bell qua RS485 GL302A Gateway   |

## 1. Tổng Quan

Tài liệu này mô tả quy trình cấu hình WiFi cho thiết bị chuông đèn (Bell) thông qua giao thức RS485 GL302A Gateway. Quy trình này được tích hợp vào luồng test chính của Bell device.

### 1.1 Mục Đích

- Tự động cấu hình WiFi cho thiết bị chuông đèn trong quá trình sản xuất
- Đảm bảo thiết bị có thể kết nối WiFi ngay sau khi rời khỏi line test
- Ghi log chi tiết các bước cấu hình để truy vết và debug

### 1.2 Yêu Cầu

- **Hardware**:
  - G6T Adapter (COM port để cấp nguồn và điều khiển)
  - DT COM port (RS485 để giao tiếp với Gateway chuông đèn)
  - Thiết bị chuông đèn với firmware hỗ trợ giao thức RS485 GL302A
  
- **Software**:
  - HardwareTestApp với BellRS485Service
  - File cấu hình: `config/bell-wifi-config.json`
  - File test cases: `config/bell-rs485-test-cases.json`

## 2. Luồng Hoạt Động

### 2.1 Sơ Đồ Tổng Quan

```
START
  ↓
[1] Kết nối G6T COM
  ↓
[2] Kết nối DT COM (UART/RS485)
  ↓
[3] Bật Camera Preview
  ↓
[4] G6T Power On
  ↓
[5] Cấu hình WiFi qua RS485
    ├─ 5a. Kết nối RS485 (nếu chưa)
    ├─ 5b. Handshake để lấy Gateway Serial
    ├─ 5c. Gửi lệnh SET_WIFIINFO (0x0D)
    └─ 5d. Gửi lệnh SET_SERVERINFO (0x09) - tùy chọn
  ↓
[6] Camera Detect LED ROI
  ↓
[7] Button Test
  ↓
[8] Device Test
  ↓
END
```

### 2.2 Chi Tiết Các Bước

#### Bước 1-4: Chuẩn Bị

Giống như luồng Bell device hiện tại - xem `BELL_DEVICE_WORKFLOW.md`

#### Bước 5: Cấu Hình WiFi Qua RS485

##### 5a. Kết Nối RS485

```
Port: DT COM port (đã kết nối ở bước 2)
BaudRate: 9600 (cấu hình từ bell-wifi-config.json)
Format: 8N1
Protocol: RS485 half-duplex
```

**Log mẫu:**
```
[INFO] RS485 ket noi thanh cong: COM5 @ 9600 baud
```

##### 5b. Handshake - Lấy Gateway Serial

**Mục đích:** Lấy serial number của Gateway để derive AES key cho các lệnh sau.

**Frame gửi:**
```
TX: 1F 2F 3F FF 01 09 2A
```

**Frame nhận:**
```
RX: 1F 2F 3F FF 02 [serial_12_bytes] [CRC_high] [CRC_low]
```

**Ví dụ:**
```
TX: 1F 2F 3F FF 01 09 2A
RX: 1F 2F 3F FF 02 30 30 32 30 32 32 30 39 30 30 30 32 XX XX
Serial: 002022090002
```

**Log mẫu:**
```
[STEP] RS485 Handshake: gửi 0x01 để lấy Gateway Serial
[TX][RS485] 1F 2F 3F FF 01 09 2A
[RX][RS485] 1F 2F 3F FF 02 30 30 32 30 32 32 30 39 30 30 30 32 XX XX
[ACK][PASS] RS485 Handshake - Gateway Serial: 002022090002
[INFO] AES Key derived từ serial: 2B 7E 15 16 29 AE D2 A6 AB F7 15 99 09 CF XX XX
```

##### 5c. Gửi Lệnh SET_WIFIINFO (0x0D)

**Mục đích:** Cấu hình SSID và password WiFi cho Gateway.

**Function Code:** `0x0D`

**Payload Format:**
```
ssid\0password\0
```

**Frame Format:**
```
1F 2F 3F FF 05 0D [ssid\0password\0] [CRC_low] [CRC_high]
```

**Ví dụ:** SSID="EMIC-FACTORY", Password="factory2024"
```
TX: 1F 2F 3F FF 05 0D 45 4D 49 43 2D 46 41 43 54 4F 52 59 00 66 61 63 74 6F 72 79 32 30 32 34 00 XX XX
```

**Response Format:**
```
1F 2F 3F [status] 04 [CRC]
```

- `status = 0x00`: SUCCESS - Gateway đã nhận và queue lệnh WiFi config
- `status != 0x00`: FAIL

**Log mẫu:**
```
[STEP] Cau hinh WiFi: SSID='EMIC-FACTORY'
[TX][RS485] 1F 2F 3F FF 05 0D 45 4D 49 43 2D 46 41 43 54 4F 52 59 00 66 61 63 74 6F 72 79 32 30 32 34 00 XX XX
[RX][RS485] 1F 2F 3F 00 04 XX XX
[ACK][PASS] WiFi Config - SSID: EMIC-FACTORY
[INFO] WiFi Profile: Factory WiFi Default - Cấu hình WiFi mặc định cho line sản xuất
[INFO] Delay 2s de cho Gateway xu ly WiFi config...
```

**Lưu ý quan trọng:**
- `SET_WIFIINFO` trả ACK ngay khi Gateway nhận lệnh, KHÔNG đợi kết nối WiFi thành công
- Việc kết nối WiFi diễn ra bất đồng bộ trong firmware Gateway
- Cần delay 2s sau khi gửi lệnh để cho Gateway xử lý

##### 5d. Gửi Lệnh SET_SERVERINFO (0x09) - Tùy Chọn

**Mục đích:** Cấu hình MQTT broker URI cho Gateway (nếu cần).

**Function Code:** `0x09`

**Payload Format:**
```
uri\0[username\0][password\0]
```

Payload phải được pad đến bội số 16 bytes bằng `0x00`.

**Frame Format:**
```
1F 2F 3F FF 05 09 [padded_payload] [CRC_low] [CRC_high]
```

**Ví dụ:** URI="mqtt://192.168.1.100:1883"
```
TX: 1F 2F 3F FF 05 09 6D 71 74 74 3A 2F 2F 31 39 32 2E 31 36 38 2E 31 2E 31 30 30 3A 31 38 38 33 00 00 00 00 00 00 00 XX XX
```

**Response Format:**
```
1F 2F 3F [status] 04 [CRC]
```

**Log mẫu:**
```
[STEP] Cau hinh Server: URI='mqtt://192.168.1.100:1883'
[TX][RS485] 1F 2F 3F FF 05 09 6D 71 74 74 3A 2F 2F 31 39 32 2E 31 36 38 2E 31 2E 31 30 30 3A 31 38 38 33 00 00 00 00 00 00 00 XX XX
[RX][RS485] 1F 2F 3F 00 04 XX XX
[ACK][PASS] Server Config - URI: mqtt://192.168.1.100:1883
[INFO] Delay 2s de cho Gateway xu ly Server config...
```

#### Bước 6-8: Tiếp Tục Test

Sau khi cấu hình WiFi xong, tiếp tục các bước test như bình thường:
- LED Test (Camera detect ROI)
- Button Test
- Device Test

## 3. File Cấu Hình

### 3.1 bell-wifi-config.json

File này chứa toàn bộ cấu hình WiFi, RS485, và các tham số test.

**Vị trí:** `HardwareTestApp/config/bell-wifi-config.json`

**Cấu trúc chính:**

```json
{
  "wifiProfiles": [
    {
      "id": "default",
      "name": "Factory WiFi Default",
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
    "enableServerConfig": true,
    "verifyAfterConfig": true
  },
  "logging": {
    "logRs485Frames": true,
    "logWifiConfig": true,
    "logDetailedErrors": true
  }
}
```

### 3.2 Các Profile WiFi

Có thể cấu hình nhiều WiFi profile, mặc định sẽ dùng profile có `isDefault: true`.

**Ví dụ:**
```json
{
  "id": "test_line_1",
  "name": "Test Line 1",
  "ssid": "EMIC-TEST-LINE1",
  "password": "testline123",
  "description": "Line test 1 - Khu vực A",
  "isDefault": false
}
```

### 3.3 Cấu Hình Logging

```json
{
  "logging": {
    "logRs485Frames": true,        // Log tất cả TX/RX frames
    "logWifiConfig": true,          // Log chi tiết WiFi config
    "logDetailedErrors": true,      // Log chi tiết lỗi
    "saveLogToFile": true,          // Lưu log ra file
    "logFilePath": "logs/bell-wifi-config.log"
  }
}
```

## 4. Format Log Chi Tiết

### 4.1 Log RS485 Communication

```
[STEP] RS485 Handshake: gửi 0x01 để lấy Gateway Serial
[TX][RS485] 1F 2F 3F FF 01 09 2A
[RX][RS485] 1F 2F 3F FF 02 30 30 32 30 32 32 30 39 30 30 30 32 XX XX
[ACK][PASS] RS485 Handshake - Gateway Serial: 002022090002
```

### 4.2 Log WiFi Configuration

```
[STEP] ========== CAU HINH WIFI QUA RS485 ==========
[INFO] RS485 ket noi thanh cong: COM5 @ 9600 baud
[STEP] Cau hinh WiFi: SSID='EMIC-FACTORY'
[TX][RS485] 1F 2F 3F FF 05 0D ...
[RX][RS485] 1F 2F 3F 00 04 ...
[ACK][PASS] WiFi Config - SSID: EMIC-FACTORY
[INFO] WiFi Profile: Factory WiFi Default - Cấu hình WiFi mặc định cho line sản xuất
[INFO] Delay 2s de cho Gateway xu ly WiFi config...
[STEP] ========== HOAN THANH CAU HINH WIFI ==========
```

### 4.3 Log Error

```
[ACK][FAIL] RS485 Handshake - Không nhận được dữ liệu từ Gateway
[ACK][FAIL] WiFi Config - Gateway khong nhan cau hinh
[ACK][FAIL] Dung flow vi WiFi Config that bai.
```

## 5. CRC16 Calculation

### 5.1 Thuật Toán

CRC16 sử dụng thuật toán chuẩn của RS485 Gateway GL302A với lookup table.

```csharp
private ushort CalculateCrc16(byte[] data)
{
    ushort crc = 0xFFFF;
    
    foreach (var b in data)
    {
        crc ^= b;
        for (int i = 0; i < 8; i++)
        {
            if ((crc & 0x0001) != 0)
            {
                crc = (ushort)((crc >> 1) ^ 0xA001);
            }
            else
            {
                crc >>= 1;
            }
        }
    }
    
    return crc;
}
```

### 5.2 Byte Order

| Hướng           | Byte Order          | Ghi Chú                                      |
| --------------- | ------------------- | -------------------------------------------- |
| Tool -> Gateway | `CRC low, CRC high` | PC gửi request theo thứ tự low byte trước    |
| Gateway -> Tool | `CRC high, CRC low` | PC parse response theo thứ tự high byte trước |

## 6. AES Key Derivation

### 6.1 Base Key

```
2B 7E 15 16 29 AE D2 A6 AB F7 15 99 09 CF 4F 3C
```

### 6.2 Derive Key Từ Serial

1. Lấy serial Gateway dạng 12 ký tự ASCII (ví dụ: "002022090002")
2. Tính CRC16 trên 12 byte ASCII
3. Ghi đè `key[14] = crc_high`, `key[15] = crc_low`

**Ví dụ:**
```
Serial: 002022090002
CRC16: 0xABCD
Key[14] = 0xAB
Key[15] = 0xCD
Final Key: 2B 7E 15 16 29 AE D2 A6 AB F7 15 99 09 CF AB CD
```

**Lưu ý:** Hiện tại `SET_WIFIINFO` và `SET_SERVERINFO` không mã hóa payload request, chỉ có response GET commands mới dùng AES.

## 7. Xử Lý Lỗi

### 7.1 Lỗi Kết Nối RS485

```
Error: Không thể mở RS485 port COM5: Access denied
Action: 
  - Kiểm tra COM port có đúng không
  - Kiểm tra COM port có bị chiếm bởi ứng dụng khác không
  - Kiểm tra quyền truy cập COM port
```

### 7.2 Lỗi Handshake Timeout

```
Error: Không nhận được dữ liệu từ Gateway
Action:
  - Kiểm tra kết nối vật lý RS485
  - Kiểm tra Gateway đã được cấp nguồn chưa (G6T Power On)
  - Kiểm tra baudrate đúng 9600
```

### 7.3 Lỗi CRC Không Khớp

```
Error: CRC không khớp: received=0xABCD, calculated=0x1234
Action:
  - Nhiễu trên đường truyền RS485
  - Kiểm tra kết nối vật lý
  - Thử lại lệnh
```

### 7.4 Lỗi WiFi Config Failed

```
Error: Gateway không nhận cấu hình (Status != 0x00)
Action:
  - Kiểm tra payload format đúng: ssid\0password\0
  - Kiểm tra CRC của request frame
  - Thử lại với profile WiFi khác
```

## 8. Test Case Summary

### 8.1 Danh Sách Test Steps

| Step | Tên                | Timeout | Retry | Critical |
| ---- | ------------------ | ------- | ----- | -------- |
| 1    | G6T COM Connect    | -       | 0     | Yes      |
| 2    | DT COM Connect     | -       | 0     | Yes      |
| 3    | Camera Preview     | -       | 0     | Yes      |
| 4    | G6T Power On       | 3s      | 0     | Yes      |
| 5a   | RS485 Connect      | -       | 0     | Yes      |
| 5b   | RS485 Handshake    | 3s      | 0     | Yes      |
| 5c   | WiFi Config        | 5s      | 0     | Yes      |
| 5d   | Server Config      | 5s      | 0     | No       |
| 6    | LED Test           | 5s      | 0     | Yes      |
| 7    | Button Test        | 15s     | 1     | Yes      |
| 8    | Device Test        | 2s      | 4     | Yes      |

### 8.2 Pass/Fail Criteria

**PASS điều kiện:**
- Tất cả critical steps PASS
- RS485 Handshake thành công và lấy được Gateway Serial
- WiFi Config nhận được ACK SUCCESS từ Gateway
- LED Test, Button Test, Device Test PASS như bình thường

**FAIL điều kiện:**
- Bất kỳ critical step nào FAIL
- RS485 communication timeout hoặc CRC error
- WiFi Config không nhận được ACK hoặc nhận FAIL

## 9. Tích Hợp Với Mainform

### 9.1 Khởi Tạo Service

```csharp
// Đọc config
var wifiConfig = LoadWifiConfig("config/bell-wifi-config.json");

// Khởi tạo RS485 service
var rs485Service = new BellRS485Service(logger);

// Khởi tạo Bell service với RS485 support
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
    rs485Service: rs485Service,      // Thêm RS485 service
    wifiConfig: wifiConfig            // Thêm WiFi config
);
```

### 9.2 Chạy Test Với WiFi Config

```csharp
var results = await bellService.RunStartSequenceAsync(
    g6tComPort: "COM3",
    detectorComPort: "COM5",
    roi1: mainRoi,
    deviceType: "Bell",
    buttonRois: new[] { roi2, roi3 },
    progress: progressReporter,
    ct: cancellationToken,
    qrValue: null
);
```

**Lưu ý:** Nếu `_rs485Service` và `_wifiConfig` được truyền vào constructor, bước cấu hình WiFi sẽ tự động chạy.

### 9.3 Tắt WiFi Config

Nếu không muốn chạy WiFi config, có 2 cách:

1. Không truyền `rs485Service` và `wifiConfig` vào constructor
2. Hoặc set `testSequence.enableWifiConfig = false` trong `bell-wifi-config.json`

## 10. Tham Khảo

### 10.1 Tài Liệu Liên Quan

- `RS485_TOOL_PROTOCOL_STANDARD.md` - Đặc tả giao thức RS485 GL302A
- `RS485_PRODUCTION_TEST_SPEC.md` - Đặc tả production test
- `RS485_EXAMPLES.md` - Ví dụ frame RS485
- `BELL_DEVICE_WORKFLOW.md` - Luồng test Bell device hiện tại

### 10.2 File Liên Quan

- `BellRS485Service.cs` - Service giao tiếp RS485
- `BellWifiConfig.cs` - Domain model cho WiFi config
- `BellDeviceTestService.cs` - Service test Bell device
- `bell-wifi-config.json` - File cấu hình WiFi
- `bell-rs485-test-cases.json` - File test cases RS485

## 11. Ghi Chú Quan Trọng

### 11.1 Thứ Tự Thực Hiện

⚠️ **QUAN TRỌNG:** Phải thực hiện G6T Power On TRƯỚC khi gửi lệnh RS485.

**Lý do:** Gateway cần được cấp nguồn từ G6T trước khi có thể nhận lệnh RS485.

### 11.2 Timeout và Delay

- **Handshake Timeout:** 3s (đủ cho Gateway khởi động và trả ACK)
- **WiFi Config Delay:** 2s (cho Gateway xử lý config bất đồng bộ)
- **Server Config Delay:** 2s (cho Gateway xử lý config)

### 11.3 Baudrate

- **G6T COM:** 115200 baud (điều khiển nguồn, relay)
- **DT COM (RS485):** 9600 baud (giao tiếp Gateway)

### 11.4 Logging

- Bật `logRs485Frames = true` để debug chi tiết
- Bật `saveLogToFile = true` để lưu log cho mục đích truy vết
- Log file sẽ chứa toàn bộ TX/RX frames và error details

### 11.5 Production Line Setup

Khuyến nghị cấu hình cho production line:

```json
{
  "testSequence": {
    "enableWifiConfig": true,
    "enableServerConfig": true,
    "verifyAfterConfig": false,
    "clearDataAfterTest": false
  },
  "logging": {
    "logRs485Frames": false,
    "logWifiConfig": true,
    "logDetailedErrors": true,
    "saveLogToFile": true
  }
}
```

---

## Tổng Kết

Quy trình cấu hình WiFi cho Bell device qua RS485:

✅ **Tự động hóa:** Cấu hình WiFi tự động trong luồng test
✅ **Logging chi tiết:** Ghi log đầy đủ TX/RX frames và kết quả
✅ **Linh hoạt:** Hỗ trợ nhiều WiFi profile
✅ **Tích hợp RS485:** Tuân thủ đặc tả RS485 GL302A
✅ **Error handling:** Xử lý đầy đủ các trường hợp lỗi
✅ **Non-blocking:** Không làm ảnh hưởng đến các bước test khác nếu tắt feature
✅ **Production ready:** Sẵn sàng cho môi trường sản xuất
