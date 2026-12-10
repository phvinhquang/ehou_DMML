using System.Globalization;
using System.Net;
using System.Text;
using PhanKhuc.Data;
using PhanKhuc.Eval;
using PhanKhuc.Pipeline;

namespace PhanKhuc.Web;

public static class Pages
{
    public static readonly string[] Colors = ["#0b6e8f", "#d1731a", "#6a4c93", "#2f7d4a", "#b23a48", "#8a6d1d", "#4a5d8f", "#7a7a72"];
    private static readonly CultureInfo Vi = Culture();

    private static CultureInfo Culture()
    {
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        c.NumberFormat.NumberDecimalSeparator = ",";
        c.NumberFormat.NumberGroupSeparator = ".";
        c.NumberFormat.PercentDecimalSeparator = ",";
        c.NumberFormat.PercentGroupSeparator = ".";
        return c;
    }

    public static string E(string text) => WebUtility.HtmlEncode(text);
    public static string N(double v, int digits = 0) => v.ToString("N" + digits, Vi);
    public static string P(double v, int digits = 1) => (v * 100).ToString("N" + digits, Vi) + "%";
    public static string Money(double v) => "£" + N(v);

    public static string Value(int column, double v) => column switch
    {
        2 or 3 => Money(v),
        6 => P(v),
        0 or 5 => N(v) + " ngày",
        _ => N(v, v == Math.Floor(v) ? 0 : 1),
    };

    private static string Layout(string title, string active, string body)
    {
        (string, string)[] menu = [("/", "Bản đồ nhóm"), ("/customers", "Tra khách"), ("/campaign", "Lập danh sách liên hệ"), ("/probe", "Thử một hồ sơ"), ("/journal", "Nhật ký đơn"), ("/model", "Quản trị mô hình")];
        var nav = string.Concat(menu.Select(m => $"<a href=\"{m.Item1}\"{(m.Item1 == active ? " class=\"on\"" : "")}>{m.Item2}</a>"));
        return $"""
        <!doctype html>
        <html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{E(title)} · Sổ Khách Quen</title><link rel="stylesheet" href="/style.css"></head>
        <body><header><div class="brand">Sổ Khách Quen<small>phân khúc khách hàng bán lẻ trực tuyến</small></div><nav>{nav}</nav></header>
        <main><h1>{E(title)}</h1>{body}</main></body></html>
        """;
    }

    public static string Chip(SegmentModel model, int s) => $"<a class=\"chip c{s}\" href=\"/segment/{s + 1}\">Nhóm {s + 1} · {E(model.Segments[s].Name)}</a>";

    public static string Home(Book book)
    {
        var model = book.Model;
        var members = book.Members.Values.ToList();
        var total = members.Sum(m => m.Raw[2]);
        var html = new StringBuilder();
        html.Append($"<p class=\"lead\">{N(members.Count)} khách có mua hàng trong 12 tháng trước ngày {model.Cutoff:dd/MM/yyyy}, chi tiêu ròng {Money(total)}. Mỗi khách thuộc một trong {model.Spec.K} nhóm.</p><div class=\"cards\">");
        foreach (var p in model.Segments)
        {
            var mine = members.Where(m => m.Segment == p.Segment).ToList();
            html.Append($"""
                <article class="card c{p.Segment}"><h2><a href="/segment/{p.Segment + 1}">Nhóm {p.Segment + 1}</a></h2><p class="name">{E(p.Name)}</p>
                <dl><dt>Số khách</dt><dd>{N(mine.Count)} ({P(mine.Count / (double)members.Count)})</dd>
                <dt>Phần doanh thu</dt><dd>{P(total <= 0 ? 0 : mine.Sum(m => m.Raw[2]) / total)}</dd>
                <dt>Trung vị chi tiêu</dt><dd>{Money(p.Median[2])}</dd>
                <dt>Trung vị số hoá đơn</dt><dd>{N(p.Median[1], p.Median[1] % 1 == 0 ? 0 : 1)}</dd>
                <dt>Mua lại 3 tháng (kỳ trước)</dt><dd>{P(p.Repurchase)}</dd></dl></article>
                """);
        }
        html.Append("</div><h2>Vị trí khách theo lần mua cuối và chi tiêu</h2>");
        html.Append(Scatter(members));
        html.Append("<p class=\"note\">Mỗi chấm là một khách (lấy một phần ba số khách). Trục ngang: số ngày từ lần mua cuối. Trục dọc: chi tiêu ròng theo thang lôgarit.</p>");
        return Layout("Bản đồ nhóm khách", "/", html.ToString());
    }

    private static string Scatter(IReadOnlyList<Member> members)
    {
        const int w = 900, h = 360, left = 60, bottom = 30;
        var svg = new StringBuilder($"<svg class=\"scatter\" viewBox=\"0 0 {w} {h}\" role=\"img\" aria-label=\"Biểu đồ phân tán khách\">");
        double X(double days) => left + days / 365.0 * (w - left - 10);
        double Y(double money) => h - bottom - Math.Clamp((Math.Log10(1 + money) - 1) / 4.0, 0, 1) * (h - bottom - 10);
        var f = CultureInfo.InvariantCulture;
        foreach (var tick in new[] { 10, 100, 1000, 10000, 100000 })
            svg.Append(f, $"<line x1=\"{left}\" x2=\"{w - 10}\" y1=\"{Y(tick):0}\" y2=\"{Y(tick):0}\" class=\"grid\"/><text x=\"{left - 6}\" y=\"{Y(tick) + 4:0}\" text-anchor=\"end\">£{tick}</text>");
        foreach (var day in new[] { 0, 90, 180, 270, 365 })
            svg.Append(f, $"<text x=\"{X(day):0}\" y=\"{h - 10}\" text-anchor=\"middle\">{day}</text>");
        foreach (var (m, i) in members.Select((m, i) => (m, i)))
            if (i % 3 == 0) svg.Append(f, $"<circle cx=\"{X(Math.Min(365, m.Raw[0])):0.0}\" cy=\"{Y(m.Raw[2]):0.0}\" r=\"2.6\" fill=\"{Colors[m.Segment % Colors.Length]}\"/>");
        return svg.Append("</svg>").ToString();
    }

    private static string Pager(string url, int page, int pages) => pages <= 1 ? "" :
        $"<p class=\"pager\">{(page > 1 ? $"<a href=\"{url}page={page - 1}\">Trang trước</a>" : "")} Trang {page}/{pages} {(page < pages ? $"<a href=\"{url}page={page + 1}\">Trang sau</a>" : "")}</p>";

    private static string MemberTable(Book book, IEnumerable<Member> members) =>
        "<table><tr><th>Mã khách</th><th>Quốc gia</th><th>Lần mua cuối</th><th>Hoá đơn</th><th>Chi tiêu ròng</th><th>Nhóm</th></tr>" +
        string.Concat(members.Select(m => $"<tr><td><a href=\"/customer/{m.Id}\">{m.Id}</a></td><td>{E(m.Country)}</td><td>{N(m.Raw[0])} ngày</td><td>{N(m.Raw[1])}</td><td>{Money(m.Raw[2])}</td><td>{Chip(book.Model, m.Segment)}</td></tr>")) + "</table>";

    public static string Segment(Book book, int s, int page)
    {
        var model = book.Model;
        var p = model.Segments[s];
        var members = book.Members.Values.Where(m => m.Segment == s).OrderByDescending(m => m.Raw[2]).ToList();
        var rows = string.Concat(Enumerable.Range(0, Snapshot.Names.Length).Select(j =>
            $"<tr><td>{Snapshot.Labels[j]}</td><td>{Value(j, p.Median[j])}</td><td>{Value(j, model.OverallMedian[j])}</td></tr>"));
        var products = p.TopProducts.Length == 0 ? "<p>Không có mã hàng nào được từ 8% khách của nhóm mua.</p>" : "<ul>" + string.Concat(p.TopProducts.Select(t => $"<li>{E(t)}</li>")) + "</ul>";
        const int size = 25;
        var pages = Math.Max(1, (members.Count + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        var body = $"""
            <p class="lead">{Chip(model, s)}</p>
            <div class="two"><section><h2>Hồ sơ nhóm (trung vị)</h2><table><tr><th>Đặc trưng</th><th>Nhóm</th><th>Toàn bộ</th></tr>{rows}</table></section>
            <section><h2>Nhìn lại ba tháng sau ngày {model.ProfileCutoff:dd/MM/yyyy}</h2>
            <p>Khách được mô hình này xếp vào nhóm tại ngày đó: <b>{P(p.Repurchase)}</b> mua lại, chi trung bình <b>{Money(p.Spend)}</b> mỗi người, tính cả người không mua.</p>
            <p class="note">Đây là số đã xảy ra của một kỳ có mùa mua cuối năm, không phải cam kết cho kỳ tới.</p>
            <h2>Mã hàng nổi trội so với toàn bộ khách</h2>{products}</section></div>
            <h2>{N(members.Count)} khách, chi tiêu cao trước</h2>{MemberTable(book, members.Skip((page - 1) * size).Take(size))}{Pager($"/segment/{s + 1}?", page, pages)}
            """;
        return Layout($"Nhóm {s + 1}", "/", body);
    }

    public static string Customers(Book book, string query, int page)
    {
        var members = book.Members.Values.Where(m => query.Length == 0 || m.Id.ToString(CultureInfo.InvariantCulture).StartsWith(query, StringComparison.Ordinal))
            .OrderByDescending(m => m.Raw[2]).ToList();
        const int size = 25;
        var pages = Math.Max(1, (members.Count + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        var body = $"<form method=\"get\" action=\"/customers\"><label>Mã khách bắt đầu bằng <input name=\"q\" value=\"{E(query)}\" maxlength=\"10\" inputmode=\"numeric\"></label> <button>Tìm</button></form>" +
                   $"<p>{N(members.Count)} khách khớp.</p>" + MemberTable(book, members.Skip((page - 1) * size).Take(size)) + Pager($"/customers?q={Uri.EscapeDataString(query)}&", page, pages);
        return Layout("Tra khách", "/customers", body);
    }

    private static string Reasons(Book book, double[] raw)
    {
        var model = book.Model;
        var (first, second, _, scores) = model.Place(raw);
        var certainty = model.Certainty(scores);
        var rows = string.Concat(model.Explain(raw).Take(5).Select(r =>
            $"<tr><td>{Snapshot.Labels[r.Column]}</td><td>{Value(r.Column, raw[r.Column])}</td><td>{Value(r.Column, model.Segments[first].Median[r.Column])}</td><td>{Value(r.Column, model.Segments[second].Median[r.Column])}</td><td class=\"{(r.Contribution >= 0 ? "keep" : "pull")}\">{(r.Contribution >= 0 ? "giữ ở nhóm được gán" : "kéo về nhóm kế")} ({N(Math.Abs(r.Contribution), 2)})</td></tr>"));
        var measure = model.Model.Covariances.Length > 0 ? $"xác suất hậu nghiệm {P(certainty)}" : $"độ chắc {P(certainty)}";
        return $"<p>Nhóm được gán: {Chip(model, first)} · nhóm kế: {Chip(model, second)} · {measure}.</p>" +
               $"<table><tr><th>Đặc trưng</th><th>Khách</th><th>Trung vị nhóm gán</th><th>Trung vị nhóm kế</th><th>Tác dụng</th></tr>{rows}</table>" +
               "<p class=\"note\">Tác dụng tính bằng cách thay từng đặc trưng bằng giá trị giữa của toàn bộ khách rồi đo khoảng cách điểm giữa hai nhóm đổi bao nhiêu.</p>";
    }

    public static string Customer(Book book, Member m, string token, string notice)
    {
        var model = book.Model;
        var features = string.Concat(Enumerable.Range(0, Snapshot.Names.Length).Select(j =>
            $"<tr><td>{Snapshot.Labels[j]}</td><td>{Value(j, m.Raw[j])}</td><td>{Value(j, m.Base[j])}</td><td>{Value(j, model.OverallMedian[j])}</td></tr>"));
        var invoices = string.Concat(m.Invoices.OrderByDescending(i => i.Date).Take(8).Select(i => $"<tr><td>{E(i.Number)}</td><td>{i.Date:dd/MM/yyyy}</td><td>{Money(i.Value)}</td><td>{N(i.Units)}</td><td>{N(i.Products)}</td></tr>"));
        var added = string.Concat(book.Orders.Where(o => o.Customer == m.Id).Select(o => $"<tr><td>đơn ghi thêm</td><td>{o.Date:dd/MM/yyyy}</td><td>{Money(o.Value)}</td><td>{N(o.Units)}</td><td>{N(o.Products)}</td></tr>"));
        var body = $"""
            {(notice.Length > 0 ? $"<p class=\"flash\">{E(notice)}</p>" : "")}
            <p class="lead">{E(m.Country)} · {N(m.Raw[1])} hoá đơn trong cửa sổ.</p>
            <h2>Vì sao khách ở nhóm này</h2>{Reasons(book, m.Raw)}
            <div class="two"><section><h2>Đặc trưng</h2><table><tr><th>Đặc trưng</th><th>Hiện tại</th><th>Lúc huấn luyện</th><th>Trung vị chung</th></tr>{features}</table></section>
            <section><h2>Ghi một đơn mới</h2>
            <form method="post" action="/customer/{m.Id}/order" class="stack"><input type="hidden" name="token" value="{token}">
            <label>Giá trị đơn (£) <input name="value" type="number" step="0.01" min="0.01" max="100000" required></label>
            <label>Số đơn vị <input name="units" type="number" min="1" max="100000" required></label>
            <label>Số mã hàng khách chưa từng mua <input name="products" type="number" min="0" max="500" value="0" required></label>
            <button>Ghi đơn và xếp lại nhóm</button></form>
            <p class="note">Đơn được ghi vào ngay trước ngày {model.Cutoff:dd/MM/yyyy}. Mô hình không học lại, chỉ tính lại đặc trưng của khách này.</p></section></div>
            <h2>Hoá đơn gần nhất</h2><table><tr><th>Hoá đơn</th><th>Ngày</th><th>Giá trị</th><th>Đơn vị</th><th>Mã hàng</th></tr>{added}{invoices}</table>
            """;
        return Layout($"Khách {m.Id}", "/customers", body);
    }

    public static string Campaign(Book book, IReadOnlyList<int> segments, int capacity, bool bySegment)
    {
        var model = book.Model;
        var boxes = string.Concat(model.Segments.Select(p => $"<label class=\"check c{p.Segment}\"><input type=\"checkbox\" name=\"seg\" value=\"{p.Segment + 1}\"{(segments.Contains(p.Segment) ? " checked" : "")}> Nhóm {p.Segment + 1} · {E(p.Name)} <small>mua lại {P(p.Repurchase)}, chi TB {Money(p.Spend)}</small></label>"));
        var body = new StringBuilder($"<form method=\"get\" action=\"/campaign\" class=\"stack\">{boxes}<label>Số khách liên hệ được <input name=\"capacity\" type=\"number\" min=\"1\" max=\"{book.Members.Count}\" value=\"{capacity}\"></label><label>Thứ tự <select name=\"order\"><option value=\"spend\">Chi tiêu 12 tháng qua, cao trước</option><option value=\"segment\"{(bySegment ? " selected" : "")}>Nhóm có chi kỳ vọng cao trước</option></select></label><button>Lập danh sách</button></form><p class=\"note\">Khi kiểm tra trên quý cuối, xếp theo chi tiêu đã qua gom được nhiều giá trị hơn xếp theo nhóm ở mức liên hệ tới 20% khách. Nhóm dùng để chọn đối tượng và nội dung.</p>");
        if (segments.Count > 0)
        {
            var list = book.Campaign(segments, capacity, bySegment);
            var buyers = list.Sum(m => model.Segments[m.Segment].Repurchase);
            var spend = list.Sum(m => model.Segments[m.Segment].Spend);
            var query = string.Concat(segments.Select(s => $"seg={s + 1}&")) + $"capacity={capacity}&order={(bySegment ? "segment" : "spend")}";
            body.Append($"<h2>{N(list.Count)} khách trong danh sách</h2><p>Nếu kỳ tới giống ba tháng sau ngày {model.ProfileCutoff:dd/MM/yyyy}, chừng <b>{N(buyers)}</b> người trong số này sẽ mua, tổng chi quanh <b>{Money(spend)}</b>. Con số này <b>không</b> đo tác dụng của việc liên hệ.</p>");
            body.Append($"<p><a class=\"button\" href=\"/campaign.csv?{query}\">Tải CSV</a></p>");
            body.Append(MemberTable(book, list.Take(50)));
            if (list.Count > 50) body.Append($"<p class=\"note\">Bảng hiện 50 khách đầu; tệp CSV đủ {N(list.Count)} khách.</p>");
        }
        return Layout("Lập danh sách liên hệ", "/campaign", body.ToString());
    }

    public static string Probe(Book book, double[]? raw, string[] entered, string error)
    {
        var fields = string.Concat(Enumerable.Range(0, Snapshot.Names.Length).Select(j =>
            $"<label>{Snapshot.Labels[j]} <input name=\"{Snapshot.Names[j]}\" value=\"{E(entered[j])}\" inputmode=\"decimal\" required></label>"));
        var result = raw is null ? "" : "<h2>Kết quả xếp nhóm</h2>" + Reasons(book, raw);
        var body = $"<p>Nhập tám đặc trưng của một hồ sơ giả định (dùng dấu chấm thập phân; tỉ lệ trả hàng từ 0 đến 1). Giá trị điền sẵn là trung vị.</p>{(error.Length > 0 ? $"<p class=\"flash bad\">{E(error)}</p>" : "")}<form method=\"get\" action=\"/probe\" class=\"grid4\">{fields}<button>Xếp nhóm</button></form>{result}";
        return Layout("Thử một hồ sơ", "/probe", body);
    }

    public static string Journal(Book book, string token)
    {
        var rows = string.Concat(book.Orders.Reverse().Select(o => $"<tr><td>{o.Time}</td><td><a href=\"/customer/{o.Customer}\">{o.Customer}</a></td><td>{Money(o.Value)}</td><td>{N(o.Units)}</td><td>{Chip(book.Model, o.Before)}</td><td>{Chip(book.Model, o.After)}</td></tr>"));
        var table = book.Orders.Count == 0 ? "<p>Chưa ghi đơn nào.</p>" : $"<table><tr><th>Lúc ghi</th><th>Khách</th><th>Giá trị</th><th>Đơn vị</th><th>Nhóm trước</th><th>Nhóm sau</th></tr>{rows}</table>";
        return Layout("Nhật ký đơn", "/journal", table + $"<form method=\"post\" action=\"/reset\"><input type=\"hidden\" name=\"token\" value=\"{token}\"><button class=\"danger\">Đưa sổ về trạng thái ban đầu</button></form>");
    }

    private static string ScoreTable(IEnumerable<Row> rows) => "<table><tr><th>Cách chia</th><th>Số nhóm</th><th>R² chi tiêu</th><th>AUC mua lại</th><th>Thu được ở 10% đầu</th><th>Ở 20% đầu</th></tr>" +
        string.Concat(rows.Select(r => $"<tr><td>{E(r.Name)}</td><td>{(r.Groups == 0 ? "liên tục" : N(r.Groups))}</td><td>{N(r.Score.R2, 3)}</td><td>{N(r.Score.Auc, 3)}</td><td>{P(r.Score.Capture10)}</td><td>{P(r.Score.Capture20)}</td></tr>")) + "</table>";

    public static string ModelPage(Book book)
    {
        var e = book.Evaluation;
        var spec = e.Chosen;
        var clusters = string.Concat(e.TestClusters.Select(c => $"<tr><td>{Spec.AlgorithmName(c.Spec.Algorithm)}</td><td>{Spec.SetName(c.Spec.FeatureSet)}</td><td>{E(Spec.TransformName(c.Spec.Transform))}</td><td>{c.Spec.K}</td><td>{N(c.Silhouette, 3)}</td><td>{N(c.Stability, 3)}</td><td>{P(c.MinShare)}</td></tr>"));
        var intervals = string.Concat(e.Intervals.Select(i => $"<tr><td>{E(i.Comparison)}</td><td>{E(i.Metric)}</td><td>{N(i.Difference, 4)}</td><td>{N(i.Low, 4)} đến {N(i.High, 4)}</td></tr>"));
        var body = $"""
            <p class="lead">{Spec.AlgorithmName(spec.Algorithm)}, {Spec.SetName(spec.FeatureSet)}, {E(Spec.TransformName(spec.Transform))}, {spec.K} nhóm. Mô hình đang chạy khớp trên khách tại ngày {book.Model.Cutoff:dd/MM/yyyy}.</p>
            <p>{E(e.Rule)}. Đã thử {e.Candidates} cấu hình, {e.Eligible} đạt điều kiện.</p>
            <h2>Kiểm tra trên ba tháng cuối (khớp 10/06/2011, áp dụng 10/09/2011)</h2>{ScoreTable(e.Test)}
            <h2>Cấu hình tốt nhất của mỗi thuật toán đạt điều kiện, khớp lại ở kỳ kiểm tra</h2><table><tr><th>Thuật toán</th><th>Đặc trưng</th><th>Biến đổi</th><th>k</th><th>Silhouette</th><th>ARI bootstrap</th><th>Nhóm nhỏ nhất</th></tr>{clusters}</table>
            <h2>Chênh lệch và khoảng tin cậy 95%</h2><table><tr><th>So sánh</th><th>Chỉ số</th><th>Chênh</th><th>Khoảng</th></tr>{intervals}</table>
            """;
        return Layout("Quản trị mô hình", "/model", body);
    }

    public static string Error(string title, string message) => Layout(title, "", $"<p>{E(message)}</p><p><a href=\"/\">Về bản đồ nhóm</a></p>");
}
