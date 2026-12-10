using System.Diagnostics;
using System.Globalization;
using PhanKhuc.Cluster;
using PhanKhuc.Data;
using PhanKhuc.Eval;

namespace PhanKhuc.Pipeline;

/// <summary>Các phân tích bổ sung sau khi đã chốt mô hình; không dùng để chọn cấu hình.</summary>
public static class Analyzer
{
    public static void Run(IReadOnlyList<Line?> lines, Paths paths, Config config, Action<string> log)
    {
        var model = Store.ReadJson<SegmentModel>(paths.Artifact("model.json"));
        var spec = model.Spec;
        var data = Retail.Clean(lines);
        var ledger = Ledger.From(data);
        var s = Trainer.Snapshots(ledger, config);
        var fit = s["fit"];
        var val = s["validation"];
        var test = s["test"];
        var deploy = s["deploy"];
        var final = Fitter.Fit(Trainer.Raw(val), spec, config);
        var finalValue = SegmentValue.Learn(final.Labels, val.Outcomes, spec.K);
        var testLabels = Fitter.Assign(final, Trainer.Raw(test));
        var output = new Dictionary<string, object>();

        (ForwardScore Score, Fitted Fitted, int[] Labels) Evaluate(Snapshot train, Snapshot target, Spec sp, Preprocess? preprocess = null, Config? cfg = null)
        {
            cfg ??= config;
            var raw = Trainer.Raw(train);
            Fitted fitted;
            if (preprocess is null) fitted = Fitter.Fit(raw, sp, cfg);
            else
            {
                var x = raw.Select(preprocess.Apply).ToArray();
                fitted = Fitter.Ordered(sp, preprocess, Fitter.Cluster(x, sp.Algorithm, sp.K, cfg.Seed, cfg), x, raw);
            }
            var labels = Fitter.Assign(fitted, Trainer.Raw(target));
            return (Forward.Score(target.Outcomes, labels, SegmentValue.Learn(fitted.Labels, train.Outcomes, sp.K)), fitted, labels);
        }

        log("Quét số nhóm");
        {
            var raw = Trainer.Raw(fit);
            var preprocess = Preprocess.Fit(raw, spec.FeatureSet, spec.Transform, config);
            var x = raw.Select(preprocess.Apply).ToArray();
            var tree = Ward.Build(x);
            var samples = Fitter.Samples(x, config, true);
            output["kSweep"] = Enumerable.Range(2, 11).Select(k =>
            {
                var sp = spec with { K = k };
                var f = Fitter.Ordered(sp, preprocess, Fitter.Cluster(x, sp.Algorithm, k, config.Seed, config, tree), x, raw);
                var labels = Fitter.Assign(f, Trainer.Raw(val));
                var score = Forward.Score(val.Outcomes, labels, SegmentValue.Learn(f.Labels, fit.Outcomes, k));
                return new
                {
                    k, silhouette = Metrics.Silhouette(x, f.Labels), daviesBouldin = Metrics.DaviesBouldin(x, f.Labels),
                    calinskiHarabasz = Metrics.CalinskiHarabasz(x, f.Labels), stability = Fitter.Stability(x, f.Labels, sp.Algorithm, k, config, samples),
                    minShare = Enumerable.Range(0, k).Min(c => f.Labels.Count(l => l == c)) / (double)x.Length, r2 = score.R2, auc = score.Auc,
                };
            }).ToList();
        }

        log("Độ nhạy theo seed");
        output["seeds"] = Enumerable.Range(0, 20).Select(i =>
        {
            var f = Fitter.Fit(Trainer.Raw(val), spec, config, config.Seed + i);
            var labels = Fitter.Assign(f, Trainer.Raw(test));
            var score = Forward.Score(test.Outcomes, labels, SegmentValue.Learn(f.Labels, val.Outcomes, spec.K));
            return new { seed = config.Seed + i, ari = Metrics.AdjustedRand(testLabels, labels), r2 = score.R2, auc = score.Auc };
        }).ToList();

        log("Độ dài cửa sổ quan sát");
        output["windows"] = new[] { 90, 180, 270, 365, 450 }.Select(days =>
        {
            var a = Snapshot.Build(ledger, config.ValidationCutoff, days, config.OutcomeMonths);
            var b = Snapshot.Build(ledger, config.TestCutoff, days, config.OutcomeMonths);
            var r = Evaluate(a, b, spec);
            return new { days, fitCustomers = a.Customers.Count, testCustomers = b.Customers.Count, r.Score.R2, r.Score.Auc, r.Score.Capture20 };
        }).ToList();

        log("Bỏ từng đặc trưng");
        output["ablation"] = Preprocess.ColumnsOf(spec.FeatureSet).Select(column =>
        {
            var columns = Preprocess.ColumnsOf(spec.FeatureSet).Where(c => c != column).ToArray();
            var preprocess = Preprocess.Fit(Trainer.Raw(val), spec.FeatureSet, spec.Transform, config, columns);
            var r = Evaluate(val, test, spec, preprocess);
            return new { removed = Snapshot.Names[column], r.Score.R2, r.Score.Auc, ari = Metrics.AdjustedRand(testLabels, r.Labels) };
        }).ToList();

        log("Phép biến đổi");
        output["transforms"] = new[] { ("logz", config.ClipQuantile), ("logz", 0.0), ("rank", config.ClipQuantile), ("z", 0.0) }.Select(t =>
        {
            var cfg = config with { ClipQuantile = t.Item2 };
            var r = Evaluate(val, test, spec with { Transform = t.Item1 }, null, cfg);
            var sizes = Enumerable.Range(0, spec.K).Select(c => r.Fitted.Labels.Count(l => l == c)).ToArray();
            return new
            {
                transform = t.Item1, clip = t.Item2, silhouette = Metrics.Silhouette(r.Fitted.X, r.Fitted.Labels),
                minShare = sizes.Min() / (double)r.Fitted.X.Length, maxShare = sizes.Max() / (double)r.Fitted.X.Length,
                r.Score.R2, r.Score.Auc, r.Score.Capture20,
            };
        }).ToList();

        log("Trượt mốc theo tháng");
        output["rolling"] = Enumerable.Range(0, 7).Select(i =>
        {
            var cut = new DateTime(2010, 12, 10).AddMonths(i);
            var a = Snapshot.Build(ledger, cut, config.WindowDays, config.OutcomeMonths);
            var b = Snapshot.Build(ledger, cut.AddMonths(config.OutcomeMonths), config.WindowDays, config.OutcomeMonths);
            var rows = Trainer.Compare(a, b, [spec], config);
            double R2(string name) => rows.Single(r => r.Name == name).Score.R2;
            double Auc(string name) => rows.Single(r => r.Name == name).Score.Auc;
            var chosen = rows[0].Name;
            return new
            {
                fit = cut.ToString("yyyy-MM-dd"), target = b.Cutoff.ToString("yyyy-MM-dd"), customers = b.Customers.Count,
                repurchase = b.Outcomes.Average(o => o.Bought ? 1.0 : 0),
                chosen = R2(chosen), rfm = R2("Luật RFM 6 nhóm"), frequency = R2("Chỉ số hoá đơn, 5 mức"), cells = R2("Ô RFM 27 nhóm"), regression = R2("Hồi quy trên 8 biến (có giám sát)"),
                chosenAuc = Auc(chosen), rfmAuc = Auc("Luật RFM 6 nhóm"), frequencyAuc = Auc("Chỉ số hoá đơn, 5 mức"),
            };
        }).ToList();

        log("Chiến dịch theo ngân sách");
        {
            var raw = Trainer.Raw(val);
            var target = Trainer.Raw(test);
            var value = test.Outcomes.Select(o => o.Spend).ToArray();
            var rfm = Baselines.RfmSegments(raw);
            var freq = Baselines.FrequencyBins();
            double[] Scores(Rule rule)
            {
                var profile = SegmentValue.Learn(raw.Select(rule.Label).ToArray(), val.Outcomes, rule.Groups);
                return target.Select(r => profile.Spend[rule.Label(r)]).ToArray();
            }
            var regression = Regression.Fit(raw, val.Outcomes, config);
            var rankings = new Dictionary<string, double[]>
            {
                [Spec.AlgorithmName(spec.Algorithm)] = testLabels.Select(l => finalValue.Spend[l]).ToArray(),
                ["Luật RFM 6 nhóm"] = Scores(rfm),
                ["Chỉ số hoá đơn, 5 mức"] = Scores(freq),
                ["Xếp theo chi tiêu 12 tháng qua"] = target.Select(r => r[2]).ToArray(),
                ["Nhóm trước, chi tiêu qua sau"] = target.Select((r, i) => finalValue.Spend[testLabels[i]] * 1e7 + r[2]).ToArray(),
                ["Biết trước tương lai (trần)"] = value,
            };
            var shares = new[] { 0.05, 0.10, 0.20, 0.30, 0.50 };
            output["campaign"] = rankings.Select(p => new { name = p.Key, capture = shares.Select(q => Metrics.Capture(value, p.Value, q)).ToArray() }).ToList();
            output["campaignShares"] = shares;
            var random = new Random(config.Seed);
            var n = value.Length;
            var picks = Enumerable.Range(0, 1000).Select(_ => Enumerable.Range(0, n).Select(_ => random.Next(n)).ToArray()).ToList();
            var segmentScore = rankings[Spec.AlgorithmName(spec.Algorithm)];
            var spendScore = rankings["Xếp theo chi tiêu 12 tháng qua"];
            output["campaignIntervals"] = new[] { 0.05, 0.10, 0.20, 0.30 }.Select(q =>
            {
                double Difference(int[] p) => Metrics.Capture(p.Select(i => value[i]).ToArray(), p.Select(i => spendScore[i]).ToArray(), q)
                                              - Metrics.Capture(p.Select(i => value[i]).ToArray(), p.Select(i => segmentScore[i]).ToArray(), q);
                var draws = picks.Select(Difference).OrderBy(v => v).ToArray();
                return new { share = q, difference = Difference(Enumerable.Range(0, n).ToArray()), low = Preprocess.Quantile(draws, 0.025), high = Preprocess.Quantile(draws, 0.975) };
            }).ToList();
            output["regressionTest"] = regression.Evaluate(test);
        }

        log("Chuyển nhóm giữa hai kỳ");
        {
            var before = test.Customers.ToDictionary(c => c.Id, c => model.Place(c.Raw).Segment);
            var after = deploy.Customers.ToDictionary(c => c.Id, c => model.Place(c.Raw).Segment);
            var matrix = Enumerable.Range(0, spec.K).Select(_ => new int[spec.K + 1]).ToArray();
            var arrivals = new int[spec.K];
            foreach (var (id, segment) in before) matrix[segment][after.TryGetValue(id, out var next) ? next : spec.K]++;
            foreach (var (id, segment) in after)
                if (!before.ContainsKey(id)) arrivals[segment]++;
            output["migration"] = new { from = test.Cutoff, to = deploy.Cutoff, matrix, arrivals };
        }

        log("Nhóm con");
        {
            var predictions = testLabels.Select(l => finalValue.LogSpend[l]).ToArray();
            var rates = testLabels.Select(l => finalValue.Repurchase[l]).ToArray();
            var rfm = Baselines.RfmSegments(Trainer.Raw(val));
            var rfmValue = SegmentValue.Learn(Trainer.Raw(val).Select(rfm.Label).ToArray(), val.Outcomes, rfm.Groups);
            var groups = new (string, Func<Customer, bool>)[]
            {
                ("Khách ở Anh", c => c.Country == "United Kingdom"), ("Khách ngoài Anh", c => c.Country != "United Kingdom"),
                ("Một hoá đơn trong cửa sổ", c => c.Raw[1] <= 1), ("Từ hai hoá đơn", c => c.Raw[1] > 1),
                ("Mua lần đầu dưới 90 ngày trước", c => c.Raw[5] < 90), ("Mua lần đầu từ 90 ngày trước", c => c.Raw[5] >= 90),
                ("Có trả hàng", c => c.Raw[6] > 0), ("Không trả hàng", c => c.Raw[6] <= 0),
            };
            output["subgroups"] = groups.Where(g => test.Customers.Count(g.Item2) >= 2).Select(g =>
            {
                var index = Enumerable.Range(0, test.Customers.Count).Where(i => g.Item2(test.Customers[i])).ToArray();
                var actual = index.Select(i => Math.Log(1 + test.Outcomes[i].Spend)).ToArray();
                var bought = index.Select(i => test.Outcomes[i].Bought).ToArray();
                return new
                {
                    name = g.Item1, n = index.Length, repurchase = bought.Count(b => b) / (double)Math.Max(1, index.Length),
                    r2 = Metrics.RSquared(actual, index.Select(i => predictions[i]).ToArray()),
                    auc = Metrics.Auc(bought, index.Select(i => rates[i]).ToArray()),
                    rfmR2 = Metrics.RSquared(actual, index.Select(i => rfmValue.LogSpend[rfm.Label(test.Customers[i].Raw)]).ToArray()),
                    meanPredicted = index.Average(i => rates[i]),
                };
            }).ToList();
            output["calibration"] = Enumerable.Range(0, spec.K).Select(c => new
            {
                segment = c, predicted = finalValue.Repurchase[c],
                actual = testLabels.Select((l, i) => (l, i)).Where(p => p.l == c).Select(p => test.Outcomes[p.i].Bought ? 1.0 : 0).DefaultIfEmpty(0).Average(),
                predictedSpend = finalValue.Spend[c],
                actualSpend = testLabels.Select((l, i) => (l, i)).Where(p => p.l == c).Select(p => test.Outcomes[p.i].Spend).DefaultIfEmpty(0).Average(),
            }).ToList();
        }

        log("Lệch mức giữa hai kỳ");
        {
            var actual = test.Outcomes.Select(o => Math.Log(1 + o.Spend)).ToArray();
            var rows = new List<object>();
            var raw = Trainer.Raw(val);
            void Add(string name, double[] prediction)
            {
                var shift = actual.Average() - prediction.Average();
                rows.Add(new
                {
                    name, predictedMean = prediction.Average(), actualMean = actual.Average(),
                    r2 = Metrics.RSquared(actual, prediction),
                    r2Recentered = Metrics.RSquared(actual, prediction.Select(v => v + shift).ToArray()),
                });
            }
            Add(Spec.AlgorithmName(spec.Algorithm), testLabels.Select(l => finalValue.LogSpend[l]).ToArray());
            foreach (var rule in new[] { Baselines.RfmSegments(raw), Baselines.RfmCells(raw), Baselines.FrequencyBins() })
            {
                var profile = SegmentValue.Learn(raw.Select(rule.Label).ToArray(), val.Outcomes, rule.Groups);
                Add(rule.Name, Trainer.Raw(test).Select(r => profile.LogSpend[rule.Label(r)]).ToArray());
            }
            output["levelShift"] = rows;
        }

        log("Chất lượng mô hình triển khai");
        {
            var raw = Trainer.Raw(deploy);
            var x = raw.Select(model.Preprocess.Apply).ToArray();
            var labels = x.Select(model.Model.Assign).ToArray();
            var older = Fitter.Assign(final, raw);
            output["deployQuality"] = new
            {
                silhouette = Metrics.Silhouette(x, labels), daviesBouldin = Metrics.DaviesBouldin(x, labels),
                stability = Fitter.Stability(x, labels, spec.Algorithm, spec.K, config, Fitter.Samples(x, config, spec.Algorithm == "ward")),
                minShare = Enumerable.Range(0, spec.K).Min(c => labels.Count(l => l == c)) / (double)x.Length,
                ariWithTestModel = Metrics.AdjustedRand(older, labels),
                centersScaled = model.Model.Centers,
            };
        }

        log("Giữ hay bỏ dòng trùng");
        {
            var dropped = Retail.Clean(lines, true);
            var other = Trainer.Snapshots(Ledger.From(dropped), config);
            var f = Evaluate(other["validation"], other["test"], spec);
            var map = other["test"].Customers.Select((c, i) => (c.Id, i)).ToDictionary(p => p.Id, p => f.Labels[p.i]);
            var common = test.Customers.Select((c, i) => (c.Id, i)).Where(p => map.ContainsKey(p.Id)).ToList();
            output["duplicates"] = new
            {
                kept = data.Report.ExactDuplicatesKept, salesBefore = data.Sales.Sum(l => l.Value), salesAfter = dropped.Sales.Sum(l => l.Value),
                f.Score.R2, f.Score.Auc, ari = Metrics.AdjustedRand(common.Select(p => testLabels[p.i]).ToArray(), common.Select(p => map[p.Id]).ToArray()),
            };
        }

        log("Kiểm tra nhất quán");
        {
            var saved = Store.ReadCsv(paths.Artifact("customers.csv")).ToDictionary(c => int.Parse(c[0], CultureInfo.InvariantCulture), c => int.Parse(c[3], CultureInfo.InvariantCulture));
            var mismatches = deploy.Customers.Count(c => saved.GetValueOrDefault(c.Id, -1) != model.Place(c.Raw).Segment);
            var start = deploy.Cutoff.AddDays(-config.WindowDays);
            var direct = new Dictionary<int, (double Gross, double Back, HashSet<string> Invoices)>();
            foreach (var l in data.Sales.Concat(data.Returns))
            {
                if (l.Date < start || l.Date >= deploy.Cutoff) continue;
                var id = l.Customer!.Value;
                if (!direct.TryGetValue(id, out var d)) d = (0, 0, new HashSet<string>());
                if (l.Quantity > 0) { d.Gross += l.Value; d.Invoices.Add(l.Invoice); }
                else d.Back -= l.Value;
                direct[id] = d;
            }
            var money = deploy.Customers.Max(c => Math.Abs(Math.Max(0, direct[c.Id].Gross - direct[c.Id].Back) - c.Raw[2]));
            var count = deploy.Customers.Count(c => direct[c.Id].Invoices.Count != (int)c.Raw[1]);
            output["consistency"] = new { customers = deploy.Customers.Count, segmentMismatches = mismatches, maxMoneyDifference = money, frequencyMismatches = count };
        }

        log("Hội tụ, thời gian gán, tập trung doanh thu");
        {
            var raw = Trainer.Raw(deploy);
            var preprocess = Preprocess.Fit(raw, spec.FeatureSet, spec.Transform, config);
            var x = raw.Select(preprocess.Apply).ToArray();
            output["convergence"] = new
            {
                kmeans = KMeans.Run(x, spec.K, config.Seed, config.Restarts, config.MaxIterations).Trace,
                gmm = Mixture.Run(x, spec.K, config.Seed, config.MaxIterations).Trace,
                ward = Ward.Build(x).Heights.OrderBy(h => h).TakeLast(15).ToList(),
                components = Preprocess.Fit(raw, "pca", spec.Transform, config).Components.Length,
            };
            var micro = raw.Select(r =>
            {
                var watch = Stopwatch.StartNew();
                model.Place(r);
                model.Explain(r);
                return watch.Elapsed.TotalMilliseconds * 1000;
            }).OrderBy(v => v).ToArray();
            output["latency"] = new { median = Preprocess.Quantile(micro, 0.5), p95 = Preprocess.Quantile(micro, 0.95), max = micro[^1] };
            var money = raw.Select(r => r[2]).OrderByDescending(v => v).ToArray();
            output["concentration"] = new[] { 0.01, 0.05, 0.10, 0.20 }.Select(q => new { share = q, revenue = money.Take((int)Math.Round(q * money.Length)).Sum() / money.Sum() }).ToList();
            output["featureStats"] = Snapshot.Names.Select((name, j) =>
            {
                var v = raw.Select(r => r[j]).OrderBy(u => u).ToArray();
                var mean = v.Average();
                var sd = Math.Sqrt(v.Sum(u => (u - mean) * (u - mean)) / v.Length);
                return new { name, min = v[0], q25 = Preprocess.Quantile(v, 0.25), median = Preprocess.Quantile(v, 0.5), q75 = Preprocess.Quantile(v, 0.75), q99 = Preprocess.Quantile(v, 0.99), max = v[^1], mean, skew = sd == 0 ? 0 : v.Average(u => Math.Pow((u - mean) / sd, 3)) };
            }).ToList();
            var logs = raw.Select(r => r.Select(u => Math.Log(1 + u)).ToArray()).ToArray();
            output["correlation"] = Enumerable.Range(0, 8).Select(a => Enumerable.Range(0, 8).Select(b => Correlation(logs, a, b)).ToArray()).ToArray();
            output["centers"] = Enumerable.Range(0, spec.K).Select(c =>
            {
                var members = raw.Where(r => model.Place(r).Segment == c).Select(model.Preprocess.Scale).ToList();
                return Enumerable.Range(0, model.Preprocess.Columns.Length).Select(j => members.Count == 0 ? 0 : members.Average(m => m[j])).ToArray();
            }).ToList();
            output["certainty"] = Enumerable.Range(0, spec.K).Select(c =>
            {
                var values = raw.Select(r => model.Place(r)).Where(p => p.Segment == c).Select(p => model.Certainty(p.Scores)).OrderBy(v => v).ToArray();
                return new { segment = c, median = values.Length == 0 ? 0 : Preprocess.Quantile(values, 0.5), low = values.Length == 0 ? 0 : values.Count(v => v < (model.Model.Covariances.Length > 0 ? 0.6 : 0.1)) / (double)values.Length };
            }).ToList();
            output["sample"] = Enumerable.Range(0, raw.Count).Where(i => i % 3 == 0).Select(i => new[] { raw[i][0], raw[i][1], raw[i][2], model.Place(raw[i]).Segment }).ToList();
        }

        Store.WriteJson(paths.Artifact("analysis.json"), output);
        log("Đã ghi analysis.json");
    }

    public static double Correlation(double[][] x, int a, int b)
    {
        var ma = x.Average(r => r[a]);
        var mb = x.Average(r => r[b]);
        double sab = 0, saa = 0, sbb = 0;
        foreach (var r in x)
        {
            sab += (r[a] - ma) * (r[b] - mb);
            saa += (r[a] - ma) * (r[a] - ma);
            sbb += (r[b] - mb) * (r[b] - mb);
        }
        return saa == 0 || sbb == 0 ? 0 : sab / Math.Sqrt(saa * sbb);
    }
}
