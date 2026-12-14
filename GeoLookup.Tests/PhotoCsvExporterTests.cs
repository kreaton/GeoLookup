using GeoLookup.Photos;

namespace GeoLookup.Tests;

public class PhotoCsvExporterTests
{
    [Fact]
    public void QuotesFieldsWithSeparatorsAndQuotes()
    {
        using var data = new TestData();
        string path = Path.Combine(data.Folder, "out.csv");
        var photos = new[]
        {
            new PhotoResult(@"C:\x\a, ""b"".jpg", new DateTime(2026, 5, 1, 12, 0, 0), 55.5, 12.25, null, null),
            new PhotoResult(@"C:\x\c.jpg", null, null, null, null, "No GPS"),
        };
        PhotoCsvExporter.Write(path, photos, forExcel: false);
        var lines = File.ReadAllLines(path);
        Assert.Equal(3, lines.Length);
        Assert.Contains("\"a, \"\"b\"\".jpg\"", lines[1]);
        Assert.Contains("55.5", lines[1]); // invariant numbers in standard CSV
    }
}
