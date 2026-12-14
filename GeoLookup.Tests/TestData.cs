using System.IO.Compression;
using System.Text;

namespace GeoLookup.Tests;

/// <summary>Small synthetic GeoNames files in a temporary folder (the repository holds no GeoNames data).</summary>
internal sealed class TestData : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "GeoLookupTests-" + Guid.NewGuid().ToString("N"));

    public TestData() => Directory.CreateDirectory(Folder);

    /// <summary>One row of the 19-column "geoname" table.</summary>
    public static string Row(int id, string name, double lat, double lon, string cc, string admin1,
        string fclass = "P", string fcode = "PPL", long population = 1000, string alternates = "") =>
        string.Join('\t', id, name, name, alternates, lat.ToString(System.Globalization.CultureInfo.InvariantCulture),
            lon.ToString(System.Globalization.CultureInfo.InvariantCulture), fclass, fcode, cc, "", admin1, "", "", "",
            population, "", "10", "Europe/Copenhagen", "2024-01-01");

    public static readonly string[] DanishRows =
    [
        Row(2618425, "København", 55.67594, 12.56553, "DK", "17", "P", "PPLC", 1153615, "Copenhagen,Kopenhagen"),
        Row(2624652, "Aarhus", 56.15674, 10.21076, "DK", "18", "P", "PPLA", 285273, "Århus"),
        Row(2615876, "Odense", 55.39594, 10.38831, "DK", "21", "P", "PPLA", 180863),
        Row(9000001, "Store Bakke", 56.0, 10.0, "DK", "18", "T", "HLL", 0),
    ];

    public string WriteText(string name, IEnumerable<string> lines)
    {
        string path = Path.Combine(Folder, name);
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
        return path;
    }

    public string WriteZip(string zipName, params (string Entry, IEnumerable<string> Lines)[] entries)
    {
        string path = Path.Combine(Folder, zipName);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, lines) in entries)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
            foreach (var l in lines) w.WriteLine(l);
        }
        return path;
    }

    public string Admin1() => WriteText("admin1CodesASCII.txt",
    [
        "DK.17\tCapital Region\tCapital Region\t6418538",
        "DK.18\tCentral Jutland\tCentral Jutland\t6418539",
        "DK.21\tSouth Denmark\tSouth Denmark\t6418541",
    ]);

    public string CountryInfo() => WriteText("countryInfo.txt",
    [
        "# ISO\tISO3\tISO-Numeric\tfips\tCountry\tCapital\tArea(in sq km)\tPopulation\tContinent\ttld\tCurrencyCode\tCurrencyName\tPhone\tPostal Code Format\tPostal Code Regex\tLanguages\tgeonameid\tneighbours\tEquivalentFipsCode",
        "DK\tDNK\t208\tDA\tDenmark (test)\tCopenhagen\t43094\t5797446\tEU\t.dk\tDKK\tKrone\t45\t####\t^(\\d{4})$\tda-DK,en,fo,de-DK\t2623032\tDE\t",
    ]);

    public void Dispose()
    {
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}
