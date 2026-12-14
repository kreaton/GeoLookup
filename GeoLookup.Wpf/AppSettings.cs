using System.IO;
using System.Text.Json;

namespace GeoLookup;

/// <summary>
/// Configuration. Defaults come from appsettings.json next to the exe; what you change in the Settings window
/// is saved to %LOCALAPPDATA%\GeoLookup\settings.json and takes precedence.
/// </summary>
public sealed class AppSettings
{
    /// <summary>GeoNames sources in priority order: folders, .zip files and/or .txt files. Relative paths are relative to the exe.</summary>
    public string[] Sources { get; set; } = [];
    /// <summary>Folder for index.bin. Empty = %LOCALAPPDATA%\GeoLookup.</summary>
    public string CacheDirectory { get; set; } = "";

    // Older settings format, still understood: DataDirectory + GeoNamesFiles + Admin1File.
    public string? DataDirectory { get; set; }
    public string[]? GeoNamesFiles { get; set; }
    public string? Admin1File { get; set; }

    public static string DefaultsFile => Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    public static string UserFile => Path.Combine(AppDataDirectory, "settings.json");
    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GeoLookup");
    /// <summary>Where files downloaded from GeoNames go by default.</summary>
    public static string DownloadDirectory => Path.Combine(AppDataDirectory, "Data");

    /// <summary>Sources as absolute paths.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> ResolvedSources
    {
        get
        {
            if (Sources.Length > 0) return Sources.Select(Resolve).ToArray();
            // Migrate the old format.
            string dir = Resolve(DataDirectory ?? "Data");
            var list = (GeoNamesFiles ?? []).Select(f => Path.GetFullPath(f, dir)).ToList();
            if (Admin1File is not null) list.Add(Path.GetFullPath(Admin1File, dir));
            return list.Count > 0 ? list : [dir];
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string CacheFile => Path.Combine(
        string.IsNullOrWhiteSpace(CacheDirectory) ? AppDataDirectory : Resolve(CacheDirectory), "index.bin");

    private static string Resolve(string path) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')), AppContext.BaseDirectory);

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static AppSettings Load()
    {
        var settings = File.Exists(DefaultsFile)
            ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(DefaultsFile), JsonOptions) ?? new()
            : new AppSettings();
        if (File.Exists(UserFile))
        {
            try
            {
                var user = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(UserFile), JsonOptions);
                if (user is not null)
                {
                    if (user.Sources.Length > 0) settings.Sources = user.Sources;
                    settings.CacheDirectory = user.CacheDirectory;
                }
            }
            catch (JsonException) { /* broken user file: fall back to the defaults */ }
        }
        return settings;
    }

    /// <summary>Saves the user's choices (sources and cache folder) to settings.json.</summary>
    public void Save()
    {
        Directory.CreateDirectory(AppDataDirectory);
        var user = new AppSettings { Sources = [.. ResolvedSources], CacheDirectory = CacheDirectory };
        File.WriteAllText(UserFile, JsonSerializer.Serialize(user, JsonOptions));
    }

    public AppSettings Clone() => new() { Sources = [.. ResolvedSources], CacheDirectory = CacheDirectory };
}

/// <summary>Remembered UI choices, kept in %LOCALAPPDATA%\GeoLookup\state.json.</summary>
public sealed class UserState
{
    public string PhotoFolder { get; set; } = "";
    public bool IncludeSubfolders { get; set; } = true;
    public bool SkipCloudFiles { get; set; } = true;
    /// <summary>Device name (\\.\DISPLAY2) of the screen last used for the full-screen viewer.</summary>
    public string ViewerMonitor { get; set; } = "";
    public string LastTargetFolder { get; set; } = "";

    private static string FilePath => Path.Combine(AppSettings.AppDataDirectory, "state.json");

    public static UserState Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<UserState>(File.ReadAllText(FilePath), AppSettings.JsonOptions) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.AppDataDirectory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, AppSettings.JsonOptions));
        }
        catch (IOException) { /* not important */ }
    }
}
