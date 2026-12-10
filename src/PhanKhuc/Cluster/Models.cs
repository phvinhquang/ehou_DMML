namespace PhanKhuc.Cluster;

/// <summary>Mô hình phân khúc đã khớp: tâm cụm, hoặc hỗn hợp Gauss.</summary>
public sealed record ClusterModel
{
    public required string Algorithm { get; init; }
    public required double[][] Centers { get; init; }
    public double[] Weights { get; init; } = [];
    public double[][][] Covariances { get; init; } = [];
    private double[][][]? _factors;

    public int K => Centers.Length;

    /// <summary>Điểm của điểm x ở cụm s: âm nửa bình phương khoảng cách, hoặc log xác suất đồng thời.</summary>
    public double Score(double[] x, int s)
    {
        if (Covariances.Length == 0) return -0.5 * LinearAlgebra.SquaredDistance(x, Centers[s]);
        _factors ??= Covariances.Select(LinearAlgebra.Cholesky).ToArray();
        return Math.Log(Weights[s]) + Gaussian.LogDensity(x, Centers[s], _factors[s]);
    }

    public double[] Scores(double[] x) => Enumerable.Range(0, K).Select(s => Score(x, s)).ToArray();

    public int Assign(double[] x)
    {
        var best = 0;
        var value = double.NegativeInfinity;
        for (var s = 0; s < K; s++)
        {
            var score = Score(x, s);
            if (score > value) (best, value) = (s, score);
        }
        return best;
    }

    public ClusterModel Reorder(int[] order) => new()
    {
        Algorithm = Algorithm,
        Centers = order.Select(i => Centers[i]).ToArray(),
        Weights = Weights.Length == 0 ? [] : order.Select(i => Weights[i]).ToArray(),
        Covariances = Covariances.Length == 0 ? [] : order.Select(i => Covariances[i]).ToArray(),
    };
}

public static class Gaussian
{
    public static double LogDensity(double[] x, double[] mean, double[][] factor)
    {
        var d = x.Length;
        Span<double> y = stackalloc double[d];
        var quad = 0.0;
        var log = 0.0;
        for (var i = 0; i < d; i++)
        {
            var s = x[i] - mean[i];
            for (var k = 0; k < i; k++) s -= factor[i][k] * y[k];
            y[i] = s / factor[i][i];
            quad += y[i] * y[i];
            log += Math.Log(factor[i][i]);
        }
        return -0.5 * (d * Math.Log(2 * Math.PI) + quad) - log;
    }
}

public sealed record Fit(ClusterModel Model, int[] Labels, IReadOnlyList<double> Trace);

public static class KMeans
{
    public static Fit Run(double[][] x, int k, int seed, int restarts, int maxIterations)
    {
        Check(x, k);
        Fit? best = null;
        var inertia = double.MaxValue;
        var random = new Random(seed);
        for (var r = 0; r < restarts; r++)
        {
            var fit = Once(x, k, random, maxIterations);
            if (fit.Trace[^1] < inertia) (best, inertia) = (fit, fit.Trace[^1]);
        }
        return best!;
    }

    internal static void Check(double[][] x, int k)
    {
        if (k < 1 || k > x.Length) throw new ArgumentException($"Số cụm {k} không hợp lệ cho {x.Length} điểm.");
    }

    private static Fit Once(double[][] x, int k, Random random, int maxIterations)
    {
        var n = x.Length;
        var d = x[0].Length;
        var centers = new double[k][];
        centers[0] = (double[])x[random.Next(n)].Clone();
        var near = x.Select(p => LinearAlgebra.SquaredDistance(p, centers[0])).ToArray();
        for (var c = 1; c < k; c++)
        {
            var target = random.NextDouble() * near.Sum();
            var pick = 0;
            while (pick < n - 1 && (target -= near[pick]) > 0) pick++;
            centers[c] = (double[])x[pick].Clone();
            for (var i = 0; i < n; i++) near[i] = Math.Min(near[i], LinearAlgebra.SquaredDistance(x[i], centers[c]));
        }

        var labels = new int[n];
        Array.Fill(labels, -1);
        var trace = new List<double>();
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            var changed = 0;
            var total = 0.0;
            for (var i = 0; i < n; i++)
            {
                var best = 0;
                var distance = double.MaxValue;
                for (var c = 0; c < k; c++)
                {
                    var value = LinearAlgebra.SquaredDistance(x[i], centers[c]);
                    if (value < distance) (best, distance) = (c, value);
                }
                if (labels[i] != best) changed++;
                labels[i] = best;
                near[i] = distance;
                total += distance;
            }
            trace.Add(total);
            if (changed == 0) break;
            var sums = LinearAlgebra.Zero(k, d);
            var counts = new int[k];
            for (var i = 0; i < n; i++)
            {
                counts[labels[i]]++;
                for (var j = 0; j < d; j++) sums[labels[i]][j] += x[i][j];
            }
            for (var c = 0; c < k; c++)
            {
                if (counts[c] == 0)
                {
                    var far = Array.IndexOf(near, near.Max());
                    centers[c] = (double[])x[far].Clone();
                    near[far] = 0;
                    continue;
                }
                for (var j = 0; j < d; j++) centers[c][j] = sums[c][j] / counts[c];
            }
        }
        return new Fit(new ClusterModel { Algorithm = "kmeans", Centers = centers }, labels, trace);
    }
}

/// <summary>Phân cụm phân cấp Ward bằng thuật toán chuỗi láng giềng gần nhất.</summary>
public sealed class Ward
{
    private readonly double[][] _x;
    private readonly List<(int A, int B, double Height)> _merges;

    private Ward(double[][] x, List<(int, int, double)> merges) => (_x, _merges) = (x, merges);

    public IReadOnlyList<double> Heights => _merges.Select(m => m.Height).ToList();

    public static Ward Build(double[][] x)
    {
        var n = x.Length;
        var d = x[0].Length;
        var center = x.Select(p => (double[])p.Clone()).ToArray();
        var size = Enumerable.Repeat(1, n).ToArray();
        var active = Enumerable.Range(0, n).ToList();
        var slot = Enumerable.Range(0, n).ToArray();
        var merges = new List<(int, int, double)>(n - 1);
        var chain = new Stack<int>();
        double Delta(int a, int b) => (double)size[a] * size[b] / (size[a] + size[b]) * LinearAlgebra.SquaredDistance(center[a], center[b]);
        while (active.Count > 1)
        {
            if (chain.Count == 0) chain.Push(active[0]);
            var top = chain.Peek();
            var previous = chain.Count > 1 ? chain.ElementAt(1) : -1;
            var best = previous;
            var value = previous >= 0 ? Delta(top, previous) : double.MaxValue;
            foreach (var other in active)
            {
                if (other == top) continue;
                var delta = Delta(top, other);
                if (delta < value) (best, value) = (other, delta);
            }
            if (best == previous && previous >= 0)
            {
                chain.Pop();
                chain.Pop();
                merges.Add((top, previous, value));
                var total = size[top] + size[previous];
                for (var j = 0; j < d; j++) center[previous][j] = (center[previous][j] * size[previous] + center[top][j] * size[top]) / total;
                size[previous] = total;
                var position = slot[top];
                var last = active[^1];
                active[position] = last;
                slot[last] = position;
                active.RemoveAt(active.Count - 1);
            }
            else chain.Push(best);
        }
        return new Ward(x, merges);
    }

    /// <summary>Cắt cây tại k cụm: áp n − k phép gộp thấp nhất.</summary>
    public Fit Cut(int k)
    {
        KMeans.Check(_x, k);
        var n = _x.Length;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var (a, b, _) in _merges.OrderBy(m => m.Height).Take(n - k)) parent[Find(a)] = Find(b);
        var ids = new Dictionary<int, int>();
        var labels = new int[n];
        for (var i = 0; i < n; i++)
        {
            var root = Find(i);
            if (!ids.TryGetValue(root, out var id)) ids[root] = id = ids.Count;
            labels[i] = id;
        }
        var d = _x[0].Length;
        var centers = LinearAlgebra.Zero(k, d);
        var counts = new int[k];
        for (var i = 0; i < n; i++)
        {
            counts[labels[i]]++;
            for (var j = 0; j < d; j++) centers[labels[i]][j] += _x[i][j];
        }
        for (var c = 0; c < k; c++)
        for (var j = 0; j < d; j++) centers[c][j] /= counts[c];
        return new Fit(new ClusterModel { Algorithm = "ward", Centers = centers }, labels, Heights);
    }
}

/// <summary>Hỗn hợp Gauss hiệp phương sai đầy đủ, khớp bằng EM, khởi tạo từ K-means.</summary>
public static class Mixture
{
    public const double Ridge = 1e-3;

    public static Fit Run(double[][] x, int k, int seed, int maxIterations)
    {
        KMeans.Check(x, k);
        var n = x.Length;
        var d = x[0].Length;
        var start = KMeans.Run(x, k, seed, 3, maxIterations);
        var resp = LinearAlgebra.Zero(n, k);
        for (var i = 0; i < n; i++) resp[i][start.Labels[i]] = 1;
        var weights = new double[k];
        var means = LinearAlgebra.Zero(k, d);
        var covariances = new double[k][][];
        var trace = new List<double>();
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            for (var c = 0; c < k; c++)
            {
                var mass = 1e-10;
                var mean = new double[d];
                for (var i = 0; i < n; i++)
                {
                    mass += resp[i][c];
                    for (var j = 0; j < d; j++) mean[j] += resp[i][c] * x[i][j];
                }
                for (var j = 0; j < d; j++) mean[j] /= mass;
                var cov = LinearAlgebra.Zero(d, d);
                var diff = new double[d];
                for (var i = 0; i < n; i++)
                {
                    var r = resp[i][c];
                    if (r < 1e-12) continue;
                    for (var j = 0; j < d; j++) diff[j] = x[i][j] - mean[j];
                    for (var a = 0; a < d; a++)
                    for (var b = 0; b <= a; b++) cov[a][b] += r * diff[a] * diff[b];
                }
                for (var a = 0; a < d; a++)
                {
                    for (var b = 0; b <= a; b++) cov[b][a] = cov[a][b] = cov[a][b] / mass;
                    cov[a][a] += Ridge;
                }
                (weights[c], means[c], covariances[c]) = (mass / n, mean, cov);
            }
            var factors = covariances.Select(LinearAlgebra.Cholesky).ToArray();
            var likelihood = 0.0;
            for (var i = 0; i < n; i++)
            {
                var max = double.NegativeInfinity;
                for (var c = 0; c < k; c++)
                {
                    resp[i][c] = Math.Log(weights[c]) + Gaussian.LogDensity(x[i], means[c], factors[c]);
                    max = Math.Max(max, resp[i][c]);
                }
                var sum = 0.0;
                for (var c = 0; c < k; c++) sum += resp[i][c] = Math.Exp(resp[i][c] - max);
                for (var c = 0; c < k; c++) resp[i][c] /= sum;
                likelihood += max + Math.Log(sum);
            }
            trace.Add(likelihood / n);
            if (trace.Count > 1 && Math.Abs(trace[^1] - trace[^2]) < 1e-6) break;
        }
        var model = new ClusterModel { Algorithm = "gmm", Centers = means, Weights = weights, Covariances = covariances };
        return new Fit(model, x.Select(model.Assign).ToArray(), trace);
    }
}
