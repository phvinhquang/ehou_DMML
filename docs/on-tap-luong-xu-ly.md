# Ôn tập: luồng xử lý của PhanKhuc (từ đọc file đến huấn luyện)

Ghi lại buổi trao đổi ngày 14/12/2026. Đã đi qua **bước 0 đến bước 5**. Buổi sau tiếp tục từ **bước 6: ba thuật toán phân cụm**.

Đường dẫn code tính từ `src/PhanKhuc/`. Số liệu lấy từ `data/artifacts/`.

## Cách làm việc đã thống nhất

- Đi **từng bước một**. Mỗi lần chỉ nói một bước, giải thích ngắn gọn, dễ hiểu.
- Mỗi bước nêu: code nằm ở đâu, đầu vào, đầu ra, vì sao làm vậy, và điểm dễ bị hỏi khi bảo vệ.
- Người học hỏi thêm ở từng bước trước khi đi tiếp.

## Tổng quan 10 bước

| # | Bước | Code chính | Kết quả |
|---|---|---|---|
| 0 | Khởi động, cấu hình | `Program.cs`, `Config.cs` | Đường dẫn và các ngưỡng |
| 1 | Đọc file | `Data/XlsxReader.cs`, `Data/Retail.cs` (`Read`, `Parse`) | 1.067.371 `Line` trong RAM |
| 2 | Làm sạch | `Data/Retail.cs:86` (`Clean`) | 788.187 dòng bán, 17.641 dòng trả |
| 3 | Gộp theo hoá đơn | `Data/Features.cs:14` (`Ledger.From`) | 36.594 hoá đơn |
| 4 | Đặc trưng và đích tại 4 mốc | `Data/Features.cs:40` (`Snapshot.Build`) | 4 bảng, khoảng 4.300 khách × 8 biến |
| 5 | Biến đổi đặc trưng | `Cluster/Preprocess.cs` | Bảng số đã chuẩn hoá |
| 6 | Phân cụm (K-means, Ward, GMM) | `Cluster/Models.cs`, `Pipeline/Model.cs` | Nhãn cụm |
| 7 | Chấm điểm 108 cấu hình | `Pipeline/Trainer.cs:46` (`Grid`), `Eval/Metrics.cs` | `validation_grid.csv` |
| 8 | Chọn cấu hình | `Pipeline/Trainer.cs:78` (`Select`) | `kmeans-rfm-logz-k7` |
| 9 | Đánh giá trên test | `Trainer.Compare`, `Trainer.Bootstrap` | `evaluation.json` |
| 10 | Mô hình cuối cho web | `Trainer.Deploy`, `Trainer.WriteBook` | `model.json`, `customers.csv` |

Toàn bộ dữ liệu chạy trong **RAM** từ bước 1 đến bước 9. Chỉ có các file kết quả trong `data/artifacts/` được ghi ra.

---

## Bước 0: Khởi động

- `Program.cs:25`: chọn lệnh. Lệnh `train` gọi `Prepare()` (đọc và làm sạch) rồi `Trainer.Run()`.
- `Config.cs`: chứa mọi ngưỡng, gồm seed 42, cửa sổ 365 ngày, đích 3 tháng, 4 mốc, k = 3..8, 10 lần khởi tạo, 20 mẫu bootstrap, MinShare 0,03, MinStability 0,80, Tolerance 0,005, cắt phân vị 0,01, PCA 0,90.

## Bước 1: Đọc file

- File zip chứa một file xlsx có **2 sheet** (2009–2010 và 2010–2011). Dòng tiêu đề của mỗi sheet được bỏ qua.
- `XlsxReader.Rows` tự đọc XML bên trong xlsx, trả về từng dòng gồm 8 ô chữ.
- `Retail.Parse` (`Retail.cs:71`) đổi **1 dòng Excel thành 1 đối tượng `Line`** trong RAM: hoá đơn, mã hàng, mô tả, số lượng, ngày, giá, mã khách, quốc gia. Kết quả là đối tượng trong bộ nhớ, **không phải file**.
  - Ngày trong Excel là số thực (số ngày tính từ 30/12/1899), được cộng vào mốc đó.
  - Dòng không đọc được thì trả về `null` (dữ liệu thật: 0 dòng).
- Bước này **chưa lọc gì**, chỉ đổi chữ thành số và ngày.

## Bước 2: Làm sạch (`Retail.cs:86`, `Clean`)

Các dòng đi qua 4 cửa lọc theo thứ tự:

| # | Loại bỏ | Số dòng | Lý do |
|---|---|---|---|
| 1 | Trùng giữa 2 sheet | 22.523 | Hai sheet chồng nhau một khoảng ngày; không bỏ thì đếm đơn 2 lần |
| 2 | Thiếu mã khách | 235.287 | Không biết dòng đó của ai thì không phân khúc được |
| 3 | Mã không phải hàng | 3.673 | POST, M, ADJUST, BANK CHARGES… Mã hàng phải bắt đầu bằng 5 chữ số |
| 4 | Giá trị sai | 60 | Không phải bán hợp lệ, cũng không phải trả hợp lệ |

Phần còn lại được chia làm hai: **bán** 788.187 dòng và **trả** 17.641 dòng (hoá đơn bắt đầu bằng "C"). Cuối hàm có bước kiểm tra tổng số dòng khớp (`Retail.cs:165`).

`Clean` trả về `Dataset(Sales, Returns, Report)`:

- `Sales` và `Returns` được đưa thẳng sang bước 3 trong RAM.
- `Report` được ghi ra `preparation_report.json` (`Program.cs:60`). File này chỉ là **biên bản thống kê**, không bước nào đọc lại.

Điểm cần nhớ khi bảo vệ:

- **Giữ hoá đơn trả hàng** để tính chi tiêu ròng và tỉ lệ trả. Giáo trình thì bỏ hẳn.
- Bỏ dòng thiếu mã khách làm mất 22% số dòng và khoảng 13% doanh thu. Đây là cái giá bắt buộc.
- Dòng trùng hệt nhau trong cùng sheet vẫn giữ (11.665 dòng), vì có thể là khách mua 2 lần thật.

## Bước 3: Gộp theo hoá đơn (`Features.cs:14`, `Ledger.From`)

Mỗi dòng gốc là 1 mặt hàng trong 1 hoá đơn. Bước này tạo ra một "sổ" gồm 3 phần:

- **Invoices**: các dòng cùng (khách, số hoá đơn) gộp thành 1 hoá đơn, gồm ngày, tổng tiền, tổng đơn vị, số mã hàng, quốc gia. Có 36.594 hoá đơn.
- **Credits**: mỗi dòng trả thành 1 bản ghi (khách, ngày, tiền trả), không gộp.
- **Codes**: danh sách (ngày, mã hàng) của mỗi khách, dùng để đếm số mã khác nhau.

Điểm cần nhớ: **frequency đếm số hoá đơn, không phải số dòng**. Ở bước này chưa có khái niệm mốc thời gian.

## Bước 4: Đặc trưng và đích tại 4 mốc (`Features.cs:40`, `Snapshot.Build`)

Đứng tại một **mốc**, nhìn lùi 365 ngày để tính **đặc trưng**, nhìn tới 3 tháng để lấy **đích**:

```
[ 365 ngày trước → ĐẶC TRƯNG ] MỐC [ 3 tháng sau → ĐÍCH ]
```

8 đặc trưng (`Features.cs:65`, `Vector`), tính trong cửa sổ 365 ngày:

1. recency: số ngày từ lần mua cuối đến mốc
2. frequency: số hoá đơn
3. monetary: tiền mua trừ tiền trả
4. avg_order: tiền mua ÷ số hoá đơn
5. variety: số mã hàng khác nhau
6. tenure: số ngày từ lần mua đầu **trong cửa sổ** đến mốc
7. return_rate: tiền trả ÷ tiền mua
8. units_per_order: tổng đơn vị ÷ số hoá đơn

Đích: **Bought** (có mua trong 3 tháng sau không) và **Spend** (chi ròng trong 3 tháng đó). Phân cụm **không dùng** đích; đích chỉ dùng để chấm điểm.

| Mốc | Ngày | Số khách | Mua lại | Vai trò |
|---|---|---|---|---|
| fit | 10/03/2011 | 4.273 | 37,4% | Học |
| validation | 10/06/2011 | 4.323 | 36,3% | Chọn cấu hình |
| test | 10/09/2011 | 4.306 | 50,8% (mùa lễ) | Kiểm tra cuối, dùng 1 lần |
| deploy | 10/12/2011 | 4.261 | 0% (chưa có tương lai) | Mô hình cho web |

Chỉ khách có ít nhất 1 hoá đơn trong cửa sổ mới vào bảng.

**Kết quả của bước 4 là một bảng 8 cột cho mỗi mốc.** RFM, 8 đặc trưng và PCA **không phải ba kết quả khác nhau của bước 4**. Đó là ba cách chọn cột từ cùng một bảng, diễn ra ở bước 5.

Ví dụ khách thật ở mốc deploy (`customers.csv`):

| Khách | R | F | M (£) | avg_order | variety | tenure | return_rate | units/đơn |
|---|---|---|---|---|---|---|---|---|
| 12347 | 2,3 | 6 | 3.598 | 600 | 87 | 317 | 0 | 356 |
| 12346 | 326 | 1 | 0 | 77.184 | 1 | 326 | 1 | 74.215 |

Khách 12346 mua một đơn 77.184 £ rồi trả lại toàn bộ, là một **ngoại lai** điển hình.

Trung vị ở mốc fit: R = 110 ngày, F = 2 đơn, M = 648 £. Trung vị chi tiêu 3 tháng sau bằng 0, tức hơn một nửa số khách không quay lại.

### Vì sao chia theo thời gian, không chia ngẫu nhiên

1. Giống thực tế: đứng ở hôm nay để đoán tương lai.
2. Không rò rỉ tương lai vào dữ liệu học.
3. Kiểm tra được mô hình có bền theo thời gian và theo mùa hay không.

### Vì sao tách riêng validation và test

- **Validation dùng để chọn**: dùng 108 lần, lấy cấu hình có điểm cao nhất. Cấu hình đứng đầu thường có phần **may**, nên điểm validation của nó bị **lạc quan**.
- **Test dùng để đo**: giữ kín, chỉ dùng 1 lần sau khi đã chọn xong (`Trainer.cs:214` chọn, `Trainer.cs:235` mới dùng test). Vì vậy điểm test là ước lượng trung thực.
- Mô hình được chọn: R² validation 0,3175 nhưng R² test chỉ 0,181. Mức giảm này một phần do "chọn trúng may", một phần do mốc test rơi vào mùa cuối năm.
- Ví dụ dễ nhớ: chọn học sinh giỏi nhất qua đề ôn (validation), rồi muốn biết sức học thật thì cho làm đề thi mới (test).

## Bước 5: Biến đổi đặc trưng (`Cluster/Preprocess.cs`)

**Vì sao cần:** K-means dùng khoảng cách. Dữ liệu thô bị (1) chênh đơn vị (£ hàng nghìn so với vài đơn) và (2) lệch phải, có ngoại lai.

**Chọn cột** (`ColumnsOf`, dòng 21):

| Bộ | Cột | Số chiều |
|---|---|---|
| rfm | R, F, M | 3 |
| hanhvi | cả 8 | 8 |
| pca | 8 cột, nén còn 90% phương sai | 4 |

**`logz`** (cách được chọn, dòng 43–59), áp cho từng cột:

1. log(1 + x)
2. cắt ở phân vị 1% và 99%
3. z-score, chia cho n

Tham số thật của mô hình cuối, đổi lại sang đơn vị gốc: monetary bị cắt trong khoảng 40 £ đến 16.700 £; frequency từ 1 đến 28 đơn; recency từ 1 đến 353 ngày. Với khách 12346: z của monetary là −2,33 sau khi cắt, nếu không cắt sẽ là −5,39.

**`rank`** (dòng 34–42): đổi giá trị thành thứ hạng phần trăm rồi sang thang phân phối chuẩn. Miễn nhiễm hoàn toàn với ngoại lai, nhưng mất thông tin về mức chênh lệch thật.

**PCA** (dòng 62–74): tính ma trận hiệp phương sai, tìm trị riêng bằng phép quay Jacobi, giữ đủ 90% phương sai (được 4 thành phần), rồi chiếu dữ liệu xuống.

### "Học" nghĩa là gì: hàm `Fit` (`Preprocess.cs:28`)

"Học" là **tính ra vài con số từ dữ liệu rồi ghi nhớ chúng**. Hàm `Fit` là một hàm cơ bản:

- **Đầu vào:** bảng 8 đặc trưng của các khách ở một mốc (ở giai đoạn chọn cấu hình là mốc fit 10/03), kèm tên bộ đặc trưng và tên phép biến đổi.
- **Đầu ra:** các tham số.
  - `logz`: Low, High, Mean, Deviation
  - `rank`: Grid (101 mốc phân vị)
  - `pca`: thêm Components
- `Fit` **không biến đổi dữ liệu**. Việc biến đổi do `Apply` thực hiện (`Trainer.cs:54`).

Luồng xử lý của `Fit`:

1. chọn cột
2. với từng cột, tính tham số (logz hoặc rank)
3. nếu là bộ pca thì tính thêm thành phần chính
4. trả về đối tượng `Preprocess`

Quy tắc chung: **học ở một mốc, áp cho mốc sau**, không bao giờ học trên chính mốc đang được chấm điểm. Nếu vi phạm sẽ bị rò rỉ dữ liệu.

| Giai đoạn | Học trên | Áp cho |
|---|---|---|
| Chọn cấu hình (bước 7–8) | fit (10/03) | validation (10/06) |
| Đánh giá test (bước 9) | validation (10/06) | test (10/09) |
| Mô hình cuối (bước 10) | deploy (10/12) | khách trên web |

Ví dụ dễ nhớ: tính trung bình và độ lệch từ điểm lớp A (học), rồi dùng đúng các con số đó để quy đổi điểm lớp B (áp).

### Khác giáo trình

| Giáo trình | Dự án | Lý do |
|---|---|---|
| Xoá ngoại lai bằng IQR | log rồi cắt ở phân vị 1%/99% | Khách nào cũng phải được xếp nhóm. IQR trên dữ liệu lệch mạnh sẽ loại nhầm nhiều khách lớn. |
| Z-score chia n − 1 | chia n | Chênh khoảng 0,01% với 4.300 khách, không ảnh hưởng kết quả |
| PCA giữ khoảng 95% | giữ 90% | Là lựa chọn của người làm; bộ PCA cũng không thắng |

---

## Còn lại cho buổi sau

> Cập nhật 15/12/2026: bước 6 và phần chỉ số của bước 7 đã học xong, xem `on-tap-buoc-6-7.md`. Buổi tiếp theo bắt đầu từ bước 8.

- **Bước 6**: K-means (k-means++, 10 lần khởi tạo), Ward (cây phân cấp, cắt tại k), GMM (EM). Sau đó `Fitter.Ordered` đánh số nhóm theo trung vị chi tiêu giảm dần.
- **Bước 7**: chấm điểm, gồm nhóm nhỏ nhất ≥ 3%, ARI bootstrap ≥ 0,80, R² dự báo validation, và Silhouette/DB/CH để tham khảo.
- **Bước 8**: luật chọn. Có 38/108 cấu hình đạt điều kiện; k=4 có Silhouette cao nhất nhưng k=7 có R² tốt hơn; k=8 bị loại vì ARI 0,717.
- **Bước 9–10**: đánh giá test và khớp mô hình cuối.
- Câu hỏi đang mở, ghi trong `src/PhanKhuc/questions.md`:
  - R, F, M được chọn theo quy tắc cụ thể hay vì phù hợp với bài toán?
  - Vì sao dùng log mà không dùng cách khác?
