# Kiến thức Khai phá dữ liệu & Máy học — tài liệu tham chiếu cho agent làm việc với codebase C#

> **Mục đích:** Tổng hợp kiến thức của học phần *Nhập môn Khai phá dữ liệu và Máy học* (Bài 2–6 + một bài tự luận về luật kết hợp) thành tài liệu mà một coding agent có thể dùng ngay khi viết code C#.
> Tài liệu gốc minh hoạ bằng Python (pandas, scikit-learn, mlxtend), Weka và ML.NET. Ở đây mọi thứ được quy đổi sang **C# / .NET**: dùng **ML.NET** khi thư viện có sẵn, hoặc **tự cài đặt** (kèm mã giả và code mẫu) khi ML.NET không hỗ trợ (Apriori, FP-Growth, DBSCAN, chi-square, Silhouette...).
>
> Quy ước: `n` = số mẫu, `d` = số chiều/đặc trưng, `k`/`K` = số cụm hoặc số fold tuỳ ngữ cảnh.

---

## 0. Bản đồ nhanh: bài toán → thuật toán → công cụ trong .NET

| Bài toán | Thuật toán trong môn học | ML.NET có sẵn? | Gợi ý trong C# |
|---|---|---|---|
| Xử lý giá trị thiếu | Xoá dòng, hằng số, mean/median, mean theo lớp, dự đoán | Một phần | `Transforms.ReplaceMissingValues` (Mean/Min/Max/Default). Median / theo lớp: tự viết |
| Phát hiện ngoại lai | IQR, độ lệch chuẩn | Không (có AnomalyDetection nhưng khác mục đích) | Tự viết (mục 2.3) |
| Chuẩn hoá | Simple (chia max), Min-Max, Z-score | Có | `NormalizeMinMax`, `NormalizeMeanVariance`, `NormalizeMaxAbs` |
| Mã hoá biến phân loại | Label Encoding, One-Hot | Có | `Conversion.MapValueToKey`, `Categorical.OneHotEncoding` |
| Rời rạc hoá | Equal-width, equal-frequency binning | Có (`NormalizeBinning`) | Hoặc tự viết |
| Tương quan | Pearson, Chi-square (χ²) | Không | Tự viết; p-value dùng `MathNet.Numerics` |
| Giảm chiều | PCA | Có | `Transforms.ProjectToPrincipalComponents` |
| Chọn mẫu | Random, stratified, systematic, weighted | Một phần | `Data.TrainTestSplit(samplingKeyColumnName)`, `Data.ShuffleRows`, còn lại tự viết |
| Luật kết hợp | Apriori, FP-Growth | **Không** | Tự cài đặt (mục 3) |
| Phân lớp | Cây quyết định (ID3/C4.5/CART), Random Forest, SVM, One-vs-Rest | Có (khác tên) | `FastForest`, `FastTree`, `LinearSvm`, `SdcaLogisticRegression`, `OneVersusAll` |
| Phân cụm | K-Means, DBSCAN | K-Means có, **DBSCAN không** | `Clustering.Trainers.KMeans`; DBSCAN tự viết |
| Đánh giá | Confusion matrix, Accuracy, Precision, Recall, Specificity, F1, Fβ, ROC/AUC, K-Fold, Silhouette... | Phần lớn | `Evaluate`, `CrossValidate`; Specificity/Silhouette/Fβ tự tính |
| Tích hợp | Lưu/nạp mô hình, dự đoán, API client–server | Có | `mlContext.Model.Save/Load`, `PredictionEngine`, `PredictionEnginePool` (ASP.NET Core) |

**Gói NuGet:** `Microsoft.ML` (bản 4.x tại thời điểm viết, ví dụ 4.0.3, hãy kiểm tra bản mới nhất trên NuGet), `Microsoft.ML.FastTree` (cho FastTree/FastForest), `Microsoft.Extensions.ML` (PredictionEnginePool cho web), tuỳ chọn `MathNet.Numerics` (thống kê, eigen, phân phối χ²).

---

## 1. Quy trình triển khai một dự án máy học (Bài 4.5, Bài 6.2)

1. **Xác định bài toán**: phân lớp / hồi quy / phân cụm / luật kết hợp; chọn tiêu chí đánh giá (Accuracy, F1, MSE/RMSE...).
2. **Thu thập & tiền xử lý**: làm sạch, chuẩn hoá, mã hoá biến, chia dữ liệu.
   - **Training set** (có thể tách thêm validation set để chỉnh siêu tham số).
   - **Test set**: giữ riêng, **không** dùng trong huấn luyện hay chọn mẫu.
3. **Huấn luyện** trên training set.
4. **Đánh giá** trên test set; chưa đạt thì quay lại bước 3 hoặc 2.
5. **Sử dụng (triển khai)**, gồm hai giai đoạn:
   - *Giai đoạn nghiên cứu*: huấn luyện → đánh giá → tinh chỉnh → **lưu mô hình**.
   - *Giai đoạn sử dụng*: nhận dữ liệu thô → **tiền xử lý y hệt lúc huấn luyện** → nạp mô hình → Predict.
   - Theo dõi mô hình sau triển khai (suy giảm hiệu suất) và huấn luyện lại định kỳ.

> **Quy tắc vàng khi code:** mọi bước tiền xử lý (encoder, scaler, imputer) phải được *fit trên tập train* rồi *áp dụng nguyên trạng* cho test và dữ liệu mới. Trong ML.NET, hãy gom tất cả vào **một pipeline** rồi lưu cả pipeline thành một file `.zip`, để lúc dự đoán không phải tự lặp lại tiền xử lý.

### Overfitting và Underfitting (Bài 4.3–4.4)

| | Overfitting (quá khớp) | Underfitting (chưa khớp) |
|---|---|---|
| Triệu chứng | Train rất tốt, test kém | Train kém và test cũng kém |
| Nguyên nhân | Mô hình quá phức tạp, huấn luyện quá lâu, dữ liệu nhiễu, dữ liệu ít, đặc trưng thừa | Mô hình quá đơn giản, thiếu đặc trưng, huấn luyện quá ngắn, regularization quá mạnh |
| Khắc phục | Giảm độ phức tạp (giới hạn độ sâu cây, số lá), regularization, cross-validation, early stopping, chọn đặc trưng, tỉa cây | Mô hình phức tạp hơn, feature engineering, huấn luyện lâu hơn, giảm regularization, đổi thuật toán |

Các tham số tương ứng trong ML.NET: `FastTree`/`FastForest`: `numberOfLeaves`, `minimumExampleCountPerLeaf`, `numberOfTrees`; `SdcaLogisticRegression`: `l1Regularization`, `l2Regularization`; `LinearSvm`: `lambda`, `numberOfIterations`.

---

## 2. Tiền xử lý dữ liệu (Bài 2)

### 2.1 Chất lượng dữ liệu
Sáu yếu tố: **chính xác** (accuracy), **đầy đủ** (completeness), **nhất quán** (consistency), **thời sự** (timeliness), **khả tín** (believability), **khả diễn giải** (interpretability).

Bốn tác vụ tiền xử lý: **làm sạch** (cleaning) → **tích hợp** (integration) → **giảm kích thước** (reduction) → **biến đổi** (transformation).

### 2.2 Xử lý giá trị thiếu (missing values)

| # | Phương pháp | Khi nào dùng | Ghi chú |
|---|---|---|---|
| 1 | Xoá bản ghi | Thiếu nhãn lớp, hoặc bản ghi thiếu nhiều thuộc tính | Mất thông tin; tránh khi tỉ lệ thiếu giữa các cột chênh nhau nhiều |
| 2 | Điền thủ công | Ít giá trị thiếu | Không khả thi với dữ liệu lớn |
| 3 | Hằng số chung ("Unknown", −∞) | Đơn giản | Thuật toán có thể coi "Unknown" là một giá trị có nghĩa |
| 4 | **Mean** (phân phối đối xứng) / **Median** (phân phối lệch) | Mặc định hợp lý | |
| 5 | Mean/Median **theo lớp** (cùng nhãn) | Bài toán có nhãn | Ví dụ: thu nhập thiếu → trung bình thu nhập của nhóm cùng mức rủi ro |
| 6 | Giá trị có xác suất cao nhất (hồi quy, Bayes, cây quyết định) | Muốn tận dụng thông tin các cột khác | Phức tạp hơn |

Lưu ý: cách 3–6 có thể gây sai lệch. Có trường hợp "thiếu" không phải lỗi (ví dụ không có bằng lái thì để trống). Ví dụ thực tế trong bài tự luận: cột `CustomerID` thiếu nhiều nhưng **không dùng** trong phân tích nên giữ nguyên; cột `Description` thiếu ít nhưng **bắt buộc** cho phân tích nên xoá dòng. Tiêu chí: *cột đó có tham gia vào mô hình hay không.*

```csharp
// ML.NET: thay giá trị thiếu (NaN) bằng mean
var pipeline = mlContext.Transforms.ReplaceMissingValues(
    outputColumnName: "Income", inputColumnName: "Income",
    replacementMode: MissingValueReplacingEstimator.ReplacementMode.Mean);

// Median theo lớp: tự viết bằng LINQ
static void ImputeMedianByClass<T>(List<T> rows, Func<T, double?> get, Action<T, double> set, Func<T, string> cls)
{
    foreach (var g in rows.GroupBy(cls))
    {
        var vals = g.Select(get).Where(v => v.HasValue).Select(v => v!.Value).OrderBy(v => v).ToArray();
        if (vals.Length == 0) continue;
        double median = vals.Length % 2 == 1 ? vals[vals.Length / 2]
                      : (vals[vals.Length / 2 - 1] + vals[vals.Length / 2]) / 2.0;
        foreach (var r in g) if (!get(r).HasValue) set(r, median);
    }
}
```

### 2.3 Xử lý nhiễu và ngoại lai
- **Làm mịn (smoothing)**: binning (thay giá trị trong bin bằng mean/median/biên của bin), hồi quy, phân cụm.
- **Loại ngoại lai bằng IQR**:
  - `Q1` = phân vị 25%, `Q3` = phân vị 75%, `IQR = Q3 − Q1`
  - Cận dưới `= Q1 − 1.5·IQR`, cận trên `= Q3 + 1.5·IQR`; ngoài khoảng này là ngoại lai.
  - Ví dụ (bài tự luận, Online Retail): Quantity có Q1=1, Q3=10 nên IQR=9, cận [−12.5; 23.5]; UnitPrice có Q1=1.25, Q3=4.15, cận [−3.1; 8.5].
- **Sửa lỗi theo luật nghiệp vụ** (chạy *trước* IQR): ví dụ loại hoá đơn huỷ (mã bắt đầu bằng `C`), `Quantity <= 0`, `UnitPrice <= 0`. Giá trị âm do trả hàng phải loại bằng luật nghiệp vụ, không phải bằng thống kê.
- Sửa lỗi chính tả bằng khớp chuỗi (string matching).

```csharp
static double Quantile(double[] sorted, double p) // nội suy tuyến tính, giống pandas/numpy mặc định
{
    double pos = (sorted.Length - 1) * p;
    int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
    return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
}

static (double lower, double upper) IqrBounds(IEnumerable<double> values, double factor = 1.5)
{
    var s = values.OrderBy(v => v).ToArray();
    double q1 = Quantile(s, 0.25), q3 = Quantile(s, 0.75), iqr = q3 - q1;
    return (q1 - factor * iqr, q3 + factor * iqr);
}
```

### 2.4 Tích hợp dữ liệu
- **Định danh thực thể** (cùng một thực thể nhưng biểu diễn khác nhau giữa các nguồn): chuẩn hoá định dạng, so khớp theo quy tắc (bỏ dấu câu, đưa về chữ thường...), so khớp bằng máy học.
- **Dư thừa**: bản ghi trùng (dùng `DistinctBy` / `GROUP BY`), thuộc tính suy ra được từ thuộc tính khác (ví dụ Doanh thu = Số lượng × Giá), tên thuộc tính không nhất quán, bảng phi chuẩn.
- **Xung đột giá trị**: khác đơn vị, khác định dạng ngày, khác độ chính xác. Cách xử lý: luật chuyển đổi về một định dạng thống nhất.

### 2.5 Phân tích tương quan

**Pearson (dữ liệu số):**

r = Cov(X, Y) / (σ_X · σ_Y) = Σ(xᵢ − x̄)(yᵢ − ȳ) / √(Σ(xᵢ − x̄)² · Σ(yᵢ − ȳ)²), với r ∈ [−1, 1].

Quy tắc trong môn học: nếu |r| > 0.8 thì có thể bỏ một trong hai đặc trưng hoặc gộp chúng bằng PCA. Tương quan **không** phải quan hệ nhân quả.

```csharp
static double Pearson(double[] x, double[] y)
{
    double mx = x.Average(), my = y.Average(), sxy = 0, sxx = 0, syy = 0;
    for (int i = 0; i < x.Length; i++)
    {
        double dx = x[i] - mx, dy = y[i] - my;
        sxy += dx * dy; sxx += dx * dx; syy += dy * dy;
    }
    return sxy / Math.Sqrt(sxx * syy);
}
```

**Kiểm định Chi-square χ² (dữ liệu định danh/phân loại).** Tám bước:
1. Lập bảng dữ liệu ban đầu.
2. Lập bảng tần số quan sát O (bảng chéo r × c).
3. Giả thuyết H0: "X và Y độc lập".
4. Bảng tần số kỳ vọng: `E_ij = (tổng hàng i × tổng cột j) / N`.
5. `χ² = Σ_ij (O_ij − E_ij)² / E_ij`.
6. Bậc tự do `df = (r − 1)(c − 1)`.
7. p-value = P(χ²_df ≥ χ² tính được).
8. Nếu p < α (thường 0.05) thì bác bỏ H0: X và Y phụ thuộc, có thể cân nhắc bỏ bớt một thuộc tính.

```csharp
// Cần MathNet.Numerics cho p-value
using MathNet.Numerics.Distributions;

static (double chi2, int df, double pValue) ChiSquareTest(string[] x, string[] y)
{
    var xs = x.Distinct().ToArray(); var ys = y.Distinct().ToArray();
    var O = new double[xs.Length, ys.Length];
    var xi = xs.Select((v, i) => (v, i)).ToDictionary(t => t.v, t => t.i);
    var yi = ys.Select((v, i) => (v, i)).ToDictionary(t => t.v, t => t.i);
    for (int k = 0; k < x.Length; k++) O[xi[x[k]], yi[y[k]]]++;
    int N = x.Length; double chi2 = 0;
    for (int i = 0; i < xs.Length; i++)
        for (int j = 0; j < ys.Length; j++)
        {
            double row = Enumerable.Range(0, ys.Length).Sum(c => O[i, c]);
            double col = Enumerable.Range(0, xs.Length).Sum(r => O[r, j]);
            double E = row * col / N;
            chi2 += (O[i, j] - E) * (O[i, j] - E) / E;
        }
    int df = (xs.Length - 1) * (ys.Length - 1);
    double p = 1 - ChiSquared.CDF(df, chi2);
    return (chi2, df, p);
}
```

### 2.6 Giảm kích thước dữ liệu
- **Giảm số chiều**: wavelet, **PCA**, chọn tập con thuộc tính, xây dựng thuộc tính mới.
- **Giảm số lượng**: tham số (hồi quy, log-linear) hoặc phi tham số (histogram, phân cụm, lấy mẫu, data cube).
- **Nén**: lossless hoặc lossy.

#### PCA, 6 bước
1. **Chuẩn hoá Z-score** từng thuộc tính (mean 0, std 1). Bắt buộc, nếu không thì thuộc tính có miền giá trị lớn sẽ chi phối kết quả.
2. Tính **ma trận hiệp phương sai** `C = (1/(n−1)) · Xᵀ X` (kích thước d×d, X đã chuẩn hoá).
3. Tính **trị riêng / vector riêng** của C.
4. Sắp vector riêng theo trị riêng giảm dần: PC1, PC2, ...
5. Chọn k thành phần, thường theo tỉ lệ phương sai giải thích tích luỹ `Σ_{i≤k} λᵢ / Σ λᵢ` (ví dụ ≥ 95%).
6. Chiếu dữ liệu: `Z = X · W_k` (W_k gồm k vector riêng, kích thước d×k).

Tương ứng với sklearn: `components_` = các vector riêng, `explained_variance_` = trị riêng, `explained_variance_ratio_` = tỉ lệ phương sai.

```csharp
// ML.NET (PCA ngẫu nhiên hoá, trên cột vector "Features")
var pipeline = mlContext.Transforms.Concatenate("Features", "F1", "F2", "F3", "F4")
    .Append(mlContext.Transforms.NormalizeMeanVariance("Features"))
    .Append(mlContext.Transforms.ProjectToPrincipalComponents("PcaFeatures", "Features", rank: 2));

// Tự viết với MathNet.Numerics (cần trị riêng / tỉ lệ phương sai chính xác)
using MathNet.Numerics.LinearAlgebra;
var X = Matrix<double>.Build.DenseOfArray(data);              // đã chuẩn hoá z-score
var cov = X.TransposeThisAndMultiply(X) / (X.RowCount - 1);
var evd = cov.Evd(Symmetricity.Symmetric);                    // trị riêng theo thứ tự tăng dần
var order = Enumerable.Range(0, evd.EigenValues.Count)
    .OrderByDescending(i => evd.EigenValues[i].Real).ToArray();
var Wk = Matrix<double>.Build.DenseOfColumnVectors(order.Take(k).Select(i => evd.EigenVectors.Column(i)));
var Z = X * Wk;
double ratio = order.Take(k).Sum(i => evd.EigenValues[i].Real) / evd.EigenValues.Sum(e => e.Real);
```

#### Chọn mẫu (sampling)
| Kỹ thuật | Mô tả | C# |
|---|---|---|
| Ngẫu nhiên đơn giản | Mọi mẫu có xác suất như nhau | `rows.OrderBy(_ => rng.Next()).Take(m)` hoặc Fisher–Yates |
| **Phân tầng (stratified)** | Lấy ngẫu nhiên trong từng nhóm, giữ tỉ lệ lớp | `GroupBy(label)` rồi lấy cùng tỉ lệ ở mỗi nhóm; ML.NET: `TrainTestSplit(..., samplingKeyColumnName)` (lưu ý: tham số này chỉ giữ các dòng cùng key ở cùng một phía, **không** phải stratify theo nhãn, nên muốn stratify thật thì tự viết) |
| Có hệ thống | Cứ mỗi n mẫu lấy 1 | `rows.Where((r, i) => i % step == 0)` |
| Theo cụm | Chọn ngẫu nhiên vài cụm, lấy toàn bộ cụm | |
| Theo trọng số | Xác suất chọn tỉ lệ với trọng số | Roulette-wheel trên tổng tích luỹ |

Lấy mẫu cũng dùng để xử lý **dữ liệu mất cân bằng** (oversample lớp thiểu số, undersample lớp đa số). **Chỉ lấy mẫu trên tập train**, không đụng tới tập test.

### 2.7 Biến đổi dữ liệu

**Chuẩn hoá (normalization):**

| Tên | Công thức | ML.NET |
|---|---|---|
| Simple feature scaling | x' = x / x_max | `NormalizeMaxAbs` (chia cho max \|x\|) |
| Min-Max | x' = (x − x_min) / (x_max − x_min), thuộc [0, 1] | `NormalizeMinMax` |
| Z-score | x' = (x − x̄) / s, với s = √(Σ(xᵢ − x̄)² / (n − 1)) | `NormalizeMeanVariance` |

> Môn học dùng độ lệch chuẩn **mẫu** (chia n−1) cho Z-score. Nếu cần khớp số với Excel/Sheets (`STDEV`) hoặc sklearn (`StandardScaler` chia n) thì kiểm tra lại mẫu số. Mặc định trong ML.NET, `NormalizeMinMax`/`NormalizeMeanVariance` có `fixZero: true` (giữ 0 → 0); đặt `fixZero: false` nếu muốn đúng công thức kinh điển.

**Mã hoá biến phân loại:**
- Label Encoding (sklearn `LabelEncoder`) tương ứng `mlContext.Transforms.Conversion.MapValueToKey("Label")`; đổi ngược bằng `MapKeyToValue`.
- One-Hot (sklearn `OneHotEncoder`) tương ứng `mlContext.Transforms.Categorical.OneHotEncoding("OutlookEncoded", "Outlook")`.
- Imputer (sklearn `SimpleImputer(strategy='mean')`) tương ứng `ReplaceMissingValues`.

**Rời rạc hoá (discretization):**
- **Equal-width binning**: độ rộng w = (max − min) / số_bin; bin = ⌊(x − min) / w⌋ (giá trị max đưa vào bin cuối).
- **Equal-frequency binning**: sắp xếp rồi chia đều số phần tử. Ví dụ tuổi {10,12,15,18,20,22,25,28,30} chia 3 bin: {10,12,15}, {18,20,22}, {25,28,30}.
- Sau khi chia bin, thay giá trị bằng mean/median/biên của bin (smoothing).
- Histogram analysis, natural partitioning (ngưỡng có nghĩa nghiệp vụ, ví dụ nhóm tuổi).
- ML.NET: `mlContext.Transforms.NormalizeBinning(col, maximumBinCount: 3)`.

**Phân cấp khái niệm** (concept hierarchy): thành phố → tỉnh → quốc gia, để khai phá ở nhiều mức trừu tượng.

---

## 3. Khai phá luật kết hợp (Bài 3 + bài tự luận) — ML.NET KHÔNG có, cần tự cài đặt

### 3.1 Khái niệm
- CSDL giao dịch D = {t1..tn}, mỗi giao dịch là một tập item. Một **k-itemset** là tập gồm k item.
- Luật **X → Y**: X, Y ≠ ∅; X, Y ⊂ I; X ∩ Y = ∅. X là tiền đề (antecedent), Y là hệ quả (consequent).
- **Luật mạnh**: support ≥ min_sup **và** confidence ≥ min_conf.
- Gồm 2 giai đoạn: (1) tìm tập phổ biến, (2) sinh luật mạnh.

### 3.2 Độ đo

| Độ đo | Công thức | Ý nghĩa |
|---|---|---|
| support(X → Y) | count(X ∪ Y) / \|D\| | Mức phổ biến, thuộc [0, 1] |
| confidence(X → Y) | support(X ∪ Y) / support(X) = P(Y\|X) | Độ tin cậy; **có hướng** |
| lift(X → Y) | confidence(X → Y) / support(Y) = support(X ∪ Y) / (support(X)·support(Y)) | >1: tương quan dương; =1: độc lập; <1: tương quan âm. **Đối xứng** |
| leverage | support(X ∪ Y) − support(X)·support(Y) | (mlxtend có; tuỳ chọn) |
| conviction | (1 − support(Y)) / (1 − confidence) | (mlxtend có; tuỳ chọn) |

Bài học từ bài tự luận:
- Đọc **lift trước** để loại quan hệ chỉ do cả hai item đều bán chạy; dùng **confidence** để quyết định hướng gợi ý (hai chiều của cùng một cặp có thể chênh nhau nhiều, ví dụ 0.90 so với 0.58).
- Support là **tỉ lệ**, nên khi lọc theo một lát cắt nhỏ (ví dụ một quốc gia) cần nâng min_support để ngưỡng vẫn ứng với một số giao dịch tối thiểu (ví dụ ≥ 15 hoá đơn). Quy đổi: `min_count = ceil(min_support × |D|)`.
- Tiền xử lý cho bài toán giỏ hàng: bỏ hoá đơn huỷ, số lượng/giá ≤ 0, mô tả rỗng, rồi IQR; sau đó **gom theo mã hoá đơn** để có ma trận nhị phân hoá đơn × sản phẩm (chỉ ghi có/không, bỏ số lượng).
- Sắp xếp kết quả theo một **thứ tự toàn phần** (lift ↓, confidence ↓, rồi chuỗi vế trái, chuỗi vế phải ↑) để output ổn định, không phụ thuộc thứ tự sinh luật.
- Kiểm chứng: Apriori và FP-Growth phải cho **cùng** tập phổ biến và tập luật (bài tự luận: 316 tập phổ biến, 84 luật trên 17.944 hoá đơn với min_sup=0.021, min_conf=0.41; FP-Growth nhanh hơn khoảng 9 lần). Rất nên dùng làm **unit test** cho cài đặt C#.

### 3.3 Apriori
**Tính chất Apriori (anti-monotone):** mọi tập con của tập phổ biến đều phổ biến; mọi tập cha của tập không phổ biến đều không phổ biến.

```
Apriori(D, minSup):
  L1 = {item | count(item) >= minCount}
  k = 2
  while L(k-1) ≠ ∅:
     Ck = join(L(k-1))          // ghép 2 tập (k-1) có chung (k-2) phần tử đầu (đã sắp xếp)
     Ck = prune(Ck)             // bỏ ứng viên có tập con (k-1) không thuộc L(k-1)
     đếm support của Ck bằng một lượt quét D
     Lk = {c ∈ Ck | count(c) >= minCount}
     k++
  return ∪ Lk

GenerateRules(frequent, minConf):
  for mỗi tập phổ biến I với |I| >= 2:
     for mỗi tập con khác rỗng S ⊂ I, S ≠ I:
        conf = support(I) / support(S)
        if conf >= minConf: xuất luật S → I\S  (kèm support(I), conf, lift = conf / support(I\S))
```

**Ví dụ kiểm thử (dùng làm unit test):**
```
t1 {Sữa, Bánh mì, Trứng, Phở}
t2 {Bánh mì, Bơ}
t3 {Sữa, Bánh mì, Bơ, Hành tây}
t4 {Sữa, Bánh mì, Bơ}
t5 {Bánh mì, Trứng}
min_support = 0.4, min_confidence = 0.8
```
- L1: Bánh mì 1.0, Sữa 0.6, Bơ 0.6, Trứng 0.4
- L2: {Sữa, Bánh mì} 0.6, {Sữa, Bơ} 0.4, {Bánh mì, Trứng} 0.4, {Bánh mì, Bơ} 0.6
- L3: {Sữa, Bánh mì, Bơ} 0.4
- Luật mạnh (đúng 4 luật, conf = 100%): {Sữa}→{Bánh mì}, {Trứng}→{Bánh mì}, {Bơ}→{Bánh mì}, {Sữa, Bơ}→{Bánh mì}

**Cài đặt C# tham khảo:**
```csharp
public sealed record Rule(string[] Antecedent, string[] Consequent, double Support, double Confidence, double Lift);

public static class Apriori
{
    // Itemset biểu diễn bằng mảng int đã sắp xếp; key chuỗi để tra cứu
    static string Key(IEnumerable<int> s) => string.Join(",", s);

    public static Dictionary<string, (int[] Items, int Count)> FrequentItemsets(List<HashSet<int>> tx, double minSupport)
    {
        int minCount = (int)Math.Ceiling(minSupport * tx.Count - 1e-9);
        var result = new Dictionary<string, (int[], int)>();
        // L1
        var counts = new Dictionary<int, int>();
        foreach (var t in tx) foreach (var i in t) counts[i] = counts.GetValueOrDefault(i) + 1;
        var Lk = counts.Where(kv => kv.Value >= minCount).Select(kv => new[] { kv.Key }).OrderBy(a => a[0]).ToList();
        foreach (var s in Lk) result[Key(s)] = (s, counts[s[0]]);

        while (Lk.Count > 0)
        {
            var prev = new HashSet<string>(Lk.Select(Key));
            var candidates = new List<int[]>();
            for (int a = 0; a < Lk.Count; a++)
                for (int b = a + 1; b < Lk.Count; b++)
                {
                    var x = Lk[a]; var y = Lk[b]; int k = x.Length;
                    if (!x.Take(k - 1).SequenceEqual(y.Take(k - 1))) continue;   // join
                    var c = x.Append(y[k - 1]).OrderBy(v => v).ToArray();
                    // prune: mọi tập con (k) phải thuộc L(k)
                    bool ok = Enumerable.Range(0, c.Length)
                        .All(skip => prev.Contains(Key(c.Where((_, idx) => idx != skip))));
                    if (ok) candidates.Add(c);
                }
            var next = new List<int[]>();
            foreach (var c in candidates)
            {
                int cnt = tx.Count(t => c.All(t.Contains));
                if (cnt >= minCount) { next.Add(c); result[Key(c)] = (c, cnt); }
            }
            Lk = next.OrderBy(Key, StringComparer.Ordinal).ToList();
        }
        return result;
    }

    public static List<Rule> Rules(Dictionary<string, (int[] Items, int Count)> freq, int n, double minConf, string[] names)
    {
        var rules = new List<Rule>();
        foreach (var (items, count) in freq.Values.Where(f => f.Items.Length >= 2))
        {
            int m = items.Length;
            for (int mask = 1; mask < (1 << m) - 1; mask++)   // mọi tập con khác rỗng, khác chính nó
            {
                var X = items.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
                var Y = items.Where((_, i) => (mask & (1 << i)) == 0).ToArray();
                double sXY = (double)count / n, sX = (double)freq[Key(X)].Count / n, sY = (double)freq[Key(Y)].Count / n;
                double conf = sXY / sX;
                if (conf >= minConf)
                    rules.Add(new Rule(X.Select(i => names[i]).ToArray(), Y.Select(i => names[i]).ToArray(), sXY, conf, conf / sY));
            }
        }
        return rules.OrderByDescending(r => r.Lift).ThenByDescending(r => r.Confidence)
                    .ThenBy(r => string.Join(", ", r.Antecedent.OrderBy(s => s)), StringComparer.Ordinal)
                    .ThenBy(r => string.Join(", ", r.Consequent.OrderBy(s => s)), StringComparer.Ordinal).ToList();
    }
}
```
> Tối ưu khi dữ liệu lớn (hàng nghìn item × hàng chục nghìn giao dịch): biểu diễn mỗi item bằng **bitset các giao dịch** (`System.Collections.BitArray` hoặc `ulong[]`), đếm support bằng AND + popcount (`BitOperations.PopCount`); giới hạn `maxLen` (bài tự luận dùng `max_len=5`). Dùng `<` hoặc `>=` nhất quán với mlxtend (mlxtend giữ itemset có support **≥** min_support).

### 3.4 FP-Growth
Không sinh ứng viên, chỉ quét dữ liệu 2 lượt.

```
Bước 1 — Dựng FP-tree:
  1.1 Đếm support từng item, bỏ item < minCount.
  1.2 Với mỗi giao dịch: giữ item phổ biến, sắp theo support giảm dần
      (hoà thì sắp theo một khoá cố định, ví dụ tên, để cây xác định).
  1.3 Chèn từng giao dịch đã sắp vào cây từ gốc null: nếu nút con trùng item thì count++,
      ngược lại tạo nút mới. Duy trì header table: item → danh sách liên kết các nút của item đó.

Bước 2 — Khai phá (đệ quy), duyệt item từ ít phổ biến nhất:
  FPGrowth(tree, suffix):
    for item trong header (support tăng dần):
       newSet = {item} ∪ suffix ; xuất newSet với support = tổng count các nút của item
       conditional pattern base = với mỗi nút của item: đường đi từ cha của nút lên gốc, kèm count của nút
       dựng conditional FP-tree từ pattern base (bỏ item < minCount)
       nếu cây không rỗng: FPGrowth(condTree, newSet)

Bước 3 — Sinh luật giống Apriori.
```

Ví dụ: cùng 5 giao dịch trên, thứ tự Bánh mì > Sữa > Bơ > Trứng. FP-tree:
```
null
└─ Bánh mì:5
   ├─ Sữa:3
   │  ├─ Trứng:1
   │  └─ Bơ:2
   ├─ Bơ:1
   └─ Trứng:1
```
Pattern base của Trứng là {[Bánh mì, Sữa]:1, [Bánh mì]:1}, cho ra {Bánh mì, Trứng} = 0.4. Pattern base của Bơ là {[Bánh mì]:1, [Bánh mì, Sữa]:2}, cho ra {Bánh mì, Bơ} 0.6, {Sữa, Bơ} 0.4, {Bánh mì, Sữa, Bơ} 0.4. Kết quả phải trùng với Apriori.

```csharp
sealed class FpNode
{
    public int Item; public int Count; public FpNode? Parent;
    public Dictionary<int, FpNode> Children = new();
}
// Header: Dictionary<int, List<FpNode>>. Chèn transaction đã sắp:
static void Insert(FpNode root, IReadOnlyList<int> items, int count, Dictionary<int, List<FpNode>> header)
{
    var node = root;
    foreach (var it in items)
    {
        if (!node.Children.TryGetValue(it, out var child))
        {
            child = new FpNode { Item = it, Parent = node };
            node.Children[it] = child;
            (header.TryGetValue(it, out var l) ? l : header[it] = new()).Add(child);
        }
        child.Count += count;
        node = child;
    }
}
// Khai phá: với mỗi item, tạo pattern base bằng cách đi ngược Parent từ mỗi nút trong header[item],
// rồi gọi lại Build + Mine trên danh sách (path, count) đó.
```

### 3.5 Sử dụng luật đã khai phá (gợi ý sản phẩm)
1. **Lưu** luật ra CSV/JSON (antecedents, consequents dạng chuỗi nối bằng ", "; support; confidence; lift). Trong C#: `System.Text.Json` hoặc CsvHelper.
2. **Dùng**: với giỏ hàng hiện tại B, lấy các luật có `Antecedent ⊆ B` và `Consequent ⊄ B`, gợi ý các item thuộc `Consequent \ B`, xếp theo confidence (hoặc lift).
3. Thực tế (bài tự luận): chỉ gợi ý mạnh khi giỏ đã chứa đủ vế trái nhiều item (confidence cao), còn chiều ngược lại thì chỉ "hiển thị cả bộ để tham khảo".

```csharp
static IEnumerable<(string Item, double Score)> Recommend(ISet<string> basket, IEnumerable<Rule> rules, int top = 5) =>
    rules.Where(r => r.Antecedent.All(basket.Contains))
         .SelectMany(r => r.Consequent.Where(c => !basket.Contains(c)).Select(c => (c, r.Confidence)))
         .GroupBy(t => t.c).Select(g => (g.Key, g.Max(t => t.Confidence)))
         .OrderByDescending(t => t.Item2).Take(top);
```

---

## 4. Phân lớp dữ liệu (Bài 4)

- **Học có giám sát**: dữ liệu (x, y) với x là đặc trưng, y là nhãn; học ánh xạ f: X → Y. Phân lớp (nhãn rời rạc) và hồi quy (giá trị liên tục).
- **Không giám sát**: không có nhãn (phân cụm, luật kết hợp). **Bán giám sát**: chỉ một phần có nhãn.

### 4.1 Cây quyết định
- Gồm nút trong (kiểm tra thuộc tính), nhánh (giá trị/kết quả), lá (nhãn lớp).
- **Huấn luyện** (đệ quy, top-down): tất cả mẫu ở gốc; tại mỗi nút chọn thuộc tính tốt nhất theo **Information Gain / Entropy** (ID3, C4.5) hoặc **Gini** (CART); chia dữ liệu theo thuộc tính đó.
- **Điều kiện dừng**: mọi mẫu cùng lớp; hết thuộc tính (khi đó lấy lớp đa số); đạt max_depth hoặc min_samples.
- **Tỉa cây** (pruning) để tránh overfitting.
- **Dự đoán**: đi từ gốc theo kết quả kiểm tra tới lá, nhãn của lá là kết quả.

Công thức (bài giảng nêu tên, công thức chuẩn bổ sung tại đây):
- Entropy(S) = − Σ_c p_c · log₂ p_c
- Gain(S, A) = Entropy(S) − Σ_v (|S_v| / |S|) · Entropy(S_v)
- C4.5 dùng GainRatio = Gain / SplitInfo, với SplitInfo = − Σ_v (|S_v| / |S|) · log₂(|S_v| / |S|)
- Gini(S) = 1 − Σ_c p_c²; CART chọn phép chia nhị phân có Gini có trọng số nhỏ nhất.

Các biến thể: **ID3** (Information Gain, thuộc tính rời rạc), **C4.5/J48** (rời rạc + liên tục, có tỉa), **CART** (Gini, phân lớp và hồi quy, cây nhị phân), **Random Forest** (nhiều cây trên mẫu bootstrap và tập con thuộc tính ngẫu nhiên, bầu chọn đa số; ít overfitting).

**Dữ liệu kiểm thử Play Golf** (14 mẫu: 9 Yes / 5 No, nên Entropy gốc ≈ 0.940; Outlook có Gain lớn nhất ≈ 0.247 nên được chọn làm gốc):

| Outlook | Temp | Humidity | Windy | Play |
|---|---|---|---|---|
| Rainy | Hot | High | False | No |
| Rainy | Hot | High | True | No |
| Overcast | Hot | High | False | Yes |
| Sunny | Mild | High | False | Yes |
| Sunny | Cool | Normal | False | Yes |
| Sunny | Cool | Normal | True | No |
| Overcast | Cool | Normal | True | Yes |
| Rainy | Mild | High | False | No |
| Rainy | Cool | Normal | False | Yes |
| Sunny | Mild | Normal | False | Yes |
| Rainy | Mild | Normal | True | Yes |
| Overcast | Mild | High | True | Yes |
| Overcast | Hot | Normal | False | Yes |
| Sunny | Mild | High | True | No |

Cây kỳ vọng (ID3): Outlook = Overcast cho Yes; Outlook = Sunny thì xét Windy (False cho Yes, True cho No); Outlook = Rainy thì xét Humidity (High cho No, Normal cho Yes). Kiểm tra: [Sunny, Cool, High, False] cho Yes; [Rainy, Hot, High, False] cho No.

**Trong ML.NET:** không có trainer "một cây quyết định đơn" kiểu ID3/CART. Các lựa chọn:
- `mlContext.BinaryClassification.Trainers.FastForest()` / `MulticlassClassification` qua `OneVersusAll(FastForest)`: Random Forest (gói `Microsoft.ML.FastTree`).
- `FastTree`: gradient boosted trees.
- Gần với "một cây": `FastTree(numberOfTrees: 1, numberOfLeaves: ..., minimumExampleCountPerLeaf: ...)` (vẫn là cây hồi quy boosting, không phải ID3).
- Nếu bài toán **yêu cầu đúng ID3/C4.5/CART** hoặc cần in luật của cây (tương tự `export_text` của sklearn) thì **tự cài đặt** theo công thức trên (Accord.NET từng có `C45Learning`/`ID3Learning` nhưng đã ngừng phát triển, không nên dùng cho code mới).

```csharp
// ID3 tối giản cho thuộc tính phân loại
sealed class TreeNode { public string? Attr; public Dictionary<string, TreeNode> Kids = new(); public string? Label; }

static double Entropy(IEnumerable<string> labels)
{
    var arr = labels.ToArray();
    return arr.GroupBy(x => x).Sum(g => { double p = (double)g.Count() / arr.Length; return -p * Math.Log2(p); });
}

static TreeNode Id3(List<Dictionary<string, string>> rows, List<string> attrs, string target)
{
    var labels = rows.Select(r => r[target]).ToList();
    string majority = labels.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
    if (labels.Distinct().Count() == 1 || attrs.Count == 0) return new TreeNode { Label = majority };
    double baseH = Entropy(labels);
    string best = attrs.OrderByDescending(a => baseH - rows.GroupBy(r => r[a])
        .Sum(g => (double)g.Count() / rows.Count * Entropy(g.Select(r => r[target])))).First();
    var node = new TreeNode { Attr = best, Label = majority };   // Label = fallback cho giá trị chưa gặp
    foreach (var g in rows.GroupBy(r => r[best]))
        node.Kids[g.Key] = Id3(g.ToList(), attrs.Where(a => a != best).ToList(), target);
    return node;
}

static string Predict(TreeNode n, IReadOnlyDictionary<string, string> x) =>
    n.Attr is null ? n.Label! : n.Kids.TryGetValue(x[n.Attr], out var k) ? Predict(k, x) : n.Label!;
```

### 4.2 SVM (Support Vector Machine)
- Tìm **siêu phẳng** w·x + b = 0 phân tách hai lớp với **lề (margin) lớn nhất**; khoảng cách lề là 2/‖w‖. Các điểm nằm sát lề là **support vectors**.
- Ví dụ một chiều (cân nặng → béo phì): ngưỡng nên đặt **chính giữa** hai điểm gần nhau nhất của hai lớp (63 và 85 cho ngưỡng 74), không đặt tuỳ ý (ví dụ 70).
- **Hard margin**: không cho phép lỗi, nhạy với ngoại lai. **Soft margin**: cho phép một số lỗi, điều khiển bằng tham số C (sklearn) / λ (ML.NET; λ lớn tương ứng regularization mạnh hơn, tức C nhỏ).
  - Bài toán soft margin: min ½‖w‖² + C·Σ ξᵢ, với yᵢ(w·xᵢ + b) ≥ 1 − ξᵢ, ξᵢ ≥ 0.
- **Phi tuyến**: ánh xạ φ(x) lên không gian nhiều chiều hơn (ví dụ x ↦ (x, x²)) để có thể phân tách tuyến tính.
- **Kernel trick**: K(x, x') = ⟨φ(x), φ(x')⟩, tính trực tiếp mà không cần ánh xạ. Các kernel thông dụng: linear x·x'; polynomial (γ x·x' + r)^d; RBF exp(−γ‖x − x'‖²); sigmoid tanh(γ x·x' + r).
- **Luôn chuẩn hoá đặc trưng** trước khi dùng SVM.

**Trong ML.NET:**
- `mlContext.BinaryClassification.Trainers.LinearSvm(labelColumnName, featureColumnName, numberOfIterations)`: SVM tuyến tính (nhị phân).
- `LdSvm` (Local Deep SVM): xấp xỉ phi tuyến. ML.NET **không có SVM kernel RBF đầy đủ** như LibSVM. Cần kernel thật thì cân nhắc thư viện LibSVM bản .NET, hoặc xấp xỉ bằng `ApproximatedKernelMap` (Random Fourier Features, kernel Gaussian) rồi đưa vào `LinearSvm`:
```csharp
var pipeline = mlContext.Transforms.Concatenate("Features", featureCols)
    .Append(mlContext.Transforms.NormalizeMeanVariance("Features"))
    .Append(mlContext.Transforms.ApproximatedKernelMap("Features", rank: 1000))   // ~ RBF
    .Append(mlContext.BinaryClassification.Trainers.LinearSvm());
```

### 4.3 Đa lớp: One-vs-Rest (OvR / OvA)
1. Với mỗi lớp c: tạo bộ dữ liệu nhị phân (c là positive, còn lại là negative).
2. Huấn luyện một bộ phân lớp nhị phân cho mỗi lớp (SVM, Logistic Regression...).
3. Dự đoán: chạy tất cả mô hình, chọn lớp có **điểm (score) hoặc xác suất cao nhất**.

```csharp
var pipeline = mlContext.Transforms.Conversion.MapValueToKey("Label")
    .Append(mlContext.Transforms.Concatenate("Features", featureCols))
    .Append(mlContext.Transforms.NormalizeMinMax("Features"))
    .Append(mlContext.MulticlassClassification.Trainers.OneVersusAll(
        mlContext.BinaryClassification.Trainers.LinearSvm()))
    .Append(mlContext.Transforms.Conversion.MapKeyToValue("PredictedLabel"));
```

---

## 5. Phân cụm dữ liệu (Bài 5)

### 5.1 K-Means
```
Input: K, {x1..xn}
1. Khởi tạo ngẫu nhiên K tâm c1..cK
2. Lặp tới khi hội tụ (không điểm nào đổi cụm) hoặc đạt maxIter:
   2.1 Gán mỗi xi vào cụm của tâm gần nhất (khoảng cách Euclid)
   2.2 Cập nhật cj = trung bình các xi trong cụm j
```
- **Hàm mục tiêu**: J = Σᵢ ‖xᵢ − c_{cụm(i)}‖² (tổng bình phương khoảng cách tới tâm, còn gọi WCSS/inertia).
- **Tránh cực trị địa phương**: chạy L lần (ví dụ L = 100) với khởi tạo khác nhau, chọn lần có **J nhỏ nhất**. (ML.NET dùng khởi tạo k-means++ / k-means|| để giảm vấn đề này.)
- **Chọn K**: trực quan hoá; **Elbow** (vẽ J theo K, chọn điểm "khuỷu tay" nơi J ngừng giảm mạnh); theo nhu cầu nghiệp vụ (ví dụ 60 sinh viên chia nhóm cố định thì K cố định).
- Ưu điểm: đơn giản. Nhược điểm: phải biết K trước, chi phí lớn khi n và K lớn, nhạy với khởi tạo, chỉ tìm được cụm dạng "cầu", nhạy với thang đo nên **phải chuẩn hoá**.

```csharp
// ML.NET (theo tutorial Iris k-means của Microsoft Learn mà bài giảng tham chiếu)
var pipeline = mlContext.Transforms.Concatenate("Features", "SepalLength", "SepalWidth", "PetalLength", "PetalWidth")
    .Append(mlContext.Transforms.NormalizeMinMax("Features"))
    .Append(mlContext.Clustering.Trainers.KMeans("Features", numberOfClusters: 3));
var model = pipeline.Fit(data);
// Output: PredictedLabel (uint, cụm 1..K), Score (float[] khoảng cách tới từng tâm)
var metrics = mlContext.Clustering.Evaluate(model.Transform(data), scoreColumnName: "Score", featureColumnName: "Features");
// metrics.AverageDistance (~ J/n), metrics.DaviesBouldinIndex, metrics.NormalizedMutualInformation (cần Label)

// Elbow: lặp K = 1..10, ghi AverageDistance, rồi tìm khuỷu tay
```

### 5.2 DBSCAN — ML.NET KHÔNG có, cần tự cài đặt
- **Tham số**: ε (bán kính lân cận), MinPts (số điểm tối thiểu trong vùng ε).
- **Core point**: có ≥ MinPts điểm trong vùng ε (theo pseudo-code gốc, regionQuery **bao gồm chính điểm đó**).
- **Density-reachable**: p nằm trong vùng ε của q và q là core point (mở rộng theo chuỗi).
- **Density-connected**: p1 và p2 cùng density-reachable từ một điểm q.
- Điểm không thuộc cụm nào là **nhiễu (NOISE)**. Tìm được cụm hình dạng bất kỳ và không cần biết trước K.

Mã giả (Ester et al., 1996):
```
DBSCAN(Points, Eps, MinPts):
  ClusterId = nextId(NOISE)
  for each Point in Points:
    if Point.ClId == UNCLASSIFIED:
      if ExpandCluster(Points, Point, ClusterId, Eps, MinPts):
        ClusterId = nextId(ClusterId)

ExpandCluster(Points, Point, ClId, Eps, MinPts):
  seeds = regionQuery(Point, Eps)
  if seeds.size < MinPts: Point.ClId = NOISE; return false
  gán ClId cho mọi điểm trong seeds; seeds.remove(Point)
  while seeds not empty:
    cur = seeds.first()
    result = regionQuery(cur, Eps)
    if result.size >= MinPts:
      for r in result:
        if r.ClId in {UNCLASSIFIED, NOISE}:
          if r.ClId == UNCLASSIFIED: seeds.append(r)
          r.ClId = ClId
    seeds.remove(cur)
  return true
```

```csharp
public static int[] Dbscan(double[][] X, double eps, int minPts)
{
    const int UNCLASSIFIED = -2, NOISE = -1;
    int n = X.Length; var label = Enumerable.Repeat(UNCLASSIFIED, n).ToArray();
    double eps2 = eps * eps;
    List<int> Region(int p)
    {
        var res = new List<int>();
        for (int j = 0; j < n; j++)
        {
            double s = 0; for (int d = 0; d < X[p].Length; d++) { double t = X[p][d] - X[j][d]; s += t * t; }
            if (s <= eps2) res.Add(j);          // bao gồm chính p
        }
        return res;
    }
    int cid = 0;
    for (int i = 0; i < n; i++)
    {
        if (label[i] != UNCLASSIFIED) continue;
        var seeds = Region(i);
        if (seeds.Count < minPts) { label[i] = NOISE; continue; }
        foreach (var s in seeds) label[s] = cid;
        var queue = new Queue<int>(seeds.Where(s => s != i));
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            var res = Region(cur);
            if (res.Count < minPts) continue;
            foreach (var r in res)
                if (label[r] == UNCLASSIFIED || label[r] == NOISE)
                {
                    if (label[r] == UNCLASSIFIED) queue.Enqueue(r);
                    label[r] = cid;
                }
        }
        cid++;
    }
    return label;   // -1 = nhiễu, 0..cid-1 = cụm
}
```
> Độ phức tạp O(n²) với regionQuery tuyến tính; dữ liệu lớn thì dùng KD-tree hoặc grid index.

**Chọn tham số:**
- MinPts ≈ **số chiều + 1** (dữ liệu nhiều nhiễu thì chọn lớn hơn).
- ε: dùng **k-distance plot** (với mỗi điểm tính khoảng cách tới láng giềng thứ k = MinPts, sắp giảm dần, vẽ đồ thị, chọn ε tại "khuỷu tay"), kết hợp kiến thức nghiệp vụ và thử nghiệm.
- ε tăng thì cụm to hơn và ít cụm hơn; ε giảm thì nhiều cụm nhỏ và nhiều nhiễu. Kết quả rất nhạy với cả hai tham số. **Chuẩn hoá dữ liệu** trước.

---

## 6. Đánh giá mô hình (Bài 4.6–4.7, Bài 6.1)

### 6.1 Ma trận nhầm lẫn (nhị phân)
Bài giảng trình bày **hàng = dự đoán, cột = thực tế**:

| | Thực tế Positive | Thực tế Negative |
|---|---|---|
| **Dự đoán Positive** | TP | FP |
| **Dự đoán Negative** | FN | TN |

> ⚠️ ML.NET `ConfusionMatrix` (và sklearn) dùng **hàng = thực tế (truth), cột = dự đoán**. Đừng nhầm hướng khi in hoặc so sánh với tài liệu môn học.

### 6.2 Công thức

| Độ đo | Công thức | Dùng khi | ML.NET (`BinaryClassificationMetrics`) |
|---|---|---|---|
| Accuracy | (TP + TN) / (TP + TN + FP + FN) | Dữ liệu cân bằng | `Accuracy` |
| Error rate | 1 − Accuracy | | tự tính |
| Precision | TP / (TP + FP) | Cần tránh báo nhầm positive | `PositivePrecision` |
| Recall = Sensitivity = TPR | TP / (TP + FN) | Không được bỏ sót positive (bệnh, gian lận) | `PositiveRecall` |
| Specificity = TNR | TN / (TN + FP) | Tránh báo động nhầm | `NegativeRecall` |
| FPR | FP / (FP + TN) = 1 − Specificity | Trục x của ROC | tự tính |
| F1 | 2·P·R / (P + R) | Dữ liệu mất cân bằng | `F1Score` |
| Fβ | (1 + β²)·P·R / (β²·P + R) | β > 1 ưu tiên Recall, β < 1 ưu tiên Precision | tự tính |
| ROC / AUC | Đường TPR theo FPR khi quét ngưỡng; AUC càng gần 1 càng tốt | So sánh mô hình độc lập ngưỡng | `AreaUnderRocCurve` |

ROC: (1) với mỗi ngưỡng quyết định tính (FPR, TPR); (2) vẽ các điểm; (3) nối các điểm. Đường càng gần góc trên trái thì càng tốt. AUC có thể tính bằng quy tắc hình thang.

Đa lớp (`MulticlassClassificationMetrics`): `MicroAccuracy`, `MacroAccuracy`, `LogLoss`, `PerClassLogLoss`, `ConfusionMatrix`. Precision/Recall/F1 theo từng lớp thì tự tính từ confusion matrix (one-vs-rest).

```csharp
public sealed record BinaryCounts(int TP, int FP, int FN, int TN)
{
    public double Accuracy => (double)(TP + TN) / (TP + TN + FP + FN);
    public double Precision => TP + FP == 0 ? 0 : (double)TP / (TP + FP);
    public double Recall => TP + FN == 0 ? 0 : (double)TP / (TP + FN);
    public double Specificity => TN + FP == 0 ? 0 : (double)TN / (TN + FP);
    public double F(double beta = 1) { double p = Precision, r = Recall, b2 = beta * beta;
        return p + r == 0 ? 0 : (1 + b2) * p * r / (b2 * p + r); }
}

static double RocAuc(double[] scores, bool[] labels)
{
    var pts = new List<(double fpr, double tpr)> { (0, 0) };
    int P = labels.Count(l => l), N = labels.Length - P, tp = 0, fp = 0;
    foreach (var g in scores.Select((s, i) => (s, l: labels[i])).GroupBy(t => t.s).OrderByDescending(g => g.Key))
    {
        foreach (var t in g) if (t.l) tp++; else fp++;
        pts.Add(((double)fp / N, (double)tp / P));
    }
    double auc = 0;
    for (int i = 1; i < pts.Count; i++) auc += (pts[i].fpr - pts[i - 1].fpr) * (pts[i].tpr + pts[i - 1].tpr) / 2;
    return auc;
}
```

### 6.3 K-Fold Cross Validation
1. Chọn k (5 hoặc 10).
2. Chia D thành k fold bằng nhau (nên **stratified** để giữ tỉ lệ lớp, xáo trộn với `random_state` hay seed cố định).
3. Lặp k lần: huấn luyện trên k−1 fold, đánh giá trên fold còn lại, lưu metric.
4. **Lấy trung bình** các metric (kèm độ lệch chuẩn).

Ví dụ: 100 mẫu, k = 5 thì mỗi lần train 80 mẫu, validate 20 mẫu.

```csharp
var cv = mlContext.BinaryClassification.CrossValidate(data, pipeline, numberOfFolds: 5, labelColumnName: "Label", seed: 42);
double meanAcc = cv.Average(f => f.Metrics.Accuracy);
double stdAcc = Math.Sqrt(cv.Average(f => Math.Pow(f.Metrics.Accuracy - meanAcc, 2)));
// Mỗi phần tử cv[i] có .Model (ITransformer) và .ScoredHoldOutSet
```
> Code Python trong bài giảng chọn "model của fold có accuracy cao nhất". Về chuẩn mực, CV dùng để **ước lượng hiệu năng / chọn siêu tham số**; mô hình cuối cùng nên được **huấn luyện lại trên toàn bộ tập train** với cấu hình đã chọn. Nên giữ cách làm chuẩn này, trừ khi codebase yêu cầu khác.

### 6.4 Độ đo chất lượng phân cụm

| Độ đo | Ý nghĩa | Cách tính |
|---|---|---|
| Homogeneity (đồng nhất) | Mỗi cụm chỉ chứa một loại nhãn | Tỉ lệ đối tượng trong cụm có cùng nhãn (đơn giản: purity = Σ_cụm max_nhãn count / n) |
| Completeness (đầy đủ) | Các đối tượng cùng nhãn nằm chung một cụm | Tỉ lệ đối tượng cùng nhãn nằm trong cụm chiếm đa số của nhãn đó |
| Centroid distance | Độ chụm của cụm | Khoảng cách trung bình từ các điểm tới tâm cụm (ML.NET: `AverageDistance`) |
| Diameter | Độ trải của cụm | Khoảng cách lớn nhất giữa hai điểm trong cụm |
| **Silhouette** | Cân bằng giữa chụm và tách | s(i) = (b − a) / max(a, b), thuộc [−1, 1]; a = khoảng cách trung bình tới các điểm cùng cụm, b = khoảng cách trung bình tới cụm gần nhất khác. Điểm thuộc cụm chỉ có 1 phần tử thì s = 0. Lấy trung bình trên mọi điểm |

ML.NET có `DaviesBouldinIndex` (càng nhỏ càng tốt) và `NormalizedMutualInformation` (cần nhãn), nhưng **không có Silhouette**, nên phải tự viết:
```csharp
static double Silhouette(double[][] X, int[] label)   // bỏ qua nhiễu (label < 0) nếu là DBSCAN
{
    double Dist(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());
    var idx = Enumerable.Range(0, X.Length).Where(i => label[i] >= 0).ToArray();
    var clusters = idx.GroupBy(i => label[i]).ToDictionary(g => g.Key, g => g.ToArray());
    double total = 0;
    foreach (var i in idx)
    {
        var own = clusters[label[i]];
        if (own.Length == 1) continue;  // s = 0
        double a = own.Where(j => j != i).Average(j => Dist(X[i], X[j]));
        double b = clusters.Where(c => c.Key != label[i]).Min(c => c.Value.Average(j => Dist(X[i], X[j])));
        total += (b - a) / Math.Max(a, b);
    }
    return total / idx.Length;
}
```

---

## 7. Tích hợp mô hình vào ứng dụng .NET (Bài 6.2)

### 7.1 Các thành phần ML.NET
| Thành phần | Vai trò |
|---|---|
| `MLContext` | Điểm vào chung: `Data`, `Transforms`, `BinaryClassification`, `MulticlassClassification`, `Regression`, `Clustering`, `Ranking`, `AnomalyDetection`, `Model`... Tạo với `new MLContext(seed: 42)` để kết quả tái lập được |
| `IDataView` | Bảng dữ liệu lazy, theo cột |
| `IEstimator<TTransformer>` | Bước chưa huấn luyện (transform hoặc trainer); nối bằng `.Append(...)` thành pipeline |
| `ITransformer` | Kết quả của `estimator.Fit(data)`: mô hình đã huấn luyện, dùng `.Transform(data)` |
| `PredictionEngine<TIn,TOut>` | Dự đoán từng mẫu. **Không thread-safe** |
| `PredictionEnginePool` | (gói `Microsoft.Extensions.ML`) dùng trong ASP.NET Core, thread-safe |

Nhóm trainer của ML.NET (theo bài giảng): Regression, Classification, Clustering, Ranking, Anomaly Detection, Recommendation, Time Series, Text, Image, custom. Có thể nhập mô hình ONNX/TensorFlow.

Các hàm chính (lưu ý vị trí thật trong API, vì bài giảng liệt kê gộp vào "MLContext"):
- `mlContext.Data.LoadFromTextFile<T>(path, separatorChar, hasHeader, allowQuoting)`
- `mlContext.Data.LoadFromEnumerable(list)`
- `mlContext.Data.CreateDatabaseLoader<T>().Load(dbSource)` (LoadFromDatabase)
- `mlContext.Data.TrainTestSplit(data, testFraction: 0.2, seed: 42)` trả về `.TrainSet` và `.TestSet`
- `pipeline.Fit(trainData)` trả về `ITransformer`; `model.Transform(data)` trả về `IDataView`
- `mlContext.<Task>.Evaluate(predictions)` trả về `<Task>Metrics`
- `mlContext.Model.Save(model, trainData.Schema, "model.zip")` / `mlContext.Model.Load("model.zip", out var schema)`
- `mlContext.Transforms.*`: `Categorical`, `Conversion`, `FeatureSelection`, `Text`, `Normalize*`, `Concatenate`, `ReplaceMissingValues`...

### 7.2 Quy trình Code-First (7 bước)
```csharp
using Microsoft.ML;
using Microsoft.ML.Data;

public class InputRow
{
    [LoadColumn(0)] public string Outlook { get; set; } = "";
    [LoadColumn(1)] public string Temp { get; set; } = "";
    [LoadColumn(2)] public string Humidity { get; set; } = "";
    [LoadColumn(3)] public string Windy { get; set; } = "";
    [LoadColumn(4), ColumnName("Label")] public bool PlayGolf { get; set; }
}
public class Prediction
{
    [ColumnName("PredictedLabel")] public bool PlayGolf { get; set; }
    public float Probability { get; set; }
    public float Score { get; set; }
}

var ml = new MLContext(seed: 42);
// 1. Nạp dữ liệu
IDataView data = ml.Data.LoadFromTextFile<InputRow>("playgolf.csv", separatorChar: ',', hasHeader: true);
var split = ml.Data.TrainTestSplit(data, testFraction: 0.2, seed: 42);
// 2. Pipeline: tiền xử lý + thuật toán
string[] cats = { "Outlook", "Temp", "Humidity", "Windy" };
var pipeline = ml.Transforms.Categorical.OneHotEncoding(cats.Select(c => new InputOutputColumnPair(c, c)).ToArray())
    .Append(ml.Transforms.Concatenate("Features", cats))
    .Append(ml.BinaryClassification.Trainers.FastForest(numberOfTrees: 50));
// 3. Huấn luyện
ITransformer model = pipeline.Fit(split.TrainSet);
// 4. Đánh giá
var m = ml.BinaryClassification.EvaluateNonCalibrated(model.Transform(split.TestSet));
Console.WriteLine($"Acc={m.Accuracy:F3} F1={m.F1Score:F3} AUC={m.AreaUnderRocCurve:F3}");
Console.WriteLine(m.ConfusionMatrix.GetFormattedConfusionTable());
// 5. Lưu mô hình (cả pipeline tiền xử lý)
ml.Model.Save(model, split.TrainSet.Schema, "model.zip");
// 6. Nạp lại mô hình
var loaded = ml.Model.Load("model.zip", out _);
// 7. Dự đoán
var engine = ml.Model.CreatePredictionEngine<InputRow, Prediction>(loaded);
var p = engine.Predict(new InputRow { Outlook = "Rainy", Temp = "Mild", Humidity = "Normal", Windy = "False" });
```
> FastForest là trainer **không calibrated** nên dùng `EvaluateNonCalibrated` và không có cột `Probability` thật; với `SdcaLogisticRegression`/`LbfgsLogisticRegression` thì dùng `Evaluate` và có `Probability`. Nhãn dạng chuỗi cho phân lớp nhị phân phải đổi sang `bool`; đa lớp thì dùng `MapValueToKey("Label")`.

### 7.3 Chế độ GUI: ML.NET Model Builder
Visual Studio: Project > Add > Machine Learning Model, rồi chọn Scenario, môi trường (Local/Azure), dữ liệu, Train (AutoML tự thử thuật toán), Evaluate, và sinh code + `.mbconfig` + `.zip`. Code sinh ra có lớp `ModelInput`/`ModelOutput` và hàm `Predict`. AutoML cũng dùng được qua code (`Microsoft.ML.AutoML`) hoặc CLI (`mlnet`).

### 7.4 Kiến trúc client–server (mobile / đa nền tảng)
```
[Web / Mobile client] --HTTP(JSON)--> [API Server]
                                          ├─ 1.1 Tiền xử lý dữ liệu thô (giống lúc train)
                                          ├─ 1.2 Nạp mô hình từ kho lưu trữ (model.zip)
                                          └─ 2   Predict
                                     <--- kết quả dự đoán (JSON)
```
ASP.NET Core minimal API:
```csharp
builder.Services.AddPredictionEnginePool<InputRow, Prediction>()
       .FromFile(modelName: "golf", filePath: "model.zip", watchForChanges: true);
app.MapPost("/predict", (PredictionEnginePool<InputRow, Prediction> pool, InputRow input)
    => pool.Predict("golf", input));
```

### 7.5 Đối chiếu với nền tảng khác (để hiểu code gốc nếu gặp)
- Python: `joblib.dump(model, file)` / `joblib.load(file)`; web dùng Flask; desktop dùng PyQt.
- Java + Weka: `weka.core.SerializationHelper.write(path, model)` / `read(path)` rồi ép kiểu (ví dụ `SMO` cho SVM) và `classifyInstance(...)`.
- Mô hình huấn luyện bằng Python có thể chuyển sang **ONNX** (`skl2onnx`) và chạy trong .NET bằng `Microsoft.ML.OnnxRuntime` hoặc `ml.Transforms.ApplyOnnxModel(...)`.

---

## 8. Checklist cho agent khi viết code

1. Xác định loại bài toán và metric chính trước khi code (F1 hoặc Recall cho dữ liệu lệch, không chỉ dùng Accuracy).
2. Chia train/test **trước** mọi bước fit (scaler, imputer, encoder, sampling); cố định `seed`.
3. Gom tiền xử lý và trainer vào **một pipeline ML.NET** rồi lưu một file `.zip`.
4. Chuẩn hoá đặc trưng cho các thuật toán dùng khoảng cách hoặc lề (K-Means, DBSCAN, SVM, PCA). Cây quyết định không cần.
5. Xử lý thiếu: mean (đối xứng), median (lệch), theo lớp nếu có nhãn; xoá dòng khi cột bắt buộc bị thiếu.
6. Ngoại lai: luật nghiệp vụ trước, IQR (1.5×) sau.
7. Luật kết hợp, DBSCAN, Silhouette, Chi-square, Specificity, Fβ: **tự cài đặt**, có unit test bằng ví dụ trong tài liệu này (5 giao dịch Sữa/Bánh mì..., Play Golf).
8. Báo cáo CV bằng trung bình ± độ lệch chuẩn; mô hình cuối huấn luyện lại trên toàn bộ train.
9. `PredictionEngine` không thread-safe; trong web dùng `PredictionEnginePool`.
10. Kết quả sắp xếp theo thứ tự xác định (deterministic) để test ổn định.
