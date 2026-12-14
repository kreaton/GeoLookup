using System.Net.Http;

namespace GeoLookup.Geo;

/// <summary>Downloads GeoNames files from download.geonames.org (CC BY 4.0) into a local folder.</summary>
public static class GeoNamesDownload
{
    public const string BaseUrl = "https://download.geonames.org/export/dump/";

    /// <summary>A good starting set: every town with 1000+ inhabitants worldwide, plus region and country names (about 12 MB).</summary>
    public static readonly string[] StarterFiles = ["cities1000.zip", "admin1CodesASCII.txt", "countryInfo.txt"];

    /// <summary>
    /// Downloads <paramref name="files"/> (names on the GeoNames dump page, such as "DK.zip") into <paramref name="folder"/>.
    /// Each file is written to a temporary name first, so an interrupted download never leaves a broken file.
    /// Progress reports (file, bytes so far, total bytes or null).
    /// </summary>
    public static async Task DownloadAsync(IEnumerable<string> files, string folder,
        IProgress<(string File, long Done, long? Total)>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GeoLookup (+https://github.com/kreaton/GeoLookup)");
        foreach (var file in files)
        {
            if (file.Contains('/') || file.Contains('\\') || file.Contains("..")) throw new ArgumentException($"Bad file name: {file}");
            using var response = await http.GetAsync(BaseUrl + file, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            long? total = response.Content.Headers.ContentLength;
            string target = Path.Combine(folder, file);
            string tmp = target + ".download";
            await using (var src = await response.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    progress?.Report((file, done, total));
                }
            }
            File.Move(tmp, target, overwrite: true);
        }
    }
}
