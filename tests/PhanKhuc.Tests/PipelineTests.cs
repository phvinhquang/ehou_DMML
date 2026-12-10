using System.Text.Json;
using PhanKhuc.Data;
using PhanKhuc.Pipeline;
using Xunit;

namespace PhanKhuc.Tests;

public class PipelineTests(Trained trained) : IClassFixture<Trained>
{
    [Fact]
    public void TrainingWritesAConsistentModel()
    {
        var model = Store.ReadJson<SegmentModel>(trained.Paths.Artifact("model.json"));
        var evaluation = Store.ReadJson<Evaluation>(trained.Paths.Artifact("evaluation.json"));
        Assert.Equal(model.Spec, evaluation.Chosen);
        Assert.Equal(model.Spec.K, model.Segments.Count);
        Assert.Equal(1, model.Segments.Sum(s => s.Share), 6);
        Assert.Equal(1, model.Segments.Sum(s => s.RevenueShare), 6);
        Assert.Contains(evaluation.Test, r => r.Name == "Luật RFM 6 nhóm");
        Assert.Equal(9, evaluation.Intervals.Count);
        var customers = Benchmark.Customers(trained.Paths);
        var saved = Store.ReadCsv(trained.Paths.Artifact("customers.csv")).Select(c => int.Parse(c[3])).ToList();
        Assert.Equal(saved, customers.Select(c => model.Place(c).Segment).ToList());
        Assert.True(File.Exists(trained.Paths.Artifact("validation_grid.csv")));
    }

    [Fact]
    public void ExplanationRanksFeaturesAndCertaintyIsBounded()
    {
        var model = Store.ReadJson<SegmentModel>(trained.Paths.Artifact("model.json"));
        var raw = Benchmark.Customers(trained.Paths)[0];
        var reasons = model.Explain(raw);
        Assert.Equal(model.Preprocess.Columns.Length, reasons.Count);
        Assert.True(Math.Abs(reasons[0].Contribution) >= Math.Abs(reasons[^1].Contribution));
        Assert.InRange(model.Certainty(model.Place(raw).Scores), 0, 1);
    }

    [Fact]
    public void QuickRefitKeepsTheSameModel()
    {
        var before = File.ReadAllText(trained.Paths.Artifact("model.json"));
        Assert.Equal(0, Cli.Run(["quick"], Synthetic.Small, trained.Paths.Root));
        Assert.Equal(before, File.ReadAllText(trained.Paths.Artifact("model.json")));
    }

    [Fact]
    public void AnalysisCoversEverySectionAndAgreesWithDirectCounts()
    {
        Assert.Equal(0, Cli.Run(["analyze"], Synthetic.Small, trained.Paths.Root));
        using var json = JsonDocument.Parse(File.ReadAllText(trained.Paths.Artifact("analysis.json")));
        var root = json.RootElement;
        foreach (var key in new[] { "kSweep", "seeds", "windows", "ablation", "transforms", "rolling", "campaign", "migration", "subgroups", "duplicates", "consistency", "convergence", "latency", "centers", "levelShift", "deployQuality", "calibration", "campaign" })
            Assert.True(root.TryGetProperty(key, out _), key);
        var consistency = root.GetProperty("consistency");
        Assert.Equal(0, consistency.GetProperty("segmentMismatches").GetInt32());
        Assert.Equal(0, consistency.GetProperty("frequencyMismatches").GetInt32());
        Assert.True(consistency.GetProperty("maxMoneyDifference").GetDouble() < 1e-6);
    }

    [Fact]
    public void BenchmarkRunsInProcessAndAsAChildProcess()
    {
        var timings = Benchmark.Run(trained.Paths, Synthetic.Small, _ => { }, (a, n) => Benchmark.One(trained.Paths, Synthetic.Small, a, n), [60]);
        Assert.Equal(3, timings.Count);
        Assert.All(timings, t => Assert.True(t.Repeatable));
        var child = Benchmark.Run(trained.Paths, Synthetic.Small, _ => { }, null, [40]);
        Assert.All(child, t => Assert.True(t.PeakMegabytes > 0));
    }

    [Fact]
    public void CommandLineReportsProblemsWithExitCodes()
    {
        var empty = Directory.CreateTempSubdirectory("pk-empty-").FullName;
        Assert.Equal(2, Cli.Run(["nham"], Synthetic.Small, empty));
        Assert.Equal(1, Cli.Run(["prepare"], Synthetic.Small, empty));
        Assert.Equal(1, Cli.Run(["quick"], Synthetic.Small, empty));
        Assert.Equal(0, Cli.Run(["prepare"], Synthetic.Small, trained.Paths.Root));
    }

    [Fact]
    public void HomeFolderComesFromTheEnvironmentOrTheDataFolder()
    {
        var previous = Environment.GetEnvironmentVariable("PHANKHUC_HOME");
        try
        {
            Environment.SetEnvironmentVariable("PHANKHUC_HOME", "/tmp/x");
            Assert.Equal("/tmp/x", Config.Home());
            Environment.SetEnvironmentVariable("PHANKHUC_HOME", null);
            Assert.False(string.IsNullOrEmpty(Config.Home()));
        }
        finally { Environment.SetEnvironmentVariable("PHANKHUC_HOME", previous); }
    }
}
