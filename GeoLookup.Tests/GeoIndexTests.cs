using GeoLookup.Geo;

namespace GeoLookup.Tests;

public class GeoIndexTests
{
    private static async Task<GeoIndex> BuildDanish(TestData data, string? cache = null)
    {
        data.Admin1();
        data.CountryInfo();
        data.WriteZip("DK.zip", ("DK.txt", TestData.DanishRows));
        return await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([data.Folder]), cache);
    }

    [Fact]
    public async Task ReverseLookupFindsNearestTownWithRegionAndCountry()
    {
        using var data = new TestData();
        var index = await BuildDanish(data);
        var hit = index.ReverseLookup(56.16, 10.20, 1, populatedOnly: true)[0];
        Assert.Equal("Aarhus", hit.Place.Name);
        Assert.Equal("Central Jutland", hit.Place.Region);
        Assert.Equal("Denmark (test)", hit.Place.Country); // from countryInfo.txt, not Windows
        Assert.True(hit.DistanceKm < 1);
    }

    [Fact]
    public async Task PopulatedOnlySkipsTerrain()
    {
        using var data = new TestData();
        var index = await BuildDanish(data);
        Assert.Equal("Store Bakke", index.ReverseLookup(56.0, 10.0, 1, populatedOnly: false)[0].Place.Name);
        Assert.NotEqual("Store Bakke", index.ReverseLookup(56.0, 10.0, 1, populatedOnly: true)[0].Place.Name);
    }

    [Theory]
    [InlineData("København", "København")]
    [InlineData("kobenhavn", "København")]
    [InlineData("copenhagen", "København")]
    [InlineData("Århus", "Aarhus")]
    [InlineData("odens", "Odense")]
    public async Task SearchMatchesNamesAlternatesAndTransliterations(string query, string expected)
    {
        using var data = new TestData();
        var index = await BuildDanish(data);
        Assert.Equal(expected, index.Search(query, 5, populatedOnly: false)[0].Place.Name);
    }

    [Fact]
    public async Task CacheIsReusedUntilASourceChanges()
    {
        using var data = new TestData();
        string cache = Path.Combine(data.Folder, "cache", "index.bin");
        var built = await BuildDanish(data, cache);
        Assert.False(built.FromCache);
        Assert.Null(built.CacheError);

        var cached = await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([data.Folder]), cache);
        Assert.True(cached.FromCache);
        Assert.Equal(built.Places.Count, cached.Places.Count);
        Assert.Equal("Denmark (test)", cached.Places[0].Country);
        Assert.Equal(built.ReverseLookup(55.4, 10.4, 2, false).Select(r => r.Place.Id),
                     cached.ReverseLookup(55.4, 10.4, 2, false).Select(r => r.Place.Id));

        File.SetLastWriteTimeUtc(Path.Combine(data.Folder, "admin1CodesASCII.txt"), DateTime.UtcNow.AddMinutes(1));
        var rebuilt = await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([data.Folder]), cache);
        Assert.False(rebuilt.FromCache);

        var forced = await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([data.Folder]), cache, forceRebuild: true);
        Assert.False(forced.FromCache);
    }

    [Fact]
    public async Task FirstSourceWinsForDuplicateIds()
    {
        using var data = new TestData();
        string first = data.WriteText("a.txt", [TestData.Row(1, "First", 55, 12, "DK", "17")]);
        string second = data.WriteText("b.txt", [TestData.Row(1, "Second", 55, 12, "DK", "17"), TestData.Row(2, "Other", 56, 10, "DK", "18")]);
        var index = await GeoIndex.LoadOrBuildAsync(GeoSources.Resolve([first, second]), null);
        Assert.Equal(2, index.Places.Count);
        Assert.Contains(index.Places, p => p.Name == "First");
        Assert.DoesNotContain(index.Places, p => p.Name == "Second");
    }

    [Theory]
    [InlineData("Ærø", "aero")]
    [InlineData("Søby", "soeby")]
    [InlineData("Søby", "soby")]
    [InlineData("Ålborg", "aalborg")]
    [InlineData("Malmö", "malmo")]
    public void NormalizerProducesSearchableVariants(string name, string variant) =>
        Assert.Contains(variant, NameNormalizer.Variants(name));
}
