using PhanKhuc.Cluster;
using PhanKhuc.Data;

namespace PhanKhuc.Eval;

/// <summary>Bộ gán nhóm không dùng phân cụm, làm mốc so sánh.</summary>
public sealed record Rule(string Name, int Groups, Func<double[], int> Label);

public static class Baselines
{
    public static readonly string[] RfmNames = ["Chủ lực", "Trung thành", "Mới mua", "Đang rời", "Ngủ đông", "Còn lại"];

    private static double[] Cuts(IReadOnlyList<double[]> raw, int column, params double[] q)
    {
        var sorted = raw.Select(r => r[column]).OrderBy(v => v).ToArray();
        return q.Select(v => Preprocess.Quantile(sorted, v)).ToArray();
    }

    private static int Level(double value, double[] cuts) => 1 + cuts.Count(c => value > c);

    private static (Func<double[], int> R, Func<double[], int> F, Func<double[], int> M) Scores(IReadOnlyList<double[]> fit)
    {
        var r = Cuts(fit, 0, 1 / 3.0, 2 / 3.0);
        var f = Cuts(fit, 1, 1 / 3.0, 2 / 3.0);
        var m = Cuts(fit, 2, 1 / 3.0, 2 / 3.0);
        return (x => 4 - Level(x[0], r), x => Level(x[1], f), x => Level(x[2], m));
    }

    public static Rule RfmSegments(IReadOnlyList<double[]> fit)
    {
        var (r, f, m) = Scores(fit);
        return new Rule("Luật RFM 6 nhóm", 6, x => Named(r(x), f(x), m(x)));
    }

    public static int Named(int r, int f, int m)
    {
        if (r == 3 && f == 3 && m == 3) return 0;
        if (r >= 2 && f >= 2 && m >= 2) return 1;
        if (r == 3 && f == 1) return 2;
        if (r == 1 && (f >= 2 || m >= 2)) return 3;
        if (r == 1) return 4;
        return 5;
    }

    public static Rule RfmCells(IReadOnlyList<double[]> fit)
    {
        var (r, f, m) = Scores(fit);
        return new Rule("Ô RFM 27 nhóm", 27, x => (r(x) - 1) * 9 + (f(x) - 1) * 3 + m(x) - 1);
    }

    public static Rule FrequencyBins() =>
        new("Chỉ số hoá đơn, 5 mức", 5, x => x[1] <= 1 ? 0 : x[1] <= 2 ? 1 : x[1] <= 4 ? 2 : x[1] <= 9 ? 3 : 4);

    public static Rule Random(int k, int seed)
    {
        var random = new Random(seed);
        return new Rule($"Ngẫu nhiên {k} nhóm", k, _ => random.Next(k));
    }
}

/// <summary>Hồi quy trên đặc trưng liên tục: mốc có giám sát, cho biết phần thông tin mà việc chia nhóm bỏ lại.</summary>
public sealed record Regression(Preprocess Scale, double[] Linear, double[] Logistic, double[] Money)
{
    private const double Ridge = 1e-6;

    private static double[] Row(Preprocess scale, double[] raw) => [1, .. scale.Scale(raw)];

    public static Regression Fit(IReadOnlyList<double[]> raw, IReadOnlyList<Outcome> outcomes, Config config)
    {
        var scale = Preprocess.Fit(raw, "hanhvi", "logz", config);
        var x = raw.Select(r => Row(scale, r)).ToArray();
        var linear = LeastSquares(x, outcomes.Select(o => Math.Log(1 + o.Spend)).ToArray(), null);
        var money = LeastSquares(x, outcomes.Select(o => o.Spend).ToArray(), null);
        var y = outcomes.Select(o => o.Bought ? 1.0 : 0).ToArray();
        var w = new double[x[0].Length];
        for (var iteration = 0; iteration < 30; iteration++)
        {
            var p = x.Select(r => Sigmoid(Dot(r, w))).ToArray();
            var weight = p.Select(v => Math.Max(1e-6, v * (1 - v))).ToArray();
            var target = x.Select((r, i) => Dot(r, w) + (y[i] - p[i]) / weight[i]).ToArray();
            var next = LeastSquares(x, target, weight);
            var moved = next.Zip(w, (a, b) => Math.Abs(a - b)).Max();
            w = next;
            if (moved < 1e-8) break;
        }
        return new Regression(scale, linear, w, money);
    }

    public static double[] LeastSquares(double[][] x, double[] y, double[]? weight)
    {
        var d = x[0].Length;
        var a = LinearAlgebra.Zero(d, d);
        var b = new double[d];
        for (var i = 0; i < x.Length; i++)
        {
            var w = weight?[i] ?? 1;
            for (var j = 0; j < d; j++)
            {
                b[j] += w * x[i][j] * y[i];
                for (var k = 0; k < d; k++) a[j][k] += w * x[i][j] * x[i][k];
            }
        }
        for (var j = 0; j < d; j++) a[j][j] += Ridge;
        return LinearAlgebra.Solve(a, b);
    }

    private static double Dot(double[] a, double[] b) => a.Zip(b, (u, v) => u * v).Sum();

    private static double Sigmoid(double v) => 1 / (1 + Math.Exp(-v));

    public ForwardScore Evaluate(Snapshot snapshot)
    {
        var x = snapshot.Customers.Select(c => Row(Scale, c.Raw)).ToArray();
        return Forward.Score(snapshot.Outcomes, x.Select(r => Dot(r, Linear)).ToArray(),
            x.Select(r => Sigmoid(Dot(r, Logistic))).ToArray(), x.Select(r => Dot(r, Money)).ToArray());
    }
}
