using System.Globalization;
using System.Text;
using PhanKhuc;
using PhanKhuc.Data;
using PhanKhuc.Pipeline;
using PhanKhuc.Web;

return Cli.Run(args);

namespace PhanKhuc
{
    public static class Cli
    {
        public static int Run(string[] args, Config? config = null, string? root = null)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            try { Console.OutputEncoding = Encoding.UTF8; }
            catch (IOException) { /* đầu ra không phải cửa sổ dòng lệnh */ }
            config ??= new Config();
            var paths = new Paths(root ?? Config.Home());
            var command = args.Length > 0 ? args[0] : "serve";
            try
            {
                switch (command)
                {
                    case "prepare": Prepare(paths); break;
                    case "train": Train(paths, config, null); break;
                    case "quick": Train(paths, config, Store.ReadJson<SegmentModel>(paths.Artifact("model.json")).Spec); break;
                    case "analyze": Analyzer.Run(Retail.Read(paths.RawZip).ToList(), paths, config, Console.WriteLine); break;
                    case "benchmark": Benchmark.Run(paths, config, Console.WriteLine); break;
                    case "bench-one": Console.WriteLine(Benchmark.One(paths, config, args[1], int.Parse(args[2], CultureInfo.InvariantCulture))); break;
                    case "all":
                        Train(paths, config, null);
                        Benchmark.Run(paths, config, Console.WriteLine);
                        Analyzer.Run(Retail.Read(paths.RawZip).ToList(), paths, config, Console.WriteLine);
                        break;
                    case "serve":
                        var port = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 5000;
                        WebApp.Build(paths, config, port).Run();
                        break;
                    default:
                        Console.Error.WriteLine("Lệnh: prepare | train | quick | analyze | benchmark | all | serve [cổng]");
                        return 2;
                }
                return 0;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException or IndexOutOfRangeException)
            {
                Console.Error.WriteLine($"Lỗi: {error.Message}");
                return 1;
            }
        }

        private static Dataset Load(Paths paths) => Retail.Clean(Retail.Read(paths.RawZip));

        private static Dataset Prepare(Paths paths)
        {
            var data = Load(paths);
            Store.WriteJson(paths.Artifact("preparation_report.json"), data.Report);
            var r = data.Report;
            Console.WriteLine($"Đọc {r.Rows} dòng; trùng giữa hai trang {r.Overlap}; thiếu mã khách {r.NoCustomer}; mã không phải hàng {r.NonProduct}; giá trị không hợp lệ {r.BadValue}");
            Console.WriteLine($"Còn {r.Sales} dòng bán, {r.Returns} dòng trả; {r.Customers} khách, {r.Invoices} hoá đơn, {r.First:yyyy-MM-dd} đến {r.Last:yyyy-MM-dd}");
            return data;
        }

        private static void Train(Paths paths, Config config, Spec? spec)
        {
            var lines = new List<string>();
            void Log(string text)
            {
                lines.Add(text);
                Console.WriteLine(text);
            }
            var data = Prepare(paths);
            Trainer.Run(data, paths, config, Log, spec);
            if (spec is null) File.WriteAllLines(paths.Artifact("train_log.txt"), lines);
        }
    }
}
