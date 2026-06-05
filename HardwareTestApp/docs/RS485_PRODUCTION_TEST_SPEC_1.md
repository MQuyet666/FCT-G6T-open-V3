# Đặc Tả RS485 Production Test

| Thuộc tính    | Giá trị                                                             |
| ------------- | ------------------------------------------------------------------- |
| Mã tài liệu   | EMIC-GL302A-RS485-PRODTEST                                          |
| Phiên bản     | 1.3.2                                                               |
| Ngày cập nhật | 15/05/2026                                                          |
| Phạm vi       | Đặc tả namespace production test `0xC0..0xC3` cho Gateway GL302A-V2 |

## 1. Root cause và ranh giới tài liệu

Root cause của việc tách riêng tài liệu này là production test hiện đã trở thành một namespace RS485 riêng với report nhị phân riêng (`0xA1/0xA2/0xA3`), không nên tiếp tục trộn với tài liệu ví dụ lệnh cấu hình chung.

Tài liệu này chỉ mô tả production test. Frame transport, CRC, AES và quy ước handshake/ACK/RETURN dùng chung được mô tả trong `RS485_TOOL_PROTOCOL_STANDARD.md`.

## 2. Command map production test

| FC     | Tên                  | Request payload                                         | Response                                     |
| ------ | -------------------- | ------------------------------------------------------- | -------------------------------------------- |
| `0xC0` | RUN_SINGLE_TEST      | `test_id` (1 byte), riêng `0x40` hỗ trợ payload mở rộng | `RETURN` success + report `0xA1`             |
| `0xC1` | RUN_ALL_TESTS        | `profile_id` (1 byte)                                   | `RETURN` success + report `0xA2`             |
| `0xC2` | GET_TEST_MANIFEST    | Không có                                                | `RETURN` success + report `0xA3`             |
| `0xC3` | GET_LAST_TEST_REPORT | Không có                                                | `RETURN` success + cached `0xA1` hoặc `0xA2` |

Nếu chưa từng chạy `0xC0` hoặc `0xC1` sau boot, `GET_LAST_TEST_REPORT` sẽ trả `status = FAIL`.

## 3. Profile ID

| Profile        | Giá trị | Ý nghĩa                                                                 |
| -------------- | ------- | ----------------------------------------------------------------------- |
| `SAFE_QUICK`   | `0x00`  | Chạy nhanh nhóm self cơ bản + power/NTC + WiFi/MQTT + LoRa RF peer test |
| `FACTORY_FULL` | `0x01`  | Chạy toàn bộ self/hardware/runtime/network test hiện có                 |

### 3.1 Thành phần từng profile

- `SAFE_QUICK`: `device_id`, `chip_id`, `firmware_version`, `server_config`, `time_valid`, `power_source`, `ntc_test`, `wifi_link`, `mqtt_link`, `lora_rf_peer`.
- `FACTORY_FULL`: toàn bộ các test trong `SAFE_QUICK` cộng thêm `led_self_test`, `buzzer_self_test`, `relay_self_test`, `button_idle`.

## 4. Test ID registry hiện tại

| Test ID      | Tên                | Category         | Flags                         | Mô tả ngắn                                                            |
| ------------ | ------------------ | ---------------- | ----------------------------- | --------------------------------------------------------------------- |
| `0x01`       | `device_id`        | `SELF (0x00)`    | `CRITICAL (0x01)`             | Kiểm tra gateway serial đã có dữ liệu                                 |
| `0x02`       | `chip_id`          | `SELF (0x00)`    | `CRITICAL`                    | Kiểm tra silicon/base MAC hợp lệ                                      |
| `0x03`       | `firmware_version` | `SELF (0x00)`    | `CRITICAL`                    | Kiểm tra đọc được version đang chạy                                   |
| `0x04`       | `server_config`    | `SELF (0x00)`    | `CRITICAL`                    | Kiểm tra broker URI đã có cấu hình                                    |
| `0x05`       | `time_valid`       | `SELF (0x00)`    | `0x00`                        | Kiểm tra system time hợp lệ                                           |
| `0x10`       | `led_self_test`    | `SELF (0x00)`    | `CRITICAL`                    | Chạy sequence LED và restore trạng thái                               |
| `0x11`       | `buzzer_self_test` | `SELF (0x00)`    | `CRITICAL`                    | Kích buzzer, xác nhận active và stop được                             |
| `0x12`       | `relay_self_test`  | `SELF (0x00)`    | `CRITICAL`                    | Toggle relay alarm/fault và restore                                   |
| `0x13`       | `button_idle`      | `SELF (0x00)`    | `CRITICAL`                    | Xác nhận các nút không bị kẹt/pressed                                 |
| `0x14`       | `power_source`     | `SELF (0x00)`    | `CRITICAL`                    | Kiểm tra gateway có nguồn chính và trạng thái sạc không fault         |
| `0x15`       | `ntc_test`         | `SELF (0x00)`    | `0x00`                        | Kiểm tra NTC đọc được và đang ở dải bình thường; report chỉ PASS/FAIL |
| `0x16`       | `relay_on`         | `SELF (0x00)`    | `0x00`                        | Bật cùng lúc relay alarm và relay fault; kiểm tra cả hai hoạt động    |
| `0x17`       | `relay_off`        | `SELF (0x00)`    | `0x00`                        | Tắt cùng lúc relay alarm và relay fault; kiểm tra cả hai đã tắt       |
| `0x20`       | `wifi_link`        | `RUNTIME (0x01)` | `CRITICAL + REQUIRES_NETWORK` | Kiểm tra WiFi runtime đang connected                                  |
| `0x21`       | `mqtt_link`        | `RUNTIME (0x01)` | `CRITICAL + REQUIRES_NETWORK` | Kiểm tra MQTT runtime đang connected                                  |
| **Ghi chú:** |                    |                  |                               |                                                                       |

- `relay_on` và `relay_off` là single-test only; chúng **không** được thêm vào profile `SAFE_QUICK` hay `FACTORY_FULL`.
- Lưu ý với `ntc_test`: firmware không tách riêng ngắn mạch, hở mạch hay bình thường thành các test ID độc lập. `0x15` là một bài test NTC duy nhất; PASS khi cảm biến đọc được và ở trạng thái `normal`, ngược lại FAIL.

Lưu ý: `lora_rf_peer` là flow production trước/sau onboarding. Firmware dùng bootstrap crypto domain riêng cho RF test nên GW mới nạp code vẫn test được trước khi pair/onboard. Detail string hiện trả `peer`, `req`, `rsp`, `rt`:

- `peer`: địa chỉ GW phản hồi
- `peer serial`: serial 6 byte của GW phản hồi
- `req`: RSSI/SNR peer đo được trên frame request
- `rsp`: RSSI/SNR GW local đo được trên frame response
- `rt`: round-trip time tính theo mili giây

### 4.1 Mô tả chi tiết về power_source test (0x14)

**Mục đích**: Xác nhận gateway đang được cấp điện từ nguồn chính (main power) và trạng thái sạc (nếu có pin) không lỗi.

**Quy trình kiểm tra**:

1. Đọc trạng thái nguồn chính (main power state) từ emic_power_monitor
2. Đọc điện áp pin/battery (nếu có) từ ADC
3. Đọc trạng thái sạc (charge state) từ emic_power_monitor
4. Kiểm tra:
   - `main_power` phải là `on` (có điện chính)
   - `charge_state` phải **không phải** `fault` (không được lỗi sạc)
   - Nếu pin có trong thiết kế, điện áp pin phải ≥ ngưỡng tối thiểu trong spec quy định

**Tiêu chí PASS/FAIL**:

- **PASS**: Nguồn chính active (`main=on`) VÀ trạng thái sạc không fault (charge state là `fast`, `slow`, `stop`, hoặc `not_charging`)
- **FAIL**: Mất nguồn chính (`main=off`) HOẶC trạng thái sạc lỗi (`charge=fault`)

**Detail string format**:

```raw
main=<on|off> batt=<mV> charge=<state>
```

Ví dụ:

- `main=on batt=4078mV charge=fast` → PASS (có chính, đang sạc nhanh)
- `main=on batt=3950mV charge=stop` → PASS (có chính, sạc đã dừng)
- `main=off batt=4000mV charge=not_charging` → FAIL (mất chính)
- `main=on batt=2200mV charge=fault` → FAIL (lỗi sạc, có thể cáp sạc lỏng hoặc pin xấu)

**Lưu ý**:

- Charge state có thể là: `not_charging` (không có pin), `fast` (sạc nhanh), `slow` (sạc chậm), `stop` (sạc đủ), `fault` (lỗi sạc)
- Test này trong `SAFE_QUICK` profile để phát hiện sớm các vấn đề nguồn trên production line
- Điện áp pin được báo cáo cho mục đích chẩn đoán nhưng không ảnh hưởng trực tiếp đến kết quả PASS/FAIL (trừ khi rơi dưới ngưỡng khẩn cấp)

### 4.2 Payload mở rộng cho `RUN_SINGLE_TEST test_id=0x40`

Nếu chỉ gửi 1 byte `0x40` thì firmware dùng:

- không chỉ định peer mục tiêu
- threshold mặc định trong firmware

Nếu payload dài hơn 1 byte, layout là:

| Offset | Size | Trường      | Ghi chú                     |
| ------ | ---- | ----------- | --------------------------- |
| 0      | 1    | `test_id`   | `0x40`                      |
| 1      | 1    | `cfg_flags` | bitmask các trường phía sau |
| 2..    | var  | `cfg_data`  | Theo thứ tự cờ bên dưới     |

`cfg_flags`:

- `0x01`: có `target_gw_addr` (2 byte BE)
- `0x02`: có `target_gw_serial` (6 byte)
- `0x04`: có `min_req_rssi_dbm` (1 byte signed)
- `0x08`: có `min_req_snr_db` (1 byte signed)
- `0x10`: có `min_rsp_rssi_dbm` (1 byte signed)
- `0x20`: có `min_rsp_snr_db` (1 byte signed)

Official PC tool hiện encode toàn bộ threshold signed của RF peer test bằng 1 byte cho mỗi trường.

Thứ tự trường trong `cfg_data` là cố định theo đúng thứ tự các cờ ở trên.

Ví dụ:

- `40 01 00 02`
  Ý nghĩa: test RF với peer GW addr `0x0002`, threshold dùng mặc định firmware.

- `40 03 00 02 A1 B2 C3 D4 E5 F6`
  Ý nghĩa: peer mục tiêu phải có addr `0x0002` và serial `A1B2C3D4E5F6`.

- `40 3F 00 02 A1 B2 C3 D4 E5 F6 A1 FB A1 FB`
  Ý nghĩa: target addr + serial, đồng thời override threshold:
  `req_rssi >= -95`, `req_snr >= -5`, `rsp_rssi >= -95`, `rsp_snr >= -5`.

## 5. Result code, category và flags

### 5.1 Result code

| Giá trị | Ý nghĩa |
| ------- | ------- |
| `0x00`  | PASS    |
| `0x01`  | FAIL    |
| `0x02`  | SKIP    |
| `0x03`  | ERROR   |

### 5.2 Category

| Giá trị | Ý nghĩa |
| ------- | ------- |
| `0x00`  | SELF    |
| `0x01`  | RUNTIME |
| `0x02`  | NETWORK |

### 5.3 Flags

| Bit  | Giá trị | Ý nghĩa                                                   |
| ---- | ------- | --------------------------------------------------------- |
| bit0 | `0x01`  | `CRITICAL`: fail sẽ cộng vào `critical_failed`            |
| bit1 | `0x02`  | `REQUIRES_NETWORK`: cần WiFi/MQTT hoặc hạ tầng RF phù hợp |

## 6. Binary report format

### 6.1 Single test report `0xA1`

| Offset | Size | Trường           | Ghi chú                       |
| ------ | ---- | ---------------- | ----------------------------- |
| 0      | 1    | `report_type`    | Luôn là `0xA1`                |
| 1      | 1    | `report_version` | Hiện tại `0x01`               |
| 2      | 1    | `test_id`        | ID test vừa chạy              |
| 3      | 1    | `status`         | PASS/FAIL/SKIP/ERROR          |
| 4      | 1    | `category`       | SELF/RUNTIME/NETWORK          |
| 5      | 1    | `flags`          | Bitmask flags                 |
| 6..7   | 2    | `duration_ms`    | Little-endian                 |
| 8..    | var  | `name_lp`        | Length-prefixed test name     |
| ..     | var  | `detail_lp`      | Length-prefixed detail string |

Ví dụ detail hiện firmware có thể trả:

- `serial=...`
- `chip=...`
- `fw=...`
- `led_seq=11111 restore=1`
- `relay=1111 restore=1`
- `main=on batt=4078mV charge=fast`
- `alarm=1 fault=1` (relay_on test)
- `alarm=1 fault=1` (relay_off test, cả hai bằng 1 vì đã bị tắt rồi)
- `ntc=pass temp=28.4C adc=1210mV`
- `ntc=fail adc=3290mV`
- `wifi=connected rssi=-56 lim=-75 ssid=Factory_AP`
- `mqtt=disconnected`
- `peer=0x0002/A1B2C3D4E5F6 req=-78/9 rsp=-76/8 lim=-95/-5,-95/-5 rt=134ms`

### 6.2 Batch report `0xA2`

| Offset | Size | Trường              | Ghi chú                               |
| ------ | ---- | ------------------- | ------------------------------------- |
| 0      | 1    | `report_type`       | Luôn `0xA2`                           |
| 1      | 1    | `report_version`    | Hiện tại `0x01`                       |
| 2      | 1    | `profile_id`        | Profile vừa chạy                      |
| 3      | 1    | `overall_status`    | PASS nếu toàn bộ pass, ngược lại FAIL |
| 4      | 1    | `test_count`        | Số bài đã chạy                        |
| 5      | 1    | `passed`            | Số PASS                               |
| 6      | 1    | `failed`            | Số FAIL hoặc ERROR                    |
| 7      | 1    | `skipped`           | Số SKIP                               |
| 8      | 1    | `critical_failed`   | Số fail có cờ CRITICAL                |
| 9..12  | 4    | `total_duration_ms` | Little-endian                         |
| 13..   | var  | `entries[]`         | Danh sách summary từng test           |

Mỗi entry trong `entries[]` có layout: `test_id, status, category, flags, duration_ms_le, name_lp`.

### 6.3 Manifest report `0xA3`

| Offset | Size | Trường               |
| ------ | ---- | -------------------- |
| 0      | 1    | `report_type = 0xA3` |
| 1      | 1    | `report_version`     |
| 2      | 1    | `count`              |
| 3..    | var  | `entries[]`          |

## 7. Ví dụ request frame hiện tại

Các request dưới đây được sinh theo official PC tool hiện tại:

## Ghi Chú Vận Hành RF Peer

- GW khởi phát bài test `lora_rf_peer` sẽ tự chuyển sang `CH1` và giữ ở `CH1` trong suốt thời gian chờ phản hồi từ peer.

- Nếu test timeout, detail string vẫn trả `rf_test=ESP_ERR_TIMEOUT ...` như cũ; tool không cần thay đổi parser hay flow gửi lệnh.

- Để line chạy ổn định, GW cố định nên được provision sao cho `operation channel = CH1`; khi đó fixture sẽ nghe `CH1` liên tục.
  
  Run Single wifi_link : 1F 2F 3F FF 05 C0 20 97 96
  Run All factory_full : 1F 2F 3F FF 05 C1 01 56 1E
  Get Test Manifest    : 1F 2F 3F FF 05 C2 69 57
  Get Last Test Report : 1F 2F 3F FF 05 C3 A8 97

## Cập Nhật Wi-Fi Production Test

- Root cause trước đây: `wifi_link` chỉ kiểm tra gateway đã có IP hay chưa, chưa chặn trường hợp vẫn connect được nhưng RF Wi-Fi yếu.
- Từ firmware hiện tại, `wifi_link` đọc RSSI của AP đang associate bằng Wi-Fi STA driver và fail nếu RSSI thấp hơn ngưỡng.
- Ngưỡng mặc định hiện tại: `-75 dBm`. Đây là ngưỡng production mặc định để phát hiện lỗi antenna/RF front-end nhưng vẫn tránh quá nhạy với nhiễu môi trường line.
- Detail string điển hình: `wifi=connected rssi=-56 lim=-75 ssid=Factory_AP`. Nếu mất link: `wifi=disconnected`. Nếu driver không trả được AP info dù gateway đã có IP: report trả `ERROR`.

### Payload mở rộng cho `RUN_SINGLE_TEST test_id=0x20`

Nếu chỉ gửi 1 byte `0x20` thì firmware dùng ngưỡng mặc định `-75 dBm`.

Nếu payload dài hơn 1 byte, layout là:

| Offset | Size | Trường      | Ghi chú                     |
| ------ | ---- | ----------- | --------------------------- |
| 0      | 1    | `test_id`   | `0x20`                      |
| 1      | 1    | `cfg_flags` | bitmask cấu hình Wi-Fi test |
| 2..    | var  | `cfg_data`  | Theo thứ tự cờ bên dưới     |

`cfg_flags`:

- `0x01`: có `min_rssi_dbm` (1 byte signed, đơn vị dBm)

Ví dụ:

- `20 01 B5`
  Ý nghĩa: chạy `wifi_link` với ngưỡng riêng `min_rssi_dbm = -75 dBm`.

## 8. Quy trình line test đề xuất

### 8.1 Workflow firmware-side

1. Handshake để lấy serial gateway.
2. Tùy chọn gọi `0xC2` để xác nhận firmware đang support đúng manifest kỳ vọng.
3. Nếu cần test batch thuần firmware, gửi `0xC1 0x01` để chạy `FACTORY_FULL`.
4. Parse batch report `0xA2` sau khi decrypt RETURN payload.
5. Nếu `overall_status = PASS` và `critical_failed = 0` thì coi batch profile pass.
6. Nếu fail, dùng `0xC0` hoặc `0xC3` để khoanh vùng và xác nhận lại.

### 8.2 Workflow official PC tool production auto

1. Flash firmware.
2. Handshake lại để lấy serial gateway runtime.
3. Provision serial qua `SET_DEVICEID` rồi verify lại bằng `GET_DEVICEID`.
4. Provision QR qua `SET_QRCODE`. QR production do official PC tool tự cấp theo format 32 ký tự `QR` + `serial 12 ký tự` + `counter 18 chữ số`, quản lý bằng local allocator và traceability để không cấp phát trùng.
5. Provision Wi-Fi qua `SET_WIFIINFO`, sau đó poll `GET_WIFIINFO` hoặc chạy `wifi_link` để chờ runtime có IP hợp lệ.
6. Provision server qua `SET_SERVERINFO`.
7. Chạy tuần tự các `RUN_SINGLE_TEST` theo recipe đang chọn trên tool. Mặc định `safe_quick_station` và `factory_full_station` đều bao gồm `power_source` và `ntc_test`.
8. Sau khi pass toàn bộ step và test, tool gửi `CLEAR_DATA (0x01, payload = FF)` để xóa NVS/test data rồi chờ Gateway reboot.

### 8.3 Khoanh vùng lỗi

1. Xác định `test_id` lỗi từ batch report hoặc từ step fail trên tool.
2. Gửi `0xC0 [test_id]`.
3. Parse single report `0xA1` để lấy detail string.
4. Sau khi xử lý xong có thể gọi lại `0xC0` hoặc `0xC1`.

## 9. Ghi chú tích hợp

- Tất cả report production test đi trong `RETURN` có payload AES-encrypted.

- Bên tích hợp phải handshake trước để biết serial dùng derive key.

- `GET_LAST_TEST_REPORT` không tạo report mới; nó chỉ trả cache gần nhất.

- `SAFE_QUICK` phù hợp cho smoke test nhanh; `FACTORY_FULL` phù hợp cho batch test firmware-side.

- `factory_reset` ở cuối official PC tool workflow là step tool-side map tới `CLEAR_DATA`, không phải test ID chính thức trong `GET_TEST_MANIFEST`.
