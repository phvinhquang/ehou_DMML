using PhanKhuc.Data;

namespace PhanKhuc.Cluster;

/// <summary>Phép biến đổi đặc trưng; mọi tham số học ở mốc khớp mô hình và được lưu cùng mô hình.</summary>
public sealed record Preprocess
{
    public required string FeatureSet { get; init; }
    public required string Transform { get; init; }
    public required int[] Columns { get; init; }
    public double[] Low { get; init; } = [];
    public double[] High { get; init; } = [];
    public double[] Mean { get; init; } = [];
    public double[] Deviation { get; init; } = [];
    public double[][] Grid { get; init; } = [];
    public double[][] Components { get; init; } = [];

    public static readonly string[] FeatureSets = ["rfm", "hanhvi", "pca"];
    public static readonly string[] Transforms = ["logz", "rank"];

    public static int[] ColumnsOf(string featureSet) => featureSet switch
    {
        "rfm" => [0, 1, 2],
        "hanhvi" or "pca" => Enumerable.Range(0, Snapshot.Names.Length).ToArray(),
        _ => throw new ArgumentException($"Bộ đặc trưng không hỗ trợ: {featureSet}"),
    };

    public static Preprocess Fit(IReadOnlyList<double[]> raw, string featureSet, string transform, Config config, int[]? columns = null)
    {
        if (raw.Count < 2) throw new ArgumentException("Cần ít nhất hai khách để khớp phép biến đổi.");
        columns ??= ColumnsOf(featureSet);
        var d = columns.Length;
        Preprocess model;
        if (transform == "rank")
        {
            var grid = columns.Select(c =>
            {
                var sorted = raw.Select(r => r[c]).OrderBy(v => v).ToArray();
                return Enumerable.Range(0, 101).Select(q => Quantile(sorted, q / 100.0)).ToArray();
            }).ToArray();
            model = new Preprocess { FeatureSet = featureSet, Transform = transform, Columns = columns, Grid = grid };
        }
        else if (transform is "logz" or "z")
        {
            double[] low = new double[d], high = new double[d], mean = new double[d], deviation = new double[d];
            for (var j = 0; j < d; j++)
            {
                var values = raw.Select(r => transform == "z" ? r[columns[j]] : Math.Log(1 + r[columns[j]])).ToArray();
                var sorted = values.OrderBy(v => v).ToArray();
                var q = transform == "z" ? 0 : config.ClipQuantile;
                low[j] = Quantile(sorted, q);
                high[j] = Quantile(sorted, 1 - q);
                var clipped = values.Select(v => Math.Clamp(v, low[j], high[j])).ToArray();
                mean[j] = clipped.Average();
                var variance = clipped.Sum(v => (v - mean[j]) * (v - mean[j])) / clipped.Length;
                deviation[j] = variance > 1e-12 ? Math.Sqrt(variance) : 1;
            }
            model = new Preprocess { FeatureSet = featureSet, Transform = transform, Columns = columns, Low = low, High = high, Mean = mean, Deviation = deviation };
        }
        else throw new ArgumentException($"Phép biến đổi không hỗ trợ: {transform}");

        if (featureSet != "pca") return model;
        var z = raw.Select(model.Scale).ToArray();
        var center = Enumerable.Range(0, d).Select(j => z.Average(r => r[j])).ToArray();
        var cov = LinearAlgebra.Zero(d, d);
        foreach (var row in z)
            for (var a = 0; a < d; a++)
            for (var b = 0; b < d; b++)
                cov[a][b] += (row[a] - center[a]) * (row[b] - center[b]) / z.Length;
        var (values2, vectors) = LinearAlgebra.Eigen(cov);
        var total = values2.Sum();
        var keep = 0;
        for (var sum = 0.0; keep < d && sum < config.PcaVariance * total; keep++) sum += values2[keep];
        return model with { Components = vectors.Take(keep).ToArray() };
    }

    /// <summary>Đặc trưng đã chuẩn hoá, trước phép chiếu thành phần chính.</summary>
    public double[] Scale(double[] raw)
    {
        var result = new double[Columns.Length];
        for (var j = 0; j < Columns.Length; j++)
        {
            var value = raw[Columns[j]];
            if (Transform == "rank")
            {
                var grid = Grid[j];
                int below = 0, upto = 0;
                foreach (var g in grid)
                {
                    if (g < value) below++;
                    if (g <= value) upto++;
                }
                var p = Math.Clamp((below + upto) / 2.0 / grid.Length, 0.5 / grid.Length, 1 - 0.5 / grid.Length);
                result[j] = InverseNormal(p);
            }
            else
            {
                var v = Transform == "z" ? value : Math.Log(1 + value);
                result[j] = (Math.Clamp(v, Low[j], High[j]) - Mean[j]) / Deviation[j];
            }
        }
        return result;
    }

    public double[] Project(double[] scaled) =>
        Components.Length == 0 ? scaled : Components.Select(c => c.Zip(scaled, (a, b) => a * b).Sum()).ToArray();

    public double[] Apply(double[] raw) => Project(Scale(raw));

    public static double Quantile(double[] sorted, double q)
    {
        var position = q * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, sorted.Length - 1);
        return sorted[lower] + (position - lower) * (sorted[upper] - sorted[lower]);
    }

    /// <summary>Hàm phân vị chuẩn theo xấp xỉ hữu tỉ của Acklam.</summary>
    public static double InverseNormal(double p)
    {
        if (p is <= 0 or >= 1) throw new ArgumentOutOfRangeException(nameof(p));
        double[] a = [-39.69683028665376, 220.9460984245205, -275.9285104469687, 138.3577518672690, -30.66479806614716, 2.506628277459239];
        double[] b = [-54.47609879822406, 161.5858368580409, -155.6989798598866, 66.80131188771972, -13.28068155288572];
        double[] c = [-0.007784894002430293, -0.3223964580411365, -2.400758277161838, -2.549732539343734, 4.374664141464968, 2.938163982698783];
        double[] d = [0.007784695709041462, 0.3224671290700398, 2.445134137142996, 3.754408661907416];
        if (p < 0.02425)
        {
            var q = Math.Sqrt(-2 * Math.Log(p));
            return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
        }
        if (p > 1 - 0.02425) return -InverseNormal(1 - p);
        var x = p - 0.5;
        var r = x * x;
        return (((((a[0] * r + a[1]) * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * x / (((((b[0] * r + b[1]) * r + b[2]) * r + b[3]) * r + b[4]) * r + 1);
    }
}
