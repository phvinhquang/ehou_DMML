using System.Diagnostics;
using PhanKhuc.Cluster;
using PhanKhuc.Data;
using PhanKhuc.Eval;

namespace PhanKhuc.Pipeline;

public sealed record Candidate(Spec Spec, int Dimensions, double Silhouette, double DaviesBouldin, double CalinskiHarabasz,
    double MinShare, double Stability, ForwardScore Validation, bool Eligible, double Seconds);

public sealed record Row(string Name, int Groups, ForwardScore Score);

public sealed record Interval(string Comparison, string Metric, double Difference, double Low, double High);

public sealed record ClusterRow(Spec Spec, double Silhouette, double DaviesBouldin, double CalinskiHarabasz, double Stability, double MinShare, int[] Sizes);

public sealed record SnapshotInfo(string Name, DateTime Cutoff, int Customers, double Repurchase, double MeanSpend, double MedianSpend, double[] Median);

public sealed record Evaluation
{
    public required Spec Chosen { get; init; }
    public required string Rule { get; init; }
    public required int Candidates { get; init; }
    public required int Eligible { get; init; }
    public required List<SnapshotInfo> Snapshots { get; init; }
    public required List<Spec> BestPerAlgorithm { get; init; }
    public required List<Row> Validation { get; init; }
    public required List<Row> Test { get; init; }
    public required List<ClusterRow> TestClusters { get; init; }
    public required List<Interval> Intervals { get; init; }
    public required double[][] TestSegmentRows { get; init; }
}

public static class Trainer
{
    public static Dictionary<string, Snapshot> Snapshots(Ledger ledger, Config config) => new()
    {
        ["fit"] = Snapshot.Build(ledger, config.FitCutoff, config.WindowDays, config.OutcomeMonths),
        ["validation"] = Snapshot.Build(ledger, config.ValidationCutoff, config.WindowDays, config.OutcomeMonths),
        ["test"] = Snapshot.Build(ledger, config.TestCutoff, config.WindowDays, config.OutcomeMonths),
        ["deploy"] = Snapshot.Build(ledger, config.DeployCutoff, config.WindowDays, config.OutcomeMonths),
    };

    public static IReadOnlyList<double[]> Raw(Snapshot s) => s.Customers.Select(c => c.Raw).ToList();

    public static List<Candidate> Grid(Snapshot fit, Snapshot validation, Config config, Action<string> log)
    {
        var raw = Raw(fit);
        var results = new List<Candidate>();
        foreach (var set in Preprocess.FeatureSets)
        foreach (var transform in Preprocess.Transforms)
        {
            var preprocess = Preprocess.Fit(raw, set, transform, config);
            var x = raw.Select(preprocess.Apply).ToArray();
            var tree = Ward.Build(x);
            var samples = Fitter.Samples(x, config, true);
            foreach (var algorithm in Spec.Algorithms)
            for (var k = config.MinK; k <= config.MaxK; k++)
            {
                var watch = Stopwatch.StartNew();
                var spec = new Spec(set, transform, algorithm, k);
                var fitted = Fitter.Ordered(spec, preprocess, Fitter.Cluster(x, algorithm, k, config.Seed, config, tree), x, raw);
                var minShare = Enumerable.Range(0, k).Min(c => fitted.Labels.Count(l => l == c)) / (double)x.Length;
                var stability = Fitter.Stability(x, fitted.Labels, algorithm, k, config, samples);
                var profile = SegmentValue.Learn(fitted.Labels, fit.Outcomes, k);
                var score = Forward.Score(validation.Outcomes, Fitter.Assign(fitted, Raw(validation)), profile);
                var candidate = new Candidate(spec, x[0].Length, Metrics.Silhouette(x, fitted.Labels), Metrics.DaviesBouldin(x, fitted.Labels),
                    Metrics.CalinskiHarabasz(x, fitted.Labels), minShare, stability, score,
                    minShare >= config.MinShare && stability >= config.MinStability, watch.Elapsed.TotalSeconds);
                results.Add(candidate);
                log($"  {spec.Id,-26} sil {candidate.Silhouette:0.000}  ổn định {stability:0.000}  nhóm nhỏ nhất {minShare:0.000}  R² val {score.R2:0.0000}{(candidate.Eligible ? "" : "  (loại)")}");
            }
        }
        return results;
    }

    /// <summary>Trong các cấu hình đạt hai điều kiện, lấy R² dự báo cao nhất; trong khoảng dung sai thì chọn ít nhóm hơn rồi ổn định hơn.</summary>
    public static Candidate Select(IReadOnlyList<Candidate> candidates, double tolerance)
    {
        var pool = candidates.Where(c => c.Eligible).ToList();
        if (pool.Count == 0) throw new InvalidOperationException("Không cấu hình nào đạt điều kiện kích thước nhóm và độ ổn định.");
        var top = pool.Max(c => c.Validation.R2);
        return pool.Where(c => c.Validation.R2 >= top - tolerance).OrderBy(c => c.Spec.K).ThenByDescending(c => c.Stability).First();
    }

    public static List<Row> Compare(Snapshot fit, Snapshot target, IReadOnlyList<Spec> specs, Config config, Dictionary<string, (double[] Log, double[] Rate, double[] Spend)>? keep = null)
    {
        var raw = Raw(fit);
        var rows = new List<Row>();
        void Add(string name, int groups, int[] fitLabels, int[] targetLabels)
        {
            var profile = SegmentValue.Learn(fitLabels, fit.Outcomes, groups);
            rows.Add(new Row(name, groups, Forward.Score(target.Outcomes, targetLabels, profile)));
            if (keep is not null)
                keep[name] = (targetLabels.Select(l => profile.LogSpend[l]).ToArray(), targetLabels.Select(l => profile.Repurchase[l]).ToArray(), targetLabels.Select(l => profile.Spend[l]).ToArray());
        }
        foreach (var spec in specs)
        {
            var fitted = Fitter.Fit(raw, spec, config);
            Add(Spec.AlgorithmName(spec.Algorithm), spec.K, fitted.Labels, Fitter.Assign(fitted, Raw(target)));
        }
        foreach (var rule in new[] { Baselines.RfmSegments(raw), Baselines.RfmCells(raw), Baselines.FrequencyBins() })
            Add(rule.Name, rule.Groups, raw.Select(rule.Label).ToArray(), Raw(target).Select(rule.Label).ToArray());
        var k = specs[0].K;
        var randoms = Enumerable.Range(0, 20).Select(s =>
        {
            var rule = Baselines.Random(k, config.Seed + s);
            var profile = SegmentValue.Learn(raw.Select(rule.Label).ToArray(), fit.Outcomes, k);
            return Forward.Score(target.Outcomes, Raw(target).Select(rule.Label).ToArray(), profile);
        }).ToList();
        rows.Add(new Row($"Ngẫu nhiên {k} nhóm", k, new ForwardScore(randoms.Average(r => r.R2), randoms.Average(r => r.Auc), randoms.Average(r => r.Capture10), randoms.Average(r => r.Capture20))));
        rows.Add(new Row("Hồi quy trên 8 biến (có giám sát)", 0, Regression.Fit(raw, fit.Outcomes, config).Evaluate(target)));
        return rows;
    }

    /// <summary>Khoảng tin cậy bootstrap theo khách cho chênh lệch giữa mô hình chọn và các mốc.</summary>
    public static List<Interval> Bootstrap(Snapshot target, Dictionary<string, (double[] Log, double[] Rate, double[] Spend)> predictions, string chosen, IEnumerable<string> others, int seed, int repeats = 1000)
    {
        var result = new List<Interval>();
        var log = target.Outcomes.Select(o => Math.Log(1 + o.Spend)).ToArray();
        var bought = target.Outcomes.Select(o => o.Bought).ToArray();
        var value = target.Outcomes.Select(o => o.Spend).ToArray();
        var n = log.Length;
        foreach (var other in others)
        {
            var a = predictions[chosen];
            var b = predictions[other];
            var metrics = new (string, Func<int[], double>)[]
            {
                ("R²", p => Metrics.RSquared(Pick(log, p), Pick(a.Log, p)) - Metrics.RSquared(Pick(log, p), Pick(b.Log, p))),
                ("AUC mua lại", p => Metrics.Auc(Pick(bought, p), Pick(a.Rate, p)) - Metrics.Auc(Pick(bought, p), Pick(b.Rate, p))),
                ("Thu được ở 20% khách đầu", p => Metrics.Capture(Pick(value, p), Pick(a.Spend, p), 0.2) - Metrics.Capture(Pick(value, p), Pick(b.Spend, p), 0.2)),
            };
            foreach (var (name, metric) in metrics)
            {
                var random = new Random(seed);
                var draws = Enumerable.Range(0, repeats).Select(_ => metric(Enumerable.Range(0, n).Select(_ => random.Next(n)).ToArray())).OrderBy(v => v).ToArray();
                result.Add(new Interval($"{chosen} trừ {other}", name, metric(Enumerable.Range(0, n).ToArray()), Preprocess.Quantile(draws, 0.025), Preprocess.Quantile(draws, 0.975)));
            }
        }
        return result;
    }

    private static T[] Pick<T>(T[] values, int[] index) => index.Select(i => values[i]).ToArray();

    private static ClusterRow Describe(Snapshot s, Spec spec, Config config)
    {
        var fitted = Fitter.Fit(Raw(s), spec, config);
        var stability = Fitter.Stability(fitted.X, fitted.Labels, spec.Algorithm, spec.K, config, Fitter.Samples(fitted.X, config, spec.Algorithm == "ward"));
        var sizes = Enumerable.Range(0, spec.K).Select(c => fitted.Labels.Count(l => l == c)).ToArray();
        return new ClusterRow(spec, Metrics.Silhouette(fitted.X, fitted.Labels), Metrics.DaviesBouldin(fitted.X, fitted.Labels),
            Metrics.CalinskiHarabasz(fitted.X, fitted.Labels), stability, sizes.Min() / (double)fitted.X.Length, sizes);
    }

    public static SegmentModel Deploy(Snapshot deploy, Snapshot profileSnapshot, Ledger ledger, IReadOnlyDictionary<string, string> descriptions, Spec spec, Config config)
    {
        var raw = Raw(deploy);
        var fitted = Fitter.Fit(raw, spec, config);
        var model = new SegmentModel
        {
            Spec = spec, Preprocess = fitted.Preprocess, Model = fitted.Model, Cutoff = deploy.Cutoff, ProfileCutoff = profileSnapshot.Cutoff,
            OverallMedian = Medians(raw), Segments = [],
        };
        // Giá trị kỳ vọng của mỗi nhóm đo ở mốc gần nhất đã biết kết cục, bằng chính mô hình triển khai.
        var past = Raw(profileSnapshot).Select(r => model.Place(r).Segment).ToArray();
        var value = SegmentValue.Learn(past, profileSnapshot.Outcomes, spec.K);
        var labels = raw.Select(r => model.Place(r).Segment).ToArray();
        var moneySorted = raw.Select(r => r[2]).OrderBy(v => v).ToArray();
        var total = raw.Sum(r => r[2]);
        var medians = Enumerable.Range(0, spec.K).Select(c => Medians(raw.Where((_, i) => labels[i] == c).ToList())).ToArray();
        var names = Naming.Unique(medians.Select(m => Naming.Describe(m, moneySorted)).ToList());
        var start = deploy.Cutoff.AddDays(-config.WindowDays);
        var baskets = deploy.Customers.Select(c => ledger.Codes[c.Id].Where(p => p.Date >= start && p.Date < deploy.Cutoff).Select(p => p.Code).Distinct().ToList()).ToList();
        var overall = baskets.SelectMany(b => b).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count() / (double)baskets.Count);
        for (var c = 0; c < spec.K; c++)
        {
            var members = Enumerable.Range(0, raw.Count).Where(i => labels[i] == c).ToList();
            var top = members.SelectMany(i => baskets[i]).GroupBy(code => code)
                .Select(g => (g.Key, Share: g.Count() / (double)members.Count))
                .Where(p => p.Share >= 0.08)
                .OrderByDescending(p => p.Share / overall[p.Key]).ThenByDescending(p => p.Share).Take(5)
                .Select(p => $"{descriptions.GetValueOrDefault(p.Key, p.Key)} ({p.Share * 100:0}% khách nhóm, gấp {(p.Share / overall[p.Key]).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',')} lần)").ToArray();
            var mean = Enumerable.Range(0, Snapshot.Names.Length).Select(j => members.Count == 0 ? 0 : members.Average(i => raw[i][j])).ToArray();
            model.Segments.Add(new Profile(c, names[c], members.Count, members.Count / (double)raw.Count, members.Sum(i => raw[i][2]) / total,
                medians[c], mean, value.Repurchase[c], value.Spend[c], value.LogSpend[c], top));
        }
        return model;
    }

    public static double[] Medians(IReadOnlyList<double[]> raw) => Enumerable.Range(0, Snapshot.Names.Length)
        .Select(j => raw.Count == 0 ? 0 : Preprocess.Quantile(raw.Select(r => r[j]).OrderBy(v => v).ToArray(), 0.5)).ToArray();

    public static Dictionary<string, string> Descriptions(Dataset data) => data.Sales.Where(l => l.Description.Length > 0)
        .GroupBy(l => l.Code).ToDictionary(g => g.Key, g => g.GroupBy(l => l.Description).OrderByDescending(x => x.Count()).First().Key.Replace(',', ' '));

    private static SnapshotInfo Info(string name, Snapshot s)
    {
        var spend = s.Outcomes.Select(o => o.Spend).OrderBy(v => v).ToArray();
        return new SnapshotInfo(name, s.Cutoff, s.Customers.Count, s.Outcomes.Average(o => o.Bought ? 1.0 : 0), spend.Average(), Preprocess.Quantile(spend, 0.5), Medians(Raw(s)));
    }

    public static Evaluation Run(Dataset data, Paths paths, Config config, Action<string> log, Spec? fixedSpec = null)
    {
        var watch = Stopwatch.StartNew();
        var ledger = Ledger.From(data);
        var s = Snapshots(ledger, config);
        foreach (var (name, snapshot) in s) log($"Mốc {name} {snapshot.Cutoff:yyyy-MM-dd}: {snapshot.Customers.Count} khách, mua lại {snapshot.Outcomes.Average(o => o.Bought ? 1.0 : 0):P1}");
        Spec chosen;
        List<Spec> best;
        int candidates, eligible;
        if (fixedSpec is null)
        {
            var grid = Grid(s["fit"], s["validation"], config, log);
            chosen = Select(grid, config.Tolerance).Spec;
            best = Spec.Algorithms.Where(a => grid.Any(c => c.Eligible && c.Spec.Algorithm == a))
                .Select(a => Select(grid.Where(c => c.Spec.Algorithm == a).ToList(), config.Tolerance).Spec)
                .OrderByDescending(b => b.Algorithm == chosen.Algorithm).ToList();
            best[0] = chosen;
            candidates = grid.Count;
            eligible = grid.Count(c => c.Eligible);
            Store.WriteCsv(paths.Artifact("validation_grid.csv"),
                "algorithm,feature_set,transform,k,dimensions,silhouette,davies_bouldin,calinski_harabasz,min_share,stability,r2,auc,capture10,capture20,eligible",
                grid.Select(c => string.Join(',', c.Spec.Algorithm, c.Spec.FeatureSet, c.Spec.Transform, c.Spec.K, c.Dimensions,
                    Store.Number(c.Silhouette), Store.Number(c.DaviesBouldin), Store.Number(c.CalinskiHarabasz), Store.Number(c.MinShare), Store.Number(c.Stability),
                    Store.Number(c.Validation.R2), Store.Number(c.Validation.Auc), Store.Number(c.Validation.Capture10), Store.Number(c.Validation.Capture20), c.Eligible ? 1 : 0)));
        }
        else
        {
            var old = Store.ReadJson<Evaluation>(paths.Artifact("evaluation.json"));
            (chosen, best, candidates, eligible) = (fixedSpec, old.BestPerAlgorithm, old.Candidates, old.Eligible);
        }
        log($"Chọn: {chosen.Id}");
        var validation = Compare(s["fit"], s["validation"], best, config);
        var predictions = new Dictionary<string, (double[] Log, double[] Rate, double[] Spend)>();
        var test = Compare(s["validation"], s["test"], best, config, predictions);
        foreach (var row in test) log($"Test {row.Name,-36} R² {row.Score.R2:0.0000}  AUC {row.Score.Auc:0.0000}  top10 {row.Score.Capture10:0.000}  top20 {row.Score.Capture20:0.000}");
        var chosenName = Spec.AlgorithmName(chosen.Algorithm);
        var intervals = Bootstrap(s["test"], predictions, chosenName, ["Luật RFM 6 nhóm", "Ô RFM 27 nhóm", "Chỉ số hoá đơn, 5 mức"], config.Seed);
        var clusters = best.Select(b => Describe(s["validation"], b, config)).ToList();
        var final = Fitter.Fit(Raw(s["validation"]), chosen, config);
        var testLabels = Fitter.Assign(final, Raw(s["test"]));
        var trainValue = SegmentValue.Learn(final.Labels, s["validation"].Outcomes, chosen.K);
        var testValue = SegmentValue.Learn(testLabels, s["test"].Outcomes, chosen.K);
        var segmentRows = Enumerable.Range(0, chosen.K).Select(c => new[]
        {
            final.Labels.Count(l => l == c), trainValue.Repurchase[c], trainValue.Spend[c],
            testLabels.Count(l => l == c), testValue.Repurchase[c], testValue.Spend[c],
        }).ToArray();

        var evaluation = new Evaluation
        {
            Chosen = chosen,
            Rule = $"R² dự báo cao nhất trong các cấu hình có nhóm nhỏ nhất từ {config.MinShare:P0} và ARI bootstrap từ {config.MinStability:0.00}; chênh không quá {config.Tolerance} thì lấy ít nhóm hơn",
            Candidates = candidates, Eligible = eligible,
            Snapshots = s.Select(p => Info(p.Key, p.Value)).ToList(),
            BestPerAlgorithm = best, Validation = validation, Test = test, TestClusters = clusters, Intervals = intervals, TestSegmentRows = segmentRows,
        };
        Store.WriteJson(paths.Artifact("evaluation.json"), evaluation);

        var descriptions = Descriptions(data);
        var model = Deploy(s["deploy"], s["test"], ledger, descriptions, chosen, config);
        Store.WriteJson(paths.Artifact("model.json"), model);
        WriteBook(paths, ledger, s["deploy"], model, config);
        foreach (var p in model.Segments) log($"Nhóm {p.Segment + 1}: {p.Name} – {p.Size} khách, {p.RevenueShare:P1} doanh thu, mua lại {p.Repurchase:P1}");
        log($"Xong sau {watch.Elapsed.TotalSeconds:0.0} s");
        return evaluation;
    }

    /// <summary>Sổ khách và sổ hoá đơn của cửa sổ triển khai, đủ để web chạy mà không đọc lại dữ liệu thô.</summary>
    public static void WriteBook(Paths paths, Ledger ledger, Snapshot deploy, SegmentModel model, Config config)
    {
        var start = deploy.Cutoff.AddDays(-config.WindowDays);
        var ids = deploy.Customers.Select(c => c.Id).ToHashSet();
        var returned = ledger.Credits.Where(c => c.Date >= start && c.Date < deploy.Cutoff).GroupBy(c => c.Customer).ToDictionary(g => g.Key, g => g.Sum(c => c.Value));
        Store.WriteCsv(paths.Artifact("customers.csv"), "id,country,returned,segment," + string.Join(',', Snapshot.Names),
            deploy.Customers.Select(c => $"{c.Id},{c.Country.Replace(',', ' ')},{Store.Number(returned.GetValueOrDefault(c.Id))},{model.Place(c.Raw).Segment}," + string.Join(',', c.Raw.Select(Store.Number))));
        Store.WriteCsv(paths.Artifact("invoices.csv"), "customer,number,date,value,units,products",
            ledger.Invoices.Where(i => ids.Contains(i.Customer) && i.Date >= start && i.Date < deploy.Cutoff)
                .Select(i => $"{i.Customer},{i.Number},{i.Date:yyyy-MM-ddTHH:mm},{Store.Number(i.Value)},{i.Units},{i.Products}"));
    }
}
