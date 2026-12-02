# RELEASE NOTES

**Software:** G7B Test System  
**Version:** v1.0.3  
**Release Date:** 01/12/2026  
**Release Type:** Feature Update / Bug Fix  
**Released By:** [Hoàng Minh Quyết]

## 1. New Features

- Cho phép chỉnh các tham số test chuông đèn trong `bell-wifi-config.json`, gồm RS485, Wi-Fi, LED, NTC, Button, Relay, WDI và cleanup.
- Bổ sung ngưỡng màu theo từng vùng cho **ROI2 Blue** và **ROI3 Green** trong nhóm `ledColorThresholds`. Cấu hình nguồn đặt Hue **185–245°** cho Blue, **95–160°** cho Green, độ bão hòa tối thiểu **0,40** và độ sáng tối thiểu **0,55** cho cả hai.
- Bổ sung thời gian chờ xác minh sau khi tắt nút và relay trong `testDelays`. Mặc định là **500 ms** sau `Button3Off` và **200 ms** sau `relay_off` cuối.

## 2. Improvements

- Log LED hiển thị ngưỡng đang dùng, kết quả tốt nhất của từng màu, thời điểm ghi nhận và vùng chưa được kiểm tra. Log FAIL ghi rõ màu hoặc giai đoạn chưa đạt.
- Log Button và Relay phân biệt lỗi gửi lệnh với lỗi xác nhận trạng thái thực tế. Log Button giữ lại báo cáo RS485 để tra cứu khi có mẫu lỗi.
- Wi-Fi Verify dùng số lần thử và thời gian chờ từ JSON. Cấu hình nguồn cho phép tối đa **5 lần thử**, cách nhau **2 giây**, và dừng khi xác minh thành công.

## 3. Bug Fixes

- **LED ROI2:** Loại phản sáng trắng hoặc vàng khỏi tiêu chí nhận màu đỏ của ROI2.
- **Hiển thị LED:** Ô LED chỉ lấy trạng thái từ kết quả tổng hợp của RS485 và camera. Dòng PASS chi tiết của RS485 không còn làm ô LED chuyển xanh khi camera FAIL.
- **WDI:** Mỗi lượt đọc `ReadSensorSignal` dùng `wdiSensorTimeoutMs` từ JSON. Cấu hình nguồn là **2.000 ms/lượt**, tối đa **7 lượt**.
- **Button:** Mẫu thiếu tín hiệu của một hoặc nhiều nút sẽ FAIL dù Gateway vẫn phát hiện nút khác đang nhấn. ACK lỗi, timeout và báo cáo trạng thái thiếu hoặc sai định dạng cũng dẫn đến FAIL.
- **Relay:** Khắc phục trường hợp báo PASS dù lệnh tắt cuối gặp lỗi hoặc relay chưa nhả.

## 4. Modified Features

### Button Test

Jig bật và tắt ba nút cùng lúc bằng `Button3On` và `Button3Off`. App đọc báo cáo `button_idle (0x13)` một lần ở mỗi giai đoạn và hiển thị một kết quả chung **Button Test PASS/FAIL**.

| Giai đoạn | Điều kiện đạt |
| --- | --- |
| Trước khi bật | `Status=Pass`, `en=111`, `press=000/000` |
| Sau `Button3On` | G6T ACK OK, `Status=Fail`, `en=111`, `press=111/111` |
| Sau `Button3Off` | G6T ACK OK, `Status=Pass`, `en=111`, `press=000/000` |

Thứ tự bit là **ALARM → FUNC → CONFIG**. Ví dụ, `press=101/101` ở giai đoạn bật cho thấy FUNC chưa được phát hiện. App báo **Button Test FAIL** và ghi giá trị thực tế trong log.

### Relay Test

Relay chỉ PASS khi Input2 đi đủ chuỗi **HIGH → LOW → HIGH**. Sau `relay_off` cuối, app chờ theo cấu hình rồi đọc lại Input2. Nếu bước trước đã FAIL, app vẫn thử tắt relay và giữ nguyên lý do FAIL ban đầu.

## 5. Known Issues

- **Kết quả tổng:** UI vẫn chốt kết quả trước cleanup cuối. Lỗi cleanup có thể được ghi sau khi màn hình đã hiện PASS.
- **LED ROI1:** Dùng thời gian còn lại trong cửa sổ dò LED chung. Nếu ROI2 và ROI3 đạt muộn, ROI1 có ít thời gian lấy ảnh.
- **Button:** Firmware lấy hai mẫu trạng thái. Lỗi chập chờn xảy ra hoàn toàn ngoài hai mẫu có thể bị bỏ lỡ.

## 6. Notes

- Bản firmware chuông đèn dùng với v1.0.3 cần trả trường `Detail` có dạng `en=111 press=000/000` hoặc `en=111 press=111/111` tương ứng với trạng thái thực tế. App sẽ báo FAIL nếu thiếu dữ liệu cần để xác nhận ba nút.
- Sau khi chỉnh file nguồn `HardwareTestApp/config/bell-wifi-config.json`, build hoặc publish lại để chép cấu hình cạnh EXE. App nạp cấu hình khi khởi động. Cấu hình nguồn đặt cửa sổ dò LED **3.000 ms** và khoảng nghỉ giữa các lượt dò **100 ms**.
- Khi triển khai sang máy Windows 64-bit khác, publish **Release / win-x64 / Self-contained** vào thư mục trống. Nén và chuyển toàn bộ thư mục publish, rồi giải nén vào thư mục mới trên máy nhận.
- Build kiểm tra gần nhất có **0 lỗi, 9 cảnh báo**. Đã mô phỏng các ca Button đủ ba nút, thiếu nút, kẹt, hai mẫu không khớp và thiếu báo cáo. Bản sửa Button mới nhất chưa được xác nhận trên jig thật.
