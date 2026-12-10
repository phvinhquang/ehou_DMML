using PhanKhuc.Cluster;
using PhanKhuc.Data;

namespace PhanKhuc.Eval;

public static class Metrics
{
    public static double Silhouette(double[][] x, int[] labels)
    {
        var k = labels.Max() + 1;
        var counts = new int[k];
        foreach (var l in labels) counts[l]++;
        var scores = new double[x.Length];
        Parallel.For(0, x.Length, i =>
        {
            var sums = new double[k];
            for (var j = 0; j < x.Length; j++)
                if (j != i) sums[labels[j]] += Math.Sqrt(LinearAlgebra.SquaredDistance(x[i], x[j]));
            var own = labels[i];
            if (counts[own] <= 1) return;
            var a = sums[own] / (counts[own] - 1);
            var b = double.MaxValue;
            for (var c = 0; c < k; c++)
                if (c != own && counts[c] > 0) b = Math.Min(b, sums[c] / counts[c]);
            if (b < double.MaxValue && Math.Max(a, b) > 0) scores[i] = (b - a) / Math.Max(a, b);
        });
        return scores.Average();
    }

    private static (double[][] Centers, int[] Counts) Centers(double[][] x, int[] labels)
    {
        var k = labels.Max() + 1;
        var centers = LinearAlgebra.Zero(k, x[0].Length);
        var counts = new int[k];
        for (var i = 0; i < x.Length; i++)
        {
            counts[labels[i]]++;
            for (var j = 0; j < x[0].Length; j++) centers[labels[i]][j] += x[i][j];
        }
        for (var c = 0; c < k; c++)
            for (var j = 0; j < x[0].Length; j++) centers[c][j] /= Math.Max(1, counts[c]);
        return (centers, counts);
    }

    public static double DaviesBouldin(double[][] x, int[] labels)
    {
        var (centers, counts) = Centers(x, labels);
        var used = Enumerable.Range(0, counts.Length).Where(c => counts[c] > 0).ToArray();
        var spread = new double[counts.Length];
        for (var i = 0; i < x.Length; i++) spread[labels[i]] += Math.Sqrt(LinearAlgebra.SquaredDistance(x[i], centers[labels[i]])) / counts[labels[i]];
        if (used.Length < 2) return 0;
        return used.Average(a => used.Where(b => b != a).Max(b =>
            (spread[a] + spread[b]) / Math.Max(1e-12, Math.Sqrt(LinearAlgebra.SquaredDistance(centers[a], centers[b])))));
    }

    public static double CalinskiHarabasz(double[][] x, int[] labels)
    {
        var (centers, counts) = Centers(x, labels);
        var k = counts.Count(c => c > 0);
        if (k < 2 || x.Length <= k) return 0;
        var mean = Enumerable.Range(0, x[0].Length).Select(j => x.Average(p => p[j])).ToArray();
        var between = Enumerable.Range(0, counts.Length).Sum(c => counts[c] * LinearAlgebra.SquaredDistance(centers[c], mean));
        var within = x.Select((p, i) => LinearAlgebra.SquaredDistance(p, centers[labels[i]])).Sum();
        return between / (k - 1) / (within / (x.Length - k));
    }

    public static double AdjustedRand(int[] a, int[] b)
    {
        if (a.Length != b.Length || a.Length < 2) throw new ArgumentException("Hai dãy nhãn phải cùng độ dài và có từ hai phần tử.");
        var table = new Dictionary<(int, int), int>();
        var rows = new Dictionary<int, int>();
        var columns = new Dictionary<int, int>();
        for (var i = 0; i < a.Length; i++)
        {
            table[(a[i], b[i])] = table.GetValueOrDefault((a[i], b[i])) + 1;
            rows[a[i]] = rows.GetValueOrDefault(a[i]) + 1;
            columns[b[i]] = columns.GetValueOrDefault(b[i]) + 1;
        }
        static double Pairs(int n) => n * (n - 1.0) / 2;
        var index = table.Values.Sum(Pairs);
        var r = rows.Values.Sum(Pairs);
        var c = columns.Values.Sum(Pairs);
        var expected = r * c / Pairs(a.Length);
        var max = (r + c) / 2;
        return Math.Abs(max - expected) < 1e-12 ? 1 : (index - expected) / (max - expected);
    }

    public static double RSquared(double[] actual, double[] predicted)
    {
        var mean = actual.Average();
        var total = actual.Sum(v => (v - mean) * (v - mean));
        var error = actual.Zip(predicted, (a, p) => (a - p) * (a - p)).Sum();
        return total <= 0 ? 0 : 1 - error / total;
    }

    /// <summary>AUC theo tổng hạng, điểm bằng nhau nhận hạng trung bình.</summary>
    public static double Auc(bool[] positive, double[] score)
    {
        var order = Enumerable.Range(0, score.Length).OrderBy(i => score[i]).ToArray();
        var ranks = new double[score.Length];
        for (var i = 0; i < order.Length;)
        {
            var j = i;
            while (j + 1 < order.Length && score[order[j + 1]] == score[order[i]]) j++;
            for (var t = i; t <= j; t++) ranks[order[t]] = (i + j) / 2.0 + 1;
            i = j + 1;
        }
        double positives = positive.Count(p => p);
        var negatives = positive.Length - positives;
        if (positives == 0 || negatives == 0) return 0.5;
        var sum = Enumerable.Range(0, score.Length).Where(i => positive[i]).Sum(i => ranks[i]);
        return (sum - positives * (positives + 1) / 2) / (positives * negatives);
    }

    /// <summary>Tỉ phần giá trị tương lai thu được khi liên hệ một phần khách có điểm cao nhất; hoà điểm chia đều (kỳ vọng).</summary>
    public static double Capture(double[] value, double[] score, double share)
    {
        var total = value.Sum();
        if (total <= 0) return 0;
        double budget = Math.Round(share * value.Length), got = 0;
        foreach (var group in Enumerable.Range(0, value.Length).GroupBy(i => score[i]).OrderByDescending(g => g.Key))
        {
            var size = group.Count();
            var take = Math.Min(budget, size);
            got += group.Sum(i => value[i]) * take / size;
            budget -= take;
            if (budget <= 0) break;
        }
        return got / total;
    }
}

/// <summary>Hồ sơ giá trị của từng nhóm ở mốc khớp, dùng để dự báo khách ở mốc sau.</summary>
public sealed record SegmentValue(double[] LogSpend, double[] Repurchase, double[] Spend, double Prior, double PriorRate, double PriorSpend)
{
    public static SegmentValue Learn(int[] labels, IReadOnlyList<Outcome> outcomes, int k)
    {
        double[] log = new double[k], rate = new double[k], spend = new double[k];
        var counts = new int[k];
        for (var i = 0; i < labels.Length; i++)
        {
            counts[labels[i]]++;
            log[labels[i]] += Math.Log(1 + outcomes[i].Spend);
            rate[labels[i]] += outcomes[i].Bought ? 1 : 0;
            spend[labels[i]] += outcomes[i].Spend;
        }
        var prior = outcomes.Average(o => Math.Log(1 + o.Spend));
        var priorRate = outcomes.Average(o => o.Bought ? 1.0 : 0);
        var priorSpend = outcomes.Average(o => o.Spend);
        for (var c = 0; c < k; c++)
        {
            log[c] = counts[c] == 0 ? prior : log[c] / counts[c];
            rate[c] = counts[c] == 0 ? priorRate : rate[c] / counts[c];
            spend[c] = counts[c] == 0 ? priorSpend : spend[c] / counts[c];
        }
        return new SegmentValue(log, rate, spend, prior, priorRate, priorSpend);
    }
}

public sealed record ForwardScore(double R2, double Auc, double Capture10, double Capture20);

public static class Forward
{
    public static ForwardScore Score(IReadOnlyList<Outcome> actual, double[] logSpend, double[] rate, double[] spend)
    {
        var log = actual.Select(o => Math.Log(1 + o.Spend)).ToArray();
        var value = actual.Select(o => o.Spend).ToArray();
        return new ForwardScore(Metrics.RSquared(log, logSpend), Metrics.Auc(actual.Select(o => o.Bought).ToArray(), rate),
            Metrics.Capture(value, spend, 0.10), Metrics.Capture(value, spend, 0.20));
    }

    public static ForwardScore Score(IReadOnlyList<Outcome> actual, int[] labels, SegmentValue profile) =>
        Score(actual, labels.Select(l => profile.LogSpend[l]).ToArray(), labels.Select(l => profile.Repurchase[l]).ToArray(),
            labels.Select(l => profile.Spend[l]).ToArray());
}
