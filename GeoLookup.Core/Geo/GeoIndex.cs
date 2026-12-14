using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NGeoNames;

namespace GeoLookup.Geo;

public sealed record GeoPlace(
    int Id,
    string Name,
    string AsciiName,
    double Latitude,
    double Longitude,
    string FeatureClass,
    string FeatureCode,
    string FeatureDescription,
    string Region,
    string CountryCode,
    string Country,
    long Population)
{
    public bool IsPopulated => FeatureClass == "P";
    public string Coordinates => string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.00000}, {Longitude:0.00000}");
}

public sealed record ReverseResult(GeoPlace Place, double DistanceKm, double Bearing)
{
    public string DistanceText => DistanceKm < 1 ? $"{DistanceKm * 1000:0} m" : $"{DistanceKm:0.00} km";
    public string Direction => $"{SphereMath.Compass(Bearing)} ({Bearing:0}°)";
}

public sealed record NameResult(GeoPlace Place, string MatchedOn, int Rank);

/// <summary>Loads GeoNames data and answers name → coordinate and coordinate → name queries.</summary>
public sealed class GeoIndex
{
    private const char Sep = '\u0001';

    private GeoPlace[] _places = [];
    // Per place, all normalized names packed into one string: "\u0001key1\u0001key2\u0001".
    // A single vectorized IndexOf per place then tests exact ("\u0001q\u0001"), prefix ("\u0001q") and substring.
    private string[] _allKeys = [];
    private string[] _primaryKeys = [];
    private KdTree3D _tree = null!;

    public IReadOnlyList<GeoPlace> Places => _places;
    public IReadOnlyList<(string File, int Count)> Sources { get; private set; } = [];
    /// <summary>True when the index was read from the binary cache instead of being built from the text files.</summary>
    public bool FromCache { get; private set; }
    /// <summary>Time spent reading the text files or the cache.</summary>
    public TimeSpan LoadTime { get; private set; }
    /// <summary>Time spent building the k-d tree and name index (zero when loaded from cache).</summary>
    public TimeSpan BuildTime { get; private set; }
    public string? CacheError { get; private set; }
    public int LastVisited => _tree.LastVisited;
    public int TreeCount => _tree.Count;

    /// <summary>
    /// Reads the index from <paramref name="cacheFile"/> if it was built from exactly these source files
    /// (same paths, order, sizes and modification times); otherwise builds it and writes the cache.
    /// </summary>
    public static async Task<GeoIndex> LoadOrBuildAsync(SourceSet sources, string? cacheFile, bool forceRebuild = false,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var files = sources.UsedFiles;
        if (cacheFile is not null && !forceRebuild)
        {
            var sw = Stopwatch.StartNew();
            var cached = GeoIndexCache.TryRead(cacheFile, files);
            if (cached is not null)
            {
                cached.FromCache = true;
                cached.LoadTime = sw.Elapsed;
                return cached;
            }
        }

        var index = await BuildAsync(sources, progress, ct);
        if (cacheFile is not null)
        {
            progress?.Report("Saving index cache…");
            try { GeoIndexCache.Write(cacheFile, files, index); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { index.CacheError = ex.Message; }
        }
        return index;
    }

    /// <summary>
    /// Builds the index from the place tables in <paramref name="sources"/> (plain .txt or read directly out of .zip files),
    /// with region names from admin1CodesASCII.txt and country names from countryInfo.txt.
    /// A place present in several tables (same geonameid) is kept once, from the first.
    /// </summary>
    public static async Task<GeoIndex> BuildAsync(SourceSet sources, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var index = new GeoIndex();
        var sw = Stopwatch.StartNew();

        var admin1 = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in sources.Admin1)
        {
            using var stream = part.Open();
            await foreach (var a in GeoFileReader.ReadAdmin1CodesAsync(stream, ct))
                admin1.TryAdd(a.Code, a.Name);
        }
        foreach (var part in sources.CountryInfo)
        {
            using var stream = part.Open();
            await foreach (var c in GeoFileReader.ReadCountryInfoAsync(stream, ct))
                if (!string.IsNullOrEmpty(c.ISO_Alpha2) && !string.IsNullOrEmpty(c.Country))
                    index._countryNames.TryAdd(c.ISO_Alpha2, c.Country);
        }

        var seen = new HashSet<int>();
        var places = new List<GeoPlace>(200_000);
        var alternates = new List<string[]>(200_000);
        var counts = new List<(string, int)>();
        foreach (var part in sources.Places)
        {
            int added = 0, read = 0;
            using var stream = part.Open();
            await foreach (var g in GeoFileReader.ReadExtendedGeoNamesAsync(stream, ct))
            {
                if (++read % 100_000 == 0) progress?.Report($"Reading {part.Name}: {read:#,0} rows…");
                if (!seen.Add(g.Id)) continue;
                string cc = g.CountryCode ?? "";
                string adm1 = g.Admincodes is { Length: > 0 } ? g.Admincodes[0] ?? "" : "";
                string region = admin1.TryGetValue($"{cc}.{adm1}", out var r) ? r : adm1;
                places.Add(index.MakePlace(g.Id, g.Name, g.NameASCII ?? g.Name, g.Latitude, g.Longitude,
                    g.FeatureClass ?? "", g.FeatureCode ?? "", region, cc, g.Population));
                alternates.Add(g.AlternateNames ?? []);
                added++;
            }
            counts.Add((part.Name, added));
        }
        index._places = [.. places];
        index.Sources = counts;
        index.LoadTime = sw.Elapsed;

        sw.Restart();
        progress?.Report($"Building k-d tree and name index for {index._places.Length:#,0} places…");
        // Spatial index: every (lat, lon) becomes a unit-sphere (x, y, z) vector.
        var vectors = new Vec3[index._places.Length];
        for (int i = 0; i < vectors.Length; i++)
            vectors[i] = SphereMath.ToUnitVector(index._places[i].Latitude, index._places[i].Longitude);
        var treeTask = Task.Run(() => new KdTree3D(vectors), ct);

        // Name index (built in parallel with the tree).
        int n = index._places.Length;
        index._allKeys = new string[n];
        index._primaryKeys = new string[n];
        Parallel.For(0, n, i =>
        {
            var p = index._places[i];
            index._primaryKeys[i] = Pack([p.Name, p.AsciiName]);
            index._allKeys[i] = Pack(alternates[i].Prepend(p.AsciiName).Prepend(p.Name));
        });
        index._tree = await treeTask;
        index.BuildTime = sw.Elapsed;
        return index;
    }

    // Country names from countryInfo.txt (ISO code → name); Windows' names are the fallback.
    private readonly Dictionary<string, string> _countryNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _countryCache = new(StringComparer.Ordinal);
    // Shared so repeated descriptions are stored once.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), string> Descriptions = new();

    private GeoPlace MakePlace(int id, string name, string ascii, double lat, double lon,
        string fclass, string fcode, string region, string cc, long population)
    {
        if (!_countryCache.TryGetValue(cc, out var country))
            _countryCache[cc] = country = _countryNames.TryGetValue(cc, out var c) ? c : CountryName(cc);
        return new(id, name, ascii, lat, lon, fclass, fcode,
            Descriptions.GetOrAdd((fclass, fcode), k => FeatureCodes.Describe(k.Item1, k.Item2)),
            region, cc, country, population);
    }

    private static string Pack(IEnumerable<string> names)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
            foreach (var k in NameNormalizer.Variants(name))
                if (k.Length > 0 && !k.Contains(Sep)) keys.Add(k);
        return Sep + string.Join(Sep, keys) + Sep;
    }

    private static string CountryName(string cc)
    {
        if (cc.Length != 2) return cc;
        try { return new RegionInfo(cc).EnglishName; }
        catch (ArgumentException) { return cc; }
    }

    /// <summary>Binary cache: header with the source files' identity, then places, name keys and the tree arrays.</summary>
    private static class GeoIndexCache
    {
        private const string Magic = "GEOLOOKUP-INDEX";
        private const int Version = 2;

        public static void Write(string path, string[] sources, GeoIndex index)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var w = new BinaryWriter(fs, Encoding.UTF8))
            {
                w.Write(Magic);
                w.Write(Version);
                WriteSources(w, sources);

                w.Write(index.Sources.Count);
                foreach (var (file, count) in index.Sources) { w.Write(file); w.Write(count); }

                w.Write(index._countryNames.Count);
                foreach (var (cc, name) in index._countryNames) { w.Write(cc); w.Write(name); }

                w.Write(index._places.Length);
                for (int i = 0; i < index._places.Length; i++)
                {
                    var p = index._places[i];
                    w.Write(p.Id); w.Write(p.Name); w.Write(p.AsciiName);
                    w.Write(p.Latitude); w.Write(p.Longitude);
                    w.Write(p.FeatureClass); w.Write(p.FeatureCode);
                    w.Write(p.Region); w.Write(p.CountryCode); w.Write(p.Population);
                    w.Write(index._primaryKeys[i]); w.Write(index._allKeys[i]);
                }

                var (coords, ids, axis) = index._tree.Export();
                w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(coords.AsSpan()));
                w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(ids.AsSpan()));
                w.Write(axis);
            }
            File.Move(tmp, path, overwrite: true);
        }

        public static GeoIndex? TryRead(string path, string[] sources)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                using var r = new BinaryReader(fs, Encoding.UTF8);
                if (r.ReadString() != Magic || r.ReadInt32() != Version) return null;
                if (!SourcesMatch(r, sources)) return null;

                var index = new GeoIndex();
                var src = new (string, int)[r.ReadInt32()];
                for (int i = 0; i < src.Length; i++) src[i] = (r.ReadString(), r.ReadInt32());
                index.Sources = src;

                int countries = r.ReadInt32();
                for (int i = 0; i < countries; i++) index._countryNames[r.ReadString()] = r.ReadString();

                int n = r.ReadInt32();
                var pool = new Dictionary<string, string>(StringComparer.Ordinal); // de-duplicate repeated strings
                string Pooled(string s) => pool.TryGetValue(s, out var e) ? e : pool[s] = s;
                index._places = new GeoPlace[n];
                index._primaryKeys = new string[n];
                index._allKeys = new string[n];
                for (int i = 0; i < n; i++)
                {
                    int id = r.ReadInt32(); string name = r.ReadString(); string ascii = r.ReadString();
                    double lat = r.ReadDouble(), lon = r.ReadDouble();
                    string fclass = Pooled(r.ReadString()), fcode = Pooled(r.ReadString());
                    string region = Pooled(r.ReadString()), cc = Pooled(r.ReadString());
                    long pop = r.ReadInt64();
                    if (ascii == name) ascii = name;
                    index._places[i] = index.MakePlace(id, name, ascii, lat, lon, fclass, fcode, region, cc, pop);
                    index._primaryKeys[i] = r.ReadString();
                    index._allKeys[i] = r.ReadString();
                }

                var coords = new double[n * 3];
                var ids = new int[n];
                var axis = new byte[n];
                fs.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(coords.AsSpan()));
                fs.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(ids.AsSpan()));
                fs.ReadExactly(axis);
                index._tree = new KdTree3D(coords, ids, axis);
                return index;
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or FormatException or ArgumentException)
            {
                return null; // corrupt or truncated cache: rebuild
            }
        }

        private static void WriteSources(BinaryWriter w, string[] sources)
        {
            w.Write(sources.Length);
            foreach (var s in sources)
            {
                var fi = new FileInfo(s);
                w.Write(Path.GetFullPath(s)); w.Write(fi.Length); w.Write(fi.LastWriteTimeUtc.Ticks);
            }
        }

        private static bool SourcesMatch(BinaryReader r, string[] sources)
        {
            if (r.ReadInt32() != sources.Length) return false;
            foreach (var s in sources)
            {
                var fi = new FileInfo(s);
                if (r.ReadString() != Path.GetFullPath(s) | r.ReadInt64() != fi.Length | r.ReadInt64() != fi.LastWriteTimeUtc.Ticks)
                    return false;
            }
            return true;
        }
    }

    /// <summary>Coordinate → nearest places, using the k-d tree.</summary>
    public List<ReverseResult> ReverseLookup(double lat, double lon, int k, bool populatedOnly)
    {
        var q = SphereMath.ToUnitVector(lat, lon);
        Func<int, bool>? filter = populatedOnly ? i => _places[i].IsPopulated : null;
        return _tree.Nearest(q, k, filter)
            .Select(h =>
            {
                var p = _places[h.Id];
                return new ReverseResult(p, SphereMath.ChordSqToKm(h.ChordSq),
                    SphereMath.Bearing(lat, lon, p.Latitude, p.Longitude));
            })
            .ToList();
    }

    /// <summary>Name → places. Exact matches first, then prefix, then substring; larger places first.</summary>
    public List<NameResult> Search(string query, int max, bool populatedOnly, CancellationToken ct = default)
    {
        var variants = NameNormalizer.Variants(query).Where(v => v.Length > 0 && !v.Contains(Sep)).Distinct().ToArray();
        if (variants.Length == 0) return [];
        var exact = variants.Select(v => Sep + v + Sep).ToArray();
        var prefix = variants.Select(v => Sep + v).ToArray();

        var hits = new System.Collections.Concurrent.ConcurrentBag<NameResult>();
        Parallel.For(0, _places.Length, new ParallelOptions { CancellationToken = ct }, i =>
        {
            var p = _places[i];
            if (populatedOnly && !p.IsPopulated) return;

            string all = _allKeys[i];
            int rank = int.MaxValue;
            for (int v = 0; v < variants.Length && rank > 0; v++)
            {
                if (all.Contains(exact[v], StringComparison.Ordinal)) rank = 0;
                else if (rank > 1 && all.Contains(prefix[v], StringComparison.Ordinal)) rank = 1;
                else if (rank > 2 && all.Contains(variants[v], StringComparison.Ordinal)) rank = 2;
            }
            if (rank == int.MaxValue) return;

            // Prefer hits on the primary name over hits on an alternate name.
            string primaryKeys = _primaryKeys[i];
            bool primary = variants.Any(v => primaryKeys.Contains(v, StringComparison.Ordinal));
            hits.Add(new NameResult(p, primary ? "name" : "alternate name", rank * 2 + (primary ? 0 : 1)));
        });

        return hits
            .OrderBy(h => h.Rank)
            .ThenBy(h => h.Place.IsPopulated ? 0 : 1)
            .ThenByDescending(h => h.Place.Population)
            .ThenBy(h => h.Place.Name, StringComparer.CurrentCulture)
            .Take(max)
            .ToList();
    }
}

/// <summary>Case- and accent-insensitive keys, with both Danish transliterations (ø→oe / ø→o, å→aa / å→a, æ→ae).</summary>
public static class NameNormalizer
{
    public static IEnumerable<string> Variants(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) yield break;
        string lower = s.Trim().ToLowerInvariant();
        string a = StripDiacritics(lower.Replace("æ", "ae").Replace("ø", "oe").Replace("å", "aa"));
        string b = StripDiacritics(lower.Replace("æ", "ae").Replace("ø", "o").Replace("å", "a"));
        yield return a;
        if (b != a) yield return b;
    }

    private static string StripDiacritics(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
