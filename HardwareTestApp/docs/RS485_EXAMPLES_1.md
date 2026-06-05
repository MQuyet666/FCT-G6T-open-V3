# Ví Dụ RS485 Theo Code Hiện Tại

| Thuộc tính    | Giá trị                                                       |
| ------------- | ------------------------------------------------------------- |
| Mã tài liệu   | EMIC-GL302A-RS485-EXAMPLES                                    |
| Phiên bản     | 1.3.3                                                         |
| Ngày cập nhật | 15/05/2026                                                    |
| Phạm vi       | Ví dụ request frame theo firmware + protocol builder hiện tại |

Root cause của lần cập nhật này: bản cũ chỉ bao phủ một phần command map, thiếu các production test mới (`power_source`, `ntc_test`, `relay_on`, `relay_off`) và chưa nói rõ những FC nào đang có payload contract chính thức theo code hiện tại. Bản 1.3.2 bổ sung subcommand chọn active MQTT profile trong extended `SET_SERVERINFO`; bản 1.3.3 bổ sung QR code provisioning.

Tài liệu này đã đối chiếu lại theo các nguồn sau:

- `components/system/rs485_config_manager/include/rs485_config_manager.h`
- `components/system/rs485_config_manager/rs485_config_manager.c`
- `gl302a_tool/protocol.py`

## 1. Quy ước chung

- Tất cả request ví dụ dưới đây dùng header `1F 2F 3F FF`.
- Trừ handshake, luồng tích hợp chuẩn hiện tại dùng `CMD_SIMPLE (0x05)`.
- CRC trong request luôn theo thứ tự `low-byte trước, high-byte sau`.
- Mọi `RETURN` có payload vẫn là AES-encrypted; muốn parse đúng phải handshake trước để lấy serial gateway và derive key.
- Riêng ví dụ payload mở rộng của `lora_rf_peer` bên dưới được ghi theo parser firmware hiện tại.

## 2. Handshake

```text
1F 2F 3F FF 01 09 2A
```

Kỳ vọng ACK:

```text
1F 2F 3F FF 02 [serial_ascii_12] [CRC]
```

Ví dụ `serial_ascii_12`: `002022090002`.

## 3. Nhóm lệnh SET / Control

### 3.1 CLEAR_DATA (`0x01`)

```text
1F 2F 3F FF 05 01 FF 87 9E
```

- Payload request: `FF`
- Kỳ vọng: `RETURN status=SUCCESS`, sau đó gateway đi vào reboot path gần như ngay lập tức.
- Trong official PC tool, đây là step `factory_reset` ở cuối production flow; nó không phải test ID trong manifest.

### 3.2 REBOOT (`0x10`)

```text
1F 2F 3F FF 05 10 E9 0A
```

- Không có payload request.
- Kỳ vọng: `RETURN status=SUCCESS`, sau đó reboot khoảng 500 ms.

### 3.3 SET_DEVICEID (`0x04`)

Ví dụ set serial gateway thành `002022090002`:

```text
1F 2F 3F FF 05 04 30 30 32 30 32 32 30 39 30 30 30 32 57 7B
```

- Payload là 12 ký tự hex ASCII uppercase.
- Kỳ vọng: `RETURN status=SUCCESS`.

### 3.4 SET_SERVERINFO (`0x09`) legacy-compatible, chỉ có URI

```text
1F 2F 3F FF 05 09 6D 71 74 74 3A 2F 2F 31 39 32 2E 31 36 38 2E 31 2E 31 30 30 3A 31 38 38 33 00 00 00 00 00 00 00 96 28
```

- Đây là **legacy dialect**: payload logic `uri\0`, sau đó pad `0x00` tới bội số 16 byte.
- Ví dụ URI: `mqtt://192.168.1.100:1883`.
- Official tool hiện tại dùng extended v2 `BEGIN/CHUNK/COMMIT` cho cả TCP mode và TLS mode; ví dụ ở đây chỉ còn giá trị tương thích ngược với firmware/tool cũ.

### 3.5 SET_SERVERINFO (`0x09`) có credential

```text
1F 2F 3F FF 05 09 6D 71 74 74 3A 2F 2F 62 72 6F 6B 65 72 2E 68 69 76 65 6D 71 2E 63 6F 6D 3A 31 38 38 33 00 61 64 6D 69 6E 00 70 61 73 73 77 6F 72 64 31 32 33 00 B5 BE
```

- Đây là **legacy dialect**: payload logic `uri\0user\0pass\0`, sau đó pad `0x00` tới bội số 16 byte.
- Ví dụ trên dùng:
  - URI: `mqtt://broker.hivemq.com:1883`
  - User: `admin`
  - Password: `password123`
- TLS self-signed flow mới không dùng frame đơn này; thay vào đó tool gửi extended sequence `BEGIN -> CHUNK* -> COMMIT`.

### 3.6 SET_SERVERINFO chọn active MQTT profile

Đây là extended v2 subcommand `SET_ACTIVE_PROFILE (0x04)` trong FC `0x09`.

Chọn TCP profile active:

```text
1F 2F 3F FF 05 09 FF 4D 51 32 01 04 00 00 65 CA
```

Chọn TLS profile active:

```text
1F 2F 3F FF 05 09 FF 4D 51 32 01 04 01 00 64 5A
```

- Payload logic: `FF 4D 51 32 01 04 [profile] 00`.
- `profile=00` là TCP, `profile=01` là TLS.
- Production auto chuẩn gửi `BEGIN/COMMIT` cho TCP, `BEGIN/CHUNK*/COMMIT` cho TLS, rồi gửi frame chọn active profile ở cuối.

### 3.7 SET_MACADDRESS (`0x0B`)

Ví dụ set MAC `A1:B2:C3:D4:E5:F6`:

```text
1F 2F 3F FF 05 0B A1 B2 C3 D4 E5 F6 B2 38
```

- Payload là 6 byte MAC nhị phân.
- Kỳ vọng: `RETURN status=SUCCESS`.

### 3.8 SET_WIFIINFO (`0x0D`)

Ví dụ set SSID `EMIC-WIFI 2.3`, password `12345678`:

```text
1F 2F 3F FF 05 0D 45 4D 49 43 2D 57 49 46 49 20 32 2E 33 00 31 32 33 34 35 36 37 38 00 96 5D
```

- Payload logic: `ssid\0password\0`
- `RETURN status=SUCCESS` chỉ xác nhận gateway đã nhận và queue cấu hình; không đồng nghĩa Wi-Fi đã connect thành công.

### 3.9 SET_LOG_ENABLE (`0x18`) tắt log runtime

```text
1F 2F 3F FF 05 18 00 CC 4E
```

Kỳ vọng payload sau decrypt:

```text
00 00
```

Ý nghĩa:

- Byte 0: `enabled = 0`
- Byte 1: `log_level = 0 (NONE)`

### 3.10 SET_LOG_ENABLE (`0x18`) bật log runtime

```text
1F 2F 3F FF 05 18 01 0D 8E
```

Kỳ vọng payload sau decrypt:

```text
01 [default_level]
```

### 3.11 SET_QRCODE (`0x19`)

Ví dụ set QR code `QR20281200017400000000000001`:

```text
1F 2F 3F FF 05 19 51 52 32 30 32 38 31 32 30 30 30 31 37 34 30 30 30 30 30 30 30 30 30 30 30 30 30 31 A9 F3
```

- Payload request là ASCII printable, dài `1..32` byte, không kèm null terminator.
- Kỳ vọng: `RETURN status=SUCCESS`.
- Verify bằng `GET_QRCODE (0x9E)`.

## 4. Nhóm lệnh GET / Diagnostic

| Lệnh                  | FC     | Frame mẫu                 | Payload sau decrypt / ghi chú                                                                                                           |
| --------------------- | ------ | ------------------------- | --------------------------------------------------------------------------------------------------------------------------------------- |
| `GET_DEVICEID`        | `0x82` | `1F 2F 3F FF 05 82 68 A7` | 16 byte: `serial_ascii[12] + 00 00 00 00`                                                                                               |
| `GET_CHANNEL`         | `0x83` | `1F 2F 3F FF 05 83 A9 67` | 1 byte channel LoRa hiện tại                                                                                                            |
| `GET_FIRMWAREVERSION` | `0x85` | `1F 2F 3F FF 05 85 29 65` | 64 byte string version                                                                                                                  |
| `GET_PANID`           | `0x87` | `1F 2F 3F FF 05 87 A8 A4` | 6 byte mesh/PAN ID                                                                                                                      |
| `GET_END_DEVICE`      | `0x89` | `1F 2F 3F FF 05 89 29 60` | `count + entries[]`, mỗi entry 8 byte: `serial[6] + slot_id + online`; chỉ trả các device đã join                                       |
| `GET_BATVOL`          | `0x8C` | `1F 2F 3F FF 05 8C E9 63` | 2 byte `uint16_le`, đơn vị mV                                                                                                           |
| `GET_TEMPERATURE`     | `0x8D` | `1F 2F 3F FF 05 8D 28 A3` | 1 byte signed, đơn vị độ C; có thể `FAIL` nếu firmware không đọc được cảm biến hợp lệ                                                   |
| `GET_TIME`            | `0x93` | `1F 2F 3F FF 05 93 A8 AB` | 7 byte: `sec min hour day wday month year`                                                                                              |
| `GET_SERVERINFO`      | `0x94` | `1F 2F 3F FF 05 94 E9 69` | Summary v2 biến độ dài: active profile hiện tại với `transport + keepalive + uri/user/pass + cert_len`; fallback 170 byte khi gặp FW cũ |
| `GET_CHIPID`          | `0x96` | `1F 2F 3F FF 05 96 68 A8` | 12 byte: `zero[6] + base_mac[6]`                                                                                                        |
| `GET_MACADDRESS`      | `0x97` | `1F 2F 3F FF 05 97 A9 68` | 6 byte MAC; ưu tiên MAC đã lưu, fallback runtime MAC                                                                                    |
| `GET_APINFO`          | `0x98` | `1F 2F 3F FF 05 98 E9 6C` | 129 byte: `secured[1] + ssid[64] + password[64]`                                                                                        |
| `GET_VERWIFI`         | `0x99` | `1F 2F 3F FF 05 99 28 AC` | 64 byte string version Wi-Fi/ESP-IDF                                                                                                    |
| `GET_WIFIINFO`        | `0x9A` | `1F 2F 3F FF 05 9A 68 AD` | 52 byte: `mac[6] ip[4] gw[4] nm[4] mode[1] ssid[33]`                                                                                    |
| `GET_LOG_ENABLE`      | `0x9D` | `1F 2F 3F FF 05 9D 29 6F` | 2 byte: `[enabled, log_level]`                                                                                                          |
| `GET_QRCODE`          | `0x9E` | `1F 2F 3F FF 05 9E 69 6E` | 1..32 byte ASCII QR code đang lưu; `status=FAIL` nếu chưa provision                                                                     |

`GET_LOG_ENABLE` / `SET_LOG_ENABLE` dùng chung payload meaning:

- Byte 0: `0=DISABLED`, `1=ENABLED`
- Byte 1: `0=NONE`, `1=ERROR`, `2=WARN`, `3=INFO`, `4=DEBUG`, `5=VERBOSE`

## 5. Production Test

### 5.1 Lệnh điều phối profile / report

| Lệnh                         | Frame mẫu                    | Ghi chú                                                                         |
| ---------------------------- | ---------------------------- | ------------------------------------------------------------------------------- |
| `RUN_ALL_TESTS safe_quick`   | `1F 2F 3F FF 05 C1 00 97 DE` | `profile_id = 0x00`                                                             |
| `RUN_ALL_TESTS factory_full` | `1F 2F 3F FF 05 C1 01 56 1E` | `profile_id = 0x01`                                                             |
| `GET_TEST_MANIFEST`          | `1F 2F 3F FF 05 C2 69 57`    | Kỳ vọng report `0xA3` sau decrypt                                               |
| `GET_LAST_TEST_REPORT`       | `1F 2F 3F FF 05 C3 A8 97`    | Kỳ vọng cached `0xA1` hoặc `0xA2`; nếu chưa có cache sau boot thì `status=FAIL` |

### 5.2 `RUN_SINGLE_TEST` không payload mở rộng

Format chung:

```text
1F 2F 3F FF 05 C0 [test_id] [crc_low] [crc_high]
```

| Test name          | Test ID | Frame mẫu                    |
| ------------------ | ------- | ---------------------------- |
| `device_id`        | `0x01`  | `1F 2F 3F FF 05 C0 01 57 8E` |
| `chip_id`          | `0x02`  | `1F 2F 3F FF 05 C0 02 17 8F` |
| `firmware_version` | `0x03`  | `1F 2F 3F FF 05 C0 03 D6 4F` |
| `server_config`    | `0x04`  | `1F 2F 3F FF 05 C0 04 97 8D` |
| `time_valid`       | `0x05`  | `1F 2F 3F FF 05 C0 05 56 4D` |
| `led_self_test`    | `0x10`  | `1F 2F 3F FF 05 C0 10 97 82` |
| `buzzer_self_test` | `0x11`  | `1F 2F 3F FF 05 C0 11 56 42` |
| `relay_self_test`  | `0x12`  | `1F 2F 3F FF 05 C0 12 16 43` |
| `button_idle`      | `0x13`  | `1F 2F 3F FF 05 C0 13 D7 83` |
| `power_source`     | `0x14`  | `1F 2F 3F FF 05 C0 14 96 41` |
| `ntc_test`         | `0x15`  | `1F 2F 3F FF 05 C0 15 57 81` |
| `relay_on`         | `0x16`  | `1F 2F 3F FF 05 C0 16 17 80` |
| `relay_off`        | `0x17`  | `1F 2F 3F FF 05 C0 17 D6 40` |
| `wifi_link`        | `0x20`  | `1F 2F 3F FF 05 C0 20 97 96` |
| `mqtt_link`        | `0x21`  | `1F 2F 3F FF 05 C0 21 56 56` |
| `lora_rf_peer`     | `0x40`  | `1F 2F 3F FF 05 C0 40 97 BE` |

### 5.3 `wifi_link` với ngưỡng RSSI riêng

Ví dụ đặt `min_rssi = -75 dBm`:

```text
1F 2F 3F FF 05 C0 20 01 B5 2E 79
```

Payload logic:

- `20`: `test_id = wifi_link`
- `01`: `cfg_flags`, bit0 bật trường `min_rssi_dbm`
- `B5`: `-75` dưới dạng signed int8

### 5.4 `lora_rf_peer` với peer chỉ định

Ví dụ chỉ định target addr `0x0002` và serial `A1B2C3D4E5F6`:

```text
1F 2F 3F FF 05 C0 40 03 00 02 A1 B2 C3 D4 E5 F6 A0 3F
```

Payload logic:

- `40`: `test_id = lora_rf_peer`
- `03`: `cfg_flags = target_addr | target_serial`
- `00 02`: target GW addr big-endian
- `A1 B2 C3 D4 E5 F6`: target GW serial 6 byte

### 5.5 `lora_rf_peer` với target + serial + threshold theo firmware hiện tại

Ví dụ:

- `target_addr = 0x0002`
- `target_serial = A1B2C3D4E5F6`
- `min_req_rssi = -95 dBm`
- `min_req_snr = -5 dB`
- `min_rsp_rssi = -95 dBm`
- `min_rsp_snr = -5 dB`

Frame:

```text
1F 2F 3F FF 05 C0 40 3F 00 02 A1 B2 C3 D4 E5 F6 FF A1 FB FF A1 FB A0 65
```

Payload logic hiện tại của firmware:

- `40`: `test_id = lora_rf_peer`
- `3F`: `cfg_flags` bật toàn bộ trường
- `00 02`: `target_addr` big-endian
- `A1 B2 C3 D4 E5 F6`: `target_serial` 6 byte
- `FF A1`: `min_req_rssi = -95`, signed int16 big-endian
- `FB`: `min_req_snr = -5`, signed int8
- `FF A1`: `min_rsp_rssi = -95`, signed int16 big-endian
- `FB`: `min_rsp_snr = -5`, signed int8

**Lưu ý quan trọng:** theo parser firmware hiện tại, `min_req_rssi` và `min_rsp_rssi` của `lora_rf_peer` dùng signed `int16` big-endian, không phải 1 byte. Ví dụ trong tài liệu này theo đúng code hiện tại của firmware.

## 6. FC có trong header nhưng chưa publish payload contract chính thức ở bộ ví dụ này

Các FC dưới đây hiện có define trong header để phục vụ compatibility/legacy path, nhưng chưa có payload contract chính thức trong bộ tài liệu tích hợp hiện tại, nên tài liệu ví dụ này không cố suy diễn raw frame có ngữ nghĩa cho chúng:

- SET: `0x02`, `0x03`, `0x05`, `0x06`, `0x07`, `0x08`, `0x0A`, `0x0E`, `0x0F`, `0x17`
- GET: `0x84`, `0x86`, `0x88`, `0x8A`, `0x91`, `0x92`, `0x95`, `0x9B`, `0x9C`

Nếu sau này publish payload contract chính thức cho các FC này thì bổ sung ví dụ vào tài liệu này sau.

## 7. Ghi chú tích hợp

- Với mọi lệnh GET hoặc production report có payload, raw payload trong `RETURN` vẫn đang là AES-encrypted.
- Tool phải handshake trước, lấy serial từ ACK, derive key rồi mới decrypt/parse payload.
- `SET_WIFIINFO` nên được verify lại bằng `GET_WIFIINFO` hoặc `RUN_SINGLE_TEST wifi_link`.
- `CLEAR_DATA` và `REBOOT` đều có thể làm thiết bị rời phiên RS485 rất nhanh; không nên chờ thêm request tiếp theo trên cùng session.
- `relay_on` và `relay_off` là single-test only; chúng không nằm trong `SAFE_QUICK` hoặc `FACTORY_FULL`.
- Tham chiếu chi tiết:
  - `RS485_TOOL_PROTOCOL_STANDARD.md`
  - `RS485_PRODUCTION_TEST_SPEC.md`
