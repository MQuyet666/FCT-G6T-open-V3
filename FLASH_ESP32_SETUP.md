# Hướng Dẫn Cài Đặt Flash ESP32

## ⚠️ VẤN ĐỀ

Nếu bạn thấy lỗi này sau khi flash lần 2:
```
[FLASH][FAIL] Response didnt match
WARN: esptool not found, falling back to ESPToolSharp (no auto-reset).
```

**Nguyên nhân:** App đang dùng ESPToolSharp (không có auto-reset) thay vì esptool.py

---

## ✅ GIẢI PHÁP: Cài đặt esptool.py

### **Cách 1: Dùng script tự động (KHUYẾN NGHỊ)**

1. Chạy file `install_esptool.bat` trong thư mục gốc
2. Đợi cài đặt hoàn tất
3. Khởi động lại app
4. Flash lại → OK!

### **Cách 2: Cài đặt thủ công**

#### **Bước 1: Cài đặt Python**
- Tải Python từ: https://www.python.org/downloads/
- **QUAN TRỌNG:** Tick vào **"Add Python to PATH"** khi cài
- Khởi động lại máy tính

#### **Bước 2: Cài esptool**
Mở Command Prompt (cmd) và chạy:
```batch
pip install esptool
```

Hoặc nếu lỗi, thử:
```batch
py -m pip install esptool
```

#### **Bước 3: Kiểm tra**
```batch
esptool.py version
```

Nếu thấy version number → Thành công!

#### **Bước 4: Khởi động lại app**
- Đóng app FCT
- Mở lại
- Flash → OK!

---

## 🔧 KIỂM TRA ESPTOOL ĐÃ CÀI CHƯA

Mở cmd và chạy:
```batch
esptool.py version
```

**Nếu OK:**
```
esptool.py v4.x.x
```

**Nếu chưa cài:**
```
'esptool.py' is not recognized as an internal or external command
```

---

## 🎯 LỢI ÍCH KHI DÙNG ESPTOOL.PY

| Feature | ESPToolSharp | esptool.py |
|---------|--------------|------------|
| Flash lần 1 | ✅ OK | ✅ OK |
| Flash lần 2+ | ❌ FAIL | ✅ OK |
| Auto-reset | ❌ Không có | ✅ Có |
| Tốc độ | Nhanh | Nhanh |
| Ổn định | ⚠️ Trung bình | ✅ Tốt |

**Kết luận:** Nên dùng esptool.py để flash ổn định, không cần reset thủ công.

---

## 🐛 GỠ LỖI

### **Lỗi 1: Python không được nhận diện**
```
'python' is not recognized as an internal or external command
```

**Giải pháp:**
1. Cài lại Python với tùy chọn "Add to PATH"
2. Hoặc thêm Python vào PATH thủ công:
   - Tìm đường dẫn Python (thường: `C:\Users\<YourName>\AppData\Local\Programs\Python\Python3xx\`)
   - Thêm vào System Environment Variables → PATH

### **Lỗi 2: pip không hoạt động**
```
'pip' is not recognized...
```

**Giải pháp:**
```batch
python -m ensurepip --upgrade
python -m pip install esptool
```

### **Lỗi 3: esptool.py không tìm thấy sau khi cài**

**Giải pháp:**
1. Khởi động lại cmd (hoặc máy tính)
2. Kiểm tra PATH có chứa Python Scripts:
   ```batch
   echo %PATH%
   ```
   Phải có: `...\Python\Python3xx\Scripts\`

---

## 📞 HỖ TRỢ

Nếu vẫn gặp vấn đề, liên hệ team support với thông tin:
1. OS: Windows version
2. Python version: `python --version`
3. Pip version: `pip --version`
4. Error message chi tiết

---

**Cập nhật:** 2026-06-14
