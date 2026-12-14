using System.Globalization;
using System.IO;
using System.Text;

namespace GeoLookup.Photos;

public static class PhotoCsvExporter
{
    /// <summary>
    /// Writes the photos as CSV (UTF-8 with BOM so Excel shows æøå correctly).
    /// <paramref name="forExcel"/> = false: RFC 4180 style, comma-separated, invariant numbers (55.12345), ISO dates.
    /// <paramref name="forExcel"/> = true: the current culture's list separator and decimal mark (e.g. ';' and ','
    /// in Danish), so Excel opens it straight into columns.
    /// </summary>
    public static void Write(string path, IEnumerable<PhotoResult> photos, bool forExcel)
    {
        var culture = forExcel ? CultureInfo.CurrentCulture : CultureInfo.InvariantCulture;
        string sep = forExcel ? culture.TextInfo.ListSeparator : ",";
        if (string.IsNullOrEmpty(sep)) sep = ";";

        string[] header =
        [
            "File", "Folder", "DateTaken", "Latitude", "Longitude",
            "NearestPlace", "PlaceType", "DistanceKm", "Direction", "BearingDeg",
            "Region", "Country", "CountryCode", "PlaceLatitude", "PlaceLongitude", "GeoNameId", "Note",
        ];

        using var w = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        w.WriteLine(string.Join(sep, header));
        foreach (var p in photos)
        {
            var n = p.Nearest;
            string?[] row =
            [
                p.FileName,
                p.Folder,
                p.Taken?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                p.Latitude?.ToString("0.000000", culture),
                p.Longitude?.ToString("0.000000", culture),
                n?.Place.Name,
                n?.Place.FeatureDescription,
                n?.DistanceKm.ToString("0.000", culture),
                n is null ? null : Geo.SphereMath.Compass(n.Bearing),
                n?.Bearing.ToString("0", culture),
                n?.Place.Region,
                n?.Place.Country,
                n?.Place.CountryCode,
                n?.Place.Latitude.ToString("0.00000", culture),
                n?.Place.Longitude.ToString("0.00000", culture),
                n?.Place.Id.ToString(CultureInfo.InvariantCulture),
                p.Problem?.Trim('(', ')'),
            ];
            w.WriteLine(string.Join(sep, row.Select(v => Escape(v, sep))));
        }
    }

    private static string Escape(string? value, string sep)
    {
        if (string.IsNullOrEmpty(value)) return "";
        bool quote = value.Contains(sep) || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
                     || value.StartsWith(' ') || value.EndsWith(' ');
        return quote ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
