# Đặc Tả Chuẩn Giao Tiếp Tool <-> Gateway Qua RS485

| Thuộc tính    | Giá trị                                                  |
| ------------- | -------------------------------------------------------- |
| Mã tài liệu   | EMIC-GL302A-RS485-TOOL-STANDARD                          |
| Phiên bản     | 1.0.2                                                    |
| Ngày cập nhật | 11/05/2026                                               |
| Phạm vi       | Đặc tả chính thức để tool tích hợp với Gateway qua RS485 |

## 1. Mục đích và phạm vi

Tài liệu này là đặc tả chính thức cho giao tiếp Tool <-> Gateway qua RS485. Bên tích hợp sử dụng tài liệu này để xây dựng bộ tạo frame request, bộ kiểm tra CRC, bộ giải mã payload response và parser dữ liệu trả về từ Gateway.

Phạm vi tài liệu bao gồm: frame format, UART setting, CRC, AES, command map, payload layout và các quy tắc tích hợp cần tuân thủ.

## 2. Thông số UART vật lý

- UART: UART1
- TX: GPIO17
- RX: GPIO18
- DE/RE điều khiển hướng truyền: GPIO8
- Baudrate: 9600
- Format: 8N1
- Duplex: half-duplex RS485

## 3. Tổng quan frame format

### 3.1 Header cố định

- 3 byte đầu cố định: `1F 2F 3F`
- Với request từ Tool, byte thứ 4 là `FF`
- Với response kiểu `RETURN`, byte thứ 4 là `status`

### 3.2 Các loại frame

| Loại frame      | Byte điều khiển | Format                                            | Ghi chú                               |
| --------------- | --------------- | ------------------------------------------------- | ------------------------------------- |
| Handshake       | `0x01`          | `1F 2F 3F FF 01 [CRC]`                            | Không có payload                      |
| ACK             | `0x02`          | `1F 2F 3F FF 02 [serial_ascii_12] [CRC]`          | Gateway trả serial 12 ký tự hex ASCII |
| Carrier command | `0x03`          | `1F 2F 3F FF 03 [encrypted_payload] [CRC]`        | Request dùng payload mã hóa AES       |
| Simple command  | `0x05`          | `1F 2F 3F FF 05 [func] [payload] [CRC]`           | Luồng request chuẩn để tích hợp       |
| Return          | `0x04`          | `1F 2F 3F [status] 04 [encrypted_payload?] [CRC]` | Response trả về sau GET/SET/test      |

### 3.3 Trình tự tích hợp chuẩn

1. Mở cổng RS485 với 9600 8N1.
2. Gửi handshake `0x01`.
3. Nhận ACK `0x02` và lưu serial 12 ký tự hex ASCII của Gateway.
4. Dùng serial này để derive AES key cho mọi `RETURN` có payload.
5. Gửi lệnh bằng `CMD_SIMPLE (0x05)` trừ khi hệ tích hợp chủ động dùng `CMD_CARRIER (0x03)`.
6. Khi nhận `RETURN`, đọc `status` ở byte thứ 4 và nếu có payload thì giải mã AES-128-ECB trước khi parse payload logic.

## 4. CRC16 và quy ước byte order

### 4.1 Thuật toán

- CRC16 dùng lookup table chuẩn của giao thức RS485 Gateway GL302A-V2.
- Giá trị khởi tạo: `0xFFFF`.
- CRC được tính trên toàn bộ frame trước 2 byte CRC cuối.

### 4.2 Byte order

| Hướng           | Byte order          | Yêu cầu tích hợp                         |
| --------------- | ------------------- | ---------------------------------------- |
| Tool -> Gateway | `CRC low, CRC high` | Tool gửi request theo thứ tự này         |
| Gateway -> Tool | `CRC high, CRC low` | Tool phải parse response theo thứ tự này |

## 5. AES-128-ECB cho RETURN payload

### 5.1 Khi nào dùng AES

- Handshake và ACK: không mã hóa.
- `RETURN` không payload: không có phần AES.
- `RETURN` có payload: payload được mã hóa AES-128-ECB theo block 16 byte.

### 5.2 Base key

```text
2B 7E 15 16 29 AE D2 A6 AB F7 15 99 09 CF 4F 3C
```

### 5.3 Cách derive key theo serial Gateway

1. Lấy serial gateway ở dạng 12 ký tự hex ASCII uppercase, ví dụ `121314171717`.
2. Tính CRC16 trên chính chuỗi ASCII 12 byte đó, không phải trên 6 byte nhị phân.
3. Ghi đè `key[14] = crc_high`, `key[15] = crc_low`.
4. Dùng AES-128 ECB để decrypt từng block 16 byte của payload response.

### 5.4 Padding

- Payload response được pad `0x00` đến bội số của 16.
- Sau khi decrypt, parser phải dựa trên payload contract của từng function để xác định phần dữ liệu hợp lệ.

## 6. Status code của RETURN

| Giá trị | Ý nghĩa   |
| ------- | --------- |
| `0x00`  | SUCCESS   |
| `0x01`  | FAIL      |
| `0x02`  | BUFFOVER  |
| `0x0F`  | UNKNOWCMD |

## 7. Command map chính thức

### 7.1 Nhóm lệnh cấu hình và chẩn đoán

| FC     | Tên                 | Request payload         | Response payload              | Ghi chú                                              |
| ------ | ------------------- | ----------------------- | ----------------------------- | ---------------------------------------------------- |
| `0x01` | CLEAR_DATA          | `0xFF`                  | Status only                   | Xóa NVS/runtime config và reboot gần như ngay        |
| `0x04` | SET_DEVICEID        | 12 ký tự hex ASCII      | Status only                   | Lưu serial 6 byte vào NVS                            |
| `0x09` | SET_SERVERINFO      | `uri\0[user\0][pass\0]` | Status only                   | Payload có thể pad `0x00` tới bội số 16 byte         |
| `0x0B` | SET_MACADDRESS      | 6 byte MAC              | Status only                   | Lưu master MAC vào NVS                               |
| `0x0D` | SET_WIFIINFO        | `ssid\0password\0`      | Status only                   | `SUCCESS` chỉ xác nhận Gateway đã nhận và queue lệnh |
| `0x10` | REBOOT              | Không có                | Status only                   | Gateway reboot sau khoảng 500 ms                     |
| `0x18` | SET_LOG_ENABLE      | 1 byte `0` hoặc `1`     | 2 byte `[enabled, log_level]` | Lưu NVS và áp dụng log state ngay                    |
| `0x82` | GET_DEVICEID        | Không có                | 16 byte                       | 12 ký tự serial ASCII + 4 byte zero pad              |
| `0x83` | GET_CHANNEL         | Không có                | 1 byte channel                | Kênh LoRa hiện tại                                   |
| `0x85` | GET_FIRMWAREVERSION | Không có                | 64 byte string                | Đọc từ running app description                       |
| `0x87` | GET_PANID           | Không có                | 6 byte                        | Mesh ID                                              |
| `0x89` | GET_END_DEVICE      | Không có                | `count + entries[]`           | Mỗi entry 8 byte: serial[6] + slot_id + online       |
| `0x8C` | GET_BATVOL          | Không có                | 2 byte                        | `uint16_le`, điện áp pin theo mV                     |
| `0x8D` | GET_TEMPERATURE     | Không có                | 1 byte                        | `int8`, nhiệt độ độ C                                |
| `0x93` | GET_TIME            | Không có                | 7 byte                        | `sec min hour day wday month year`                   |
| `0x94` | GET_SERVERINFO      | Không có                | 170 byte                      | `host[40] + port_le[2] + user[64] + pass[64]`        |
| `0x96` | GET_CHIPID          | Không có                | 12 byte                       | 6 byte đầu zero, 6 byte sau là base MAC              |
| `0x97` | GET_MACADDRESS      | Không có                | 6 byte MAC                    | Ưu tiên MAC đã lưu, fallback runtime MAC             |
| `0x98` | GET_APINFO          | Không có                | 129 byte                      | `secured[1] + ssid[64] + password[64]`               |
| `0x99` | GET_VERWIFI         | Không có                | 64 byte string                | ESP-IDF version                                      |
| `0x9A` | GET_WIFIINFO        | Không có                | 52 byte                       | `mac[6] ip[4] gw[4] nm[4] mode[1] ssid[33]`          |
| `0x9D` | GET_LOG_ENABLE      | Không có                | 2 byte `[enabled, log_level]` | Trạng thái log runtime hiện tại                      |

### 7.2 Nhóm production test

| FC     | Tên                  | Request payload                                   | Response payload          | Ghi chú                                |
| ------ | -------------------- | ------------------------------------------------- | ------------------------- | -------------------------------------- |
| `0xC0` | RUN_SINGLE_TEST      | `test_id` 1 byte; riêng `0x40` có payload mở rộng | Report `0xA1`             | Chạy 1 test                            |
| `0xC1` | RUN_ALL_TESTS        | `profile_id` 1 byte                               | Report `0xA2`             | `0x00=safe_quick`, `0x01=factory_full` |
| `0xC2` | GET_TEST_MANIFEST    | Không có                                          | Report `0xA3`             | Danh sách test đang publish            |
| `0xC3` | GET_LAST_TEST_REPORT | Không có                                          | Cached `0xA1` hoặc `0xA2` | Fail nếu chưa có cache sau boot        |

### 7.3 Phạm vi tích hợp

Các function code không được liệt kê trong bảng trên không thuộc phạm vi chuẩn tích hợp của tài liệu này.

## 8. Payload layout cần parse ở tool

### 8.1 ACK sau handshake

```text
1F 2F 3F FF 02 [serial_ascii_12] [CRC]
```

- `serial_ascii_12` là 12 ký tự hex ASCII uppercase, ví dụ `002022090002`.
- Đây là dữ liệu bắt buộc để derive AES key cho các response GET/REPORT phía sau.

### 8.2 GET_DEVICEID (`0x82`)

- Payload sau decrypt dài 16 byte.
- 12 byte đầu là serial ASCII uppercase.
- 4 byte cuối là zero padding.

### 8.3 GET_SERVERINFO (`0x94`)

| Offset   | Kích thước | Trường                             |
| -------- | ---------- | ---------------------------------- |
| 0..39    | 40         | host, null-terminated nếu ngắn hơn |
| 40..41   | 2          | port little-endian                 |
| 42..105  | 64         | username                           |
| 106..169 | 64         | password                           |

### 8.4 GET_APINFO (`0x98`)

| Offset  | Kích thước | Trường                               |
| ------- | ---------- | ------------------------------------ |
| 0       | 1          | `secured`: `0` open, `1` có password |
| 1..64   | 64         | SSID                                 |
| 65..128 | 64         | password                             |

### 8.5 GET_WIFIINFO (`0x9A`)

| Offset | Kích thước | Trường               |
| ------ | ---------- | -------------------- |
| 0..5   | 6          | MAC                  |
| 6..9   | 4          | IP                   |
| 10..13 | 4          | Gateway              |
| 14..17 | 4          | Netmask              |
| 18     | 1          | Mode (`0x02` = DHCP) |
| 19..51 | 33         | SSID                 |

### 8.6 GET/SET_LOG_ENABLE (`0x9D` / `0x18`)

Payload sau decrypt luôn là 2 byte:

| Byte | Ý nghĩa                                                                      |
| ---- | ---------------------------------------------------------------------------- |
| 0    | `enabled`: `0=DISABLED`, `1=ENABLED`                                         |
| 1    | `log_level`: `0=NONE`, `1=ERROR`, `2=WARN`, `3=INFO`, `4=DEBUG`, `5=VERBOSE` |

`SET_LOG_ENABLE` trả cùng payload 2 byte để Tool cập nhật ngay trạng thái thực tế của Gateway.

### 8.7 GET_BATVOL (`0x8C`)

- Payload sau decrypt dài 2 byte little-endian.
- Giá trị là điện áp pin theo đơn vị mV.

### 8.8 GET_TEMPERATURE (`0x8D`)

- Payload sau decrypt dài 1 byte signed.
- Giá trị là nhiệt độ theo độ C.
- Nếu firmware không đọc được cảm biến NTC hợp lệ, lệnh có thể trả `status = FAIL` thay vì payload.

### 8.9 GET_END_DEVICE (`0x89`)

- Byte 0: `count`.
- Sau đó mỗi device chiếm 8 byte: `serial[6] + slot_id[1] + online[1]`.
- Nếu không có end-device đang publish, `count = 0`.

## 9. Production report format tóm tắt

| Report type | Ý nghĩa            | Layout lõi                                                                                          |
| ----------- | ------------------ | --------------------------------------------------------------------------------------------------- |
| `0xA1`      | Single test report | `type version test_id status category flags duration_ms name_lp detail_lp`                          |
| `0xA2`      | Batch report       | `type version profile overall count passed failed skipped critical_failed total_duration entries[]` |
| `0xA3`      | Manifest           | `type version count entries[]`                                                                      |

Chi tiết production test được mô tả riêng trong `RS485_PRODUCTION_TEST_SPEC.md`.

## 10. Ví dụ request chuẩn

Các request mẫu dưới đây tuân theo đặc tả chuẩn của tài liệu này và dùng CRC `low-high` ở chiều Tool -> Gateway.

```text
Handshake            : 1F 2F 3F FF 01 09 2A
Get Device ID        : 1F 2F 3F FF 05 82 68 A7
Get Server Info      : 1F 2F 3F FF 05 94 E9 69
Get AP Info          : 1F 2F 3F FF 05 98 E9 6C
Get WiFi Info        : 1F 2F 3F FF 05 9A 68 AD
Get Log Enable       : 1F 2F 3F FF 05 9D 29 6F
Set Log Disable      : 1F 2F 3F FF 05 18 00 CC 4E
Set Log Enable       : 1F 2F 3F FF 05 18 01 0D 8E
Run Single wifi_link : 1F 2F 3F FF 05 C0 20 97 96
Run All factory_full : 1F 2F 3F FF 05 C1 01 56 1E
Get Test Manifest    : 1F 2F 3F FF 05 C2 69 57
Get Last Test Report : 1F 2F 3F FF 05 C3 A8 97
```

## 11. Yêu cầu tích hợp quan trọng

- Luồng request chuẩn là `CMD_SIMPLE (0x05)`.
- Gateway chấp nhận cùng command map cho cả `CMD_CARRIER (0x03)` và `CMD_SIMPLE (0x05)`.
- Official PC tool hiện có builder cho `GET_BATVOL (0x8C)` và `GET_TEMPERATURE (0x8D)`; bên tích hợp có thể dùng trực tiếp hai lệnh này nếu cần đọc trạng thái nguồn và NTC.
- `SET_WIFIINFO` trả ACK khi Gateway đã nhận và queue lệnh; kết quả đổi WiFi hoàn tất ở runtime bất đồng bộ.
- `SET_LOG_ENABLE` và `GET_LOG_ENABLE` trả `RETURN` có payload 2 byte sau khi mã hóa AES.
- Tool phải handshake trước để lấy serial dùng cho derive AES key.
- Tool phải thực hiện CRC đúng quy ước `low-high` ở request và parse `high-low` ở response.

## Bổ Sung Cho `RUN_SINGLE_TEST` Wi-Fi

- `RUN_SINGLE_TEST` với `test_id = 0x20` hiện hỗ trợ payload mở rộng để override ngưỡng RSSI Wi-Fi khi cần debug hoặc tune line sản xuất.
- Nếu chỉ gửi `0x20` thì firmware dùng ngưỡng mặc định `-75 dBm`.

Layout payload mở rộng:

| Offset | Size | Trường         | Ghi chú                                 |
| ------ | ---- | -------------- | --------------------------------------- |
| 0      | 1    | `test_id`      | `0x20`                                  |
| 1      | 1    | `cfg_flags`    | hiện tại dùng bit `0x01`                |
| 2      | 1    | `min_rssi_dbm` | signed 8-bit dBm khi `cfg_flags & 0x01` |

Ví dụ payload `20 01 B5` tương ứng với `min_rssi_dbm = -75 dBm`.

## Bổ Sung Cho `RUN_SINGLE_TEST` RF Peer

- `RUN_SINGLE_TEST` với `test_id = 0x40` hiện hỗ trợ payload mở rộng để chỉ định peer mục tiêu và override threshold RF trong official PC tool.
- Nếu chỉ gửi `0x40` thì firmware dùng peer bất kỳ phù hợp và threshold mặc định.

Layout payload mở rộng:

| Offset | Size | Trường      | Ghi chú                     |
| ------ | ---- | ----------- | --------------------------- |
| 0      | 1    | `test_id`   | `0x40`                      |
| 1      | 1    | `cfg_flags` | bitmask các trường phía sau |
| 2..    | var  | `cfg_data`  | Theo thứ tự cờ bên dưới     |

`cfg_flags`:

- `0x01`: có `target_gw_addr` (2 byte big-endian)
- `0x02`: có `target_gw_serial` (6 byte)
- `0x04`: có `min_req_rssi_dbm` (1 byte signed)
- `0x08`: có `min_req_snr_db` (1 byte signed)
- `0x10`: có `min_rsp_rssi_dbm` (1 byte signed)
- `0x20`: có `min_rsp_snr_db` (1 byte signed)

Ví dụ payload `40 3F 00 02 A1 B2 C3 D4 E5 F6 A1 FB A1 FB` tương ứng với target addr `0x0002`, target serial `A1B2C3D4E5F6`, và threshold `req_rssi=-95`, `req_snr=-5`, `rsp_rssi=-95`, `rsp_snr=-5`.