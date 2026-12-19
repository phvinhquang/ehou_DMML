# Ôn tập: bước 5 (đào sâu), bước 6 phân cụm, bước 7 chỉ số đánh giá

Ghi lại buổi trao đổi ngày 15/12/2026, tiếp nối `on-tap-luong-xu-ly.md` (bước 0–5). Buổi này đào sâu thêm bước 5, đi hết **bước 6** và phần **chỉ số của bước 7**. Buổi sau tiếp tục từ **bước 8: luật chọn**.

Đường dẫn code tính từ `src/PhanKhuc/`. Số liệu lấy từ `data/artifacts/` (`validation_grid.csv`, `evaluation.json`).

---

## Bước 5 (đào sâu): 6 phiên bản dữ liệu

3 bộ cột × 2 phép biến đổi = **6 bảng dữ liệu** (`Pipeline/Trainer.cs:51-53`). Hai điểm cần nói chính xác:

- **Biến đổi theo bộ, không theo từng cột.** Trong một bộ, mọi cột dùng chung một phép biến đổi.
- **pca là hai tầng.** 8 cột được logz hoặc rank trước, sau đó mới chạy PCA (`Preprocess.cs:62-74`). Vì vậy pca không phải phép biến đổi thứ ba ngang hàng với logz và rank.

Sáu bảng này **chưa được chấm điểm**. Mỗi bảng là đầu vào cho 3 thuật toán × 6 giá trị k = 18 cấu hình, tổng cộng 108. Cây Ward và 20 mẫu bootstrap được tạo 1 lần cho mỗi bảng (`Trainer.cs:55-56`).

| Phiên bản | Số chiều | Đạt điều kiện / 18 | R² val tốt nhất (trong số đạt) |
|---|---|---|---|
| **rfm-logz** | 3 | **11** | **0,3175** (K-means k7, được chọn) |
| rfm-rank | 3 | 8 | 0,3024 |
| pca-rank | 4 | 5 | 0,2645 |
| hanhvi-rank | 8 | 5 | 0,2643 |
| hanhvi-logz | 8 | 5 | 0,2468 |
| pca-logz | 4 | 4 | 0,2328 |

Rút ra:

- **RFM thắng.** Thêm 5 cột hành vi làm kết quả kém đi, vì nhiễu làm khoảng cách bị loãng.
- **logz thắng rank.** Đây là một phần câu trả lời cho câu hỏi "vì sao dùng log".
- **PCA không giúp gì**, nên việc giữ 90% hay 95% phương sai không ảnh hưởng kết luận.

### Thuật toán rank (`Preprocess.cs:34-42`, `84-95`)

Ý tưởng: **chỉ quan tâm khách đứng thứ mấy, không quan tâm hơn người khác bao nhiêu.** Giống xếp hàng theo chiều cao: chỉ tính vị trí trong hàng, không tính số cm.

1. **Học:** với mỗi cột, sắp xếp giá trị ở mốc fit và lưu **101 mốc phân vị** (0%, 1%, …, 100%).
2. **Áp:** tính vị trí phần trăm **p = (below + upto) / 2 / n**, với `below` là số mốc nhỏ hơn x, `upto` là số mốc nhỏ hơn hoặc bằng x. Khi không có giá trị trùng, công thức này chính là **p = (thứ hạng − 0,5) / n**, tức điểm giữa ô của mỗi người.
3. Kẹp p trong khoảng [0,5/101; 1 − 0,5/101], rồi đổi sang thang chuẩn **z = Φ⁻¹(p)**. z luôn nằm trong khoảng ±2,58.

Hai chi tiết đáng nhớ:

- **Trừ 0,5** để không ai rơi đúng vào 0% hay 100% (ở đó z = ±∞).
- **Giá trị trùng** nhận cùng một p, nằm giữa khối trùng. Điều này quan trọng với cột frequency, vì rất nhiều khách có F = 1.

Ví dụ 5 khách chi 100, 200, 300, 400, 50.000 £:

| | 100 | 200 | 300 | 400 | 50.000 |
|---|---|---|---|---|---|
| p | 10% | 30% | 50% | 70% | 90% |
| z (rank) | −1,28 | −0,52 | 0 | +0,52 | +1,28 |
| log(1 + x) | 4,6 | 5,3 | 5,7 | 6,0 | **10,8** |

Với rank, khách chi 50.000 £ chỉ hơn khách 400 £ **một bậc**. Với log, khách đó vẫn tách xa. Bài toán dự báo chi tiêu cần thông tin "chi lớn hơn hẳn", nên logz thắng.

---

## Bước 6: Phân cụm

- **Đầu vào:** một bảng đã biến đổi, cùng số nhóm k.
- **Đầu ra:** nhãn nhóm của mỗi khách, cùng một mô hình (các tâm) để xếp khách mới.
- **Code:** `Fitter.Cluster` (`Pipeline/Model.cs:25`) chọn thuật toán; thuật toán nằm trong `Cluster/Models.cs`.

### 6.1 K-means (`Models.cs:67-148`)

K-means có 2 giai đoạn tách biệt:

1. **Khởi tạo bằng k-means++** (dòng 93–102). Chưa phân khách ở giai đoạn này.
   - Tâm 1 là một khách bốc ngẫu nhiên.
   - Mỗi tâm tiếp theo được bốc **theo dữ liệu**: xác suất bốc một khách tỉ lệ với bình phương khoảng cách từ khách đó tới tâm gần nhất đã chọn. Khách càng xa càng dễ được chọn, nên các tâm tản ra.
2. **Lặp** (dòng 107–145): gán mỗi khách vào tâm gần nhất, rồi tính lại tâm bằng trung bình nhóm. Dừng khi không ai đổi nhóm, hoặc sau 200 vòng. Nếu một nhóm rỗng, tâm của nó được dời tới khách xa tâm mình nhất.

Ví dụ k-means++ với 9 khách trên trục số (0 1 2 | 10 11 12 | 20 21 22), k = 3:

- Tâm 1 bốc được khách 1.
- Khi chọn tâm 2, cụm phải chiếm khoảng 79% xác suất; giả sử bốc được khách 21.
- Khi chọn tâm 3, cụm giữa chiếm khoảng 98,5% xác suất.
- Kết quả: mỗi cụm có một tâm, sau đó mới bắt đầu lặp.

**Chạy 10 lần, giữ lần tốt nhất** (`Run`, dòng 69–81):

- K-means chỉ tìm được **cực tiểu cục bộ**. Ví dụ: nếu tâm ban đầu là 0, 2 và 16, thuật toán dừng với cụm trái bị chẻ đôi và hai cụm phải bị gộp chung. Inertia khi đó là 154,5, so với 6 nếu chia đúng.
- Mỗi lần chạy làm lại **cả hai giai đoạn**, nên 10 lần cho ra 10 bộ k tâm khởi đầu khác nhau. Kết quả cuối của các lần có thể trùng nhau. Code giữ lần có **inertia** (tổng bình phương khoảng cách tới tâm) nhỏ nhất.
- k cố định trong 10 lần chạy đó. Trong grid, K-means chạy 6 bảng × 6 k × 10 = 360 lần, giữ lại 36 kết quả.
- Khi đo ARI bootstrap và khi khởi tạo GMM, K-means chỉ chạy 3 lần cho nhanh.
- Seed bằng 42, nên kết quả tái lập được.

Ví dụ dễ nhớ: thả bóng tìm đáy thung lũng sâu nhất. Một quả bóng có thể kẹt trong hố nông, nên thả 10 quả ở 10 chỗ và lấy quả nằm thấp nhất.

**Đánh số lại nhóm** (`Fitter.Ordered`, `Model.cs:42`): nhóm được xếp theo trung vị monetary giảm dần, nên nhóm 0 luôn là nhóm chi nhiều nhất.

### 6.2 Ward (`Models.cs:150-235`)

Ward là phân cụm phân cấp **gộp từ dưới lên**:

- Ban đầu mỗi khách là một nhóm riêng.
- Mỗi bước, gộp cặp nhóm làm SSE tăng ít nhất: **Δ = nA·nB / (nA + nB) · ‖tâm A − tâm B‖²**.
- Lặp đến khi còn một nhóm, ta được một cây (dendrogram). Cắt cây để còn k nhóm.

Cài đặt:

- Xây cây bằng thuật toán chuỗi láng giềng gần nhất. Cây được xây **1 lần cho mỗi bảng**, rồi cắt 6 lần (`Cut` áp n − k phép gộp thấp nhất).
- Không có yếu tố ngẫu nhiên.
- Khách mới được xếp vào **tâm gần nhất**, vì không chèn được khách mới vào cây.

Kết quả: **bị loại 0/36.** Silhouette và R² gần bằng K-means, nhưng độ ổn định chỉ khoảng 0,45–0,53 (cao nhất 0,59). Lý do là Ward gộp tham lam và không quay lại sửa: một thay đổi nhỏ trong dữ liệu bootstrap làm cây đổi hình và lát cắt ra khác hẳn.

| rfm-logz | Silhouette K-means / Ward | R² val | ARI |
|---|---|---|---|
| k4 | 0,380 / 0,357 | 0,286 / 0,286 | **0,94 / 0,53** |
| k7 | 0,290 / 0,233 | 0,318 / 0,311 | **0,93 / 0,48** |

**Vì sao không dùng DBSCAN như giáo trình?** DBSCAN không cho chọn k, và gán ngoại lai thành nhiễu, trong khi khách nào cũng phải có nhóm.

### 6.3 GMM: hỗn hợp Gauss (`Models.cs:237-304`)

Mỗi nhóm là một "đám mây" phân phối chuẩn, có 3 tham số: **tâm, hiệp phương sai** (hình elip, hướng, độ rộng), **trọng số**. GMM **gán mềm**: mỗi khách có xác suất thuộc từng nhóm.

Thuật toán EM:

0. Khởi tạo bằng K-means (3 lần chạy).
1. **M**: tính lại trọng số, tâm, hiệp phương sai theo xác suất. Cộng 0,001 vào đường chéo (`Ridge`) để đám mây không co về 0.
2. **E**: tính lại xác suất thuộc nhóm. Code tính trong thang log để tránh tràn số.
3. Dừng khi log-likelihood tăng ít hơn 10⁻⁶.

Kết quả: ổn định nhất (20/36 đạt), nhưng R² thấp hơn K-means. Tốt nhất là rfm-rank k7 với 0,288, so với 0,318 của K-means. Các đám mây rộng và chồng lên nhau (Silhouette khoảng 0,17), nên mỗi nhóm trộn nhiều loại khách và dự báo kém. K-means là trường hợp đặc biệt của GMM: cụm tròn, bằng nhau, gán cứng.

Trên web, mô hình cuối là K-means nên không có xác suất thật. "Độ chắc" được tính bằng tỉ số khoảng cách tới tâm gần nhất và tâm gần nhì (`Model.cs:108`).

### Tóm tắt bước 6

| | K-means | Ward | GMM |
|---|---|---|---|
| Cách làm | gán, tính tâm, lặp | gộp dần từ dưới lên | EM, gán mềm |
| Hình dạng cụm | tròn | theo cây (mục tiêu SSE) | elip |
| Ngẫu nhiên | có (10 lần khởi tạo) | không | có (khởi tạo bằng K-means) |
| Đạt điều kiện | 18/36 | **0/36** | 20/36 |
| R² tốt nhất (trong số đạt) | **0,318** | — | 0,288 |

---

## Bước 7: các chỉ số đánh giá (`Eval/Metrics.cs`)

| Nhóm | Chỉ số | Vai trò |
|---|---|---|
| A. Hình học | Silhouette, Davies–Bouldin, Calinski–Harabasz | Chỉ tham khảo |
| B. Điều kiện bắt buộc | Nhóm nhỏ nhất ≥ 3%, ARI bootstrap ≥ 0,80 | Không đạt thì bị loại |
| C. Dự báo | **R²**, AUC, Capture 10%/20% | **R² dùng để chọn** |

### A. Chỉ số hình học (tính trên dữ liệu đã biến đổi ở mốc fit)

- **Silhouette** (−1 đến 1, cao là tốt):
  - a = khoảng cách trung bình tới khách cùng nhóm
  - b = khoảng cách trung bình tới nhóm gần nhất khác nhóm mình
  - s = (b − a) / max(a, b), rồi lấy trung bình mọi khách
- **Davies–Bouldin** (thấp là tốt): trung bình của tỉ số "xấu nhất" (độ tản A + độ tản B) / khoảng cách hai tâm.
- **Calinski–Harabasz** (cao là tốt): độ tản giữa các nhóm / độ tản trong nhóm, có điều chỉnh bậc tự do. Cùng ý tưởng với ANOVA.

| K-means rfm-logz | Silhouette | DB | CH | R² val |
|---|---|---|---|---|
| k3 | 0,347 | 1,020 | **3.468** | 0,261 |
| k4 | **0,380** | **0,876** | 3.444 | 0,286 |
| k7 | 0,290 | 1,000 | 3.021 | **0,318** |

Chỉ số hình học thích ít nhóm, còn R² thích k = 7. **Vì sao không chọn theo Silhouette?**

1. Dữ liệu khách hàng là một khối liền, cấu trúc cụm yếu (Silhouette khoảng 0,3).
2. Mục tiêu là các nhóm khác nhau về hành vi tương lai, không phải đẹp về hình học.
3. Silhouette không so được giữa các bộ đặc trưng có số chiều khác nhau (rfm 0,29 so với hanhvi 0,21). R² luôn đo trên cùng một đích.

### B. Điều kiện bắt buộc

- **Nhóm nhỏ nhất ≥ 3%.** Mô hình được chọn đạt 5,8%.
- **ARI bootstrap ≥ 0,80** (`Fitter.Stability`, `Model.cs:63`):
  1. Tạo 20 mẫu bốc lại có hoàn lại.
  2. Phân cụm lại trên từng mẫu, rồi xếp lại toàn bộ khách gốc.
  3. So với cách chia gốc bằng ARI, lấy trung bình.
- **ARI** xét từng cặp khách: hai cách chia có cùng đồng ý "cùng nhóm" hay "khác nhóm" không, đã trừ phần trùng do may. ARI = 1 là giống hệt, ≈ 0 là ngẫu nhiên, và **không phụ thuộc tên nhãn**.
- Số thật: K-means k7 đạt 0,925, k8 chỉ 0,717 (bị loại), Ward khoảng 0,48.

### C. Chỉ số dự báo (`SegmentValue.Learn`, `Forward.Score`)

Cách tính:

1. Ở mốc fit, mỗi nhóm học trung bình log(1 + chi tiêu 3 tháng sau), tỉ lệ mua lại và chi trung bình.
2. Khách ở mốc validation được xếp vào nhóm. Dự báo của khách = con số của nhóm mình.
3. So với thực tế.

Các chỉ số:

- **R²** = 1 − SSE / SST, tính trên thang **log(1 + chi tiêu)**. R² = 0 tức là bằng đoán bằng trung bình chung; R² < 0 là tệ hơn.
- **AUC mua lại**: xác suất một khách có quay lại được chấm điểm cao hơn một khách không quay lại. 0,5 là ngẫu nhiên. Mô hình được chọn: 0,779 trên val, 0,751 trên test.
- **Capture 10%**: 10% khách có dự báo cao nhất nắm bao nhiêu % doanh thu tương lai. Ngẫu nhiên khoảng 10%, mô hình được chọn **60%** trên val. Khi ngưỡng cắt ngang một nhóm, phần của nhóm đó được chia đều.

### Vì sao R² 0,32 được coi là tốt

1. **So với trần.** Hồi quy có giám sát, được nhìn đích khi học, cũng chỉ đạt 0,341 trên val. K-means đạt 0,318, khoảng 93% của trần.

   | Val | Ngẫu nhiên | Số hoá đơn 5 mức | RFM 6 nhóm | RFM 27 ô | **K-means** | Hồi quy |
   |---|---|---|---|---|---|---|
   | R² | −0,002 | 0,281 | 0,298 | 0,310 | **0,318** | 0,341 |

2. **Tương lai từng khách vốn ngẫu nhiên.** Chỉ 37% khách mua lại, trung vị chi tiêu tương lai bằng 0, và nhiều yếu tố quyết định không có trong dữ liệu.
3. **Một nhóm chỉ có một con số.** Đích có hai kiểu giá trị: 0 (không mua) hoặc khoảng 5–8 (có mua). Một nhóm 50% mua lại được dự báo là 3, nên sai với **mọi người** trong nhóm dù tỉ lệ đúng. Phần chênh lệch bên trong nhóm thì phân cụm không giải thích được.
4. **Doanh nghiệp cần xếp hạng.** AUC 0,78 và Capture 10% là 60%, gấp 6 lần chọn bừa. Ở Capture 10%, K-means hơn hẳn luật RFM (60% so với 40%).

Trên test, mọi phương pháp đều giảm vì mùa cuối năm (tỉ lệ mua lại 51%), nhưng thứ hạng giữ nguyên:

| Test | Ngẫu nhiên | RFM 6 nhóm | RFM 27 ô | **K-means** | Hồi quy |
|---|---|---|---|---|---|
| R² | −0,090 | 0,155 | 0,177 | **0,181** | 0,199 |

K-means đạt khoảng 91% của trần.

**Câu trả lời ngắn khi bảo vệ:**

> R² phải so với trần: hồi quy có giám sát cũng chỉ đạt 0,34, vì hành vi mua của từng khách có phần ngẫu nhiên lớn. K-means không dùng đích, chỉ có 7 con số, nhưng đạt khoảng 93% của trần, hơn luật RFM, và 10% khách được chọn nắm 60% doanh thu tương lai.

---

## Còn lại cho buổi sau

> Cập nhật 19/12/2026: bước 8–10 và hai câu hỏi đang mở đã học xong, xem `on-tap-buoc-8-10.md`.

- **Bước 8: luật chọn** (`Trainer.cs:78`, `Select`). Trong 38 cấu hình đạt điều kiện, lấy R² cao nhất, chênh ≤ 0,005 thì chọn ít nhóm hơn. Cần giải thích: vì sao k7 (0,3175) mà không phải k8 (0,3197, bị loại vì ARI 0,717); vì sao không chọn k4 dù Silhouette cao nhất.
- **Bước 9**: đánh giá test, gồm các mốc so sánh và khoảng tin cậy bootstrap 95% (`Trainer.Compare`, `Trainer.Bootstrap`).
- **Bước 10**: khớp mô hình cuối ở mốc deploy và đặt tên nhóm (`Trainer.Deploy`, `Naming.Describe`).
- **Câu hỏi đang mở** (`src/PhanKhuc/questions.md`):
  - R, F, M được chọn theo quy tắc cụ thể hay vì hợp với bài toán? *(chưa trả lời)*
  - Vì sao dùng log? *(đã trả lời một phần: logz thắng rank vì giữ được mức chênh lệch chi tiêu; cần bàn thêm về so sánh với z-score thuần và IQR)*
