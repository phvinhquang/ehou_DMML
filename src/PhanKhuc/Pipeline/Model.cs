using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using PhanKhuc.Cluster;
using PhanKhuc.Data;
using PhanKhuc.Eval;

namespace PhanKhuc.Pipeline;

public sealed record Spec(string FeatureSet, string Transform, string Algorithm, int K)
{
    public string Id => $"{Algorithm}-{FeatureSet}-{Transform}-k{K}";

    public static readonly string[] Algorithms = ["kmeans", "ward", "gmm"];

    public static string AlgorithmName(string a) => a switch { "kmeans" => "K-means", "ward" => "Ward", "gmm" => "Hỗn hợp Gauss", _ => a };
    public static string SetName(string s) => s switch { "rfm" => "RFM (3 biến)", "hanhvi" => "Hành vi (8 biến)", "pca" => "Hành vi + PCA", _ => s };
    public static string TransformName(string t) => t switch { "logz" => "log + cắt đuôi + chuẩn hoá", "rank" => "hạng đổi sang phân phối chuẩn", "z" => "chỉ chuẩn hoá", _ => t };
}

public sealed record Fitted(Spec Spec, Preprocess Preprocess, ClusterModel Model, int[] Labels, double[][] X, IReadOnlyList<double> Trace);

public static class Fitter
{
    public static Fit Cluster(double[][] x, string algorithm, int k, int seed, Config config, Ward? tree = null, int? restarts = null) => algorithm switch
    {
        "kmeans" => KMeans.Run(x, k, seed, restarts ?? config.Restarts, config.MaxIterations),
        "ward" => (tree ?? Ward.Build(x)).Cut(k),
        "gmm" => Mixture.Run(x, k, seed, config.MaxIterations),
        _ => throw new ArgumentException($"Thuật toán không hỗ trợ: {algorithm}"),
    };

    /// <summary>Khớp một cấu hình trên các khách của một mốc; cụm được đánh số theo trung vị chi tiêu giảm dần.</summary>
    public static Fitted Fit(IReadOnlyList<double[]> raw, Spec spec, Config config, int? seed = null)
    {
        var preprocess = Preprocess.Fit(raw, spec.FeatureSet, spec.Transform, config);
        var x = raw.Select(preprocess.Apply).ToArray();
        var fit = Cluster(x, spec.Algorithm, spec.K, seed ?? config.Seed, config);
        return Ordered(spec, preprocess, fit, x, raw);
    }

    public static Fitted Ordered(Spec spec, Preprocess preprocess, Fit fit, double[][] x, IReadOnlyList<double[]> raw)
    {
        var model = fit.Model;
        var labels = x.Select(model.Assign).ToArray();
        var order = Enumerable.Range(0, model.K).OrderByDescending(c =>
        {
            var money = raw.Where((_, i) => labels[i] == c).Select(r => r[2]).OrderBy(v => v).ToArray();
            return money.Length == 0 ? -1 : Preprocess.Quantile(money, 0.5);
        }).ToArray();
        var sorted = model.Reorder(order);
        // Ward giữ nhãn theo cây; hai thuật toán còn lại gán theo mô hình.
        var position = new int[model.K];
        for (var i = 0; i < order.Length; i++) position[order[i]] = i;
        var source = spec.Algorithm == "ward" ? fit.Labels : labels;
        return new Fitted(spec, preprocess, sorted, source.Select(l => position[l]).ToArray(), x, fit.Trace);
    }

    public static int[] Assign(Fitted fitted, IReadOnlyList<double[]> raw) =>
        raw.Select(r => fitted.Model.Assign(fitted.Preprocess.Apply(r))).ToArray();

    /// <summary>ARI trung bình giữa phân hoạch gốc và phân hoạch của mô hình khớp trên mẫu bootstrap.</summary>
    public static double Stability(double[][] x, int[] reference, string algorithm, int k, Config config, IReadOnlyList<(double[][] Sample, Ward? Tree)> samples)
    {
        var scores = new double[samples.Count];
        Parallel.For(0, samples.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, b =>
        {
            var model = Cluster(samples[b].Sample, algorithm, k, config.Seed + 1 + b, config, samples[b].Tree, 3).Model;
            scores[b] = Metrics.AdjustedRand(reference, x.Select(model.Assign).ToArray());
        });
        return scores.Average();
    }

    public static List<(double[][], Ward?)> Samples(double[][] x, Config config, bool trees)
    {
        var picks = Enumerable.Range(0, config.Bootstraps).Select(b =>
        {
            var random = new Random(config.Seed * 1000 + b);
            return Enumerable.Range(0, x.Length).Select(_ => x[random.Next(x.Length)]).ToArray();
        }).ToArray();
        var result = new (double[][], Ward?)[picks.Length];
        Parallel.For(0, picks.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, b => result[b] = (picks[b], trees ? Ward.Build(picks[b]) : null));
        return result.ToList();
    }
}

public sealed record Profile(int Segment, string Name, int Size, double Share, double RevenueShare, double[] Median, double[] Mean,
    double Repurchase, double Spend, double LogSpend, string[] TopProducts);

public sealed record SegmentModel
{
    public required Spec Spec { get; init; }
    public required Preprocess Preprocess { get; init; }
    public required ClusterModel Model { get; init; }
    public required DateTime Cutoff { get; init; }
    public required DateTime ProfileCutoff { get; init; }
    public required double[] OverallMedian { get; init; }
    public required List<Profile> Segments { get; init; }

    public (int Segment, int Second, double Margin, double[] Scores) Place(double[] raw)
    {
        var scores = Model.Scores(Preprocess.Apply(raw));
        var order = Enumerable.Range(0, scores.Length).OrderByDescending(i => scores[i]).ToArray();
        return (order[0], order[1], scores[order[0]] - scores[order[1]], scores);
    }

    /// <summary>Độ chắc của việc gán: xác suất hậu nghiệm với hỗn hợp Gauss, tỉ số khoảng cách với mô hình tâm.</summary>
    public double Certainty(double[] scores)
    {
        var order = scores.OrderByDescending(s => s).ToArray();
        if (Model.Covariances.Length > 0) return 1 / scores.Sum(s => Math.Exp(s - order[0]));
        var near = Math.Sqrt(-2 * order[0]);
        var next = Math.Sqrt(-2 * order[1]);
        return next <= 0 ? 0 : 1 - near / next;
    }

    /// <summary>Mỗi đặc trưng đóng góp bao nhiêu vào khoảng cách điểm giữa nhóm được gán và nhóm kế: thay đặc trưng đó bằng giá trị giữa rồi xem khoảng cách đổi ra sao.</summary>
    public List<(int Column, double Contribution)> Explain(double[] raw)
    {
        var (first, second, margin, _) = Place(raw);
        var scaled = Preprocess.Scale(raw);
        var result = new List<(int, double)>();
        for (var j = 0; j < scaled.Length; j++)
        {
            var altered = (double[])scaled.Clone();
            altered[j] = 0;
            var x = Preprocess.Project(altered);
            result.Add((Preprocess.Columns[j], margin - (Model.Score(x, first) - Model.Score(x, second))));
        }
        return result.OrderByDescending(r => Math.Abs(r.Item2)).ToList();
    }
}

public static class Naming
{
    public static string Describe(double[] median, double[] moneySorted)
    {
        var below = moneySorted.Count(v => v < median[2]) / (double)moneySorted.Length;
        var value = below >= 0.90 ? "Chi rất lớn" : below >= 0.65 ? "Chi lớn" : below >= 0.35 ? "Chi vừa" : "Chi ít";
        var recency = median[0] <= 14 ? "vừa mua" : median[0] <= 75 ? "mua gần đây" : median[0] <= 150 ? "thưa dần" : "lâu chưa quay lại";
        if (median[1] <= 1.5) recency = median[0] <= 60 ? "mới mua một lần" : "một lần rồi thôi";
        var extra = median[6] >= 0.03 ? ", hay trả hàng" : "";
        return $"{value}, {recency}{extra}";
    }

    public static string[] Unique(IReadOnlyList<string> names)
    {
        var result = names.ToArray();
        foreach (var group in names.Select((n, i) => (n, i)).GroupBy(p => p.n).Where(g => g.Count() > 1))
        {
            var index = 0;
            foreach (var (n, i) in group) result[i] = $"{n} ({(char)('A' + index++)})";
        }
        return result;
    }
}

public static class Store
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
        File.Move(temporary, path, true);
    }

    public static T ReadJson<T>(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Chưa có tệp kết quả; hãy chạy lệnh train trước.", path);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? throw new InvalidDataException($"Tệp {path} rỗng.");
    }

    public static string Number(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static void WriteCsv(string path, string header, IEnumerable<string> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, rows.Prepend(header));
    }

    public static IEnumerable<string[]> ReadCsv(string path) =>
        File.ReadLines(path).Skip(1).Where(l => l.Length > 0).Select(l => l.Split(','));
}
