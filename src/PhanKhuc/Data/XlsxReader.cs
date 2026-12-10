using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace PhanKhuc.Data;

/// <summary>Đọc tuần tự các ô của tệp xlsx, đủ cho bảng giao dịch phẳng.</summary>
public static class XlsxReader
{
    public static IEnumerable<(string Sheet, string[] Cells)> Rows(Stream xlsx, int columns)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read);
        var shared = SharedStrings(zip);
        var sheets = zip.Entries
            .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .OrderBy(e => e.FullName, StringComparer.Ordinal)
            .ToList();
        if (sheets.Count == 0) throw new InvalidDataException("Tệp xlsx không có trang tính nào.");
        foreach (var sheet in sheets)
        {
            using var stream = sheet.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit });
            var name = Path.GetFileNameWithoutExtension(sheet.Name);
            string[]? cells = null;
            var column = 0;
            var type = "";
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row")
                {
                    cells = new string[columns];
                    Array.Fill(cells, "");
                    column = -1;
                    reader.Read();
                }
                else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "c")
                {
                    var reference = reader.GetAttribute("r");
                    column = reference is null ? column + 1 : ColumnIndex(reference);
                    type = reader.GetAttribute("t") ?? "";
                    reader.Read();
                }
                else if (reader.NodeType == XmlNodeType.Element && (reader.LocalName == "v" || reader.LocalName == "t"))
                {
                    var text = reader.ReadElementContentAsString();
                    if (cells is not null && column >= 0 && column < columns)
                        cells[column] = type == "s" ? shared[int.Parse(text, CultureInfo.InvariantCulture)] : cells[column] + text;
                }
                else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "row")
                {
                    if (cells is not null) yield return (name, cells);
                    cells = null;
                    reader.Read();
                }
                else reader.Read();
            }
        }
    }

    public static int ColumnIndex(string reference)
    {
        var index = 0;
        foreach (var ch in reference)
        {
            if (ch is < 'A' or > 'Z') break;
            index = index * 26 + (ch - 'A' + 1);
        }
        return index - 1;
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return list;
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var text = new System.Text.StringBuilder();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t") text.Append(reader.ReadElementContentAsString());
            else
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "si")
                {
                    list.Add(text.ToString());
                    text.Clear();
                }
                reader.Read();
            }
        }
        return list;
    }
}
