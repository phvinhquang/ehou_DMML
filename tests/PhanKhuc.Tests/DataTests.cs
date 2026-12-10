using PhanKhuc.Data;
using Xunit;

namespace PhanKhuc.Tests;

public class DataTests
{
    [Fact]
    public void CleaningCountsBalanceAndDropOverlap()
    {
        var data = Retail.Clean(Synthetic.Lines());
        var r = data.Report;
        Assert.True(r.Balanced);
        Assert.Equal(1, r.Overlap);
        Assert.Equal(1, r.OverlapMatched);
        Assert.Equal(1, r.NoCustomer);
        Assert.Equal(1, r.NonProduct);
        Assert.Equal(1, r.BadValue);
        Assert.True(r.ExactDuplicatesKept >= 1);
        Assert.All(data.Returns, l => Assert.True(l.Quantity < 0));
        Assert.Equal(r.ExactDuplicatesKept, Retail.Clean(Synthetic.Lines(), true).Report.BadValue - r.BadValue);
    }

    [Fact]
    public void XlsxRoundTripKeepsEveryField()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pk-x-").FullName, "a.zip");
        var lines = Synthetic.Lines().Take(30).ToList();
        Synthetic.WriteZip(path, lines);
        var read = Retail.Read(path).ToList();
        Assert.Equal(lines.OrderBy(l => l.Sheet).ToList(), read.Select(l => l!).ToList());
    }

    [Theory]
    [InlineData("85123A", true)]
    [InlineData("22000", true)]
    [InlineData("POST", false)]
    [InlineData("TEST001", false)]
    [InlineData("C2", false)]
    public void ProductCodesStartWithFiveDigits(string code, bool expected) => Assert.Equal(expected, Retail.IsProduct(code));

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("H12", 7)]
    [InlineData("AA3", 26)]
    public void ColumnLettersBecomeIndexes(string reference, int expected) => Assert.Equal(expected, XlsxReader.ColumnIndex(reference));

    [Fact]
    public void BadRowsAreCountedNotParsed()
    {
        Assert.Null(Retail.Parse("s", ["1", "10000", "x", "abc", "40000", "1", "1", "UK"]));
        Assert.Null(Retail.Parse("s", ["", "10000", "x", "1", "40000", "1", "1", "UK"]));
        Assert.Null(Retail.Parse("s", ["1", "10000", "x", "1", "?", "1", "1", "UK"]));
        Assert.Null(Retail.Parse("s", ["1", "10000", "x", "1", "40000", "?", "1", "UK"]));
        Assert.Null(Retail.Parse("s", ["1", "10000", "x", "1", "40000", "1", "", "UK"])!.Customer);
    }

    [Fact]
    public void MissingPackageAndEmptySalesAreRejected()
    {
        Assert.Throws<FileNotFoundException>(() => Retail.Read("/khong/co.zip").ToList());
        Assert.Throws<InvalidDataException>(() => Retail.Clean(new Line?[] { null }));
    }

    [Fact]
    public void FeaturesUseOnlyTheWindowBeforeTheCutoff()
    {
        var d = new DateTime(2011, 1, 1);
        Line Sale(string inv, int q, DateTime date, string code = "10000") => new("sheet1", inv, code, "x", q, date, 2, 5, "United Kingdom");
        var lines = new[]
        {
            Sale("1", 10, d.AddDays(-400)), Sale("2", 10, d.AddDays(-100)), Sale("3", 30, d.AddDays(-10), "10001"),
            Sale("C4", -5, d.AddDays(-5)), Sale("5", 7, d.AddDays(30)),
        };
        var snapshot = Snapshot.Build(Ledger.From(Retail.Clean(lines)), d, 365, 3);
        var customer = Assert.Single(snapshot.Customers);
        Assert.Equal([10, 2, 70, 40, 2, 100, 10.0 / 80, 20], customer.Raw);
        Assert.True(snapshot.Outcomes[0].Bought);
        Assert.Equal(14, snapshot.Outcomes[0].Spend);
    }
}
