# Ôn tập: bước 8 luật chọn, bước 9 đánh giá test, bước 10 mô hình cuối, và các file chạy

Ghi lại buổi trao đổi ngày 19/12/2026, tiếp nối `on-tap-buoc-6-7.md`. Buổi này đi hết **bước 8 đến bước 10**, làm rõ vai trò của **4 mốc thời gian**, soạn tài liệu ôn bảo vệ `tong-hop-on-tap-bao-ve.docx`, và kiểm tra các file `.sh` / `.bat`.

Đường dẫn code tính từ `src/PhanKhuc/`. Số liệu lấy từ `data/artifacts/` (`validation_grid.csv`, `evaluation.json`, `model.json`, `analysis.json`).

---

## Ôn lại các chỉ số theo cách đơn giản

| Nhóm | Chỉ số | Hỏi gì | Vai trò |
|---|---|---|---|
| A. Hình học | Silhouette | **Từng khách**: gần nhóm mình hơn hay gần nhóm bên cạnh hơn? (cao là tốt, tối đa 1) | Tham khảo |
| | Davies–Bouldin | **Từng cặp nhóm**: cặp nào dễ lẫn nhất? (thấp là tốt) | Tham khảo |
| | Calinski–Harabasz | **Cả sân**: các nhóm cách xa nhau so với độ chật bên trong? (cao là tốt) | Tham khảo |
| B. Bắt buộc | Nhóm nhỏ nhất ≥ 3% | Có nhóm nào quá bé không? | Loại |
| | ARI bootstrap ≥ 0,80 | Bốc lại dữ liệu rồi chia lại, kết quả có giống không? | Loại |
| C. Dự báo | **R²** | Đoán mức chi tiêu sát tới đâu so với đoán trung bình? | **Chọn** |
| | AUC | Có xếp khách sẽ quay lại cao hơn khách không quay lại không? | Báo cáo |
| | Capture 10% | 10% khách được chấm cao nhất nắm bao nhiêu % doanh thu tương lai? | Báo cáo |

- Cả 3 chỉ số hình học đều **thích ít nhóm** (k3, k4). Chúng được tính, ghi vào `validation_grid.csv` và hiện trên web, nhưng **không tham gia luật chọn**.
- Dự báo theo nhóm: mỗi nhóm có **một con số chung** học ở mốc trước. Ví dụ dễ nhớ: "xếp học sinh vào bàn, rồi xem điểm để ghi lên mỗi bàn".

**Vì sao chọn k7 dù k4 có Silhouette và DB tốt hơn:** mục tiêu là dự báo hành vi (R² 0,318 so với 0,286, Capture 10% là 60% so với 42%); chỉ số hình học vốn thiên vị ít nhóm trên dữ liệu liền khối; k7 vẫn đạt đủ điều kiện ổn định. Nên nói "mục tiêu **em đặt ra**", trừ khi đề bài ghi rõ.

---

## Bước 8: Luật chọn (`Pipeline/Trainer.cs:78`, `Select`)

```
108 cấu hình
  │ Tầng 1: nhóm nhỏ nhất ≥ 3% VÀ ARI ≥ 0,80   (Trainer.cs:69)
38 cấu hình đạt
  │ Tầng 2: R² validation cao nhất              (Trainer.cs:82)
  │ Tầng 3: kém đỉnh ≤ 0,005 → k nhỏ nhất, rồi ổn định hơn (Trainer.cs:83)
kmeans-rfm-logz-k7
```

- Tầng 1: trượt ARI 66, trượt nhóm nhỏ nhất 25, trượt cả hai 21, còn 38.
- Top R² của cả 108: k8 0,3197 (ARI 0,717, loại) → **k7 0,3175 (chọn)** → ward-rfm-rank-k8 0,3160 (loại) → kmeans-rfm-rank-k8 (loại) → k6 0,3111.
- k6 kém k7 **0,0064**, vượt dung sai 0,005, nên luật "ít nhóm hơn" **không được dùng** trong lần chạy này.

### Các ngưỡng lấy từ đâu

Cả ba do người làm đặt trong `Config.cs:18-20`, **không có tài liệu ghi lý do**. Lý do suy ra được:

| Ngưỡng | Lý do | Ghi chú |
|---|---|---|
| 3% (khoảng 130 khách) | Nhóm quá bé thì không đáng làm chiến dịch, trung bình nhóm không đáng tin; bằng khoảng 1/4 mức chia đều khi k = 8 | Có khoảng trống tự nhiên 2,8% → 3,3%, nên không nhạy |
| 0,80 | Mức hay dùng để coi hai cách chia là "rất giống nhau" | Quanh 0,80 có nhiều cấu hình sát ngưỡng (0,79; 0,80…). Không ảnh hưởng k7 (0,925) |
| 0,005 | Chênh nhỏ hơn mức nhiễu thì coi là hoà, chọn đơn giản hơn (dao cạo Occam) | Bằng chứng: bootstrap test cho chênh 0,004 giữa K-means và ô RFM 27 nhóm chưa có ý nghĩa. Nếu dung sai là 0,007 thì sẽ chọn k6 |

---

## Hiểu cho đúng: 4 mốc và 3 giai đoạn

Mỗi mốc là **một ngày đứng lại nhìn**: phần **A** nhìn lùi 365 ngày (đặc trưng), phần **B** nhìn tới 3 tháng (đích). Mỗi mốc là một **khung trượt 1 năm**, không lấy hết từ 2009. Phần B của mốc trước nằm trong phần A của mốc sau.

| Mốc | Phần A | Phần B |
|---|---|---|
| fit 10/03/2011 | 10/03/2010 → 10/03/2011 | 10/03 → 10/06/2011 |
| validation 10/06/2011 | 10/06/2010 → 10/06/2011 | 10/06 → 10/09/2011 |
| test 10/09/2011 | 10/09/2010 → 10/09/2011 | 10/09 → 10/12/2011 |
| deploy 10/12/2011 | 10/12/2010 → 10/12/2011 | chưa có |

**Học ở một mốc = 2 việc:** (1) chia nhóm theo A, không nhìn tương lai; (2) ghi con số cho nhóm theo B (tỉ lệ mua lại, chi trung bình). **Chấm ở mốc sau:** xếp khách vào nhóm theo A, đoán bằng con số của nhóm, so với B.

| Mốc | Giai đoạn 1: CHỌN (bước 7–8) | Giai đoạn 2: THI (bước 9) | Giai đoạn 3: DÙNG (bước 10) |
|---|---|---|---|
| fit | học | — | — |
| validation | chấm | học | — |
| test | — | chấm | ghi con số cho nhóm |
| deploy | — | — | chia nhóm |

Mốc validation **đổi vai**, và điều này hợp lệ vì ở giai đoạn 2 việc chọn đã xong.

---

## Bước 9: Đánh giá trên test (`Trainer.cs:233-238`)

- **Giữ nguyên công thức, học lại tham số:** chỉ chạy `kmeans-rfm-logz-k7`, học lại từ đầu ở **validation**, rồi chấm ở **test** (`Compare(s["validation"], s["test"])`).
- **6 đối thủ cũng học ở validation, chấm ở test** để so công bằng. Chỉ **GMM rfm-rank k7** là từ grid 108 cấu hình (cấu hình tốt nhất của GMM; Ward không có đại diện vì 0/36 đạt). Năm đối thủ còn lại nằm ngoài grid (`Eval/Baselines.cs`), do người làm chọn thêm, đủ 3 loại mốc:
  - **Đáy:** ngẫu nhiên 7 nhóm (trung bình 20 lần).
  - **Cách làm sẵn có:** chỉ số hoá đơn 5 mức (1 / 2 / 3–4 / 5–9 / ≥ 10), luật RFM 6 nhóm (chấm R, F, M mỗi biến 1–3 điểm theo phân vị 1/3, gom thành Chủ lực, Trung thành, Mới mua, Đang rời, Ngủ đông, Còn lại), ô RFM 27 nhóm.
  - **Trần:** hồi quy 8 biến có giám sát.
- **Hồi quy không xem tương lai của test.** "Có giám sát" nghĩa là được xem đích **của mốc học** trong lúc học. K-means chia nhóm **không nhìn đích**, chia xong mới xem đích để ghi con số cho nhóm. Ví dụ dễ nhớ: hồi quy học có đáp án đề ôn, K-means tự học không đáp án, cả hai đều không xem đề thi thật.

| Test | Ngẫu nhiên | RFM 6 | Hoá đơn | GMM | RFM 27 ô | **K-means** | Hồi quy |
|---|---|---|---|---|---|---|---|
| R² | −0,090 | 0,155 | 0,159 | 0,160 | 0,177 | **0,181** | 0,199 |
| AUC | 0,500 | 0,737 | 0,742 | 0,745 | 0,757 | 0,751 | 0,765 |
| Capture 10% | 10% | 36% | 53% | 45% | 36% | **54%** | 54% |

**Bootstrap 1.000 lần:** K-means hơn RFM 6 nhóm có ý nghĩa ở cả R², AUC, Capture 20%; hơn chỉ số hoá đơn ở R² và Capture 20%; **ngang** ô RFM 27 nhóm ở cả 3 chỉ số.

**Thứ tự nhóm giữ nguyên** từ validation sang test (nhóm 1 mua lại 94% → 96%, nhóm 7 10% → 23%); mọi nhóm đều tăng vì mùa lễ.

### Vì sao 0,318 "hơi lạc quan" và vì sao R² giảm xuống 0,181

- 0,318 là R² validation của cấu hình **đứng đầu trong 108 lần thử**, nên có thêm phần may (lời nguyền người thắng cuộc).
- **Đính chính so với ghi chú 14/12:** phần lạc quan do chọn là **nhỏ**. Hồi quy không qua bước chọn mà cũng giảm tương tự (0,341 → 0,199); tỉ lệ K-means so với trần chỉ tụt từ 93% xuống 91%. **Mùa lễ là nguyên nhân chính.** Bằng chứng thêm (`analysis.json`, `levelShift`): ở test, trung bình log chi tiêu thật là 3,20 còn dự báo 2,22; nếu chỉnh lại mức chung này thì R² K-means lên 0,271.

---

## Bước 10: Mô hình cuối cho web (`Trainer.Deploy`, `Trainer.WriteBook`)

**Nhóm theo deploy, số theo test.**

| Việc | Dữ liệu |
|---|---|
| Học mô hình (tham số biến đổi, 7 tâm) | deploy |
| Xếp 4.261 khách hiện tại vào nhóm (lưu `customers.csv`) | phần A của deploy |
| Tên nhóm, % khách, % doanh thu, 5 sản phẩm đặc trưng | deploy |
| Con số dự báo (mua lại, chi trung bình 3 tháng) | test: phần A để xếp khách tháng 9 vào 7 nhóm **của mô hình deploy**, phần B (10/09 → 10/12) để tính trung bình |

- Ở test **không chạy K-means lại**, chỉ dùng 7 tâm có sẵn, nên nhóm 1 ở test là cùng một nhóm với nhóm 1 ở deploy.
- Phải dùng phần A của test, không dùng nhóm ở deploy, vì R, F, M ở deploy **đã chứa** khoản chi 10/09 → 10/12. Dùng nó sẽ thành lập luận vòng tròn.
- Việc xếp khách tháng 9 vào nhóm chỉ là **bước tính tạm**, không lưu, không ảnh hưởng nhóm ở deploy. Ví dụ: An ở test thuộc nhóm 2, ở deploy thuộc nhóm 1 → trên web An ở **nhóm 1** và nhận con số trung bình của nhóm 1. Con số là trung bình nhóm, không phải lời hứa cho riêng An. Mô hình không nhớ lịch sử nhóm của từng khách.
- **Đặt tên tự động** (`Model.cs:136`): mức chi theo phân vị trung vị monetary (≥ 90% "rất lớn", ≥ 65% "lớn", ≥ 35% "vừa", còn lại "ít"); nhịp mua theo R (≤ 14 "vừa mua", ≤ 75 "mua gần đây", ≤ 150 "thưa dần", còn lại "lâu chưa quay lại"); F khoảng 1 thì "mới mua một lần" hoặc "một lần rồi thôi"; tỉ lệ trả ≥ 3% thì thêm ", hay trả hàng".

| # | Tên | Khách | % khách | % doanh thu | Mua lại* | Chi TB* |
|---|---|---|---|---|---|---|
| 1 | Chi rất lớn, vừa mua | 289 | 7% | **49%** | 97% | 4.854 £ |
| 2 | Chi lớn, mua gần đây | 617 | 15% | 21% | 80% | 779 £ |
| 3 | Chi lớn, vừa mua | 377 | 9% | 10% | 75% | 621 £ |
| 4 | Chi vừa, thưa dần | 836 | 20% | 10% | 48% | 312 £ |
| 5 | Chi vừa, mua gần đây | 583 | 14% | 5% | 57% | 539 £ |
| 6 | Chi ít, mới mua một lần | 689 | 16% | 2% | 43% | 183 £ |
| 7 | Chi ít, một lần rồi thôi | 870 | 20% | 3% | 25% | 108 £ |

\* Mượn từ mốc test, rơi vào **mùa lễ** nên cao hơn bình thường; thứ tự đúng, con số tuyệt đối lạc quan. Mô hình cuối có ARI 0,805, sát ngưỡng 0,80.

- Web: xếp khách vào tâm gần nhất; "độ chắc" = 1 − khoảng cách tâm gần nhất / khoảng cách tâm gần nhì; "lý do" = thay từng đặc trưng bằng giá trị trung bình rồi xem khách bị kéo về nhóm khác bao nhiêu.

---

## Hai câu hỏi đang mở: đã trả lời

Số liệu từ `analysis.json` (học ở validation, chấm ở test):

- **Vì sao R, F, M:** là bộ phổ biến nhất trong marketing, và đã được **thử chứ không mặc định**: RFM thắng bộ 8 biến và PCA (11/18 đạt, R² val 0,318 so với tốt nhất 0,264). Bỏ từng biến: bỏ R thì R² 0,182 nhưng ARI rơi còn 0,38; bỏ F thì R² 0,162; bỏ M thì R² 0,156. Biến nào cũng cần.
- **Vì sao log:** monetary có độ lệch 21,3, frequency 11,6. So 4 cách trên test: chỉ z-score thì R² 0,110 và có nhóm chỉ 0,05% (khoảng 2 khách), Silhouette 0,47 cao giả; rank 0,173; log không cắt 0,183 (nhóm nhỏ nhất 4,5%); **log + cắt 1%/99% 0,181 (nhóm nhỏ nhất 5,5%)**. Cắt không tăng R² nhưng làm nhóm cân đối hơn.
- Thêm: 20 seed khác nhau cho ARI ≥ 0,986, R² 0,180–0,181 (không phụ thuộc may); cửa sổ 90/180/270/365/450 ngày cho R² 0,083 / 0,157 / 0,085 / 0,181 / 0,190.

---

## Tài liệu ôn bảo vệ: `docs/tong-hop-on-tap-bao-ve.docx`

Soạn theo câu hỏi bảo vệ trên bảng (20 phút chuẩn bị): 1a quy trình xây dựng ứng dụng KPDL/máy học; 1b nghiệp vụ, thu thập, tiền xử lý, chuyển đổi dữ liệu; 2 nhóm bài toán, thuật toán, lý do, phương pháp đánh giá; 3 đề xuất giải pháp cho bài toán cùng loại và phương pháp làm việc nhóm; 4 demo.

- Phần 1: dàn ý và đoạn nói mẫu cho câu 1a, 1b, 2, 3. **Bỏ** "phương pháp làm việc nhóm" và câu demo theo yêu cầu.
- Phần 2: 10 bước; Phần 3: khoảng 30 câu hỏi dễ gặp và các điểm yếu nên thừa nhận; Phụ lục: số liệu, thuật ngữ, khác giáo trình.
- Mã nguồn tạo file (docx-js) nằm ở thư mục scratchpad của phiên, **không** lưu trong repo.

---

## Các file chạy: `.sh` và `.bat`

| File | Làm gì | Nền tảng |
|---|---|---|
| `build.sh` | Build từ mã nguồn (cần .NET SDK 10) | Linux/macOS |
| `test.sh` | Build, chạy test, đo lại độ phủ, **ghi đè** `test_log.txt` và `coverage.xml` | Linux/macOS |
| `1_CHAY_WEB.bat` | `app\PhanKhuc.exe serve`, cổng 5000 (bận thì 5050), mở trình duyệt qua `_MO_TRINH_DUYET.ps1` | Windows |
| `2_CHAY_KIEM_THU.bat` | Chạy `app\PhanKhuc.Tests.exe`; **chỉ in lại** độ phủ đã đo trong `coverage.xml` | Windows |
| `3_HUAN_LUYEN_LAI.bat` | Chọn `quick` hoặc `all`, ghi đè `data/artifacts` | Windows |

- Chỉ `2_CHAY_KIEM_THU.bat` và `test.sh` gần trùng chức năng.
- Các `.bat` dành cho thư mục nộp có `app/` (bản build `.exe`) và `source/`. **`app/` và `_MO_TRINH_DUYET.ps1` không có trong repo, cũng không có trong `IT61_BTL_PhamHoangVinhQuang_N19_De2509.rar`.** Cần kiểm tra bản nộp chính thức.
- **Kiểm thử** (31 hàm, 71 trường hợp) chạy trên dữ liệu giả 150 khách / 3 kiểu, kiểm tra **code đúng thiết kế**: làm sạch, đặc trưng không rò rỉ tương lai, 3 thuật toán tìm lại đúng 3 cụm, chỉ số khớp tính tay, luật chọn, tái lập `quick`, web và bảo mật. Không đánh giá chất lượng mô hình trên dữ liệu thật.
- **`quick`**: giữ công thức (đọc từ `model.json` cũ, đối thủ GMM và số 108/38 từ `evaluation.json` cũ), làm lại bước 1–4, 9, 10 từ dữ liệu gốc; ghi `preparation_report.json`, `evaluation.json`, `model.json`, `customers.csv`, `invoices.csv`. Không ghi `validation_grid.csv`, `train_log.txt`, `analysis.json`, `benchmark.json`. Ích lợi thật khi **dữ liệu thay đổi**: giữ công thức, học lại con số. **`all`**: chọn lại từ 108 cấu hình, thêm benchmark và phân tích.

### Kết quả kiểm tra trên macOS (máy hiện tại, .NET SDK 10.0.203)

- `build.sh`: build thành công.
- `test.sh`: lỗi "Permission denied" khi gọi `./build.sh` vì hai file `.sh` không có quyền thực thi → **đã sửa** (`chmod +x`, ghi mode 100755 vào git).
- Sau khi sửa: **70/71 đạt**, độ phủ 98,2%. Test không đạt: `PipelineTests.BenchmarkRunsInProcessAndAsAChildProcess`, vì `Benchmark.PeakMegabytes` (`Pipeline/Benchmark.cs:36`) đọc `/proc/self/status` (chỉ Linux) hoặc `PeakWorkingSet64` (trả về 0 trên macOS). Kết quả 71/71 lưu trong repo là chạy trên Ubuntu.
- Web (`serve`): trang chủ, `/probe`, `/api/model` trả lời bình thường.
- `quick` (chạy trên bản sao): khoảng 10 giây, `model.json` và `customers.csv` **giống hệt từng byte** bản đang có.

---

## Còn lại cho buổi sau

- **Chưa quyết định:** sửa `Benchmark.cs` (thêm cách đọc bộ nhớ đỉnh cho macOS) để test đạt 71/71 trên Mac.
- **Chưa quyết định:** tạo `chay_web.sh` và `huan_luyen_lai.sh` cho macOS, tương đương các `.bat`.
- Kiểm tra bản nộp chính thức có `app/` và `_MO_TRINH_DUYET.ps1` không.
- Đọc `tong-hop-on-tap-bao-ve.docx`, ghi lại chỗ khó hiểu để chỉnh.
