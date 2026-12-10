using PhanKhuc.Pipeline;
using PhanKhuc.Cluster;
using PhanKhuc.Data;
using PhanKhuc.Eval;
using Xunit;

namespace PhanKhuc.Tests;

public class ClusterTests
{
    private static (double[][] X, int[] Truth) Blobs()
    {
        var random = new Random(3);
        double[][] centers = [[0, 0], [8, 0], [0, 8]];
        var truth = Enumerable.Range(0, 120).Select(i => i % 3).ToArray();
        var x = truth.Select(t => new[] { centers[t][0] + random.NextDouble(), centers[t][1] + random.NextDouble() }).ToArray();
        return (x, truth);
    }

    [Theory]
    [InlineData("kmeans")]
    [InlineData("ward")]
    [InlineData("gmm")]
    public void EveryAlgorithmRecoversSeparatedBlobs(string algorithm)
    {
        var (x, truth) = Blobs();
        var fit = Fitter.Cluster(x, algorithm, 3, 1, Synthetic.Small);
        Assert.Equal(1.0, Metrics.AdjustedRand(truth, fit.Labels), 6);
        Assert.Equal(1.0, Metrics.AdjustedRand(truth, x.Select(fit.Model.Assign).ToArray()), 6);
        Assert.True(Metrics.Silhouette(x, fit.Labels) > 0.8);
        Assert.True(Metrics.DaviesBouldin(x, fit.Labels) < 0.3);
        Assert.True(Metrics.CalinskiHarabasz(x, fit.Labels) > 100);
    }

    [Fact]
    public void TracesMoveInTheRightDirection()
    {
        var (x, _) = Blobs();
        var kmeans = KMeans.Run(x, 4, 2, 1, 50).Trace;
        Assert.True(kmeans.Zip(kmeans.Skip(1)).All(p => p.Second <= p.First + 1e-9));
        var gmm = Mixture.Run(x, 4, 2, 50).Trace;
        Assert.True(gmm.Zip(gmm.Skip(1)).All(p => p.Second >= p.First - 1e-6));
    }

    [Fact]
    public void WardMatchesBruteForceMerging()
    {
        var random = new Random(11);
        var x = Enumerable.Range(0, 25).Select(_ => new[] { random.NextDouble(), random.NextDouble(), random.NextDouble() }).ToArray();
        var groups = Enumerable.Range(0, x.Length).Select(i => new List<int> { i }).ToList();
        double Delta(List<int> a, List<int> b)
        {
            double[] Mean(List<int> g) => Enumerable.Range(0, 3).Select(j => g.Average(i => x[i][j])).ToArray();
            return (double)a.Count * b.Count / (a.Count + b.Count) * LinearAlgebra.SquaredDistance(Mean(a), Mean(b));
        }
        while (groups.Count > 4)
        {
            var best = (from i in Enumerable.Range(0, groups.Count) from j in Enumerable.Range(i + 1, groups.Count - i - 1) select (i, j)).MinBy(p => Delta(groups[p.i], groups[p.j]));
            groups[best.i].AddRange(groups[best.j]);
            groups.RemoveAt(best.j);
        }
        var expected = new int[x.Length];
        for (var g = 0; g < groups.Count; g++)
            foreach (var i in groups[g]) expected[i] = g;
        Assert.Equal(1.0, Metrics.AdjustedRand(expected, Ward.Build(x).Cut(4).Labels), 9);
    }

    [Fact]
    public void ImpossibleClusterCountsAreRejected()
    {
        var (x, _) = Blobs();
        Assert.Throws<ArgumentException>(() => KMeans.Run(x, 0, 1, 1, 5));
        Assert.Throws<ArgumentException>(() => Ward.Build(x).Cut(1000));
        Assert.Throws<ArgumentException>(() => Fitter.Cluster(x, "dbscan", 3, 1, Synthetic.Small));
    }

    [Fact]
    public void LinearAlgebraSolvesAndDecomposes()
    {
        double[][] a = [[4, 1], [1, 3]];
        var x = LinearAlgebra.Solve(a, [1, 2]);
        Assert.Equal(1.0 / 11, x[0], 9);
        Assert.Equal(7.0 / 11, x[1], 9);
        var (values, vectors) = LinearAlgebra.Eigen(a);
        Assert.Equal(7, values.Sum(), 9);
        Assert.Equal(11, values[0] * values[1], 9);
        Assert.Equal(0, vectors[0][0] * vectors[1][0] + vectors[0][1] * vectors[1][1], 9);
        Assert.Throws<InvalidOperationException>(() => LinearAlgebra.Cholesky([[1, 2], [2, 1]]));
    }

    [Fact]
    public void TransformsAreLearnedOnceAndReused()
    {
        var random = new Random(5);
        var raw = Enumerable.Range(0, 200).Select(_ => Enumerable.Range(0, 8).Select(j => random.NextDouble() * (j + 1) * 100).ToArray()).ToList();
        var log = Preprocess.Fit(raw, "hanhvi", "logz", Synthetic.Small);
        var scaled = raw.Select(log.Apply).ToList();
        Assert.Equal(0, scaled.Average(r => r[2]), 6);
        var rank = Preprocess.Fit(raw, "rfm", "rank", Synthetic.Small);
        Assert.Equal(3, rank.Apply(raw[0]).Length);
        Assert.True(rank.Apply([1e9, 1, 1, 0, 0, 0, 0, 0])[0] > 2);
        var pca = Preprocess.Fit(raw, "pca", "logz", Synthetic.Small);
        Assert.InRange(pca.Apply(raw[0]).Length, 1, 8);
        Assert.Throws<ArgumentException>(() => Preprocess.Fit(raw, "khac", "logz", Synthetic.Small));
        Assert.Throws<ArgumentException>(() => Preprocess.Fit(raw, "rfm", "khac", Synthetic.Small));
        Assert.Throws<ArgumentException>(() => Preprocess.Fit(raw.Take(1).ToList(), "rfm", "logz", Synthetic.Small));
    }

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(0.975, 1.959964)]
    [InlineData(0.01, -2.326348)]
    [InlineData(0.99, 2.326348)]
    public void InverseNormalMatchesTables(double p, double expected) => Assert.Equal(expected, Preprocess.InverseNormal(p), 5);

    [Fact]
    public void MetricsMatchHandComputation()
    {
        Assert.Equal(1, Metrics.AdjustedRand([0, 0, 1, 1], [1, 1, 0, 0]), 9);
        Assert.Equal(-0.5, Metrics.AdjustedRand([0, 0, 1, 1], [0, 1, 0, 1]), 9);
        Assert.Equal(0.875, Metrics.Auc([false, false, true, true], [1, 2, 2, 3]), 9);
        Assert.Equal(0.5, Metrics.Auc([true, true], [1, 2]));
        Assert.Equal(0.5, Metrics.RSquared([1, 2, 3], [1.5, 2, 2.5]) - 0.25, 9);
        Assert.Equal(0.6, Metrics.Capture([60, 20, 20, 0], [4, 3, 2, 1], 0.25), 9);
        Assert.Equal(0.25, Metrics.Capture([60, 20, 20, 0], [1, 1, 1, 1], 0.25), 9);
        Assert.Equal(0, Metrics.Capture([0, 0], [1, 2], 0.5));
    }

    [Theory]
    [InlineData(3, 3, 3, 0)]
    [InlineData(2, 2, 2, 1)]
    [InlineData(3, 1, 1, 2)]
    [InlineData(1, 3, 1, 3)]
    [InlineData(1, 1, 1, 4)]
    [InlineData(2, 1, 3, 5)]
    public void RfmRulesNameSixGroups(int r, int f, int m, int expected) => Assert.Equal(expected, Baselines.Named(r, f, m));

    [Fact]
    public void SelectionPrefersFewerGroupsInsideTolerance()
    {
        Candidate Make(int k, double r2, bool eligible) => new(new Spec("rfm", "logz", "kmeans", k), 3, 0, 0, 0, 0.1, 0.9, new ForwardScore(r2, 0, 0, 0), eligible, 0);
        var list = new[] { Make(3, 0.296, true), Make(5, 0.300, true), Make(8, 0.9, false), Make(4, 0.20, true) };
        Assert.Equal(3, Trainer.Select(list, 0.005).Spec.K);
        Assert.Equal(5, Trainer.Select(list, 0.001).Spec.K);
        Assert.Throws<InvalidOperationException>(() => Trainer.Select([Make(3, 1, false)], 0.1));
    }

    [Fact]
    public void RegressionRecoversALinearSignal()
    {
        var random = new Random(9);
        var raw = Enumerable.Range(0, 300).Select(_ => Enumerable.Range(0, 8).Select(_ => random.NextDouble() * 50).ToArray()).ToList();
        var outcomes = raw.Select(r => new Outcome(r[1] > 20, r[1] > 20 ? Math.Exp(r[1] / 10) : 0)).ToList();
        var score = Regression.Fit(raw, outcomes, Synthetic.Small).Evaluate(new Snapshot(DateTime.Today, raw.Select((r, i) => new Customer(i, "x", r)).ToList(), outcomes));
        Assert.True(score.Auc > 0.98);
        Assert.True(score.R2 > 0.6);
    }

    [Fact]
    public void NamesDescribeValueAndRhythm()
    {
        double[] money = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100];
        Assert.Equal("Chi rất lớn, vừa mua", Naming.Describe([10, 5, 100, 0, 0, 0, 0, 0], money));
        Assert.Equal("Chi lớn, mua gần đây", Naming.Describe([30, 5, 75, 0, 0, 0, 0, 0], money));
        Assert.Equal("Chi ít, một lần rồi thôi", Naming.Describe([200, 1, 10, 0, 0, 0, 0, 0], money));
        Assert.Equal("Chi vừa, mới mua một lần, hay trả hàng", Naming.Describe([20, 1, 60, 0, 0, 0, 0.1, 0], money));
        Assert.Equal("Chi vừa, thưa dần", Naming.Describe([90, 3, 60, 0, 0, 0, 0, 0], money));
        Assert.Equal("Chi vừa, lâu chưa quay lại", Naming.Describe([300, 3, 60, 0, 0, 0, 0, 0], money));
        Assert.Equal(["A (A)", "B", "A (B)"], Naming.Unique(["A", "B", "A"]));
    }
}
