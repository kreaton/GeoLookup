using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace GeoLookup.Geo;

public enum SourceKind
{
    /// <summary>A GeoNames "geoname" place table (DK.txt, cities1000.txt, allCountries.txt …).</summary>
    Places,
    /// <summary>admin1CodesASCII.txt – region names.</summary>
    Admin1,
    /// <summary>countryInfo.txt – country names.</summary>
    CountryInfo,
    /// <summary>Anything else (readme.txt, unrelated files).</summary>
    Ignored,
}

/// <summary>One usable file: a plain .txt, or a .txt entry inside a .zip (read straight from the zip).</summary>
public sealed record SourcePart(SourceKind Kind, string FilePath, string? ZipEntry, long Size, string Note)
{
    public string Name => ZipEntry is null ? Path.GetFileName(FilePath) : $"{Path.GetFileName(FilePath)} › {ZipEntry}";

    public string KindText => Kind switch
    {
        SourceKind.Places => "Places",
        SourceKind.Admin1 => "Region names (admin1)",
        SourceKind.CountryInfo => "Country names",
        _ => "Not used",
    };

    /// <summary>Opens the text; for a zip entry the stream decompresses on the fly (nothing is written to disk).</summary>
    public Stream Open()
    {
        if (ZipEntry is null) return new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var zip = ZipFile.OpenRead(FilePath);
        var entry = zip.GetEntry(ZipEntry) ?? throw new FileNotFoundException($"{ZipEntry} not found in {FilePath}");
        return new OwningStream(entry.Open(), zip);
    }

    /// <summary>Disposes the zip archive together with the entry stream.</summary>
    private sealed class OwningStream(Stream inner, IDisposable owner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); owner.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

/// <summary>What a list of source entries (folders, .zip and .txt files) resolves to.</summary>
public sealed class SourceSet
{
    public List<SourcePart> Parts { get; } = [];
    public List<string> Problems { get; } = [];
    public IEnumerable<SourcePart> Places => Parts.Where(p => p.Kind == SourceKind.Places);
    public IEnumerable<SourcePart> Admin1 => Parts.Where(p => p.Kind == SourceKind.Admin1);
    public IEnumerable<SourcePart> CountryInfo => Parts.Where(p => p.Kind == SourceKind.CountryInfo);

    /// <summary>The files on disk the index depends on, in priority order (for the cache check).</summary>
    public string[] UsedFiles => Parts.Where(p => p.Kind != SourceKind.Ignored)
        .Select(p => Path.GetFullPath(p.FilePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}

public static class GeoSources
{
    /// <summary>
    /// Resolves source entries. A folder contributes its .zip and .txt files (not subfolders), in name order.
    /// Each file, or each .txt inside a zip, is recognised by name (admin1CodesASCII.txt, countryInfo.txt)
    /// or by content (a 19-column GeoNames place table).
    /// </summary>
    public static SourceSet Resolve(IEnumerable<string> entries)
    {
        var set = new SourceSet();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in entries)
        {
            string entry = raw.Trim().Trim('"');
            if (entry.Length == 0) continue;
            if (Directory.Exists(entry))
            {
                var files = Directory.EnumerateFiles(entry)
                    .Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase).ToList();
                if (files.Count == 0) set.Problems.Add($"No .zip or .txt files in {entry}");
                foreach (var f in files) AddFile(set, f, seen);
            }
            else if (File.Exists(entry)) AddFile(set, entry, seen);
            else set.Problems.Add($"Not found: {entry}");
        }
        if (!set.Places.Any()) set.Problems.Add("No GeoNames place tables found.");
        if (!set.Admin1.Any()) set.Problems.Add("No admin1CodesASCII.txt: regions will show as codes.");
        if (!set.CountryInfo.Any()) set.Problems.Add("No countryInfo.txt: country names come from Windows instead.");
        return set;
    }

    private static void AddFile(SourceSet set, string file, HashSet<string> seen)
    {
        if (!seen.Add(Path.GetFullPath(file))) return;
        try
        {
            if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(file);
                foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
                {
                    var (kind, note) = Classify(e.Name, () => e.Open());
                    set.Parts.Add(new SourcePart(kind, file, e.FullName, e.Length, note));
                }
            }
            else
            {
                var (kind, note) = Classify(Path.GetFileName(file), () => File.OpenRead(file));
                set.Parts.Add(new SourcePart(kind, file, null, new FileInfo(file).Length, note));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            set.Problems.Add($"Can't read {Path.GetFileName(file)}: {ex.Message}");
        }
    }

    private static (SourceKind, string) Classify(string name, Func<Stream> open)
    {
        if (name.Equals("admin1CodesASCII.txt", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("admin1Codes.txt", StringComparison.OrdinalIgnoreCase)) return (SourceKind.Admin1, "");
        if (name.Equals("countryInfo.txt", StringComparison.OrdinalIgnoreCase)) return (SourceKind.CountryInfo, "");
        if (name.Equals("readme.txt", StringComparison.OrdinalIgnoreCase)) return (SourceKind.Ignored, "readme");

        // Sniff the first data line: geonameid, name, asciiname, alternatenames, latitude, longitude, … (19 columns).
        using var reader = new StreamReader(open());
        for (int i = 0; i < 5; i++)
        {
            var line = reader.ReadLine();
            if (line is null) break;
            if (line.Length == 0 || line[0] == '#') continue;
            var cols = line.Split('\t');
            bool places = cols.Length == 19 && int.TryParse(cols[0], out _)
                && double.TryParse(cols[4], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                && double.TryParse(cols[5], NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            return places ? (SourceKind.Places, "") : (SourceKind.Ignored, "not a GeoNames place table");
        }
        return (SourceKind.Ignored, "empty");
    }
}
