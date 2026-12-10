using System.Globalization;
using System.IO.Compression;

namespace PhanKhuc.Data;

public sealed record Line(string Sheet, string Invoice, string Code, string Description, int Quantity, DateTime Date, double Price, int? Customer, string Country)
{
    public bool IsCancellation => Invoice.StartsWith('C');
    public double Value => Quantity * Price;
}

/// <summary>Đếm số dòng bị loại ở từng bước làm sạch; các tổng phải khớp.</summary>
public sealed class CleaningReport
{
    public int Rows { get; set; }
    public Dictionary<string, int> RowsBySheet { get; } = new();
    public int Unreadable { get; set; }
    public int Overlap { get; set; }
    public int OverlapMatched { get; set; }
    public int NoCustomer { get; set; }
    public int NonProduct { get; set; }
    public int BadValue { get; set; }
    public int Sales { get; set; }
    public int Returns { get; set; }
    public int ExactDuplicatesKept { get; set; }
    public double SalesValueNoCustomer { get; set; }
    public double SalesValueAll { get; set; }
    public int Customers { get; set; }
    public int Invoices { get; set; }
    public DateTime First { get; set; }
    public DateTime Last { get; set; }
    public Dictionary<string, int> NonProductCodes { get; set; } = new();
    public Dictionary<string, double> MonthlySales { get; set; } = new();
    public Dictionary<string, int> MonthlyCustomers { get; set; } = new();
    public Dictionary<string, double> CountrySales { get; set; } = new();

    public bool Balanced => Rows == Unreadable + Overlap + NoCustomer + NonProduct + BadValue + Sales + Returns;
}

public sealed record Dataset(IReadOnlyList<Line> Sales, IReadOnlyList<Line> Returns, CleaningReport Report);

public static class Retail
{
    private static readonly DateTime ExcelEpoch = new(1899, 12, 30);

    public static IEnumerable<Line?> Read(string zipPath)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("Không thấy gói dữ liệu Online Retail II.", zipPath);
        var buffer = new MemoryStream();
        using (var outer = ZipFile.OpenRead(zipPath))
        {
            var entry = outer.Entries.SingleOrDefault(e => e.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("Gói dữ liệu phải chứa đúng một tệp xlsx.");
            using var inner = entry.Open();
            inner.CopyTo(buffer);
        }
        buffer.Position = 0;
        string? sheet = null;
        foreach (var (name, cells) in XlsxReader.Rows(buffer, 8))
        {
            if (name != sheet)
            {
                sheet = name;
                if (cells[0] != "Invoice") throw new InvalidDataException($"Trang {name} không có dòng tiêu đề mong đợi.");
                continue;
            }
            yield return Parse(name, cells);
        }
    }

    public static Line? Parse(string sheet, string[] c)
    {
        var inv = CultureInfo.InvariantCulture;
        if (c[0].Length == 0 || c[1].Length == 0) return null;
        if (!int.TryParse(c[3], NumberStyles.Integer, inv, out var quantity)) return null;
        if (!double.TryParse(c[4], NumberStyles.Float, inv, out var serial)) return null;
        if (!double.TryParse(c[5], NumberStyles.Float, inv, out var price)) return null;
        int? customer = double.TryParse(c[6], NumberStyles.Float, inv, out var id) ? (int)id : null;
        var date = ExcelEpoch.AddSeconds(Math.Round(serial * 86400));
        return new Line(sheet, c[0].Trim(), c[1].Trim().ToUpperInvariant(), c[2].Trim(), quantity, date, price, customer, c[7].Trim());
    }

    /// <summary>Mã hàng hoá bắt đầu bằng năm chữ số; còn lại là phí, điều chỉnh hoặc mã thử.</summary>
    public static bool IsProduct(string code) => code.Length >= 5 && code.AsSpan(0, 5).IndexOfAnyExceptInRange('0', '9') < 0;

    public static Dataset Clean(IEnumerable<Line?> lines, bool dropExactDuplicates = false)
    {
        var report = new CleaningReport();
        var all = new List<Line>();
        foreach (var line in lines)
        {
            report.Rows++;
            if (line is null) { report.Unreadable++; continue; }
            report.RowsBySheet[line.Sheet] = report.RowsBySheet.GetValueOrDefault(line.Sheet) + 1;
            all.Add(line);
        }

        // Hai trang tính chồng nhau về thời gian: giữ trang trước, bỏ phần trùng khoảng ngày ở trang sau.
        var sheets = all.Select(l => l.Sheet).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        var kept = new List<Line>(all.Count);
        var end = DateTime.MinValue;
        var earlier = new HashSet<(string, string, int, DateTime, double, int?)>();
        foreach (var sheet in sheets)
        {
            var current = all.Where(l => l.Sheet == sheet).ToList();
            foreach (var l in current)
            {
                var key = (l.Invoice, l.Code, l.Quantity, l.Date, l.Price, l.Customer);
                if (l.Date <= end)
                {
                    report.Overlap++;
                    if (earlier.Contains(key)) report.OverlapMatched++;
                }
                else kept.Add(l);
            }
            foreach (var l in current) earlier.Add((l.Invoice, l.Code, l.Quantity, l.Date, l.Price, l.Customer));
            end = current.Count == 0 ? end : new[] { end, current.Max(l => l.Date) }.Max();
        }

        var seen = new HashSet<Line>();
        var sales = new List<Line>();
        var returns = new List<Line>();
        foreach (var l in kept)
        {
            var product = IsProduct(l.Code);
            if (product && !l.IsCancellation && l.Quantity > 0 && l.Price > 0)
            {
                report.SalesValueAll += l.Value;
                if (l.Customer is null) report.SalesValueNoCustomer += l.Value;
            }
            if (l.Customer is null) { report.NoCustomer++; continue; }
            if (!product)
            {
                report.NonProduct++;
                report.NonProductCodes[l.Code] = report.NonProductCodes.GetValueOrDefault(l.Code) + 1;
                continue;
            }
            var isReturn = l.IsCancellation && l.Quantity < 0 && l.Price > 0;
            var isSale = !l.IsCancellation && l.Quantity > 0 && l.Price > 0;
            if (!isReturn && !isSale) { report.BadValue++; continue; }
            if (!seen.Add(l))
            {
                report.ExactDuplicatesKept++;
                if (dropExactDuplicates) { report.BadValue++; continue; }
            }
            (isSale ? sales : returns).Add(l);
        }
        report.Sales = sales.Count;
        report.Returns = returns.Count;
        report.Customers = sales.Select(l => l.Customer!.Value).Distinct().Count();
        report.Invoices = sales.Select(l => l.Invoice).Distinct().Count();
        if (sales.Count > 0)
        {
            report.First = sales.Min(l => l.Date);
            report.Last = sales.Max(l => l.Date);
        }
        foreach (var month in sales.GroupBy(l => l.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.MonthlySales[month.Key] = Math.Round(month.Sum(l => l.Value), 2);
            report.MonthlyCustomers[month.Key] = month.Select(l => l.Customer).Distinct().Count();
        }
        report.CountrySales = sales.GroupBy(l => l.Country).Select(g => (g.Key, Sum: g.Sum(l => l.Value)))
            .OrderByDescending(g => g.Sum).Take(10).ToDictionary(g => g.Key, g => Math.Round(g.Sum, 2));
        report.NonProductCodes = report.NonProductCodes.OrderByDescending(p => p.Value).Take(25).ToDictionary(p => p.Key, p => p.Value);
        if (!report.Balanced) throw new InvalidOperationException("Số dòng sau làm sạch không khớp số dòng đọc vào.");
        if (sales.Count == 0) throw new InvalidDataException("Không còn dòng bán hàng nào sau làm sạch.");
        return new Dataset(sales, returns, report);
    }
}
