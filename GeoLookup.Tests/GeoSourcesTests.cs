using GeoLookup.Geo;

namespace GeoLookup.Tests;

public class GeoSourcesTests
{
    [Fact]
    public void FolderIsClassifiedByNameAndContent()
    {
        using var data = new TestData();
        data.Admin1();
        data.CountryInfo();
        data.WriteZip("DK.zip", ("DK.txt", TestData.DanishRows), ("readme.txt", ["GeoNames readme"]));
        data.WriteText("notes.txt", ["just some notes", "nothing tabular"]);

        var set = GeoSources.Resolve([data.Folder]);

        Assert.Single(set.Admin1);
        Assert.Single(set.CountryInfo);
        var places = Assert.Single(set.Places);
        Assert.Equal("DK.txt", places.ZipEntry);
        Assert.Contains(set.Parts, p => p.Kind == SourceKind.Ignored && p.ZipEntry == "readme.txt");
        Assert.Contains(set.Parts, p => p.Kind == SourceKind.Ignored && p.Name == "notes.txt");
        Assert.Empty(set.Problems);
        Assert.Equal(3, set.UsedFiles.Length); // admin1, countryInfo, DK.zip – not notes.txt
    }

    [Fact]
    public void MissingSourcesAreReported()
    {
        using var data = new TestData();
        string placesOnly = data.WriteText("DK.txt", TestData.DanishRows);
        var set = GeoSources.Resolve([placesOnly, Path.Combine(data.Folder, "nope.zip")]);
        Assert.Contains(set.Problems, p => p.StartsWith("Not found"));
        Assert.Contains(set.Problems, p => p.Contains("admin1CodesASCII"));
        Assert.Contains(set.Problems, p => p.Contains("countryInfo"));
        Assert.Single(set.Places);
    }

    [Fact]
    public void SameFileListedTwiceIsUsedOnce()
    {
        using var data = new TestData();
        string file = data.WriteText("DK.txt", TestData.DanishRows);
        var set = GeoSources.Resolve([file, data.Folder, file]);
        Assert.Single(set.Places);
    }
}
