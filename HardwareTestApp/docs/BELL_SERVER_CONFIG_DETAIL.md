''# Cấu hình Server cho Chuông đèn (Bell Gateway)

## Tổng quan

Document này mô tả chi tiết cách cấu hình server/MQTT broker cho thiết bị chuông đèn Gateway trong quá trình production test.

---

## 1. Cấu hình hiện tại

### File config: `bell-wifi-config.json`

```json
{
  "serverConfig": {
    "defaultUri": "mqtt://192.168.1.100:1883",
    "username": "",
    "password": "",
    "description": "Cấu hình MQTT broker mặc định"
  },
  
  "testSequence": {
    "enableWifiConfig": true,
    "enableServerConfig": true,      // ← Bật cấu hình server
    "verifyAfterConfig": true,
    "clearDataAfterTest": false
  }
}
```

### Thông tin server:

| Tham số | Giá trị | Mô tả |
|---------|---------|-------|
| **Protocol** | MQTT | Message Queue Telemetry Transport |
| **Host** | 192.168.1.100 | IP address của MQTT broker (LAN) |
| **Port** | 1883 | Port chuẩn MQTT (non-SSL) |
| **Username** | (empty) | Không yêu cầu authentication |
| **Password** | (empty) | Không yêu cầu authentication |
| **URI Format** | mqtt://host:port | Không dùng SSL/TLS |

---

## 2. Luồng cấu hình Server

### STEP 1: Kiểm tra điều kiện

```csharp
// Trong BellDeviceTestService.cs
if (_wifiConfig.TestSequence.EnableServerConfig && 
    !string.IsNullOrEmpty(_wifiConfig.ServerConfig.DefaultUri))
{
    // Thực hiện cấu hình server
}
```

**Điều kiện:**
- ✅ `enableServerConfig = true` (đã bật)
- ✅ `defaultUri` không rỗng (có: `mqtt://192.168.1.100:1883`)

→ **Server config SẼ ĐƯỢC THỰC HIỆN**

### STEP 2: Gửi lệnh Set Server Info

**Command:** RS485 Simple Command
- **CMD:** `0x05` (Simple Command)
- **FUNC:** `0x09` (SetServerInfo)

**Frame format:**
```
TX: 1F 2F 3F FF 05 09 [Payload] [CRC_LOW] [CRC_HIGH]
RX: 1F 2F 3F [Status] 04 [CRC_LOW] [CRC_HIGH]
```

### STEP 3: Tạo Payload

**Input:**
```csharp
string uri = "mqtt://192.168.1.100:1883"
string username = ""  // empty
string password = ""  // empty
```

**Payload construction:**
```csharp
// Nếu không có username/password
string payloadStr = $"{uri}\0";

// Nếu có username/password  
string payloadStr = $"{uri}\0{username}\0{password}\0";

// Convert sang bytes
byte[] payload = Encoding.ASCII.GetBytes(payloadStr);

// Padding đến bội số của 16 (AES block size)
int paddedLength = ((payload.Length + 15) / 16) * 16;
byte[] paddedPayload = new byte[paddedLength];
Array.Copy(payload, paddedPayload, payload.Length);
// Phần còn lại = 0x00 (null padding)
```

**Payload example (hiện tại):**
```
URI: "mqtt://192.168.1.100:1883"

ASCII bytes:
6D 71 74 74 3A 2F 2F 31   "mqtt://1"
39 32 2E 31 36 38 2E 31   "92.168.1"
2E 31 30 30 3A 31 38 38   ".100:188"
33 00                      "3\0"

Length: 28 bytes
Padded to: 32 bytes (28 → 32)

Final payload:
6D 71 74 74 3A 2F 2F 31 39 32 2E 31 36 38 2E 31
2E 31 30 30 3A 31 38 38 33 00 00 00 00 00 00 00
                              ^^^^^^^^^^^^^^^^^^
                              Null padding (4 bytes)
```

### STEP 4: Build và gửi frame

```csharp
// Build frame
var frame = FRAME_HEADER                    // 1F 2F 3F FF
    .Concat(new byte[] { 0x05, 0x09 })      // CMD + FUNC
    .Concat(paddedPayload)                  // Payload (32 bytes)
    .ToArray();

// Calculate CRC16
var crc = CalculateCrc16(frame);

// Final frame
var txFrame = frame
    .Concat(new[] { (byte)(crc & 0xFF), (byte)(crc >> 8) })
    .ToArray();
```

**TX Frame (38 bytes):**
```
1F 2F 3F FF                                 Header
05 09                                       CMD + FUNC
6D 71 74 74 3A 2F 2F 31                    "mqtt://1"
39 32 2E 31 36 38 2E 31                    "92.168.1"
2E 31 30 30 3A 31 38 38                    ".100:188"
33 00 00 00 00 00 00 00                    "3" + padding
96 28                                       CRC16
```

**Log output:**
```
[TX][RS485] 1F 2F 3F FF 05 09 6D 71 74 74 3A 2F 2F 31 39 32 2E 31 36 38 2E 31 2E 31 30 30 3A 31 38 38 33 00 00 00 00 00 00 00 96 28
```

### STEP 5: Nhận response

**RX Frame (7 bytes):**
```
1F 2F 3F [Status] 04 [CRC_LOW] [CRC_HIGH]
```

**Status codes:**
- `0x00` - **SUCCESS**: Config đã được lưu vào NVS
- `0x01` - **ERROR**: URI format không hợp lệ
- `0x02` - **ERROR**: Payload quá dài
- `0xFF` - **ERROR**: Lỗi khác

**Example response:**
```
[RX][RS485] 1F 2F 3F 00 04 D9 88
                    ^^
                    Status = 0x00 (OK)
```

### STEP 6: Xử lý kết quả

```csharp
var status = rxFrame[3];
var success = status == 0x00;

if (success)
{
    progress?.Report($"[ACK][PASS] Set Server - Gateway đã nhận cấu hình Server (Status=0x{status:X2})");
    
    // Delay 1s để gateway xử lý
    await Task.Delay(1000, ct);
}
else
{
    progress?.Report($"[ACK][FAIL] Set Server - Gateway trả lỗi (Status=0x{status:X2})");
    // Flow dừng lại
}
```

---

## 3. Gateway firmware xử lý

### Nhận và parse payload

```c
// Trong gateway firmware (ESP32)
void handle_set_server_info(uint8_t* payload, size_t len) {
    // Parse URI (null-terminated string)
    char* uri = (char*)payload;
    
    // Parse username (optional, sau URI)
    char* username = uri + strlen(uri) + 1;
    if (username >= (char*)(payload + len)) {
        username = NULL;  // Không có username
    }
    
    // Parse password (optional, sau username)
    char* password = NULL;
    if (username != NULL) {
        password = username + strlen(username) + 1;
        if (password >= (char*)(payload + len)) {
            password = NULL;  // Không có password
        }
    }
    
    // Validate URI format
    if (!validate_mqtt_uri(uri)) {
        send_return_frame(STATUS_ERROR_INVALID_URI);
        return;
    }
    
    // Lưu vào NVS
    nvs_handle_t nvs_handle;
    nvs_open("storage", NVS_READWRITE, &nvs_handle);
    
    nvs_set_str(nvs_handle, "mqtt_uri", uri);
    if (username != NULL) {
        nvs_set_str(nvs_handle, "mqtt_user", username);
    }
    if (password != NULL) {
        nvs_set_str(nvs_handle, "mqtt_pass", password);
    }
    
    nvs_commit(nvs_handle);
    nvs_close(nvs_handle);
    
    // Trả ACK OK
    send_return_frame(STATUS_OK);
}
```

### Khi nào MQTT connect?

**Gateway KHÔNG kết nối MQTT ngay sau Set Server:**
```c
// Sau set server info
// ✗ KHÔNG: mqtt_client_connect() ngay lập tức

// ✓ Kết nối MQTT khi:
// 1. WiFi connected thành công
// 2. Có event WIFI_EVENT_STA_GOT_IP

void wifi_event_handler(void* arg, esp_event_base_t event_base, 
                        int32_t event_id, void* event_data) {
    if (event_id == WIFI_EVENT_STA_GOT_IP) {
        // Đã có IP → Connect MQTT
        char mqtt_uri[128];
        nvs_get_str(nvs_handle, "mqtt_uri", mqtt_uri, &len);
        
        if (strlen(mqtt_uri) > 0) {
            mqtt_client_config_t mqtt_cfg = {
                .uri = mqtt_uri,
                // .username = ...
                // .password = ...
            };
            
            mqtt_client_start(&mqtt_cfg);
        }
    }
}
```

---

## 4. Timeline thực tế

```
TIME     ACTION                          GATEWAY STATE
-------- ------------------------------- ------------------------------------
13:52:19 Power On                        Boot → WiFi scan
13:52:20 RS485 Handshake                 Serial: 20260945522B
13:52:21 Set WiFi "XuongDT_3pha"         NVS: Save WiFi config
                                          (Nhưng không reconnect - BUG)
13:52:22 Set Server "mqtt://..."         NVS: Save MQTT config ✓
                                          Status: KHÔNG connect MQTT (chờ WiFi)
13:52:22 Delay 1s                        Gateway idle
13:52:23 Verify WiFi connection          ✗ FAIL - WiFi chưa connect
13:52:29 Test FAILED                     MQTT config đã lưu nhưng chưa dùng
```

**⚠️ Vấn đề:**
- Set Server **thành công** (ACK OK)
- MQTT config **đã lưu vào NVS**
- Nhưng Gateway **CHƯA KẾT NỐI MQTT** vì WiFi chưa connected

---

## 5. Kiểm tra MQTT connection

### Hiện tại KHÔNG CÓ lệnh Get Server Info

**Các lệnh hiện có:**
- ✅ `0x9A` - Get WiFi Info (có)
- ✗ `0x9B` - Get MQTT Status (KHÔNG CÓ)

**Không thể verify MQTT connection qua RS485!**

### Cách verify MQTT (gián tiếp):

1. **Check WiFi connected:**
   ```csharp
   var (connected, ssid, ip, rssi) = await GetWifiInfoAsync();
   if (connected) {
       // WiFi OK → Gateway sẽ tự connect MQTT
   }
   ```

2. **Check MQTT broker logs:**
   ```bash
   # Trên MQTT broker (192.168.1.100)
   mosquitto_sub -h localhost -t '#' -v
   
   # Xem client connect
   # Expected: Client [BELL-xxxxxx] connected
   ```

3. **Publish test message:**
   ```bash
   # Publish lệnh test
   mosquitto_pub -h 192.168.1.100 -t "bell/test" -m "ping"
   
   # Gateway sẽ phản hồi qua MQTT nếu đã connect
   ```

---

## 6. Cấu hình khác nhau cho các môi trường

### Development (máy local)
```json
{
  "serverConfig": {
    "defaultUri": "mqtt://localhost:1883",
    "username": "",
    "password": ""
  }
}
```

### Factory Test (nhà máy)
```json
{
  "serverConfig": {
    "defaultUri": "mqtt://192.168.1.100:1883",
    "username": "",
    "password": "",
    "description": "Factory MQTT broker (LAN only)"
  }
}
```

### Production (customer site)
```json
{
  "serverConfig": {
    "defaultUri": "mqtts://iot.example.com:8883",
    "username": "device-001",
    "password": "secure-password",
    "description": "Production MQTT broker (SSL/TLS)"
  }
}
```

**⚠️ Lưu ý:**
- `mqtt://` - **Không mã hóa** (port 1883)
- `mqtts://` - **SSL/TLS** (port 8883)
- Hiện tại gateway chỉ hỗ trợ `mqtt://` (non-SSL)

---

## 7. Sửa đổi cấu hình server

### Cách 1: Sửa file JSON

**File:** `config/bell-wifi-config.json`

```json
{
  "serverConfig": {
    "defaultUri": "mqtt://new-server:1883",
    "username": "new-user",
    "password": "new-pass"
  }
}
```

**Restart app để load config mới.**

### Cách 2: Sửa qua code

```csharp
// Trong BellDeviceTestService hoặc test script
var customServerUri = "mqtt://custom-broker.local:1883";
var customUser = "test-user";
var customPass = "test-pass";

await _rs485Service.SetServerInfoAsync(
    customServerUri, 
    customUser, 
    customPass, 
    progress, 
    ct
);
```

### Cách 3: GUI config (TODO)

**Thêm vào MainForm:**
```csharp
// TextBox cho MQTT URI
txtMqttUri.Text = "mqtt://192.168.1.100:1883";

// Button save
private async void btnSaveMqttConfig_Click(object sender, EventArgs e)
{
    var uri = txtMqttUri.Text;
    
    // Validate
    if (!uri.StartsWith("mqtt://")) {
        MessageBox.Show("URI phải bắt đầu bằng mqtt://");
        return;
    }
    
    // Save to config
    _wifiConfig.ServerConfig.DefaultUri = uri;
    SaveWifiConfig(_wifiConfig);
    
    MessageBox.Show("Đã lưu cấu hình MQTT!");
}
```

---

## 8. Troubleshooting

### Vấn đề 1: Set Server FAIL (Status != 0x00)

**Nguyên nhân:**
- URI format sai (không phải `mqtt://host:port`)
- Payload quá dài (> 256 bytes)
- Gateway firmware bug

**Giải pháp:**
```csharp
// Validate URI trước khi gửi
if (!uri.StartsWith("mqtt://") && !uri.StartsWith("mqtts://")) {
    throw new ArgumentException("URI phải bắt đầu bằng mqtt:// hoặc mqtts://");
}

// Check length
if (uri.Length > 200) {
    throw new ArgumentException("URI quá dài (max 200 chars)");
}
```

### Vấn đề 2: Gateway không connect MQTT

**Nguyên nhân:**
- WiFi chưa connected → Không có IP
- MQTT broker không chạy hoặc không reachable
- Port bị firewall block

**Giải pháp:**
```bash
# 1. Check MQTT broker running
netstat -an | findstr 1883

# 2. Test MQTT broker từ PC
mosquitto_sub -h 192.168.1.100 -p 1883 -t test

# 3. Check firewall
# Windows: Allow port 1883 inbound

# 4. Restart MQTT broker
service mosquitto restart
```

### Vấn đề 3: Gateway connect MQTT nhưng không publish

**Nguyên nhân:**
- MQTT topic không đúng
- QoS level không phù hợp
- Gateway firmware không có logic publish

**Debug:**
```bash
# Subscribe tất cả topics
mosquitto_sub -h 192.168.1.100 -t '#' -v

# Check client connected
# Broker log sẽ hiện:
# Client [BELL-xxxxx] connected
```

---

## 9. MQTT Broker Setup (192.168.1.100)

### Cài đặt Mosquitto (Ubuntu/Debian)

```bash
# Install
sudo apt-get update
sudo apt-get install mosquitto mosquitto-clients

# Config file: /etc/mosquitto/mosquitto.conf
listener 1883
allow_anonymous true

# Restart
sudo systemctl restart mosquitto

# Enable auto-start
sudo systemctl enable mosquitto
```

### Test broker

```bash
# Terminal 1: Subscribe
mosquitto_sub -h 192.168.1.100 -t test/topic -v

# Terminal 2: Publish
mosquitto_pub -h 192.168.1.100 -t test/topic -m "Hello MQTT"

# Expected output in Terminal 1:
# test/topic Hello MQTT
```

---

## 10. Tóm tắt

### Cấu hình hiện tại
- **MQTT Broker:** `192.168.1.100:1883`
- **Protocol:** MQTT (non-SSL)
- **Auth:** None (anonymous)
- **Status:** ✅ Enabled trong test sequence

### Flow
1. Set WiFi Config → Lưu vào NVS
2. Set Server Config → Lưu vào NVS ✅ **DONE**
3. Verify WiFi → ❌ FAIL (WiFi chưa connect)
4. MQTT Connection → ⏳ Pending (chờ WiFi)

### Vấn đề
- Gateway đã nhận server config ✅
- Nhưng CHƯA connect MQTT vì WiFi FAIL ❌
- **Root cause:** WiFi không disconnect/reconnect sau Set WiFi

### Giải pháp
Sửa WiFi issue (xem `WIFI_SERVER_CONFIG_FLOW.md`) → MQTT sẽ tự connect
