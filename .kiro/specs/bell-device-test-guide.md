# Hướng dẫn Test Thiết bị Chuông Đèn (Bell Device)

## Tổng quan Flow Test

```
START
  │
  ├─> [1] Kết nối G6T COM
  ├─> [2] Kết nối DT COM (UART @ 9600)
  ├─> [3] Bật Camera Preview
  │
  ├─> [4] LED Test
  │     ├─> PC gửi Power On (0x01) → G6T
  │     ├─> Chờ ACK từ G6T (3s)
  │     └─> Camera detect LED tại ROI2 & ROI3
  │           ├─> ROI3: Green + Orange
  │           ├─> ROI2: Blue + Red
  │           └─> PASS nếu detect đủ tất cả màu
  │
  ├─> [5] Button Test ⚠️ **YÊU CẦU THAO TÁC THỦ CÔNG**
  │     ├─> PC gửi TestButton (0x02) → G6T
  │     ├─> **👉 NHẤN NÚT TRÊN THIẾT BỊ CHUÔNG ĐÈN**
  │     ├─> Chờ ACK từ G6T (15s)
  │     ├─> Retry 1 lần nếu fail
  │     └─> PASS nếu G6T nhận được tín hiệu nút nhấn
  │
  ├─> [6] Device Test
  │     ├─> PC gửi frame UART → DT COM
  │     ├─> Đọc giá trị LoRa RSSI
  │     └─> PASS nếu đọc được giá trị
  │
  └─> [7] Reset (Tắt nguồn)
        └─> PC gửi Power Off (0x01) → G6T
```

## Chi tiết các bước test

### 1. LED Test
- **Mục đích**: Kiểm tra LED hoạt động
- **Thao tác**: Không cần thao tác, tự động
- **Thời gian**: ~5 giây
- **PASS khi**: 
  - G6T ACK Power On
  - Camera detect đủ 4 màu LED (Green, Orange, Blue, Red)

### 2. Button Test ⚠️
- **Mục đích**: Kiểm tra nút nhấn hoạt động
- **Thao tác**: **BẮT BUỘC NHẤN NÚT TRÊN THIẾT BỊ**
- **Thời gian**: 15 giây (retry 1 lần)
- **PASS khi**: 
  - Nhấn nút trong vòng 15s
  - G6T nhận được tín hiệu và trả về Status=Success
- **FAIL khi**:
  - Không nhấn nút trong 15s
  - G6T trả về Status=Failed
  - Timeout

**⚠️ LƯU Ý QUAN TRỌNG:**
- Khi log hiển thị `[STEP] Button Test: gui TestButton 0x02 toi G6T, cho ACK 15s`
- **NGAY LẬP TỨC NHẤN NÚT TRÊN THIẾT BỊ CHUÔNG ĐÈN**
- Nếu không nhấn, test sẽ fail với message: `Status=Failed`

### 3. Device Test
- **Mục đích**: Kiểm tra kết nối LoRa
- **Thao tác**: Không cần thao tác, tự động
- **Thời gian**: ~3 giây
- **PASS khi**: Đọc được giá trị LoRa RSSI qua UART

## Xử lý lỗi thường gặp

### Lỗi: "Button Test - Status=Failed"
**Nguyên nhân**: Không nhấn nút trên thiết bị trong thời gian chờ

**Giải pháp**:
1. Chạy lại test
2. Khi thấy log `[STEP] Button Test`, **NGAY LẬP TỨC** nhấn nút trên thiết bị
3. Giữ nút trong 1-2 giây

### Lỗi: "Button Test - A task was canceled"
**Nguyên nhân**: Timeout 15s

**Giải pháp**:
- Test sẽ tự động retry 1 lần
- Lần retry, hãy nhấn nút nhanh hơn

### Lỗi: "DT COM (UART) - Khong mo duoc COM18"
**Nguyên nhân**: COM port đang bị chiếm

**Giải pháp**:
1. Đóng ứng dụng khác đang dùng COM port
2. Ngắt kết nối DT COM
3. Kết nối lại

## Protocol giao tiếp

### G6T COM (Serial)
- **Baudrate**: 9600
- **Protocol**: G6T custom protocol
- **Commands**:
  - Power On: `1F 2F 3F FF 00 01 01 <CRC>`
  - TestButton: `1F 2F 3F FF 00 02 00 <CRC>`
  - Power Off: `1F 2F 3F FF 00 01 00 <CRC>`

### DT COM (UART)
- **Baudrate**: 9600
- **Protocol**: UART ASCII protocol (giống Smoke/Heat)
- **Commands**:
  - Read LoRa: `01 52 31 02 31 2E 30 2E 48 28 29 03 <BCC>`
  - Response: `02 31 2E 30 2E 48 28 <VALUE> 29 03 <BCC>`

## Kết quả test

### PASS
```
15:38:25 === START TEST: BELL ===
15:38:26 [ACK][PASS] Cap nguon - G6T ACK OK
15:38:27 [ACK][PASS] LED Test - Camera ROI PASS
15:38:28 [ACK][PASS] Button Test - G6T TestButton 0x02 ACK OK
15:38:29 [ACK][PASS] Device Test - Lora RSSI: -45
15:38:29 === TEST FLOW HOAN TAT ===
```

### FAIL (Không nhấn nút)
```
15:38:25 === START TEST: BELL ===
15:38:26 [ACK][PASS] Cap nguon - G6T ACK OK
15:38:27 [ACK][PASS] LED Test - Camera ROI PASS
15:38:28 [INFO] Button Test - lan thu 1 that bai: A task was canceled
15:38:31 [ACK][FAIL] Button Test - G6T response: Status=Failed
15:38:31 === TEST FLOW DUNG DO FAIL ===
```

## Checklist trước khi test

- [ ] Đã kết nối G6T COM
- [ ] Đã kết nối DT COM
- [ ] Camera đang hoạt động
- [ ] ROI đã được cấu hình đúng
- [ ] **Sẵn sàng nhấn nút trên thiết bị khi test Button Test**
- [ ] Thiết bị chuông đèn đã được cấp nguồn

## Thời gian test ước tính

- LED Test: ~5 giây
- Button Test: ~15 giây (tùy thuộc vào tốc độ nhấn nút)
- Device Test: ~3 giây
- **Tổng**: ~23 giây (nếu nhấn nút ngay)
