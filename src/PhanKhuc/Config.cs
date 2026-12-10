namespace PhanKhuc;

/// <summary>Toàn bộ ngưỡng và đường dẫn của hệ thống.</summary>
public sealed record Config
{
    public int Seed { get; init; } = 42;
    public int WindowDays { get; init; } = 365;
    public int OutcomeMonths { get; init; } = 3;
    public DateTime FitCutoff { get; init; } = new(2011, 3, 10);
    public DateTime ValidationCutoff { get; init; } = new(2011, 6, 10);
    public DateTime TestCutoff { get; init; } = new(2011, 9, 10);
    public DateTime DeployCutoff { get; init; } = new(2011, 12, 10);
    public int MinK { get; init; } = 3;
    public int MaxK { get; init; } = 8;
    public int Restarts { get; init; } = 10;
    public int MaxIterations { get; init; } = 200;
    public int Bootstraps { get; init; } = 20;
    public double MinShare { get; init; } = 0.03;
    public double MinStability { get; init; } = 0.80;
    public double Tolerance { get; init; } = 0.005;
    public double ClipQuantile { get; init; } = 0.01;
    public double PcaVariance { get; init; } = 0.90;

    public static string Home()
    {
        var env = Environment.GetEnvironmentVariable("PHANKHUC_HOME");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "data", "raw"))) return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }
}

public sealed record Paths(string Root)
{
    public string RawZip => Path.Combine(Root, "data", "raw", "online_retail_ii.zip");
    public string Artifacts => Path.Combine(Root, "data", "artifacts");
    public string Runtime => Path.Combine(Root, "data", "runtime");
    public string Artifact(string name) => Path.Combine(Artifacts, name);
}
