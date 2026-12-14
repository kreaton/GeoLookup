using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using GeoLookup.Geo;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace GeoLookup.Photos;

public sealed record PhotoResult(
    string FilePath,
    DateTime? Taken,
    double? Latitude,
    double? Longitude,
    ReverseResult? Nearest,
    string? Problem)
{
    public string FileName => Path.GetFileName(FilePath);
    public string Folder => Path.GetDirectoryName(FilePath) ?? "";
    public bool HasLocation => Latitude is not null;
    public string TakenText => Taken?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";
    public string PlaceText => Nearest?.Place.Name ?? Problem ?? "";
    public string DistanceText => Nearest?.DistanceText ?? "";
    public string RegionText => Nearest?.Place.Region ?? "";
    public string CountryText => Nearest?.Place.Country ?? "";
    public string Coordinates => Latitude is { } lat && Longitude is { } lon
        ? string.Create(CultureInfo.InvariantCulture, $"{lat:0.00000}, {lon:0.00000}") : "";
}

public sealed record ScanProgress(int Found, int Done, int WithLocation, int SkippedCloud);

public static class PhotoScanner
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".heic", ".heif" };

    // Cloud placeholders (iCloud, OneDrive …) are reparse points and/or carry offline/recall flags;
    // opening them makes the sync client download the whole file.
    private const FileAttributes CloudMask = FileAttributes.ReparsePoint | FileAttributes.Offline
        | (FileAttributes)0x00040000 /* RECALL_ON_OPEN */ | (FileAttributes)0x00400000 /* RECALL_ON_DATA_ACCESS */;

    public static bool IsCloudPlaceholder(FileAttributes attributes) => (attributes & CloudMask) != 0;

    /// <summary>
    /// Scans <paramref name="folder"/> for JPG/HEIC files, reads EXIF GPS + date, and looks up the nearest place.
    /// Results are handed to <paramref name="onResult"/> as they come (from worker threads).
    /// </summary>
    public static async Task ScanAsync(string folder, bool recursive, bool skipCloud, bool populatedOnly,
        GeoIndex index, Action<PhotoResult> onResult, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        int found = 0, done = 0, withLocation = 0, skipped = 0;
        var files = new BlockingCollection<string>(boundedCapacity: 1000);

        // Producer: enumerate the folder (attributes come with the directory listing, so no file is opened).
        var producer = Task.Run(() =>
        {
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = recursive,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.System,
                };
                foreach (var fi in new DirectoryInfo(folder).EnumerateFiles("*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Extensions.Contains(fi.Extension)) continue;
                    if (skipCloud && IsCloudPlaceholder(fi.Attributes)) { Interlocked.Increment(ref skipped); continue; }
                    Interlocked.Increment(ref found);
                    files.Add(fi.FullName, ct);
                }
            }
            finally { files.CompleteAdding(); }
        }, ct);

        // Consumers: a few parallel readers (only the EXIF header of each file is read).
        int workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
        var consumers = Enumerable.Range(0, workers).Select(_ => Task.Run(() =>
        {
            foreach (var path in files.GetConsumingEnumerable(ct))
            {
                var result = Read(path, index, populatedOnly);
                if (result.HasLocation) Interlocked.Increment(ref withLocation);
                Interlocked.Increment(ref done);
                onResult(result);
            }
        }, ct)).ToArray();

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        var all = Task.WhenAll(consumers.Append(producer));
        while (!all.IsCompleted)
        {
            progress.Report(new ScanProgress(found, done, withLocation, skipped));
            await Task.WhenAny(all, timer.WaitForNextTickAsync(ct).AsTask());
        }
        progress.Report(new ScanProgress(found, done, withLocation, skipped));
        await all; // propagate cancellation / errors
    }

    public static PhotoResult Read(string path, GeoIndex index, bool populatedOnly)
    {
        try
        {
            var dirs = ImageMetadataReader.ReadMetadata(path);
            DateTime? taken = null;
            foreach (var d in dirs.OfType<ExifSubIfdDirectory>())
                if (d.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var t)) { taken = t; break; }
            if (taken is null)
                foreach (var d in dirs.OfType<ExifIfd0Directory>())
                    if (d.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var t)) { taken = t; break; }

            var gps = dirs.OfType<GpsDirectory>().FirstOrDefault()?.GetGeoLocation();
            if (gps is not { } loc || loc.IsZero || double.IsNaN(loc.Latitude))
                return new PhotoResult(path, taken, null, null, null, "(no GPS)");

            var nearest = index.ReverseLookup(loc.Latitude, loc.Longitude, 1, populatedOnly).FirstOrDefault();
            return new PhotoResult(path, taken, loc.Latitude, loc.Longitude, nearest, null);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or UnauthorizedAccessException)
        {
            return new PhotoResult(path, null, null, null, null, "(unreadable)");
        }
    }
}
