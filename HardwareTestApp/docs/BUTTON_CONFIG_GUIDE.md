# Hướng Dẫn Cấu Hình Thiết Bị Nút Nhấn (Button Device Config Guide)

## Tổng Quan
Tài liệu này mô tả chi tiết các file cấu hình JSON cho thiết bị nút nhấn trong hệ thống FCT-G6T.

---

## 1. button-test-cases.json

### Mô Tả
File định nghĩa các test case cho thiết bị nút nhấn.

### Đường Dẫn
```
HardwareTestApp/config/button-test-cases.json
```

### Cấu Trúc Test Case

```json
{
  "id": "string",           // Mã định danh test case (unique)
  "name": "string",         // Tên test case
  "deviceType": "BUTTON",   // Loại thiết bị
  "steps": [                // Danh sách các bước test
    {
      "order": number,           // Thứ tự thực hiện
      "description": "string",   // Mô tả bước test
      "command": "string",       // Lệnh thực hiện
      "expectedLed": "string",   // LED mong đợi
      "timeout": number,         // Timeout (ms)
      "maxRetry": number         // Số lần retry tối đa
    }
  ]
}
```

### Các Test Case Hiện Có

#### TC_BUTTON_01: LED Test
**Mục đích**: Kiểm tra LED của thiết bị nút nhấn
```json
{
  "id": "TC_BUTTON_01",
  "name": "LED Test",
  "deviceType": "BUTTON",
  "steps": [
    {
      "order": 1,
      "description": "Enable power and detect blinking red, blue, yellow LEDs in ROI",
      "command": "POWER_ON_AND_LED_DETECT",
      "expectedLed": "RED,BLUE,YELLOW,BLINK",
      "timeout": 5000,
      "maxRetry": 1
    }
  ]
}
```

**Chi tiết**:
- **Command**: `POWER_ON_AND_LED_DETECT`
- **Expected LED**: Đỏ, Xanh (Blue), Vàng và trạng thái Blink
- **Timeout**: 5 giây
- **Max Retry**: 1 lần
- **Phương thức service**: `DetectButtonLedColorsAsync()`

#### TC_BUTTON_02: Lora Test
**Mục đích**: Kiểm tra kết nối LoRa
```json
{
  "id": "TC_BUTTON_02",
  "name": "Lora Test",
  "deviceType": "BUTTON",
  "steps": [
    {
      "order": 1,
      "description": "Read LoRa value",
      "command": "READ_LORA",
      "expectedLed": "",
      "timeout": 3000,
      "maxRetry": 1
    }
  ]
}
```

**Chi tiết**:
- **Command**: `READ_LORA`
- **Expected Value**: `"1.0.H(\u0001)"`
- **Timeout**: 3 giây
- **Max Retry**: 1 lần
- **Phương thức service**: `ReadLoraAsync()`

#### TC_BUTTON_03: Button Test
**Mục đích**: Kiểm tra chức năng nút bấm
```json
{
  "id": "TC_BUTTON_03",
  "name": "Button Test",
  "deviceType": "BUTTON",
  "steps": [
    {
      "order": 1,
      "description": "Send activate_the_button, wait 2 seconds, and detect ROI3 red LED blinking 1 time within 5 seconds",
      "command": "ACTIVATE_THE_BUTTON",
      "expectedLed": "ROI3=RED_BLINK_1",
      "timeout": 15000,
      "maxRetry": 1
    }
  ]
}
```

**Chi tiết**:
- **Command**: `ACTIVATE_THE_BUTTON`
- **Expected LED**: ROI3 LED đỏ blink 1 lần
- **Timeout**: 15 giây (bao gồm delay 2s + detect 5s)
- **Max Retry**: 1 lần
- **Phương thức service**: `ActivateTheButtonAsync()` + `DetectButtonRoi3RedAsync()`

---

## 2. appsettings.json

### Mô Tả
File cấu hình chính cho toàn bộ ứng dụng, bao gồm cấu hình cho thiết bị nút nhấn.

### Đường Dẫn
```
HardwareTestApp/config/appsettings.json
```

### Các Section Liên Quan Đến Button Device

#### 2.1. Serial Configuration

```json
{
  "Serial": {
    "G6tBaudRate": 9600,
    "DetectorBaudRate": 9600,
    "QrBaudRate": 9600,
    "ReadTimeoutMs": 100,
    "WriteTimeoutMs": 1000,
    "FrameRetryCount": 1,
    "DetectorRetryCount": 3,
    "FrameAckTimeoutSeconds": 15,
    "DetectorAckTimeoutSeconds": 1.5,
    "BellAckTimeoutSeconds": 8,
    "QrReadTimeoutSeconds": 5
  }
}
```

**Các tham số**:

| Tham số | Giá trị | Mô tả | Sử dụng trong Button |
|---------|---------|-------|---------------------|
| `G6tBaudRate` | 9600 | Tốc độ truyền G6T COM | ✅ Bắt buộc |
| `DetectorBaudRate` | 9600 | Tốc độ truyền Detector COM | ✅ Bắt buộc |
| `QrBaudRate` | 9600 | Tốc độ truyền QR COM | ❌ Không dùng |
| `ReadTimeoutMs` | 100 | Timeout đọc serial (ms) | ✅ Sử dụng |
| `WriteTimeoutMs` | 1000 | Timeout ghi serial (ms) | ✅ Sử dụng |
| `FrameRetryCount` | 1 | Số lần retry frame G6T | ✅ Sử dụng |
| `DetectorRetryCount` | 3 | Số lần retry frame Detector | ✅ Sử dụng |
| `FrameAckTimeoutSeconds` | 15 | Timeout chờ ACK G6T (s) | ✅ Sử dụng |
| `DetectorAckTimeoutSeconds` | 1.5 | Timeout chờ ACK Detector (s) | ✅ Sử dụng |
| `BellAckTimeoutSeconds` | 8 | Timeout chờ ACK Bell (s) | ❌ Không dùng |
| `QrReadTimeoutSeconds` | 5 | Timeout đọc QR (s) | ❌ Không dùng |

#### 2.2. TestTimeouts Configuration

```json
{
  "TestTimeouts": {
    "CommandAckTimeoutSeconds": 3,
    "BellCommandAckTimeoutSeconds": 5,
    "LedDetectTimeoutSeconds": 3,
    "ButtonTestTimeoutSeconds": 10,
    "LedDetectPollDelayMs": 100
  }
}
```

**Các tham số**:

| Tham số | Giá trị | Mô tả | Sử dụng trong Button |
|---------|---------|-------|---------------------|
| `CommandAckTimeoutSeconds` | 3 | Timeout chờ ACK lệnh G6T | ✅ Bắt buộc |
| `BellCommandAckTimeoutSeconds` | 5 | Timeout chờ ACK lệnh Bell | ❌ Không dùng |
| `LedDetectTimeoutSeconds` | 3 | Timeout detect LED trong ROI | ✅ Bắt buộc |
| `ButtonTestTimeoutSeconds` | 10 | Timeout test nút bấm | ✅ Bắt buộc |
| `LedDetectPollDelayMs` | 100 | Độ trễ giữa các lần check LED (ms) | ✅ Bắt buộc |

**Lưu ý**:
- `CommandAckTimeoutSeconds`: Áp dụng cho tất cả lệnh G6T (Power, UART, Calib, Activate Button)
- `LedDetectTimeoutSeconds`: Timeout cho LED Test (ROI1)
- `ButtonTestTimeoutSeconds`: Timeout cho Button Test (ROI3)
- `LedDetectPollDelayMs`: Độ trễ giữa các frame check LED, giá trị thấp = kiểm tra nhanh hơn

#### 2.3. CameraRuntime Configuration

```json
{
  "CameraRuntime": {
    "OpenCvFrameDelayMs": 33,
    "FrameBufferSize": 3,
    "CameraRetryIntervalSeconds": 2
  }
}
```

**Các tham số**:

| Tham số | Giá trị | Mô tả | Sử dụng trong Button |
|---------|---------|-------|---------------------|
| `OpenCvFrameDelayMs` | 33 | Delay giữa các frame camera (ms) | ✅ Bắt buộc |
| `FrameBufferSize` | 3 | Kích thước buffer frame | ✅ Sử dụng |
| `CameraRetryIntervalSeconds` | 2 | Thời gian chờ retry kết nối camera | ✅ Sử dụng |

**Lưu ý**:
- `OpenCvFrameDelayMs = 33`: Tương đương ~30 FPS
- Camera bắt buộc phải hoạt động để detect LED trong Button Test



#### 2.4. RfpAutomation Configuration

```json
{
  "RfpAutomation": {
    "RfpProcessName": "Renesas Flash Programmer",
    "ButtonRpjFilePath": "D:\\NapCodeRenesas\\GS06_MCU_V1\\GS06_MCU_new.rpj",
    "SmokeRpjFilePath": "",
    "HeatRpjFilePath": "",
    "DelayAfterOpenRpj": 5000,
    "TabCountToStartButton": 1,
    "FlashTimeout": "00:01:30",
    "RfpFlashWaitTime": "00:00:35",
    "LedDetectTimeout": "00:00:50",
    "SmokeHeatLedDetectDelay": "00:00:00",
    "RetryAttempts": 2,
    "DelayBetweenKeyPress": 100,
    "DelayAfterFocus": 500,
    "LedDetectPollInterval": 100
  }
}
```

**Các tham số**:

| Tham số | Giá trị | Mô tả | Sử dụng trong Button |
|---------|---------|-------|---------------------|
| `RfpProcessName` | "Renesas Flash Programmer" | Tên tiến trình RFP | ✅ Bắt buộc |
| `ButtonRpjFilePath` | "D:\\NapCode..." | Đường dẫn file RPJ cho Button | ✅ Bắt buộc |
| `SmokeRpjFilePath` | "" | Đường dẫn file RPJ cho Smoke | ❌ Không dùng |
| `HeatRpjFilePath` | "" | Đường dẫn file RPJ cho Heat | ❌ Không dùng |
| `DelayAfterOpenRpj` | 5000 | Delay sau khi mở RPJ (ms) | ✅ Sử dụng |
| `TabCountToStartButton` | 1 | Số lần nhấn Tab để focus Start | ✅ Sử dụng |
| `FlashTimeout` | "00:01:30" | Timeout flash (90s) | ✅ Sử dụng |
| `RfpFlashWaitTime` | "00:00:35" | Thời gian chờ sau flash (35s) | ✅ Sử dụng |
| `LedDetectTimeout` | "00:00:50" | Timeout detect LED (50s) | ✅ Sử dụng |
| `SmokeHeatLedDetectDelay` | "00:00:00" | Delay LED detect (Smoke/Heat) | ❌ Không dùng |
| `RetryAttempts` | 2 | Số lần retry flash | ✅ Sử dụng |
| `DelayBetweenKeyPress` | 100 | Delay giữa các phím (ms) | ✅ Sử dụng |
| `DelayAfterFocus` | 500 | Delay sau focus cửa sổ (ms) | ✅ Sử dụng |
| `LedDetectPollInterval` | 100 | Thời gian giữa các lần check LED (ms) | ✅ Sử dụng |

**Lưu ý**:
- `ButtonRpjFilePath`: Phải trỏ đến file RPJ hợp lệ cho Button device
- `FlashTimeout`: Thời gian tối đa cho quá trình flash
- `RfpFlashWaitTime`: Thời gian chờ sau khi flash xong trước khi detect LED
- `LedDetectTimeout`: Thời gian tối đa để detect LED sau flash

---

## 3. led-color-thresholds.json

### Mô Tả
File cấu hình ngưỡng màu sắc LED để phát hiện các màu LED khác nhau.

### Đường Dẫn
```
HardwareTestApp/config/led-color-thresholds.json
```

### Cấu Trúc

```json
{
  "Red": {
    "HueMin": number,
    "HueMax": number,
    "SaturationMin": number,
    "ValueMin": number
  },
  "Green": {
    "HueMin": number,
    "HueMax": number,
    "SaturationMin": number,
    "ValueMin": number
  },
  "Yellow": {
    "HueMin": number,
    "HueMax": number,
    "SaturationMin": number,
    "ValueMin": number
  },
  "Blue": {
    "HueMin": number,
    "HueMax": number,
    "SaturationMin": number,
    "ValueMin": number
  }
}
```

### Sử Dụng Trong Button Device

**Màu sử dụng**:
- ✅ **Red** (Đỏ): Phát hiện LED đỏ trong ROI1 và ROI3
- ✅ **Green** (Xanh lá): Phát hiện LED xanh trong ROI1  
- ✅ **Yellow** (Vàng): Phát hiện LED vàng trong ROI1
- ✅ **Blue** (Xanh dương): Phát hiện LED xanh dương trong ROI1

**Test case sử dụng**:
- **TC_BUTTON_01 (LED Test)**: Detect Red, Green (xanh lá), Yellow, Blue
- **TC_BUTTON_03 (Button Test)**: Detect Red trong ROI3

**HSV Color Space**:
- **Hue (H)**: Màu sắc (0-179 trong OpenCV)
- **Saturation (S)**: Độ bão hòa (0-255)
- **Value (V)**: Độ sáng (0-255)

**Ví dụ cấu hình**:
```json
{
  "Red": {
    "HueMin": 0,
    "HueMax": 10,
    "SaturationMin": 100,
    "ValueMin": 100
  },
  "Green": {
    "HueMin": 40,
    "HueMax": 80,
    "SaturationMin": 100,
    "ValueMin": 100
  },
  "Yellow": {
    "HueMin": 20,
    "HueMax": 40,
    "SaturationMin": 100,
    "ValueMin": 100
  },
  "Blue": {
    "HueMin": 100,
    "HueMax": 130,
    "SaturationMin": 100,
    "ValueMin": 100
  }
}
```

**Lưu ý khi điều chỉnh**:
- Hue càng thấp = càng gần đỏ (0-10)
- Hue càng cao = càng gần xanh dương (100-130)
- Saturation cao = màu rõ ràng, ít bị pha trộn
- Value cao = sáng hơn

---

## 4. camera.json

### Mô Tả
File cấu hình camera cho ứng dụng.

### Đường Dẫn
```
HardwareTestApp/config/camera.json
```

### Cấu Trúc

```json
{
  "CameraIndex": number,
  "FrameWidth": number,
  "FrameHeight": number,
  "Fps": number
}
```

### Ví Dụ Cấu Hình

```json
{
  "CameraIndex": 0,
  "FrameWidth": 1920,
  "FrameHeight": 1080,
  "Fps": 30
}
```

### Sử Dụng Trong Button Device

| Tham số | Mô tả | Quan trọng |
|---------|-------|-----------|
| `CameraIndex` | Index camera (0 = camera đầu tiên) | ✅ Bắt buộc |
| `FrameWidth` | Độ rộng frame (pixels) | ✅ Bắt buộc |
| `FrameHeight` | Độ cao frame (pixels) | ✅ Bắt buộc |
| `Fps` | Frame per second | ✅ Khuyến nghị 30 |

**Lưu ý**:
- Camera bắt buộc phải hoạt động để detect LED
- Frame resolution ảnh hưởng đến độ chính xác detect ROI
- FPS ảnh hưởng đến tốc độ detect LED blink

---

## 5. roi-settings.json

### Mô Tả
File cấu hình các vùng ROI (Region of Interest) cho thiết bị nút nhấn.

### Đường Dẫn
```
HardwareTestApp/config/roi-settings.json
```

### Cấu Trúc

```json
{
  "Button": {
    "MainRoi": {
      "X": number,
      "Y": number,
      "Width": number,
      "Height": number
    },
    "ButtonRois": [
      {
        "Name": "string",
        "X": number,
        "Y": number,
        "Width": number,
        "Height": number
      }
    ]
  }
}
```

### Ví Dụ Cấu Hình

```json
{
  "Button": {
    "MainRoi": {
      "X": 100,
      "Y": 100,
      "Width": 200,
      "Height": 200
    },
    "ButtonRois": [
      {
        "Name": "ROI1",
        "X": 150,
        "Y": 150,
        "Width": 50,
        "Height": 50
      },
      {
        "Name": "ROI2",
        "X": 250,
        "Y": 150,
        "Width": 50,
        "Height": 50
      },
      {
        "Name": "ROI3",
        "X": 150,
        "Y": 250,
        "Width": 50,
        "Height": 50
      }
    ]
  }
}
```

### Sử Dụng Trong Button Device

#### MainRoi (ROI Chính)
**Mục đích**: Vùng chính để detect LED trong LED Test
**Test case**: TC_BUTTON_01 (LED Test)
**Phát hiện**: Red, Green, Yellow, Blue, Blink

**Tọa độ**:
- **X**: Tọa độ X góc trên-trái (pixels)
- **Y**: Tọa độ Y góc trên-trái (pixels)
- **Width**: Độ rộng ROI (pixels)
- **Height**: Độ cao ROI (pixels)

#### ButtonRois (Danh Sách ROI Nút Bấm)
**Mục đích**: Các vùng phụ để detect LED của từng nút bấm
**Test case**: TC_BUTTON_03 (Button Test)
**Phát hiện**: ROI3 Red Blink

**ROI3 đặc biệt**:
- Sử dụng trong Button Test
- Phát hiện LED đỏ blink 1 lần trong 5 giây
- Nếu không cấu hình ROI3, có thể sử dụng MainRoi thay thế

**Lưu ý**:
- Tọa độ ROI phải nằm trong frame camera
- ROI không nên chồng lấn nhau
- Kích thước ROI nên đủ lớn để bao gồm toàn bộ LED
- Có thể cấu hình nhiều hơn 3 ROI nếu cần

---

## Tóm Tắt Các Test Case và Config Liên Quan

### TC_BUTTON_01: LED Test

**File config liên quan**:
```
✅ button-test-cases.json     → Định nghĩa test case
✅ appsettings.json           → TestTimeouts.LedDetectTimeoutSeconds
✅ led-color-thresholds.json  → Red, Green, Yellow, Blue thresholds
✅ camera.json                → Camera settings
✅ roi-settings.json          → MainRoi configuration
```

**Flow**:
1. Đọc cấu hình MainRoi từ `roi-settings.json`
2. Đọc timeout từ `appsettings.json` → `LedDetectTimeoutSeconds`
3. Đọc ngưỡng màu từ `led-color-thresholds.json`
4. Gửi lệnh Power On qua G6T
5. Detect LED trong MainRoi (Red, Green, Yellow, Blue, Blink)
6. So sánh với `expectedLed` trong `button-test-cases.json`

### TC_BUTTON_02: Lora Test

**File config liên quan**:
```
✅ button-test-cases.json     → Định nghĩa test case
✅ appsettings.json           → Serial.DetectorAckTimeoutSeconds
```

**Flow**:
1. Đọc timeout từ `appsettings.json` → `DetectorAckTimeoutSeconds`
2. Gửi lệnh Read Lora qua Detector COM
3. So sánh payload với expected value: `"1.0.H(\u0001)"`

### TC_BUTTON_03: Button Test

**File config liên quan**:
```
✅ button-test-cases.json     → Định nghĩa test case
✅ appsettings.json           → TestTimeouts.ButtonTestTimeoutSeconds
✅ led-color-thresholds.json  → Red threshold
✅ camera.json                → Camera settings
✅ roi-settings.json          → ButtonRois[ROI3] configuration
```

**Flow**:
1. Đọc cấu hình ROI3 từ `roi-settings.json` → `ButtonRois`
2. Đọc timeout từ `appsettings.json` → `ButtonTestTimeoutSeconds`
3. Đọc ngưỡng màu đỏ từ `led-color-thresholds.json`
4. Gửi lệnh Activate The Button qua G6T
5. Delay 2 giây
6. Detect Red LED blink trong ROI3 (1 lần trong 5 giây)
7. So sánh với `expectedLed` trong `button-test-cases.json`

---

## Best Practices

### 1. Timeout Configuration
```
✅ DO: Đặt timeout phù hợp với thời gian thực tế của thiết bị
✅ DO: Timeout LED Detect >= 3 giây
✅ DO: Timeout Button Test >= 10 giây (bao gồm delay 2s)
❌ DON'T: Đặt timeout quá ngắn gây false negative
❌ DON'T: Đặt timeout quá dài làm chậm test
```

### 2. LED Color Thresholds
```
✅ DO: Test trong điều kiện ánh sáng thực tế
✅ DO: Điều chỉnh ngưỡng dựa trên kết quả thực tế
✅ DO: Sử dụng SaturationMin và ValueMin để lọc nhiễu
❌ DON'T: Copy ngưỡng từ thiết bị khác
❌ DON'T: Đặt ngưỡng quá thấp (dễ false positive)
```

### 3. ROI Configuration
```
✅ DO: Đặt ROI đủ lớn để bao gồm toàn bộ LED
✅ DO: Tránh chồng lấn giữa các ROI
✅ DO: Test ROI trước khi chạy test chính
❌ DON'T: Đặt ROI ngoài frame camera
❌ DON'T: Đặt ROI quá nhỏ (miss LED)
```

### 4. RFP Automation
```
✅ DO: Kiểm tra đường dẫn RPJ file tồn tại
✅ DO: Đặt FlashTimeout đủ lớn cho quá trình flash
✅ DO: Test TabCountToStartButton với RFP thực tế
❌ DON'T: Hardcode đường dẫn tuyệt đối
❌ DON'T: Quên cấu hình RetryAttempts
```

---

## Troubleshooting

### 1. LED Test FAIL
**Nguyên nhân**:
- Ngưỡng màu không phù hợp
- ROI không đúng vị trí
- Camera không hoạt động

**Giải pháp**:
```
1. Kiểm tra camera.json → CameraIndex đúng
2. Điều chỉnh led-color-thresholds.json
3. Kiểm tra roi-settings.json → MainRoi
4. Tăng LedDetectTimeoutSeconds nếu cần
```

### 2. Button Test FAIL
**Nguyên nhân**:
- ROI3 không đúng vị trí
- Timeout quá ngắn
- Thiết bị không phản hồi Activate Button

**Giải pháp**:
```
1. Kiểm tra roi-settings.json → ButtonRois[ROI3]
2. Tăng ButtonTestTimeoutSeconds
3. Kiểm tra G6T COM connection
4. Xem log để xác định bước nào fail
```

### 3. Lora Test FAIL
**Nguyên nhân**:
- Detector COM không kết nối
- Timeout quá ngắn
- Payload không đúng format

**Giải pháp**:
```
1. Kiểm tra Detector COM port
2. Tăng DetectorAckTimeoutSeconds
3. Kiểm tra detector firmware version
4. Xem log RX frame để debug
```

---

## Change Log

### Version 1.0 (Current)
- Initial configuration for Button device
- Support 3 test cases: LED Test, Lora Test, Button Test
- RFP automation configuration
- ROI configuration for main and button ROIs

---

## Tham Khảo

- [BUTTON_DEVICE_WORKFLOW.md](BUTTON_DEVICE_WORKFLOW.md): Luồng hoạt động chi tiết
- [G6T_COM_FRAMES.md](G6T_COM_FRAMES.md): Định dạng frame G6T
- ButtonDeviceTestService.cs: Implementation code

---

## Liên Hệ

Nếu có vấn đề với cấu hình, vui lòng tham khảo:
1. Log files trong thư mục `logs/`
2. Tài liệu workflow
3. Source code trong `src/Application/Services/ButtonDeviceTestService.cs`
