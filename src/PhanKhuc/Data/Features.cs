namespace PhanKhuc.Data;

public sealed record Invoice(int Customer, string Number, DateTime Date, double Value, int Units, int Products, string Country);

public sealed record Credit(int Customer, DateTime Date, double Value);

/// <summary>Sổ mua hàng đã gộp theo hoá đơn, kèm danh sách mã hàng của từng khách.</summary>
public sealed class Ledger
{
    public required IReadOnlyList<Invoice> Invoices { get; init; }
    public required IReadOnlyList<Credit> Credits { get; init; }
    public required IReadOnlyDictionary<int, List<(DateTime Date, string Code)>> Codes { get; init; }

    public static Ledger From(Dataset data)
    {
        var invoices = data.Sales.GroupBy(l => (l.Customer!.Value, l.Invoice))
            .Select(g => new Invoice(g.Key.Value, g.Key.Invoice, g.Min(l => l.Date), g.Sum(l => l.Value),
                g.Sum(l => l.Quantity), g.Select(l => l.Code).Distinct().Count(), g.First().Country))
            .OrderBy(i => i.Date).ThenBy(i => i.Number, StringComparer.Ordinal).ToList();
        var credits = data.Returns.Select(l => new Credit(l.Customer!.Value, l.Date, -l.Value)).ToList();
        var codes = data.Sales.GroupBy(l => l.Customer!.Value)
            .ToDictionary(g => g.Key, g => g.Select(l => (l.Date, l.Code)).ToList());
        return new Ledger { Invoices = invoices, Credits = credits, Codes = codes };
    }
}

public sealed record Customer(int Id, string Country, double[] Raw);

public sealed record Outcome(bool Bought, double Spend);

/// <summary>Đặc trưng khách tại một mốc, chỉ dùng giao dịch trước mốc đó.</summary>
public sealed record Snapshot(DateTime Cutoff, IReadOnlyList<Customer> Customers, IReadOnlyList<Outcome> Outcomes)
{
    public static readonly string[] Names =
        ["recency", "frequency", "monetary", "avg_order", "variety", "tenure", "return_rate", "units_per_order"];

    public static readonly string[] Labels =
        ["Số ngày từ lần mua cuối", "Số hoá đơn", "Chi tiêu ròng (£)", "Giá trị mỗi đơn (£)", "Số mã hàng khác nhau", "Số ngày từ lần mua đầu trong cửa sổ", "Tỉ lệ giá trị trả hàng", "Số đơn vị mỗi đơn"];

    public static Snapshot Build(Ledger ledger, DateTime cutoff, int windowDays, int outcomeMonths)
    {
        var start = cutoff.AddDays(-windowDays);
        var credits = ledger.Credits.Where(c => c.Date >= start && c.Date < cutoff)
            .GroupBy(c => c.Customer).ToDictionary(g => g.Key, g => g.Sum(c => c.Value));
        var horizon = cutoff.AddMonths(outcomeMonths);
        var future = ledger.Invoices.Where(i => i.Date >= cutoff && i.Date < horizon)
            .GroupBy(i => i.Customer).ToDictionary(g => g.Key, g => g.Sum(i => i.Value));
        var futureCredits = ledger.Credits.Where(c => c.Date >= cutoff && c.Date < horizon)
            .GroupBy(c => c.Customer).ToDictionary(g => g.Key, g => g.Sum(c => c.Value));
        var customers = new List<Customer>();
        var outcomes = new List<Outcome>();
        foreach (var group in ledger.Invoices.Where(i => i.Date >= start && i.Date < cutoff).GroupBy(i => i.Customer).OrderBy(g => g.Key))
        {
            var list = group.ToList();
            var codes = ledger.Codes.TryGetValue(group.Key, out var all)
                ? all.Where(c => c.Date >= start && c.Date < cutoff).Select(c => c.Code).Distinct().Count() : 0;
            customers.Add(new Customer(group.Key, list[^1].Country,
                Vector(list, credits.GetValueOrDefault(group.Key), codes, cutoff)));
            var bought = future.TryGetValue(group.Key, out var spend);
            outcomes.Add(new Outcome(bought, bought ? Math.Max(0, spend - futureCredits.GetValueOrDefault(group.Key)) : 0));
        }
        return new Snapshot(cutoff, customers, outcomes);
    }

    public static double[] Vector(IReadOnlyList<Invoice> list, double returned, int codes, DateTime cutoff)
    {
        var gross = list.Sum(i => i.Value);
        var n = list.Count;
        return
        [
            Math.Max(0, (cutoff - list.Max(i => i.Date)).TotalDays),
            n,
            Math.Max(0, gross - returned),
            gross / n,
            codes,
            Math.Max(0, (cutoff - list.Min(i => i.Date)).TotalDays),
            gross <= 0 ? 0 : Math.Min(1, returned / gross),
            (double)list.Sum(i => i.Units) / n,
        ];
    }
}
