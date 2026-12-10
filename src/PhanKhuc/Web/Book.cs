using System.Globalization;
using PhanKhuc.Data;
using PhanKhuc.Pipeline;

namespace PhanKhuc.Web;

public sealed record Order(int Customer, DateTime Date, double Value, int Units, int Products, string Time, int Before, int After);

public sealed class Member
{
    public required int Id { get; init; }
    public required string Country { get; init; }
    public required double Returned { get; init; }
    public required int Codes { get; init; }
    public required List<Invoice> Invoices { get; init; }
    public required double[] Base { get; init; }
    public double[] Raw { get; set; } = [];
    public int Segment { get; set; }
    public int BaseSegment { get; set; }
}

/// <summary>Sổ khách đang phục vụ: dữ liệu của lần huấn luyện cộng các đơn ghi thêm trên web.</summary>
public sealed class Book
{
    public const double MaxValue = 100_000;
    public const int MaxUnits = 100_000;
    public const int MaxProducts = 500;
    public const int MaxOrders = 1000;

    private readonly Paths _paths;
    private readonly List<Order> _orders = [];

    public SegmentModel Model { get; }
    public Evaluation Evaluation { get; }
    public SortedDictionary<int, Member> Members { get; } = new();
    public IReadOnlyList<Order> Orders => _orders;

    private string JournalPath => Path.Combine(_paths.Runtime, "orders.csv");

    public Book(Paths paths)
    {
        _paths = paths;
        Model = Store.ReadJson<SegmentModel>(paths.Artifact("model.json"));
        Evaluation = Store.ReadJson<Evaluation>(paths.Artifact("evaluation.json"));
        var inv = CultureInfo.InvariantCulture;
        var invoices = Store.ReadCsv(paths.Artifact("invoices.csv"))
            .Select(c => new Invoice(int.Parse(c[0], inv), c[1], DateTime.Parse(c[2], inv), double.Parse(c[3], inv), int.Parse(c[4], inv), int.Parse(c[5], inv), ""))
            .GroupBy(i => i.Customer).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var c in Store.ReadCsv(paths.Artifact("customers.csv")))
        {
            var id = int.Parse(c[0], inv);
            var raw = c.Skip(4).Select(v => double.Parse(v, inv)).ToArray();
            if (!invoices.TryGetValue(id, out var list)) throw new InvalidDataException($"Khách {id} không có hoá đơn trong sổ.");
            var member = new Member { Id = id, Country = c[1], Returned = double.Parse(c[2], inv), Codes = (int)raw[4], Invoices = list, Base = raw, Raw = raw };
            member.Segment = member.BaseSegment = Model.Place(raw).Segment;
            Members[id] = member;
        }
        if (File.Exists(JournalPath))
        {
            foreach (var c in Store.ReadCsv(JournalPath))
            {
                var id = int.Parse(c[0], inv);
                if (!Members.ContainsKey(id)) continue;
                _orders.Add(new Order(id, DateTime.Parse(c[1], inv), double.Parse(c[2], inv), int.Parse(c[3], inv), int.Parse(c[4], inv), c[5], int.Parse(c[6], inv), int.Parse(c[7], inv)));
            }
            foreach (var id in _orders.Select(o => o.Customer).Distinct()) Recompute(Members[id]);
        }
    }

    public static string? Validate(double value, int units, int products)
    {
        if (!double.IsFinite(value) || value <= 0 || value > MaxValue) return $"Giá trị đơn phải lớn hơn 0 và không quá {MaxValue:0}.";
        if (units < 1 || units > MaxUnits) return $"Số đơn vị phải từ 1 đến {MaxUnits}.";
        if (products < 0 || products > MaxProducts || products > units) return $"Số mã hàng mới phải từ 0 đến {MaxProducts} và không quá số đơn vị.";
        return null;
    }

    /// <summary>Ghi một đơn vào ngay trước mốc của mô hình rồi tính lại đặc trưng và nhóm của khách.</summary>
    public Order Add(int id, double value, int units, int products)
    {
        var error = Validate(value, units, products);
        if (error is not null) throw new ArgumentException(error);
        if (_orders.Count >= MaxOrders) throw new ArgumentException("Nhật ký đã đầy; hãy đưa sổ về trạng thái ban đầu.");
        var member = Members[id];
        var before = member.Segment;
        var order = new Order(id, Model.Cutoff.AddMinutes(-1), value, units, products, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), before, before);
        _orders.Add(order);
        Recompute(member);
        _orders[^1] = order with { After = member.Segment };
        Save();
        return _orders[^1];
    }

    public void Reset()
    {
        _orders.Clear();
        foreach (var member in Members.Values)
        {
            member.Raw = member.Base;
            member.Segment = member.BaseSegment;
        }
        if (File.Exists(JournalPath)) File.Delete(JournalPath);
    }

    private void Recompute(Member member)
    {
        var added = _orders.Where(o => o.Customer == member.Id).ToList();
        if (added.Count == 0) return;
        var list = member.Invoices.Concat(added.Select((o, i) => new Invoice(member.Id, $"W{i}", o.Date, o.Value, o.Units, o.Products, ""))).ToList();
        member.Raw = Snapshot.Vector(list, member.Returned, member.Codes + added.Sum(o => o.Products), Model.Cutoff);
        member.Segment = Model.Place(member.Raw).Segment;
    }

    private void Save() => Store.WriteCsv(JournalPath, "customer,date,value,units,products,time,before,after",
        _orders.Select(o => $"{o.Customer},{o.Date:yyyy-MM-ddTHH:mm},{Store.Number(o.Value)},{o.Units},{o.Products},{o.Time},{o.Before},{o.After}"));

    /// <summary>Danh sách liên hệ trong các nhóm đã chọn: xếp theo chi tiêu đã qua, hoặc nhóm trước rồi mới đến chi tiêu.</summary>
    public List<Member> Campaign(IReadOnlyCollection<int> segments, int capacity, bool bySegment = false) => Members.Values
        .Where(m => segments.Contains(m.Segment))
        .OrderByDescending(m => bySegment ? Model.Segments[m.Segment].Spend : 0).ThenByDescending(m => m.Raw[2]).ThenBy(m => m.Id)
        .Take(Math.Max(0, capacity)).ToList();
}
