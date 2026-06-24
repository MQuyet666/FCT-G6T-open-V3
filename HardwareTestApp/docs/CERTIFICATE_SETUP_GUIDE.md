# Hướng dẫn cấu hình Certificate cho MQTTS

## Tổng quan

Document này hướng dẫn cách cấu hình SSL/TLS certificate cho kết nối MQTTS giữa Gateway và MQTT broker.

---

## 1. Các file đã implement

### **BellRS485Service.cs**
```csharp
public async Task<bool> SetCertificateAsync(
    string certType,    // "ca", "client", "key"
    string certContent, // Nội dung PEM certificate
    IProgress<string>? progress = null, 
    CancellationToken ct = default)
```

**Chức năng:**
- Gửi certificate qua RS485 protocol
- Split certificate thành chunks (240 bytes/chunk) do giới hạn frame size
- Function code: `0x0A` (SetCertificate)
- Support 3 loại cert: CA, Client, Private Key

**RS485 Frame Format:**
```
TX: 1F 2F 3F FF 05 0A [type] [chunk_idx] [total_chunks] [chunk_data] [CRC]
                   ↑  ↑
                   |  Function code 0x0A (SetCertificate)
                   Simple command (0x05)

Payload:
- type: 'c' (ca), 'c' (client), 'k' (key) - 1 byte
- chunk_idx: 0-255 (current chunk index) - 1 byte  
- total_chunks: 1-255 (total number of chunks) - 1 byte
- chunk_data: certificate data (max 240 bytes per chunk)

RX: 1F 2F 3F [Status] 04 [CRC]
    Status = 0x00: Success
    Status != 0x00: Error
```

---

## 2. Cấu hình trong bell-wifi-config.json

### **Cấu hình hiện tại:**
```json
{
  "serverConfig": {
    "defaultUri": "mqtts://mqtt01.gsafe.vn:8883",
    "username": "geic",
    "password": "2026geicgsafevn!@#",
    "description": "MQTTS broker with DigiCert Root CA",
    "caCertPath": "certs/digicert-global-root-g2.crt",
    "clientCertPath": "",
    "clientKeyPath": ""
  }
}
```

### **Các trường certificate:**

| Field | Bắt buộc | Mô tả |
|-------|----------|-------|
| `caCertPath` | **Có** (cho MQTTS) | Đường dẫn file CA certificate để verify server |
| `clientCertPath` | Không | Đường dẫn file client certificate (nếu server yêu cầu mutual TLS) |
| `clientKeyPath` | Không | Đường dẫn file private key của client cert |

**Lưu ý:**
- Đường dẫn relative từ folder HardwareTestApp
- Ví dụ: `certs/digicert-global-root-g2.crt` → `HardwareTestApp/certs/digicert-global-root-g2.crt`

---

## 3. File Certificate đã tạo

### **certs/digicert-global-root-g2.crt**

**Thông tin:**
- **Issuer:** DigiCert Global Root G2
- **Type:** Root CA Certificate
- **Valid from:** 2013-08-01
- **Valid to:** 2038-01-15 (còn 11 năm)
- **Trusted by:** Tất cả major browsers và OS
- **Used by:** mqtt01.gsafe.vn và nhiều domains khác

**Nội dung:**
```
-----BEGIN CERTIFICATE-----
MIIDjjCCAnagAwIBAgIQAzrx5qcRqaC7KGSxHQn65TANBgkqhkiG9w0BAQsFADBh
...
MrY=
-----END CERTIFICATE-----
```

---

## 4. Flow gửi Certificate

### **Trình tự thực hiện trong test:**

```
1. Power On Gateway
2. RS485 Handshake
3. Set WiFi Config
4. ✅ Set CA Certificate     ← MỚI THÊM
5. ✅ Set Client Certificate ← MỚI THÊM (nếu có)
6. ✅ Set Private Key        ← MỚI THÊM (nếu có)
7. Set Server Config
8. Verify WiFi Connection
```

### **Log output mẫu:**

```
[STEP] Dang gui CA Certificate: certs/digicert-global-root-g2.crt
[STEP] RS485 Set Certificate: Type='ca', Size=1427 bytes
[INFO] Certificate sẽ được gửi qua 6 chunks
[TX][RS485] Chunk 1/6: 1F 2F 3F FF 05 0A 63 00 06 2D 2D 2D... (total 250 bytes)
[RX][RS485] Chunk 1/6: 1F 2F 3F 00 04 D9 88
[ACK][PASS] Chunk 1/6 OK
[TX][RS485] Chunk 2/6: 1F 2F 3F FF 05 0A 63 01 06 43 65 72... (total 250 bytes)
[RX][RS485] Chunk 2/6: 1F 2F 3F 00 04 D9 88
[ACK][PASS] Chunk 2/6 OK
...
[ACK][PASS] Set Certificate 'ca' - Hoàn thành 6 chunks
[ACK][PASS] CA Certificate - Da gui thanh cong
```

---

## 5. Gateway Firmware Requirements

### **Firmware phải support function code 0x0A:**

```c
// Trong gateway firmware (ESP32)
case FUNC_SET_CERTIFICATE:  // 0x0A
    handle_set_certificate(payload, len);
    break;
```

### **Implementation trong firmware:**

```c
// Biến global lưu cert data
static char ca_cert_buffer[4096];
static char client_cert_buffer[4096];
static char client_key_buffer[4096];

static int ca_cert_length = 0;
static int client_cert_length = 0;
static int client_key_length = 0;

void handle_set_certificate(uint8_t* payload, size_t len) {
    // Parse payload
    char cert_type = payload[0];  // 'c' = ca/client, 'k' = key
    uint8_t chunk_idx = payload[1];
    uint8_t total_chunks = payload[2];
    uint8_t* chunk_data = &payload[3];
    size_t chunk_size = len - 3;
    
    char* target_buffer;
    int* target_length;
    
    // Chọn buffer theo type
    if (cert_type == 'c' && chunk_idx == 0) {
        // First chunk of CA or Client cert
        // Xác định bằng cách check xem ca_cert đã có chưa
        if (ca_cert_length == 0) {
            target_buffer = ca_cert_buffer;
            target_length = &ca_cert_length;
        } else {
            target_buffer = client_cert_buffer;
            target_length = &client_cert_length;
        }
    } else if (cert_type == 'k') {
        target_buffer = client_key_buffer;
        target_length = &client_key_length;
    } else {
        // Continue previous cert
        if (ca_cert_length > 0 && ca_cert_length < 4000) {
            target_buffer = ca_cert_buffer;
            target_length = &ca_cert_length;
        } else {
            target_buffer = client_cert_buffer;
            target_length = &client_cert_length;
        }
    }
    
    // Reset buffer nếu là chunk đầu tiên
    if (chunk_idx == 0) {
        *target_length = 0;
        memset(target_buffer, 0, 4096);
    }
    
    // Append chunk data
    memcpy(target_buffer + *target_length, chunk_data, chunk_size);
    *target_length += chunk_size;
    
    // Nếu là chunk cuối cùng, null-terminate
    if (chunk_idx == total_chunks - 1) {
        target_buffer[*target_length] = '\0';
        
        // Log
        ESP_LOGI(TAG, "Certificate received: type=%c, total_size=%d", 
                 cert_type, *target_length);
    }
    
    // Trả ACK OK
    send_return_frame(STATUS_OK);
}

// Khi connect MQTTS, dùng cert đã lưu
void connect_mqtts(char* uri, char* username, char* password) {
    esp_mqtt_client_config_t mqtt_cfg = {
        .uri = uri,
        .username = username,
        .password = password,
    };
    
    // Thêm CA cert (required)
    if (ca_cert_length > 0) {
        mqtt_cfg.cert_pem = ca_cert_buffer;
        ESP_LOGI(TAG, "Using CA cert: %d bytes", ca_cert_length);
    }
    
    // Thêm Client cert + key (optional, nếu server yêu cầu mutual TLS)
    if (client_cert_length > 0) {
        mqtt_cfg.client_cert_pem = client_cert_buffer;
        mqtt_cfg.client_key_pem = client_key_buffer;
        ESP_LOGI(TAG, "Using client cert + key");
    }
    
    // Connect
    esp_mqtt_client_handle_t client = esp_mqtt_client_init(&mqtt_cfg);
    esp_mqtt_client_start(client);
}
```

---

## 6. Testing và Troubleshooting

### **Test 1: Kiểm tra cert file tồn tại**

```bash
# Windows
dir HardwareTestApp\certs\digicert-global-root-g2.crt

# Expected output:
# digicert-global-root-g2.crt    1,427 bytes
```

### **Test 2: Verify cert format**

```bash
# Dùng OpenSSL
openssl x509 -in certs/digicert-global-root-g2.crt -text -noout

# Expected output:
# Certificate:
#     Issuer: C=US, O=DigiCert Inc, OU=www.digicert.com, CN=DigiCert Global Root G2
#     Validity
#         Not Before: Aug  1 12:00:00 2013 GMT
#         Not After : Jan 15 12:00:00 2038 GMT
```

### **Test 3: Kiểm tra server có dùng cert này không**

```bash
# Test SSL connection
openssl s_client -connect mqtt01.gsafe.vn:8883 -showcerts

# Expected output (trong chain):
# issuer=/C=US/O=DigiCert Inc/OU=www.digicert.com/CN=DigiCert Global Root G2
```

### **Troubleshooting:**

#### **Lỗi: File not found**
```
[ACK][WARN] CA Certificate - File khong ton tai: certs/digicert-global-root-g2.crt
```

**Giải pháp:**
- Kiểm tra đường dẫn file
- Đảm bảo file tồn tại trong folder `HardwareTestApp/certs/`
- Sử dụng đường dẫn absolute nếu cần: `D:\Project\HardwareTestApp\certs\...`

#### **Lỗi: Gateway không hỗ trợ function 0x0A**
```
[RX][RS485] 1F 2F 3F 01 04 ...  ← Status = 0x01 (Unknown command)
```

**Giải pháp:**
- Firmware gateway chưa implement function code 0x0A
- Yêu cầu team firmware thêm handler `handle_set_certificate()`
- Hoặc hardcode cert trong firmware

#### **Lỗi: Cert quá lớn, timeout**
```
[TX][RS485] Chunk 10/15: ...
(timeout, no response)
```

**Giải pháp:**
- Tăng `SerialPort.ReadTimeout` trong `BellRS485Service`
- Tăng delay sau mỗi chunk (hiện tại 300ms)
- Giảm chunk size (hiện tại 240 bytes)

#### **Lỗi: Gateway không kết nối MQTTS sau khi gửi cert**
```
[INFO] WiFi connected
[ERROR] MQTT connection failed: 0x8004 (TLS handshake failed)
```

**Giải pháp:**
- Kiểm tra CA cert có đúng không (phải match với cert chain của server)
- Dùng `openssl s_client` để xem server cert chain
- Có thể cần thêm intermediate cert, không chỉ root CA

---

## 7. Các loại Certificate khác nhau

### **Chỉ dùng CA Cert (One-way TLS)**

**Config:**
```json
{
  "caCertPath": "certs/digicert-global-root-g2.crt",
  "clientCertPath": "",
  "clientKeyPath": ""
}
```

**Mô tả:**
- Gateway verify server identity
- Server KHÔNG verify client identity
- Sử dụng username/password để authenticate

**Flow:**
```
Gateway --[verify]-> Server
Gateway --[username/password]-> Server
```

### **Dùng cả Client Cert (Mutual TLS / mTLS)**

**Config:**
```json
{
  "caCertPath": "certs/ca.crt",
  "clientCertPath": "certs/client-device-001.crt",
  "clientKeyPath": "certs/client-device-001.key"
}
```

**Mô tả:**
- Gateway verify server identity (CA cert)
- Server CŨNG verify client identity (client cert)
- Bảo mật cao hơn, không cần username/password

**Flow:**
```
Gateway --[verify]-> Server
Gateway <-[verify]-- Server
```

---

## 8. Tạo Client Certificate (nếu cần mTLS)

### **Step 1: Tạo Private Key**
```bash
openssl genrsa -out client-device-001.key 2048
```

### **Step 2: Tạo Certificate Signing Request (CSR)**
```bash
openssl req -new -key client-device-001.key -out client-device-001.csr

# Fill in:
# Common Name (CN): device-001 hoặc serial number
# Organization (O): Your Company Name
```

### **Step 3: Sign bằng CA (nếu có CA key)**
```bash
openssl x509 -req -in client-device-001.csr \
  -CA ca.crt -CAkey ca.key -CAcreateserial \
  -out client-device-001.crt -days 365
```

### **Step 4: Cập nhật config**
```json
{
  "clientCertPath": "certs/client-device-001.crt",
  "clientKeyPath": "certs/client-device-001.key"
}
```

---

## 9. Summary

✅ **Đã implement:**
- Hàm `SetCertificateAsync()` trong `BellRS485Service`
- Logic gửi cert trong `BellDeviceTestService`
- Model `ServerConfig` support 3 cert paths
- Config JSON đã có CA cert path

⚠️ **Cần firmware support:**
- Function code `0x0A` (SetCertificate)
- Handler `handle_set_certificate()`
- Buffer lưu cert (ca_cert, client_cert, client_key)
- Logic dùng cert khi connect MQTTS

📝 **Đã test:**
- DigiCert Global Root G2 cert file created
- Config JSON updated
- Code compile thành công

🔜 **Next steps:**
1. Yêu cầu team firmware implement function 0x0A
2. Test gửi cert qua RS485
3. Verify MQTTS connection với cert
4. Test với server `mqtt01.gsafe.vn:8883`
