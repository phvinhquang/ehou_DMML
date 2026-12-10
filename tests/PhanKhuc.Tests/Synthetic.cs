using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using PhanKhuc.Data;

namespace PhanKhuc.Tests;

/// <summary>Dữ liệu giả nhỏ có ba kiểu khách rõ ràng, ghi đúng định dạng gói thật.</summary>
public static class Synthetic
{
    public static readonly Config Small = new() { Bootstraps = 3, Restarts = 3, MaxIterations = 60, MaxK = 4, MinStability = 0.3, MinShare = 0.02, Tolerance = 0.01 };

    public static List<Line> Lines()
    {
        var random = new Random(7);
        var lines = new List<Line>();
        var invoice = 100000;
        for (var customer = 1; customer <= 150; customer++)
        {
            var kind = customer % 3;
            var gap = kind == 0 ? 15 : kind == 1 ? 55 : 170;
            var date = new DateTime(2009, 12, 1, 10, 0, 0).AddDays(random.Next(gap));
            while (date < new DateTime(2011, 12, 9))
            {
                var sheet = date < new DateTime(2010, 12, 10) ? "sheet1" : "sheet2";
                invoice++;
                for (var i = 0; i < 2 + random.Next(3); i++)
                {
                    var quantity = kind == 0 ? 20 + random.Next(10) : kind == 1 ? 6 + random.Next(4) : 1 + random.Next(2);
                    lines.Add(new Line(sheet, invoice.ToString(CultureInfo.InvariantCulture), (10000 + random.Next(40)).ToString(CultureInfo.InvariantCulture),
                        "HANG THU", quantity, date, 2 + random.Next(3), customer, customer % 10 == 0 ? "France" : "United Kingdom"));
                }
                if (customer % 7 == 0 && random.Next(4) == 0)
                    lines.Add(new Line(sheet, "C" + invoice, "10001", "HANG THU", -1, date.AddHours(1), 2, customer, "United Kingdom"));
                date = date.AddSeconds(Math.Round(86400 * gap * (0.6 + random.NextDouble() * 0.8)));
            }
        }
        // Một dòng phí, một dòng thiếu mã khách, một dòng giá bằng 0 và một dòng lặp y hệt.
        lines.Add(new Line("sheet1", "200001", "POST", "PHI", 1, new DateTime(2010, 3, 1), 5, 1, "France"));
        lines.Add(new Line("sheet1", "200002", "10001", "HANG THU", 1, new DateTime(2010, 3, 1), 5, null, "France"));
        lines.Add(new Line("sheet1", "200003", "10001", "HANG THU", 1, new DateTime(2010, 3, 1), 0, 1, "France"));
        var twin = new Line("sheet1", "200004", "10002", "HANG THU", 1, new DateTime(2010, 3, 2), 3, 2, "United Kingdom");
        lines.Add(twin);
        lines.Add(twin);
        // Dòng của trang sau rơi vào khoảng ngày đã có ở trang trước.
        lines.Add(twin with { Sheet = "sheet2" });
        return lines;
    }

    public static void WriteZip(string path, IReadOnlyList<Line> lines)
    {
        var xlsx = new MemoryStream();
        using (var zip = new ZipArchive(xlsx, ZipArchiveMode.Create, true))
        {
            var sheets = lines.GroupBy(l => l.Sheet).OrderBy(g => g.Key).ToList();
            for (var s = 0; s < sheets.Count; s++)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"xl/worksheets/sheet{s + 1}.xml").Open(), new UTF8Encoding(false));
                writer.Write("<worksheet><sheetData>");
                writer.Write(Row(1, ["Invoice", "StockCode", "Description", "Quantity", "InvoiceDate", "Price", "Customer ID", "Country"], new bool[8]));
                var n = 1;
                foreach (var l in sheets[s])
                {
                    var serial = (l.Date - new DateTime(1899, 12, 30)).TotalDays.ToString("R", CultureInfo.InvariantCulture);
                    writer.Write(Row(++n, [l.Invoice, l.Code, l.Description, l.Quantity.ToString(CultureInfo.InvariantCulture), serial, l.Price.ToString(CultureInfo.InvariantCulture), l.Customer?.ToString(CultureInfo.InvariantCulture) ?? "", l.Country],
                        [false, false, false, true, true, true, true, false]));
                }
                writer.Write("</sheetData></worksheet>");
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var outer = ZipFile.Open(path, ZipArchiveMode.Create);
        using var target = outer.CreateEntry("online_retail_II.xlsx").Open();
        xlsx.Position = 0;
        xlsx.CopyTo(target);
    }

    private static string Row(int number, string[] values, bool[] numeric)
    {
        var text = new StringBuilder($"<row r=\"{number}\">");
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i].Length == 0) continue;
            var reference = $"{(char)('A' + i)}{number}";
            text.Append(numeric[i] ? $"<c r=\"{reference}\"><v>{values[i]}</v></c>" : $"<c r=\"{reference}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(values[i])}</t></is></c>");
        }
        return text.Append("</row>").ToString();
    }
}

/// <summary>Chạy trọn pipeline một lần trên dữ liệu giả, dùng chung cho các phép thử.</summary>
public sealed class Trained : IDisposable
{
    public Paths Paths { get; } = new(Directory.CreateTempSubdirectory("pk-test-").FullName);

    public Trained()
    {
        Synthetic.WriteZip(Paths.RawZip, Synthetic.Lines());
        var code = Cli.Run(["train"], Synthetic.Small, Paths.Root);
        if (code != 0) throw new InvalidOperationException("Huấn luyện trên dữ liệu giả thất bại.");
    }

    public void Dispose() => Directory.Delete(Paths.Root, true);
}
