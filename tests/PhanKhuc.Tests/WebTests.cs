using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using PhanKhuc.Data;
using PhanKhuc.Web;
using Xunit;

namespace PhanKhuc.Tests;

public sealed class Server : IAsyncLifetime
{
    public Trained Data { get; } = new();
    public WebApplication App { get; private set; } = null!;
    public string Url => App.Urls.First();

    public async ValueTask InitializeAsync()
    {
        App = WebApp.Build(Data.Paths, Synthetic.Small, 0);
        await App.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Data.Dispose();
    }

    public HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(Url) };
}

public class WebTests(Server server) : IClassFixture<Server>
{
    private static async Task<string> Token(HttpClient client, string path) =>
        Regex.Match(await client.GetStringAsync(path), "name=\"token\" value=\"([0-9A-F]+)\"").Groups[1].Value;

    [Theory]
    [InlineData("/", 200)]
    [InlineData("/segment/1", 200)]
    [InlineData("/segment/99", 404)]
    [InlineData("/customers", 200)]
    [InlineData("/customers?q=1&page=2", 200)]
    [InlineData("/customers?q=abc", 400)]
    [InlineData("/customer/1", 200)]
    [InlineData("/customer/999999", 404)]
    [InlineData("/campaign", 200)]
    [InlineData("/campaign?seg=1&seg=2&capacity=60", 200)]
    [InlineData("/campaign?seg=1&capacity=10&order=segment", 200)]
    [InlineData("/campaign?seg=77", 400)]
    [InlineData("/campaign?capacity=0", 400)]
    [InlineData("/campaign.csv?seg=1&capacity=5", 200)]
    [InlineData("/campaign.csv", 400)]
    [InlineData("/probe", 200)]
    [InlineData("/probe?recency=abc", 400)]
    [InlineData("/journal", 200)]
    [InlineData("/model", 200)]
    [InlineData("/style.css", 200)]
    [InlineData("/api/segments", 200)]
    [InlineData("/api/customers/1", 200)]
    [InlineData("/api/customers/999999", 404)]
    [InlineData("/api/model", 200)]
    [InlineData("/khong-co", 404)]
    public async Task PagesAnswerWithTheExpectedStatus(string path, int status)
    {
        using var client = server.Client();
        var response = await client.GetAsync(path);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task AnOrderMovesTheCustomerPersistsAndCanBeUndone()
    {
        using var client = server.Client();
        var token = await Token(client, "/customer/2");
        var post = await client.PostAsync("/customer/2/order", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token, ["value"] = "5000", ["units"] = "900", ["products"] = "40" }));
        Assert.Equal(HttpStatusCode.SeeOther, post.StatusCode);
        Assert.Contains("Đã ghi đơn", WebUtility.HtmlDecode(await client.GetStringAsync(post.Headers.Location!.ToString())));
        var reloaded = new Book(server.Data.Paths);
        var order = Assert.Single(reloaded.Orders);
        Assert.Equal(reloaded.Members[2].Segment, order.After);
        Assert.True(reloaded.Members[2].Raw[2] > reloaded.Members[2].Base[2] + 4999);
        var reset = await client.PostAsync("/reset", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = await Token(client, "/journal") }));
        Assert.Equal(HttpStatusCode.SeeOther, reset.StatusCode);
        Assert.Empty(new Book(server.Data.Paths).Orders);
    }

    [Fact]
    public async Task ForgedMalformedAndOversizedRequestsAreRefused()
    {
        using var client = server.Client();
        var token = await Token(client, "/customer/3");
        async Task<int> Post(string path, Dictionary<string, string> form) => (int)(await client.PostAsync(path, new FormUrlEncodedContent(form))).StatusCode;
        Assert.Equal(403, await Post("/customer/3/order", new() { ["token"] = "AAAA", ["value"] = "1", ["units"] = "1", ["products"] = "0" }));
        Assert.Equal(403, await Post("/reset", new()));
        Assert.Equal(400, await Post("/customer/3/order", new() { ["token"] = token, ["value"] = "x", ["units"] = "1", ["products"] = "0" }));
        Assert.Equal(400, await Post("/customer/3/order", new() { ["token"] = token, ["value"] = "-5", ["units"] = "1", ["products"] = "0" }));
        Assert.Equal(400, await Post("/customer/3/order", new() { ["token"] = token, ["value"] = "5", ["units"] = "1", ["products"] = "9" }));
        Assert.Equal(400, await Post("/customer/3/order", new() { ["token"] = token, ["value"] = "5", ["units"] = "0", ["products"] = "0" }));
        Assert.Equal(404, await Post("/customer/999999/order", new() { ["token"] = token, ["value"] = "5", ["units"] = "1", ["products"] = "0" }));
        Assert.Equal(400, (int)(await client.PostAsync("/customer/3/order", new StringContent("{}"))).StatusCode);
        Assert.Equal(413, await Post("/api/assign", new() { ["recency"] = new string('1', 70_000) }));
        var forged = new HttpRequestMessage(HttpMethod.Get, "/");
        forged.Headers.Host = "evil.example";
        Assert.Equal(400, (int)(await client.SendAsync(forged)).StatusCode);
    }

    [Fact]
    public async Task TheApiUsesOneEnvelope()
    {
        using var client = server.Client();
        var form = Snapshot.Names.ToDictionary(n => n, n => n == "return_rate" ? "0" : "5");
        var good = JsonDocument.Parse(await (await client.PostAsync("/api/assign", new FormUrlEncodedContent(form))).Content.ReadAsStringAsync()).RootElement;
        Assert.True(good.GetProperty("success").GetBoolean());
        Assert.True(good.GetProperty("data").GetProperty("segment").GetInt32() >= 1);
        form["return_rate"] = "3";
        var bad = await client.PostAsync("/api/assign", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.False(JsonDocument.Parse(await bad.Content.ReadAsStringAsync()).RootElement.GetProperty("success").GetBoolean());
        var cross = new HttpRequestMessage(HttpMethod.Post, "/api/assign") { Content = new FormUrlEncodedContent(form) };
        cross.Headers.Add("Origin", "http://example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(cross)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/assign", new StringContent("x"))).StatusCode);
    }

    [Fact]
    public void ProbeInputIsValidated()
    {
        Assert.NotNull(WebApp.Parse(["1", "2", "3", "4", "5", "6", "0.5", "8"]).Raw);
        Assert.Null(WebApp.Parse(["1", "0", "3", "4", "5", "6", "0.5", "8"]).Raw);
        Assert.Null(WebApp.Parse(["-1", "2", "3", "4", "5", "6", "0.5", "8"]).Raw);
        Assert.Null(WebApp.Parse(["NaN", "2", "3", "4", "5", "6", "0.5", "8"]).Raw);
    }
}
