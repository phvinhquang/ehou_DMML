using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using PhanKhuc.Data;

namespace PhanKhuc.Web;

public static class WebApp
{
    private const string Cookie = "pk_sid";
    private const long MaxBody = 64 * 1024;

    public static WebApplication Build(Paths paths, Config config, int port)
    {
        var book = new Book(paths);
        var gate = new Lock();
        var secret = RandomNumberGenerator.GetBytes(32);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Listen(IPAddress.Loopback, port);
            o.Limits.MaxRequestBodySize = MaxBody;
            o.AddServerHeader = false;
        });
        var app = builder.Build();

        string Sign(string session) => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(session)));

        string Token(HttpContext context)
        {
            if (!context.Request.Cookies.TryGetValue(Cookie, out var session) || session.Length != 32)
            {
                session = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                context.Response.Cookies.Append(Cookie, session, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
            }
            return Sign(session);
        }

        bool Allowed(HttpContext context, string token) =>
            context.Request.Cookies.TryGetValue(Cookie, out var session) &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(session)), Encoding.UTF8.GetBytes(token));

        static IResult Html(string body, int status = 200) => Results.Content(body, "text/html; charset=utf-8", Encoding.UTF8, status);
        static IResult Missing(string message) => Html(Pages.Error("Không tìm thấy", message), 404);
        static IResult Ok(object data) => Results.Json(new { success = true, data, error = (string?)null });
        static IResult Fail(string error, int status) => Results.Json(new { success = false, data = (object?)null, error }, statusCode: status);

        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Content-Security-Policy"] = "default-src 'none'; style-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
            headers["Cache-Control"] = "no-store";
            var host = context.Request.Host.Host;
            if (host != "127.0.0.1" && host != "localhost")
            {
                context.Response.StatusCode = 400;
                return;
            }
            if (context.Request.ContentLength > MaxBody)
            {
                context.Response.StatusCode = 413;
                return;
            }
            try { await next(context); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                var status = error is BadHttpRequestException bad ? bad.StatusCode : 500;
                if (status == 500) Console.Error.WriteLine(error);
                if (!context.Response.HasStarted) context.Response.StatusCode = status;
            }
        });

        var style = ReadStyle();
        app.MapGet("/style.css", () => Results.Content(style, "text/css; charset=utf-8"));

        app.MapGet("/", () => { lock (gate) return Html(Pages.Home(book)); });

        app.MapGet("/segment/{number:int}", (int number, int? page) =>
        {
            lock (gate)
                return number >= 1 && number <= book.Model.Spec.K ? Html(Pages.Segment(book, number - 1, page ?? 1)) : Missing("Không có nhóm này.");
        });

        app.MapGet("/customers", (string? q, int? page) =>
        {
            var query = (q ?? "").Trim();
            if (query.Length > 10 || !query.All(char.IsAsciiDigit)) return Html(Pages.Error("Yêu cầu không hợp lệ", "Mã khách chỉ gồm tối đa 10 chữ số."), 400);
            lock (gate) return Html(Pages.Customers(book, query, page ?? 1));
        });

        app.MapGet("/customer/{id:int}", (HttpContext context, int id, int? added) =>
        {
            var token = Token(context);
            lock (gate)
            {
                if (!book.Members.TryGetValue(id, out var member)) return Missing("Không có khách này trong 12 tháng đang xét.");
                var order = added == 1 ? book.Orders.LastOrDefault(o => o.Customer == id) : null;
                var notice = order is null ? "" : order.Before == order.After ? $"Đã ghi đơn. Khách vẫn ở nhóm {order.After + 1}." : $"Đã ghi đơn. Khách chuyển từ nhóm {order.Before + 1} sang nhóm {order.After + 1}.";
                return Html(Pages.Customer(book, member, token, notice));
            }
        });

        app.MapPost("/customer/{id:int}/order", async (HttpContext context, int id) =>
        {
            var form = await Form(context);
            if (form is null) return Html(Pages.Error("Yêu cầu không hợp lệ", "Chỉ nhận biểu mẫu."), 400);
            if (!Allowed(context, form["token"].ToString())) return Html(Pages.Error("Bị từ chối", "Mã chống giả mạo không hợp lệ."), 403);
            var inv = CultureInfo.InvariantCulture;
            if (!double.TryParse(form["value"], NumberStyles.Float, inv, out var value) || !int.TryParse(form["units"], NumberStyles.Integer, inv, out var units) || !int.TryParse(form["products"], NumberStyles.Integer, inv, out var products))
                return Html(Pages.Error("Yêu cầu không hợp lệ", "Các ô phải là số."), 400);
            lock (gate)
            {
                if (!book.Members.ContainsKey(id)) return Missing("Không có khách này.");
                var problem = Book.Validate(value, units, products);
                if (problem is not null) return Html(Pages.Error("Yêu cầu không hợp lệ", problem), 400);
                book.Add(id, value, units, products);
                context.Response.Headers.Location = $"/customer/{id}?added=1";
                return Results.StatusCode(303);
            }
        });

        app.MapGet("/campaign", (HttpContext context, int? capacity, string? order) =>
        {
            lock (gate)
            {
                var segments = Segments(context, book.Model.Spec.K);
                var size = capacity ?? Math.Min(200, book.Members.Count);
                if (segments is null || size < 1 || size > book.Members.Count) return Html(Pages.Error("Yêu cầu không hợp lệ", "Nhóm hoặc số khách ngoài khoảng cho phép."), 400);
                return Html(Pages.Campaign(book, segments, size, order == "segment"));
            }
        });

        app.MapGet("/campaign.csv", (HttpContext context, int? capacity, string? order) =>
        {
            lock (gate)
            {
                var segments = Segments(context, book.Model.Spec.K);
                var size = capacity ?? Math.Min(200, book.Members.Count);
                if (segments is null || segments.Count == 0 || size < 1 || size > book.Members.Count) return Results.BadRequest();
                var text = new StringBuilder("customer,country,segment,recency_days,invoices,net_spend\n");
                foreach (var m in book.Campaign(segments, size, order == "segment"))
                    text.Append(CultureInfo.InvariantCulture, $"{m.Id},\"{m.Country.Replace("\"", "\"\"")}\",{m.Segment + 1},{m.Raw[0]:0},{m.Raw[1]:0},{m.Raw[2]:0.00}\n");
                return Results.File(Encoding.UTF8.GetBytes(text.ToString()), "text/csv; charset=utf-8", "danh_sach_lien_he.csv");
            }
        });

        app.MapGet("/probe", (HttpContext context) =>
        {
            lock (gate)
            {
                var entered = Snapshot.Names.Select((name, j) => context.Request.Query.TryGetValue(name, out var v) ? v.ToString() : Store(book.Model.OverallMedian[j])).ToArray();
                if (!Snapshot.Names.Any(context.Request.Query.ContainsKey)) return Html(Pages.Probe(book, null, entered, ""));
                var (raw, error) = Parse(entered);
                return Html(Pages.Probe(book, raw, entered.Select(v => v.Length > 20 ? v[..20] : v).ToArray(), error), raw is null ? 400 : 200);
            }
        });

        app.MapGet("/journal", (HttpContext context) =>
        {
            var token = Token(context);
            lock (gate) return Html(Pages.Journal(book, token));
        });

        app.MapPost("/reset", async (HttpContext context) =>
        {
            var form = await Form(context);
            if (form is null || !Allowed(context, form["token"].ToString())) return Html(Pages.Error("Bị từ chối", "Mã chống giả mạo không hợp lệ."), 403);
            lock (gate) book.Reset();
            context.Response.Headers.Location = "/journal";
            return Results.StatusCode(303);
        });

        app.MapGet("/model", () => { lock (gate) return Html(Pages.ModelPage(book)); });

        app.MapGet("/api/segments", () =>
        {
            lock (gate)
                return Ok(book.Model.Segments.Select(p => new { segment = p.Segment + 1, name = p.Name, customers = book.Members.Values.Count(m => m.Segment == p.Segment), p.Repurchase, p.Spend, median = Named(p.Median), p.TopProducts }).ToList());
        });

        app.MapGet("/api/customers/{id:int}", (int id) =>
        {
            lock (gate)
            {
                if (!book.Members.TryGetValue(id, out var m)) return Fail("Không có khách này.", 404);
                return Ok(Describe(book, m.Raw, m.Id));
            }
        });

        app.MapPost("/api/assign", async (HttpContext context) =>
        {
            if (context.Request.Headers.ContainsKey("Origin")) return Fail("Không nhận yêu cầu phát đi từ trang web.", 403);
            var form = await Form(context);
            if (form is null) return Fail("Cần thân yêu cầu dạng application/x-www-form-urlencoded.", 400);
            var (raw, error) = Parse(Snapshot.Names.Select(n => form[n].ToString()).ToArray());
            if (raw is null) return Fail(error, 400);
            lock (gate) return Ok(Describe(book, raw, null));
        });

        app.MapGet("/api/model", () =>
        {
            lock (gate)
                return Ok(new { book.Model.Spec.Algorithm, book.Model.Spec.FeatureSet, book.Model.Spec.Transform, book.Model.Spec.K, cutoff = book.Model.Cutoff.ToString("yyyy-MM-dd"), customers = book.Members.Count, addedOrders = book.Orders.Count });
        });

        app.MapFallback(() => Missing("Đường dẫn không tồn tại."));
        return app;
    }

    private static string Store(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static Dictionary<string, double> Named(double[] raw) => Snapshot.Names.Select((n, j) => (n, j)).ToDictionary(p => p.n, p => raw[p.j]);

    private static object Describe(Book book, double[] raw, int? id)
    {
        var (first, second, _, scores) = book.Model.Place(raw);
        return new
        {
            customer = id, segment = first + 1, name = book.Model.Segments[first].Name, nextSegment = second + 1, certainty = book.Model.Certainty(scores),
            features = Named(raw), reasons = book.Model.Explain(raw).Take(5).Select(r => new { feature = Snapshot.Names[r.Column], r.Contribution }).ToList(),
        };
    }

    public static (double[]? Raw, string Error) Parse(string[] entered)
    {
        var raw = new double[Snapshot.Names.Length];
        for (var j = 0; j < raw.Length; j++)
        {
            if (!double.TryParse(entered[j], NumberStyles.Float, CultureInfo.InvariantCulture, out raw[j]) || !double.IsFinite(raw[j]) || raw[j] < 0 || raw[j] > 1e7)
                return (null, $"{Snapshot.Labels[j]}: cần một số không âm, không quá 10 triệu.");
        }
        if (raw[1] < 1) return (null, "Số hoá đơn phải từ 1.");
        if (raw[6] > 1) return (null, "Tỉ lệ trả hàng phải nằm trong khoảng 0 đến 1.");
        return (raw, "");
    }

    private static List<int>? Segments(HttpContext context, int k)
    {
        var result = new List<int>();
        foreach (var value in context.Request.Query["seg"])
        {
            if (!int.TryParse(value, out var s) || s < 1 || s > k) return null;
            if (!result.Contains(s - 1)) result.Add(s - 1);
        }
        return result;
    }

    private static async Task<IFormCollection?> Form(HttpContext context)
    {
        if (!context.Request.HasFormContentType || !context.Request.ContentType!.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)) return null;
        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = MaxBody;
        return await context.Request.ReadFormAsync();
    }

    private static string ReadStyle()
    {
        using var stream = typeof(WebApp).Assembly.GetManifestResourceStream("style.css") ?? throw new InvalidOperationException("Thiếu tệp giao diện.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
