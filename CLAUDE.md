# CLAUDE.md

## Bối cảnh và nhiệm vụ chính

- Đây là **bài tập lớn môn "Nhập môn Khai phá dữ liệu và Máy học"** (EHOU, lớp IT61.012.N19, đề 2509). Code đã viết xong và đã có kết quả huấn luyện.
- Người dùng là sinh viên, mục tiêu là **hiểu sâu dự án để nắm môn học và bảo vệ bài**. Trọng tâm là **phương pháp huấn luyện mô hình** (vì sao chọn bước này, thuật toán này, cách đánh giá này), không phải chi tiết cài đặt C#.
- Khi giải thích: dùng tiếng Việt, dễ hiểu, gắn với **giáo trình môn học** và **con số thật** trong `data/artifacts/`. Chỉ ra chỗ dự án khác giáo trình và lý do, vì đó là chỗ dễ bị hỏi khi bảo vệ.
- Không sửa code hay chạy lại huấn luyện nếu người dùng không yêu cầu. Huấn luyện lại sẽ ghi đè `data/artifacts/`.

## Tài liệu môn học

`kien-thuc-khai-pha-du-lieu-cho-agent-csharp.md` (cùng thư mục này) tóm tắt giáo trình Bài 2–6 và bài tự luận về luật kết hợp. Đọc file này khi cần đối chiếu với lý thuyết.

## Dự án làm gì

**PhanKhuc**: phân khúc khách hàng bằng **phân cụm** trên dữ liệu UCI **Online Retail II** (cửa hàng online ở Anh, 12/2009–12/2011, khoảng 1,07 triệu dòng, khoảng 5.800 khách). Kết quả được tích hợp vào web nội bộ "Sổ Khách Quen".

- Viết bằng **C# / .NET 10**, **không dùng ML.NET hay thư viện ML nào**. Tự cài đặt K-means, Ward, GMM (EM), PCA, đại số tuyến tính, các chỉ số đánh giá và trình đọc xlsx.
- Mỗi khách có 8 đặc trưng, tính trong cửa sổ 365 ngày trước mốc: recency, frequency, monetary (3 biến **RFM**), giá trị mỗi đơn, số mã hàng, thâm niên, tỉ lệ trả hàng, số đơn vị mỗi đơn.

### Phương pháp huấn luyện (tóm tắt)

1. **Làm sạch**: bỏ dòng thiếu mã khách, mã không phải hàng (POST, ADJUST…), giá trị sai, phần trùng giữa 2 sheet. Hoá đơn trả hàng được giữ riêng để tính chi tiêu ròng và tỉ lệ trả.
2. **Chia theo thời gian**, không chia ngẫu nhiên: fit 10/03/2011, validation 10/06, test 10/09, deploy 10/12. Đích dự báo là việc mua lại và chi tiêu trong 3 tháng sau mỗi mốc.
3. **Grid 108 cấu hình** = 3 bộ đặc trưng (rfm / hanhvi 8 biến / pca 90%) × 2 phép biến đổi (logz: log + cắt phân vị 1% + z-score; rank) × 3 thuật toán (K-means có k-means++ và 10 lần khởi tạo; Ward; GMM) × k từ 3 đến 8.
4. **Luật chọn**: nhóm nhỏ nhất ≥ 3% và độ ổn định bootstrap ARI ≥ 0,80, sau đó lấy R² dự báo validation cao nhất; nếu chênh ≤ 0,005 thì chọn ít nhóm hơn.
5. **Đánh giá test**: R², AUC mua lại, capture 10%/20%. So với các mốc: ngẫu nhiên, luật RFM 6 nhóm, ô RFM 27 nhóm, chia theo số hoá đơn, hồi quy có giám sát. Có khoảng tin cậy bootstrap 95%.

### Kết quả hiện có (`data/artifacts/`)

- Mô hình được chọn: **K-means, RFM, logz, k=7** (`kmeans-rfm-logz-k7`). 38/108 cấu hình đạt điều kiện; **Ward 0/36** (ARI cao nhất 0,59).
- Silhouette cao nhất thuộc k=4 (0,380), nhưng k=7 có R² validation tốt hơn (0,318). k=8 bị loại vì ARI 0,717.
- Trên tập test: R² 0,181 / AUC 0,751. Luật RFM 6 nhóm đạt 0,155, ngẫu nhiên −0,09, hồi quy (trần) 0,199. K-means tốt hơn luật RFM 6 nhóm có ý nghĩa thống kê, và ngang ô RFM 27 nhóm.
- 7 nhóm được xếp theo trung vị chi tiêu giảm dần, tên mô tả mức chi và nhịp mua (vd. "Chi rất lớn, vừa mua", "Chi vừa, thưa dần").
- Mô hình chỉ dùng 3 biến RFM, nên trên trang `/probe` 5 ô còn lại hầu như không đổi kết quả.

### Chỗ khác giáo trình (để chuẩn bị bảo vệ)

| Giáo trình | Dự án |
|---|---|
| Ngoại lai: xoá bằng IQR | log + cắt phân vị 1%/99% |
| Bỏ hoá đơn huỷ | giữ lại để tính trả hàng |
| Chọn K bằng Elbow/Silhouette | R² dự báo + độ ổn định |
| Chia train/test ngẫu nhiên, K-fold | chia theo thời gian |
| Z-score chia n−1 | chia n |
| PCA giữ ~95% | giữ 90% |
| Có DBSCAN | dùng Ward và GMM thay thế |

Phần giáo trình không có trong dự án: luật kết hợp, cây quyết định, SVM, confusion matrix, Pearson/Chi-square, ML.NET.

## Cấu trúc và cách chạy

- `src/PhanKhuc/`: Data (đọc, làm sạch, đặc trưng), Cluster (biến đổi, thuật toán), Eval (chỉ số, mốc so sánh), Pipeline (Trainer chọn cấu hình, Analyzer, Benchmark), Web (ASP.NET minimal API, chỉ nghe 127.0.0.1). Các ngưỡng nằm trong `Config.cs`.
- `tests/PhanKhuc.Tests/`: 71 test xunit.v3 trên dữ liệu giả `Synthetic.cs` (150 khách, 3 kiểu). Lần chạy đã lưu: 71/71 đạt, độ phủ 98,1%.
- Chạy: `dotnet run --project src/PhanKhuc -c Release -- <lệnh>`. Các lệnh: `prepare | train | quick | analyze | benchmark | all | serve [cổng]`, mặc định `serve 5000`. App tìm thư mục gốc bằng cách đi ngược lên tới thư mục chứa `data/raw`, hoặc dùng biến `PHANKHUC_HOME`.
- Thư mục cha (bản nộp) có bản build sẵn `app/` và 3 file bat: `1_CHAY_WEB.bat` (serve), `2_CHAY_KIEM_THU.bat` (test), `3_HUAN_LUYEN_LAI.bat` (quick hoặc all). Web chỉ **dùng** mô hình, không có chức năng huấn luyện hay test. Đơn ghi thêm trên web lưu vào `orders.csv` riêng.
