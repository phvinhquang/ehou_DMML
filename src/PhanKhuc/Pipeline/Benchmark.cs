using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using PhanKhuc.Cluster;
using PhanKhuc.Data;

namespace PhanKhuc.Pipeline;

public sealed record Measure(string Algorithm, int N, double Seconds, double FitMegabytes, double PeakMegabytes, string Labels);

public sealed record Timing(string Algorithm, int N, double Seconds, double MinSeconds, double MaxSeconds, double FitMegabytes, double PeakMegabytes, bool Repeatable);

public static class Benchmark
{
    public const int Repeats = 3;

    public static double[][] Customers(Paths paths) => Store.ReadCsv(paths.Artifact("customers.csv"))
        .Select(c => c.Skip(4).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToArray();

    /// <summary>Một lần đo: biến đổi đặc trưng và khớp một thuật toán trên n khách lấy ngẫu nhiên theo seed.</summary>
    public static string One(Paths paths, Config config, string algorithm, int n)
    {
        var spec = Store.ReadJson<SegmentModel>(paths.Artifact("model.json")).Spec;
        var all = Customers(paths);
        var random = new Random(config.Seed);
        var raw = all.OrderBy(_ => random.Next()).Take(n).ToList();
        var before = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var fitted = Fitter.Fit(raw, spec with { Algorithm = algorithm }, config);
        var seconds = watch.Elapsed.TotalSeconds;
        var allocated = (GC.GetTotalAllocatedBytes(true) - before) / 1048576.0;
        var hash = fitted.Labels.Aggregate(17L, (h, l) => unchecked(h * 31 + l));
        return JsonSerializer.Serialize(new Measure(algorithm, raw.Count, seconds, allocated, PeakMegabytes(), hash.ToString(CultureInfo.InvariantCulture)));
    }

    public static double PeakMegabytes()
    {
        const string status = "/proc/self/status";
        if (File.Exists(status))
        {
            var line = File.ReadLines(status).FirstOrDefault(l => l.StartsWith("VmHWM:", StringComparison.Ordinal));
            if (line is not null) return double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture) / 1024;
        }
        using var process = Process.GetCurrentProcess();
        return process.PeakWorkingSet64 / 1048576.0;
    }

    private static string Child(Paths paths, string algorithm, int n)
    {
        var host = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "PhanKhuc.exe" : "PhanKhuc");
        var info = new ProcessStartInfo(host) { RedirectStandardOutput = true };
        if (!File.Exists(host))
        {
            info.FileName = Environment.ProcessPath ?? throw new InvalidOperationException("Không xác định được tệp thực thi.");
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "PhanKhuc.dll"));
        }
        else if (!info.Environment.ContainsKey("DOTNET_ROOT") && Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
            info.Environment["DOTNET_ROOT"] = Path.GetDirectoryName(Environment.ProcessPath)!;
        foreach (var a in new[] { "bench-one", algorithm, n.ToString(CultureInfo.InvariantCulture) }) info.ArgumentList.Add(a);
        info.Environment["PHANKHUC_HOME"] = paths.Root;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Không khởi chạy được tiến trình đo.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"Phép đo {algorithm} n={n} thất bại.");
        return output.Trim().Split('\n')[^1];
    }

    public static List<Timing> Run(Paths paths, Config config, Action<string> log, Func<string, int, string>? runner = null, int[]? sizes = null)
    {
        runner ??= (algorithm, n) => Child(paths, algorithm, n);
        var total = Customers(paths).Length;
        sizes ??= [1000, 2000, 3000, total];
        var results = new List<Timing>();
        foreach (var n in sizes)
        foreach (var algorithm in Spec.Algorithms)
        {
            var runs = Enumerable.Range(0, Repeats).Select(_ => JsonSerializer.Deserialize<Measure>(runner(algorithm, n))!).ToList();
            var seconds = runs.Select(r => r.Seconds).OrderBy(v => v).ToArray();
            var timing = new Timing(algorithm, runs[0].N, seconds[Repeats / 2], seconds[0], seconds[^1],
                runs.Select(r => r.FitMegabytes).OrderBy(v => v).ElementAt(Repeats / 2),
                runs.Select(r => r.PeakMegabytes).OrderBy(v => v).ElementAt(Repeats / 2),
                runs.Select(r => r.Labels).Distinct().Count() == 1);
            results.Add(timing);
            log($"  n={timing.N,-5} {Spec.AlgorithmName(algorithm),-14} {timing.Seconds:0.000} s, cấp phát {timing.FitMegabytes:0} MB, đỉnh {timing.PeakMegabytes:0} MB, lặp giống nhau: {timing.Repeatable}");
        }
        Store.WriteJson(paths.Artifact("benchmark.json"), new { machine = $"{Environment.ProcessorCount} luồng, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}", repeats = Repeats, results });
        return results;
    }
}
