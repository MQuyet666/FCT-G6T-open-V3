# Bộ lọc phản chiếu LED nút nhấn

Chỉnh `Devices.button.ButtonLedTest.BlueReflectionFilter` (ROI1 xanh dương) và
`RedReflectionFilter` (ROI3 đỏ) trong `config/led-color-thresholds.json` cạnh ứng dụng.
Khởi động lại ứng dụng sau khi chỉnh config vì bộ đọc config có cache.

| Tham số | Giá trị ban đầu | Ý nghĩa |
| --- | --- | --- |
| Enabled | true | Bật bộ lọc cho riêng màu này. false trở lại cách chấm màu trước đây. |
| MinClusterPixels | 20 | Số pixel tối thiểu của cụm đúng màu liền nhau lớn nhất trong vành sát lõi (8 hướng). |
| MinClusterRingAreaRatio | 0.25 | Tỷ lệ diện tích cụm đúng màu tối thiểu trên diện tích vành chấm màu thực tế sau khi cắt theo ROI. Chỉnh riêng trong BlueReflectionFilter và RedReflectionFilter. |
| MinClusterAreaRatio | 0.04 | Tương thích config cũ: chỉ dùng khi thiếu MinClusterRingAreaRatio, cũng tính trên vành màu. |
| CoreMinChannel | Blue: 180; Red: 200 | Mức sáng tối thiểu của pixel lõi, đo bằng max(R,G,B), thang 0–255. |
| MinCorePixels | 5 | Số pixel tối thiểu của cụm lõi liền nhau lớn nhất. Lõi có thể trắng hoặc có màu. |
| CorePeakDrop | 20 | Lõi phải có độ chói không thấp hơn đỉnh sáng quá mức này, đồng thời đạt CoreMinChannel. |
| ColorRingWidthPixels | 3 | Độ rộng vành chấm màu bên ngoài hình chữ nhật bao lõi. Lõi không tham gia chấm màu vành. |
| MinColorRingPixels | 5 | Số pixel đúng màu tối thiểu trong vành sát lõi. |
| MinColorRingRatio | 0.6 | Tỷ lệ màu đúng trên tổng pixel phân loại xanh/vàng/đỏ/cam trong vành. Pixel trắng/không rõ màu không tính vào mẫu số. |
| MinSurroundPixels | 10 | Số pixel tối thiểu của vành đo nền. Thiếu vùng đo sẽ FAIL riêng. |
| SurroundMarginPixels | 3 | Độ rộng vành đo nền bên ngoài vành chấm màu quanh lõi, giới hạn trong ROI. |
| MinCoreContrast | 25 | Độ sáng trung bình lõi trừ độ sáng trung bình vành nền phải đạt mức này. |

Độ chói dùng công thức (77R + 150G + 29B + 128) / 256, lấy phần nguyên.
CoreMinChannel vẫn kiểm tra max(R,G,B); CorePeakDrop và MinCoreContrast dùng độ chói.
Nhờ đó quầng xanh có B=255 không bị coi sáng bằng lõi trắng chỉ vì cùng giá trị kênh lớn nhất.
Chỉ pixel vượt ngưỡng sáng so với ảnh nền mới được chọn làm lõi.

ROI cần chứa LED và một phần nền xung quanh để đo tương phản. Không có vành nền
thì bộ lọc từ chối, tránh chấp nhận vùng màu sáng đều phủ kín ROI.
Các ngưỡng này là điểm khởi đầu, cần hiệu chỉnh bằng ảnh LED thật và phản chiếu trên jig.

Ngưỡng cụm được tính bằng max(MinClusterPixels, ceil(ColorRingPixels × MinClusterRingAreaRatio)).
Ví dụ vành 72 pixel, tỷ lệ 0.25, MinClusterPixels=20 thì cần cụm 20 pixel;
cụm 47 pixel đạt điều kiện diện tích. Nếu MinClusterPixels được đặt lớn hơn vành,
điều kiện vẫn FAIL, không tự hạ ngưỡng. MinColorRatio ở ButtonLedTest vẫn áp dụng
cho ROI1/ROI3, và cho ROI2 khi tắt chế độ YellowCoreDetection.

Pha sáng vẫn phải đạt màu chiếm ưu thế và số pixel màu tối thiểu trước khi qua bộ lọc.
Chỉ ROI1 có màu chiếm ưu thế Blue mới qua BlueReflectionFilter; chỉ ROI3 có màu
chiếm ưu thế Red mới qua RedReflectionFilter. ROI2 có chế độ YellowCoreDetection
riêng như mô tả bên dưới; không dùng bộ lọc xanh hoặc đỏ.
Log ROI1/ROI3 có thêm `Cluster=số đo/tối thiểu`, `Core=số đo/tối thiểu`,
`ColorRingPixels`, `ColorRingMatches`, `ColorRingRatio`, `SurroundPixels`, `CoreMean`, `SurroundMean`, `Contrast=số đo/tối thiểu`, `Reflection=PASS/FAIL` và `Reason`. Bộ lọc không đạt thì ROI là Other.
Các lý do gồm InsufficientCore, InsufficientSurround, InsufficientColorCluster, WrongCoreRingColor và LowCoreContrast. Thiếu vành nền không còn được báo chung là tương phản thấp.
Nếu cấu hình bộ lọc bật nhưng giá trị không hợp lệ, ROI không được chấp nhận và log
`Reason=InvalidReflectionConfig`.

Khung camera và LED Test dùng cùng cách chấm màu. Pha tắt vẫn chỉ
đo sáng theo OffBrightnessDelta=30 và MaxOffBrightPixels=60. Sau khi cấp nguồn, mỗi LED
cần được nhận đúng màu tại ROI tương ứng ít nhất một lần. `ON_SEEN` là số ROI đã ghi nhận.
Sau khi đủ 3 ROI, cả ba LED phải cùng tắt trong 3 frame liên tiếp trong timeout 3 giây.

Kiểm tra trên jig: LED thật đúng ROI phải đạt; kéo ROI ra vùng phản chiếu xanh/đỏ phải
không đạt; kiểm tra vàng, LED sai màu và LED kẹt sáng. Bộ lọc ảnh không bảo đảm phân biệt
phản chiếu có hình dạng và độ sáng giống hệt LED thật; trường hợp đó cần xử lý ánh sáng/che chắn jig.

## ROI2: cụm vàng sát lõi

Chỉnh `Devices.button.ButtonLedTest.YellowCoreDetection` trong config cạnh ứng dụng.
Các ngưỡng dưới đây là điểm khởi đầu cần kiểm chứng bằng mẫu vàng thật và đỏ lắp nhầm.

| Tham số | Giá trị ban đầu | Ý nghĩa |
| --- | --- | --- |
| Enabled | true | Bật cách chấm riêng cho ROI2. Thiếu mục này hoặc đặt false dùng lại cách chấm toàn ROI trước đây. |
| CoreMinChannel | 180 | Pixel lõi phải có max(R,G,B) đạt mức này và sáng hơn ảnh nền theo ngưỡng pha ON. |
| CorePeakDrop | 20 | Độ chói của pixel lõi được thấp hơn đỉnh sáng tối đa mức này. |
| MinCorePixels | 5 | Số pixel tối thiểu của cụm lõi liền nhau (8 hướng). Lõi có thể trắng hoặc có màu. |
| ColorRingWidthPixels | 4 | Độ rộng vành chấm vàng bên ngoài hình chữ nhật bao lõi, giới hạn trong ROI. |
| MinClusterPixels | 10 | Số pixel tối thiểu của cụm vàng liền nhau lớn nhất trong vành. |
| MinClusterRingAreaRatio | 0.1 | Tỷ lệ cụm vàng tối thiểu trên diện tích vành thực tế. Lấy max(MinClusterPixels, ceil(diện tích vành × tỷ lệ)). |
| MinYellowRingPixels | 10 | Tổng số pixel vàng tối thiểu trong vành. |
| MinYellowRingRatio | 0.6 | Tỷ lệ vàng trên tổng pixel xanh/vàng/đỏ/cam được phân loại trong vành. Phải lớn hơn 0.5 và không vượt 1. |

ROI2 tìm lõi trong các pixel đang sáng, rồi chấm vàng ở vành sát lõi. Không yêu cầu
vàng vượt tổng đỏ trên toàn ROI hoặc đạt MinColorRatio trên toàn ROI. Lõi trắng bị
loại khỏi vành màu; pixel chồng ngưỡng vẫn bị loại như trước và cam vẫn được ưu tiên.
Đỏ/cam trong vành làm giảm tỷ lệ vàng. Vàng rải rác hoặc nằm ngoài vành không được cộng
vào cụm đạt chuẩn. Không tìm được cụm vàng sát lõi thì ROI2 là Other/Off; không quay
lại chấp nhận theo màu vàng chiếm ưu thế trên toàn ROI. Quy tắc RGB của Yellow giữ nguyên.

Log có `YellowCore=PASS/FAIL`, `Core`, `Cluster`, `ColorRingPixels`, `ColorRingMatches`,
`ColorRingRatio` và `Reason`. `GlobalMinInfo` là mức toàn ROI để tham khảo, không là
điều kiện của chế độ mới. Trong JSON, MinColorPixels vẫn là mức toàn ROI để tham khảo;
trường Reflection chứa chuỗi chẩn đoán YellowCore cho ROI2 (giữ tên trường cũ).
ROI2 không áp dụng ngưỡng tương phản/vành nền của bộ lọc xanh/đỏ;
`RequireSurroundContrast=False` ghi rõ điều đó. Thiếu lõi/cụm vàng hoặc config sai đều FAIL.

Kiểm tra thực tế cần bao gồm: vàng quanh lõi dù đỏ ngoài vành chiếm ưu thế trên toàn ROI, đỏ lắp nhầm,
cam lắp nhầm, chỉ có lõi trắng, vàng phản chiếu xa lõi, vàng rải rác và LED vàng kẹt sáng.
Nếu ảnh LED đỏ thực tế cũng tạo ra cụm pixel bị phân loại vàng sát lõi, cần hiệu chỉnh
quy tắc màu bằng mẫu đối chứng; kiểm tra mô phỏng không bảo đảm bắt được mọi mẫu phần cứng.

## Ảnh và thống kê cả ba ROI khi FAIL

Giữ `SaveRoi2DebugImages=true` trong config để bật lưu cho **cả ba ROI**; tên cờ cũ
được giữ để các config đang dùng tiếp tục hoạt động. Khi tắt cờ này, không lưu ảnh chẩn đoán.
Thư mục vẫn là `logs/button-led-roi2/<thời gian-GUID>` cạnh ứng dụng và được ghi trong log.

Mỗi ROI có `roiN-off-original.png`, `roiN-brightest-original.png` (ảnh toàn khung),
`roiN-off-crop.png`, `roiN-brightest-crop.png` (ảnh cắt đúng ROI), và `roiN-diagnostics.json`.
`N` là 1, 2, 3. File tổng hợp là `all-rois-diagnostics.json`.

Báo cáo gồm tọa độ ROI, màu yêu cầu, config, thời điểm chụp, số pixel từng màu,
pixel sáng, mức pixel tối thiểu, RGB trung bình/cực đại và kết quả lọc phản chiếu.
`BrightThreshold`, `UsesOffBaseline`, `DetectsColor` mô tả cách đo cho từng ảnh;
không so trực tiếp BrightPixels của ảnh nền đo tuyệt đối với ảnh đang bật đo chênh nền.

Ảnh sáng nhất được chọn riêng theo tổng max(R,G,B) của từng ROI trong pha ON;
ba ảnh sáng nhất có thể khác thời điểm. Ảnh nền trước Power ON được giữ khi có baseline.
Nếu không dùng baseline, ảnh OFF lấy từ frame được nhận tắt; không có frame phù hợp
thì mục Off/Brightest tương ứng là null. Lưu chẩn đoán không làm thay đổi kết quả test.

Kiểm tra mô phỏng trên Windows:

```powershell
dotnet run --project tests/ButtonLedReflectionVerification -- HardwareTestApp/config/led-color-thresholds.json
```
