using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using GeoLookup.Geo;
using GeoLookup.Photos;
using GeoLookup.Ui;
using Microsoft.Web.WebView2.Core;

namespace GeoLookup;

public partial class MainWindow : Window
{
    internal const string RepoUrl = "https://github.com/kreaton/GeoLookup";

    private GeoIndex? _index;
    private bool _mapReady;
    private CancellationTokenSource? _searchCts;
    private AppSettings _settings = new();
    private readonly UserState _state = UserState.Load();

    // Photos tab
    private readonly ObservableCollection<PhotoResult> _photos = [];
    private readonly ConcurrentQueue<PhotoResult> _incomingPhotos = new();
    private readonly DispatcherTimer _photoDrain = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private CancellationTokenSource? _scanCts;
    private int _previewVersion;
    private bool _suppressFilter = true;
    private PhotoResult[] _mapPhotos = [];

    /// <summary>ComboBox entry: Value null = no filter.</summary>
    private sealed record FilterOption(string? Value, string Label)
    {
        public override string ToString() => Label;
    }
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public MainWindow()
    {
        InitializeComponent();
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); RunNameSearch(); };
        _photoDrain.Tick += (_, _) => DrainPhotos();
        PhotoResults.ItemsSource = _photos;
        DateFrom.SelectedDate = DateTime.Today.AddYears(-1);
        DateTo.SelectedDate = DateTime.Today;
        ResetLocationFilters();
        _suppressFilter = false;
        ApplyPhotoFilter();
        PhotoFolderBox.Text = _state.PhotoFolder;
        PhotoSubfolders.IsChecked = _state.IncludeSubfolders;
        PhotoSkipCloud.IsChecked = _state.SkipCloudFiles;
        Closing += (_, _) =>
        {
            _scanCts?.Cancel();
            _state.PhotoFolder = PhotoFolderBox.Text;
            _state.IncludeSubfolders = PhotoSubfolders.IsChecked == true;
            _state.SkipCloudFiles = PhotoSkipCloud.IsChecked == true;
            _state.Save();
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _ = InitMapAsync();
        try { _settings = AppSettings.Load(); }
        catch (Exception ex) { StatusText.Text = $"Could not read settings: {ex.Message}"; return; }
        await LoadIndexAsync(forceRebuild: false);
        NameBox.Focus();
    }

    /// <summary>Loads the index for the current settings (from the cache when it is up to date) and swaps it in.</summary>
    private async Task LoadIndexAsync(bool forceRebuild)
    {
        Tabs.IsEnabled = false;
        var sources = _settings.ResolvedSources;
        StatusText.Text = forceRebuild ? "Rebuilding the index…" : "Loading GeoNames data…";
        var progress = new Progress<string>(m => StatusText.Text = m);
        GeoIndex index;
        try
        {
            var set = await Task.Run(() => GeoSources.Resolve(sources));
            if (!set.Places.Any())
            {
                if (_index is null && await OfferStarterDownloadAsync()) return; // reloaded after the download
                throw new FileNotFoundException("No GeoNames place tables found in " + string.Join("; ", sources));
            }
            index = await Task.Run(() => GeoIndex.LoadOrBuildAsync(set, _settings.CacheFile, forceRebuild, progress));
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not load GeoNames data: {ex.Message} — check Settings ▸ GeoNames sources.";
            Tabs.IsEnabled = _index is not null; // keep working with the previous index, if any
            return;
        }

        _index = index;
        string from = string.Join(" + ", index.Sources.Select(s => $"{s.File} ({s.Count:#,0})"));
        StatusText.Text = index.FromCache
            ? $"{index.Places.Count:#,0} places from {from} · loaded from index cache in {index.LoadTime.TotalMilliseconds:0} ms"
            : $"{index.Places.Count:#,0} places from {from} read in {index.LoadTime.TotalSeconds:0.0} s · " +
              $"k-d tree + name index built in {index.BuildTime.TotalSeconds:0.0} s" +
              (index.CacheError is null ? " · cache saved" : $" · cache not saved: {index.CacheError}");
        StatusText.ToolTip = $"Sources:\n{string.Join("\n", sources)}\nIndex cache: {_settings.CacheFile}";
        Tabs.IsEnabled = true;

        // Results on screen came from the previous index: look them up again.
        if (!string.IsNullOrWhiteSpace(NameBox.Text)) RunNameSearch();
        if (ReverseResults.ItemsSource is not null && TryParseCoordinates(CoordBox.Text, out double lat, out double lon)) RunReverseLookup(lat, lon);
        if (_photos.Count > 0) RelocatePhotos();
    }

    /// <summary>Finds the nearest place again for every scanned photo (after the index changed).</summary>
    private void RelocatePhotos()
    {
        if (_index is null) return;
        bool populated = PhotoPopulatedOnly.IsChecked == true;
        for (int i = 0; i < _photos.Count; i++)
        {
            var p = _photos[i];
            if (p is { Latitude: { } lat, Longitude: { } lon })
                _photos[i] = p with { Nearest = _index.ReverseLookup(lat, lon, 1, populated).FirstOrDefault() };
        }
        string? country = (CountryFilter.SelectedItem as FilterOption)?.Value;
        PopulateLocationFilters();
        CountryFilter.SelectedItem = CountryFilter.Items.Cast<FilterOption>().FirstOrDefault(o => o.Value == country) ?? CountryFilter.Items[0];
        ApplyPhotoFilter();
    }

    private async void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings, _index) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        bool changed = !dlg.Result.ResolvedSources.SequenceEqual(_settings.ResolvedSources, StringComparer.OrdinalIgnoreCase)
                       || dlg.Result.CacheFile != _settings.CacheFile;
        _settings = dlg.Result;
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Settings could not be saved:\n{ex.Message}", "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        // Even when only the cache folder changed, LoadOrBuild reuses a valid cache there or builds one.
        if (changed || dlg.ForceRebuild) await LoadIndexAsync(dlg.ForceRebuild);
    }

    /// <summary>First start without data: offers to download the starter set, then loads it. True if it did.</summary>
    private async Task<bool> OfferStarterDownloadAsync()
    {
        StatusText.Text = "No GeoNames data yet.";
        var answer = MessageBox.Show(this,
            "GeoLookup needs place data from GeoNames (geonames.org, free under CC BY 4.0).\n\n" +
            "Download the starter set now? It is every town of 1000+ inhabitants worldwide, with region and country names (about 12 MB).\n\n" +
            "You can add country files with every village later, or use files you already have, under Settings.",
            "GeoLookup – GeoNames data", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return false;
        return await DownloadAndAddAsync();
    }

    /// <summary>Shows the download dialog; adds the folder to the sources and reloads the index on success.</summary>
    private async Task<bool> DownloadAndAddAsync()
    {
        var dlg = new DownloadWindow { Owner = this };
        if (dlg.ShowDialog() != true) return false;
        var folder = Path.GetFullPath(dlg.Folder);
        if (!_settings.ResolvedSources.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            _settings = new AppSettings { Sources = [.. _settings.ResolvedSources, folder], CacheDirectory = _settings.CacheDirectory };
            try { _settings.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        await LoadIndexAsync(forceRebuild: false);
        return true;
    }

    private async void DownloadGeoNames_Click(object sender, RoutedEventArgs e) => await DownloadAndAddAsync();

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private async void RebuildIndex_Click(object sender, RoutedEventArgs e) => await LoadIndexAsync(forceRebuild: true);

    private void OpenAppData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.AppDataDirectory);
        Process.Start(new ProcessStartInfo(AppSettings.AppDataDirectory) { UseShellExecute = true });
    }

    // ---------- Map ----------

    private async Task InitMapAsync()
    {
        try
        {
            string userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GeoLookup", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await Map.EnsureCoreWebView2Async(env);
            // Serve map.html from a virtual https origin so tile servers get a proper Referer.
            Map.CoreWebView2.SetVirtualHostNameToFolderMapping("geolookup.local",
                Path.Combine(AppContext.BaseDirectory, "Map"), CoreWebView2HostResourceAccessKind.Allow);
            Map.CoreWebView2.WebMessageReceived += Map_WebMessageReceived;
            Map.CoreWebView2.NavigationCompleted += (_, _) => _mapReady = true;
            Map.CoreWebView2.Navigate("https://geolookup.local/map.html");
        }
        catch (Exception ex)
        {
            QueryText.Text = $"Map unavailable: {ex.Message}";
        }
    }

    private async Task MapCallAsync(string function, params object[] args)
    {
        if (!_mapReady) return;
        string js = $"window.{function} && window.{function}({string.Join(",", args.Select(a => JsonSerializer.Serialize(a)))});";
        try { await Map.CoreWebView2.ExecuteScriptAsync(js); } catch { /* map not available */ }
    }

    private static object ToJs(GeoPlace p, string? distance = null) => new
    {
        id = p.Id, name = p.Name, lat = p.Latitude, lon = p.Longitude,
        kind = p.FeatureDescription, region = p.CountryCode == "DK" ? p.Region : string.Join(", ", new[] { p.Region, p.Country }.Where(s => s.Length > 0)), distance,
    };

    private void Map_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var root = doc.RootElement;
        switch (root.GetProperty("type").GetString())
        {
            case "click":
                double lat = root.GetProperty("lat").GetDouble();
                double lon = root.GetProperty("lon").GetDouble();
                Tabs.SelectedItem = ReverseTab;
                CoordBox.Text = string.Create(CultureInfo.InvariantCulture, $"{lat:0.00000}, {lon:0.00000}");
                RunReverseLookup(lat, lon);
                break;
            case "photo":
                int pi = root.GetProperty("index").GetInt32();
                if (pi >= 0 && pi < _mapPhotos.Length)
                {
                    Tabs.SelectedItem = PhotosTab;
                    var photo = _mapPhotos[pi];
                    // Make sure the row is visible even when "hide photos without GPS" filters the view.
                    PhotoResults.SelectedItem = photo;
                    PhotoResults.ScrollIntoView(photo);
                }
                break;
            case "select":
                if (Tabs.SelectedItem == PhotosTab) break;
                int id = root.GetProperty("id").GetInt32();
                var list = Tabs.SelectedItem == ReverseTab ? ReverseResults : NameResults;
                list.SelectedItem = list.Items.Cast<object>().FirstOrDefault(o => PlaceOf(o)?.Id == id);
                list.ScrollIntoView(list.SelectedItem);
                break;
        }
    }

    // ---------- Name → coordinates ----------

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e) { _searchDelay.Stop(); _searchDelay.Start(); }

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { _searchDelay.Stop(); RunNameSearch(); }
        else if (e.Key == Key.Down && NameResults.Items.Count > 0)
        {
            NameResults.SelectedIndex = 0;
            (NameResults.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem)?.Focus();
        }
    }

    private void NamePopulatedOnly_Click(object sender, RoutedEventArgs e) => RunNameSearch();

    private async void RunNameSearch()
    {
        if (_index is null) return;
        _searchCts?.Cancel();
        string q = NameBox.Text;
        if (string.IsNullOrWhiteSpace(q))
        {
            NameResults.ItemsSource = null;
            _ = MapCallAsync("showPlaces", (object)Array.Empty<object>());
            return;
        }

        // Search off the UI thread; a newer keystroke cancels an older search.
        var cts = _searchCts = new CancellationTokenSource();
        bool populatedOnly = NamePopulatedOnly.IsChecked == true;
        var index = _index;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        List<NameResult> hits;
        try { hits = await Task.Run(() => index.Search(q, 200, populatedOnly, cts.Token), cts.Token); }
        catch (OperationCanceledException) { return; }
        if (cts.IsCancellationRequested) return;
        sw.Stop();
        NameResults.ItemsSource = hits;
        QueryText.Text = $"Name search: {hits.Count} match(es) in {sw.Elapsed.TotalMilliseconds:0.0} ms";
        _ = MapCallAsync("showPlaces", (object)hits.Take(100).Select(h => ToJs(h.Place)).ToArray());
    }

    private void NameResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NameResults.SelectedItem is NameResult r) _ = MapCallAsync("focusPlace", r.Place.Id);
    }

    // ---------- Coordinates → name ----------

    private void CoordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Find_Click(sender, e);
    }

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        if (TryParseCoordinates(CoordBox.Text, out double lat, out double lon))
            RunReverseLookup(lat, lon);
        else
            QueryText.Text = "Enter coordinates as \"latitude, longitude\" in decimal degrees, e.g. 55.6761, 12.5683";
    }

    private void ReverseOption_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && _index is not null && TryParseCoordinates(CoordBox.Text, out double lat, out double lon))
            RunReverseLookup(lat, lon);
    }

    private void RunReverseLookup(double lat, double lon)
    {
        if (_index is null) return;
        int k = int.Parse(((ComboBoxItem)CountBox.SelectedItem).Content.ToString()!);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var results = _index.ReverseLookup(lat, lon, k, ReversePopulatedOnly.IsChecked == true);
        sw.Stop();

        ReverseResults.ItemsSource = results;
        QueryText.Text = $"k-d tree: {k} nearest in {sw.Elapsed.TotalMicroseconds:0} µs, " +
                         $"visited {_index.LastVisited:#,0} of {_index.TreeCount:#,0} points";
        _ = MapCallAsync("showReverse", lat, lon, results.Select(r => ToJs(r.Place, r.DistanceText)).ToArray());
    }

    private void ReverseResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReverseResults.SelectedItem is ReverseResult r) _ = MapCallAsync("focusPlace", r.Place.Id);
    }

    /// <summary>Accepts "55.67, 12.56", "55.67 12.56", "55,67; 12,56", and N/S/E/W suffixes.</summary>
    internal static bool TryParseCoordinates(string text, out double lat, out double lon)
    {
        lat = lon = 0;
        var m = Regex.Match(text.Trim(),
            @"^(-?\d+(?:[.,]\d+)?)\s*°?\s*([NSns])?\s*[,;\s]\s*(-?\d+(?:[.,]\d+)?)\s*°?\s*([EWOewo])?$");
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) ||
            !double.TryParse(m.Groups[3].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out lon))
            return false;
        if (m.Groups[2].Value is "S" or "s") lat = -lat;
        if (m.Groups[4].Value is "W" or "w") lon = -lon;
        return lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
    }

    // ---------- Photos → nearest place ----------


    private void BrowsePhotos_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose a folder with photos",
            InitialDirectory = Directory.Exists(PhotoFolderBox.Text) ? PhotoFolderBox.Text : "",
        };
        if (dlg.ShowDialog(this) == true)
        {
            PhotoFolderBox.Text = dlg.FolderName;
            Scan_Click(sender, e);
        }
    }

    private void PhotoFolderBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Scan_Click(sender, e);
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => _ = ScanAsync(PhotoFolderBox.Text.Trim().Trim('"'), keepState: false);

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_scanCts is null) _ = ScanAsync(PhotoFolderBox.Text.Trim().Trim('"'), keepState: true);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && Tabs.SelectedItem == PhotosTab) { Refresh_Click(sender, e); e.Handled = true; }
        else if (e.Key == Key.F1) { About_Click(sender, e); e.Handled = true; }
    }

    /// <summary>Scans a folder. With <paramref name="keepState"/> (Refresh) the filters, sorting and selection are kept.</summary>
    private async Task ScanAsync(string folder, bool keepState)
    {
        if (_scanCts is not null) { _scanCts.Cancel(); return; } // Scan button doubles as Cancel
        if (_index is null) return;
        if (!Directory.Exists(folder)) { PhotoStatus.Text = "Folder not found."; return; }

        string? keepCountry = (CountryFilter.SelectedItem as FilterOption)?.Value;
        string? keepRegion = (RegionFilter.SelectedItem as FilterOption)?.Value;
        var keepSelection = PhotoResults.SelectedItems.Cast<PhotoResult>().Select(p => p.FilePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _photos.Clear();
        if (!keepState) ResetLocationFilters();
        ExportCsvButton.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        while (_incomingPhotos.TryDequeue(out _)) { }
        _ = MapCallAsync("clearPhotos");
        PhotoPreview.Source = null;
        PhotoDetails.Text = "";

        var cts = _scanCts = new CancellationTokenSource();
        ScanButton.Content = "Cancel";
        PhotoProgress.Visibility = Visibility.Visible;
        PhotoProgress.IsIndeterminate = true;
        _photoDrain.Start();
        var sw = Stopwatch.StartNew();
        ScanProgress last = new(0, 0, 0, 0);
        var progress = new Progress<ScanProgress>(p =>
        {
            last = p;
            PhotoStatus.Text = $"Reading {p.Done:#,0} of {p.Found:#,0} photos · {p.WithLocation:#,0} with GPS" +
                               (p.SkippedCloud > 0 ? $" · {p.SkippedCloud:#,0} cloud-only skipped" : "");
            if (p.Found > 0) { PhotoProgress.IsIndeterminate = false; PhotoProgress.Maximum = p.Found; PhotoProgress.Value = p.Done; }
        });

        string outcome;
        try
        {
            await PhotoScanner.ScanAsync(folder, PhotoSubfolders.IsChecked == true, PhotoSkipCloud.IsChecked == true,
                PhotoPopulatedOnly.IsChecked == true, _index, _incomingPhotos.Enqueue, progress, cts.Token);
            outcome = "";
        }
        catch (OperationCanceledException) { outcome = "Cancelled · "; }
        catch (Exception ex) { outcome = $"Stopped: {ex.Message} · "; }

        _photoDrain.Stop();
        DrainPhotos();
        // Sort by date taken (photos without a date last).
        var sorted = _photos.OrderBy(p => p.Taken ?? DateTime.MaxValue).ThenBy(p => p.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
        _photos.Clear();
        foreach (var p in sorted) _photos.Add(p);

        _scanCts = null;
        ScanButton.Content = "Scan";
        PhotoProgress.Visibility = Visibility.Collapsed;
        PhotoStatus.Text = $"{outcome}{_photos.Count:#,0} photos, {_photos.Count(p => p.HasLocation):#,0} with GPS, " +
                           $"in {sw.Elapsed.TotalSeconds:0.0} s" +
                           (last.SkippedCloud > 0 ? $" · {last.SkippedCloud:#,0} cloud-only files skipped" : "");
        PopulateLocationFilters();
        if (keepState)
        {
            // Restore country → region (the region list depends on the country), then the selection.
            CountryFilter.SelectedItem = CountryFilter.Items.Cast<FilterOption>().FirstOrDefault(o => o.Value == keepCountry)
                                         ?? CountryFilter.Items[0];
            RegionFilter.SelectedItem = RegionFilter.Items.Cast<FilterOption>().FirstOrDefault(o => o.Value == keepRegion)
                                        ?? RegionFilter.Items[0];
        }
        ApplyPhotoFilter(fitMap: !keepState);
        if (keepState && keepSelection.Count > 0)
        {
            foreach (var p in _photos.Where(p => keepSelection.Contains(p.FilePath))) PhotoResults.SelectedItems.Add(p);
            if (PhotoResults.SelectedItem is not null) PhotoResults.ScrollIntoView(PhotoResults.SelectedItem);
        }
        ExportCsvButton.IsEnabled = _photos.Count > 0;
        RefreshButton.IsEnabled = true;
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        // Export what the list shows: current filter and order.
        var rows = CollectionViewSource.GetDefaultView(_photos).Cast<PhotoResult>().ToList();
        if (rows.Count == 0) return;

        string sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        string folderName = Path.GetFileName(PhotoFolderBox.Text.TrimEnd('\\', '/'));
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export photo list",
            FileName = $"photos-{(string.IsNullOrEmpty(folderName) ? "export" : folderName)}-{DateTime.Now:yyyyMMdd}.csv",
            DefaultExt = ".csv",
            Filter = $"CSV for Excel (\"{sep}\" separated, local number format)|*.csv|CSV, standard (comma separated, 55.123456)|*.csv",
            FilterIndex = 1,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            PhotoCsvExporter.Write(dlg.FileName, rows, forExcel: dlg.FilterIndex == 1);
            PhotoStatus.Text = $"Exported {rows.Count:#,0} photos to {dlg.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not write the file:\n{ex.Message}", "Export CSV", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DrainPhotos()
    {
        int n = 0;
        while (n < 5000 && _incomingPhotos.TryDequeue(out var p)) { _photos.Add(p); n++; }
    }

    private void ShowPhotosOnMap(bool fit)
    {
        // Only the photos that pass the filters; the map refers back to them by index into _mapPhotos.
        _mapPhotos = CollectionViewSource.GetDefaultView(_photos).Cast<PhotoResult>().Where(p => p.HasLocation).ToArray();
        var points = _mapPhotos
            .Select((p, i) => (object)new { index = i, name = p.FileName, lat = p.Latitude, lon = p.Longitude })
            .ToArray();
        _ = MapCallAsync("showPhotos", points, fit);
    }

    // ---------- Photo filters ----------

    private void PhotoFilter_Changed(object sender, RoutedEventArgs e) => ApplyPhotoFilter();

    private void ApplyPhotoFilter(bool fitMap = false)
    {
        if (_suppressFilter) return;

        DateTime? from = DateFilterOn.IsChecked == true ? DateFrom.SelectedDate?.Date : null;
        DateTime? toExcl = DateFilterOn.IsChecked == true ? DateTo.SelectedDate?.Date.AddDays(1) : null;
        bool gpsOnly = PhotoOnlyWithGps.IsChecked == true;
        string? country = (CountryFilter.SelectedItem as FilterOption)?.Value;
        string? region = (RegionFilter.SelectedItem as FilterOption)?.Value;
        string[] place = NameNormalizer.Variants(PlaceFilter.Text).Where(v => v.Length > 0).ToArray();
        bool dateOn = DateFilterOn.IsChecked == true && (from is not null || toExcl is not null);

        bool Matches(PhotoResult p)
        {
            if (gpsOnly && !p.HasLocation) return false;
            if (dateOn)
            {
                if (p.Taken is not { } t) return false;
                if (from is { } f && t < f) return false;
                if (toExcl is { } te && t >= te) return false;
            }
            if (country is not null && p.Nearest?.Place.Country != country) return false;
            if (region is not null && p.Nearest?.Place.Region != region) return false;
            if (place.Length > 0)
            {
                if (p.Nearest is null) return false;
                var names = NameNormalizer.Variants(p.Nearest.Place.Name);
                if (!names.Any(n => place.Any(q => n.Contains(q, StringComparison.Ordinal)))) return false;
            }
            return true;
        }

        bool any = gpsOnly || dateOn || country is not null || region is not null || place.Length > 0;
        var view = CollectionViewSource.GetDefaultView(_photos);
        view.Filter = any ? o => Matches((PhotoResult)o) : null;

        int shown = view.Cast<object>().Count();
        PhotoFilterSummary.Text = _photos.Count == 0 ? "" : $"Showing {shown:#,0} of {_photos.Count:#,0}";
        if (_scanCts is null) ShowPhotosOnMap(fitMap);
    }

    private void CountryFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        // Regions only make sense within one country.
        bool old = _suppressFilter;
        _suppressFilter = true;
        string? country = (CountryFilter.SelectedItem as FilterOption)?.Value;
        RegionFilter.ItemsSource = country is null
            ? new[] { new FilterOption(null, "(choose a country)") }
            : Options(_photos.Where(p => p.Nearest?.Place.Country == country).Select(p => p.Nearest!.Place.Region), "All regions");
        RegionFilter.SelectedIndex = 0;
        RegionFilter.IsEnabled = country is not null;
        _suppressFilter = old;
        ApplyPhotoFilter();
    }

    private static List<FilterOption> Options(IEnumerable<string> values, string allLabel)
    {
        var list = new List<FilterOption> { new(null, allLabel) };
        list.AddRange(values
            .Where(v => !string.IsNullOrEmpty(v))
            .GroupBy(v => v)
            .OrderBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g => new FilterOption(g.Key, $"{g.Key} ({g.Count():#,0})")));
        return list;
    }

    private void PopulateLocationFilters()
    {
        _suppressFilter = true;
        CountryFilter.ItemsSource = Options(_photos.Where(p => p.Nearest is not null).Select(p => p.Nearest!.Place.Country), "All countries");
        CountryFilter.SelectedIndex = 0;
        _suppressFilter = false;
    }

    private void ResetLocationFilters()
    {
        bool old = _suppressFilter;
        _suppressFilter = true;
        CountryFilter.ItemsSource = new[] { new FilterOption(null, "All countries") };
        CountryFilter.SelectedIndex = 0;
        PlaceFilter.Text = "";
        _suppressFilter = old;
    }

    private void ClearPhotoFilters_Click(object sender, RoutedEventArgs e)
    {
        _suppressFilter = true;
        DateFilterOn.IsChecked = true;
        DateFrom.SelectedDate = DateTime.Today.AddYears(-1);
        DateTo.SelectedDate = DateTime.Today;
        PhotoOnlyWithGps.IsChecked = false;
        CountryFilter.SelectedIndex = 0;
        PlaceFilter.Text = "";
        _suppressFilter = false;
        ApplyPhotoFilter(fitMap: true);
    }

    private void PhotoResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // With several selected, preview the one just clicked.
        var p = e.AddedItems.Count > 0 ? e.AddedItems[^1] as PhotoResult : PhotoResults.SelectedItem as PhotoResult;
        if (p is null) { if (PhotoResults.SelectedItems.Count == 0) { PhotoPreview.Source = null; PhotoDetails.Text = ""; } return; }
        ShowPhotoDetails(p);
    }

    private async void ShowPhotoDetails(PhotoResult p)
    {

        var n = p.Nearest;
        int selected = PhotoResults.SelectedItems.Count;
        PhotoDetails.Text = (selected > 1 ? $"{selected} photos selected\n\n" : "") + $"{p.FileName}\n{p.Folder}\n\nTaken: {(p.Taken is null ? "unknown" : p.TakenText)}\n" +
            (p.HasLocation
                ? $"GPS: {p.Coordinates}\n" + (n is null ? "" :
                  $"Nearest: {n.Place.Name} ({n.Place.FeatureDescription})\n{n.DistanceText} {n.Direction} of the photo\n" +
                  string.Join(", ", new[] { n.Place.Region, n.Place.Country }.Where(s => s.Length > 0)))
                : "No GPS position in the EXIF data.");

        if (p.HasLocation)
            _ = MapCallAsync("showPhoto",
                new { name = p.FileName, taken = p.TakenText, lat = p.Latitude, lon = p.Longitude },
                n is null ? null! : ToJs(n.Place, n.DistanceText));

        // Thumbnail, decoded off the UI thread. HEIC needs the Windows "HEIF Image Extensions".
        int version = ++_previewVersion;
        PhotoPreview.Source = null;
        var image = await Task.Run(() => ImageLoader.Load(p.FilePath, 460));
        if (version == _previewVersion) PhotoPreview.Source = image;
    }

    // ---------- Photo actions (right-click menu, keys) ----------

    /// <summary>The selected photos, in the order the list shows them.</summary>
    private List<PhotoResult> SelectedPhotos()
    {
        var selected = new HashSet<object>(PhotoResults.SelectedItems.Cast<object>(), ReferenceEqualityComparer.Instance);
        return CollectionViewSource.GetDefaultView(_photos).Cast<PhotoResult>().Where(selected.Contains).ToList();
    }


    private void PhotoResults_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var sel = SelectedPhotos();
        if (sel.Count == 0) { e.Handled = true; return; }
        // "_" marks a keyboard accelerator in WPF menu headers, so double it to show it literally.
        string what = sel.Count == 1 ? $"“{sel[0].FileName.Replace("_", "__")}”" : $"{sel.Count:#,0} photos";
        var single = sel.Count == 1 ? sel[0] : null;

        MenuItem Item(string header, Action action, string? gesture = null, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
            mi.Click += (_, _) => action();
            return mi;
        }

        PhotoMenu.Items.Clear();
        var view = new MenuItem { Header = sel.Count == 1 ? "View full screen on" : $"View {sel.Count:#,0} photos full screen on" };
        var last = ViewerMonitor();
        foreach (var m in Monitors.GetAll())
        {
            var mi = Item(m.Label.Replace("_", "__"), () => OpenViewer(m), m.DeviceName == last?.DeviceName ? "Enter" : null);
            view.Items.Add(mi);
        }
        PhotoMenu.Items.Add(view);
        PhotoMenu.Items.Add(Item(sel.Count == 1 ? "Open in default program" : $"Open {sel.Count:#,0} photos in default program", OpenInDefaultProgram));
        PhotoMenu.Items.Add(Item("Show in folder", () => ShowInFolder(sel[0]), enabled: single is not null));
        PhotoMenu.Items.Add(new Separator());
        PhotoMenu.Items.Add(Item($"Copy {what} to clipboard", CopyFilesToClipboard, "Ctrl+C"));
        PhotoMenu.Items.Add(Item($"Copy {what} to folder…", () => _ = TransferAsync(move: false)));
        PhotoMenu.Items.Add(Item($"Move {what} to folder…", () => _ = TransferAsync(move: true)));
        PhotoMenu.Items.Add(Item($"Delete {what}…", () => _ = DeleteAsync(), "Del"));
        PhotoMenu.Items.Add(new Separator());
        PhotoMenu.Items.Add(Item("Copy coordinates", () => Clipboard.SetText(single!.Coordinates), enabled: single?.HasLocation == true));
        PhotoMenu.Items.Add(Item("Find places near this photo", () => NearPhoto(single!), enabled: single?.HasLocation == true));
        PhotoMenu.Items.Add(new Separator());
        PhotoMenu.Items.Add(Item("Refresh (re-read folder)", () => Refresh_Click(this, new RoutedEventArgs()), "F5",
            enabled: _scanCts is null));
    }

    private void PhotoResults_KeyDown(object sender, KeyEventArgs e)
    {
        if (PhotoResults.SelectedItems.Count == 0) return;
        if (e.Key == Key.Enter && ViewerMonitor() is { } m) OpenViewer(m);
        else if (e.Key == Key.Delete) _ = DeleteAsync();
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) CopyFilesToClipboard();
        else return;
        e.Handled = true;
    }

    private void PhotoResults_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(PhotoResults, d) is ListViewItem)
            OpenInDefaultProgram();
    }

    /// <summary>The screen used last for the viewer, else the one this window is on.</summary>
    private MonitorInfo? ViewerMonitor() =>
        Monitors.GetAll().FirstOrDefault(m => m.DeviceName == _state.ViewerMonitor) ?? Monitors.ForWindow(this);

    private void OpenViewer(MonitorInfo monitor)
    {
        var sel = SelectedPhotos();
        if (sel.Count == 0) return;
        _state.ViewerMonitor = monitor.DeviceName;

        // Several selected: browse just those. One selected: browse the whole (filtered, sorted) list from there.
        bool browseSelection = sel.Count > 1;
        var items = browseSelection ? sel : CollectionViewSource.GetDefaultView(_photos).Cast<PhotoResult>().ToList();
        int start = browseSelection ? 0 : Math.Max(0, items.IndexOf(sel[0]));
        var viewer = new PhotoViewer(items, start, monitor, p =>
        {
            if (!browseSelection) { PhotoResults.SelectedItem = p; PhotoResults.ScrollIntoView(p); }
            else ShowPhotoDetails(p);
        });
        viewer.Closed += (_, _) => { Activate(); PhotoResults.Focus(); };
        viewer.Show();
    }

    private void OpenInDefaultProgram()
    {
        var sel = SelectedPhotos();
        if (sel.Count > 10 && MessageBox.Show(this, $"Open {sel.Count:#,0} photos in the default program?", "Open photos",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var p in sel)
        {
            try { Process.Start(new ProcessStartInfo(p.FilePath) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { PhotoStatus.Text = $"Can't open {p.FileName}: {ex.Message}"; }
        }
    }

    private static void ShowInFolder(PhotoResult p) => Process.Start("explorer.exe", $"/select,\"{p.FilePath}\"");

    private void NearPhoto(PhotoResult p)
    {
        if (p is not { Latitude: { } lat, Longitude: { } lon }) return;
        Tabs.SelectedItem = ReverseTab;
        CoordBox.Text = p.Coordinates;
        RunReverseLookup(lat, lon);
    }

    private void CopyFilesToClipboard()
    {
        var sel = SelectedPhotos();
        var files = new System.Collections.Specialized.StringCollection();
        files.AddRange(sel.Select(p => p.FilePath).ToArray());
        Clipboard.SetFileDropList(files);
        PhotoStatus.Text = $"{sel.Count:#,0} photo(s) copied to the clipboard – paste them in File Explorer.";
    }

    private async Task TransferAsync(bool move)
    {
        var sel = SelectedPhotos();
        if (sel.Count == 0) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"{(move ? "Move" : "Copy")} {sel.Count:#,0} photo(s) to…",
            InitialDirectory = Directory.Exists(_state.LastTargetFolder) ? _state.LastTargetFolder : "",
        };
        if (dlg.ShowDialog(this) != true) return;
        string target = dlg.FolderName;
        _state.LastTargetFolder = target;

        string verb = move ? "Moving" : "Copying";
        var progress = new Progress<int>(i => PhotoStatus.Text = $"{verb} {i:#,0} of {sel.Count:#,0}…");
        var files = sel.Select(p => p.FilePath).ToList();
        FileOpResult result;
        IsEnabled = false;
        try { result = await Task.Run(() => PhotoFileOps.Transfer(files, target, move, progress, CancellationToken.None)); }
        finally { IsEnabled = true; }

        if (move && result.Done.Count > 0)
        {
            // The moved photos stay in the list with their new paths (Refresh drops them if they left the folder).
            var index = _photos.Select((p, i) => (p.FilePath, i)).ToDictionary(x => x.FilePath, x => x.i, StringComparer.OrdinalIgnoreCase);
            foreach (var (from, to) in result.Done)
                if (index.TryGetValue(from, out int i)) _photos[i] = _photos[i] with { FilePath = to };
            ApplyPhotoFilter();
        }
        PhotoStatus.Text = $"{(move ? "Moved" : "Copied")} {result.Done.Count:#,0} photo(s) to {target}" +
                           (result.Failed.Count > 0 ? $" · {result.Failed.Count:#,0} failed" : "");
        ReportFailures(move ? "Move" : "Copy", result);
    }

    private async Task DeleteAsync()
    {
        var sel = SelectedPhotos();
        if (sel.Count == 0) return;
        string list = string.Join("\n", sel.Take(12).Select(p => "  " + p.FileName)) + (sel.Count > 12 ? $"\n  … and {sel.Count - 12:#,0} more" : "");
        if (MessageBox.Show(this,
                $"Move {sel.Count:#,0} photo(s) to the Recycle Bin?\n\n{list}\n\nYou can restore them from the Recycle Bin.",
                "Delete photos", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        int firstIndex = PhotoResults.SelectedIndex;
        var files = sel.Select(p => p.FilePath).ToList();
        PhotoStatus.Text = $"Deleting {files.Count:#,0} photo(s)…";
        PhotoPreview.Source = null; // release nothing is held, but clear what is shown
        FileOpResult result;
        IsEnabled = false;
        try { result = await Task.Run(() => PhotoFileOps.DeleteToRecycleBin(files)); }
        finally { IsEnabled = true; }

        var gone = result.Done.Select(d => d.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = _photos.Count - 1; i >= 0; i--)
            if (gone.Contains(_photos[i].FilePath)) _photos.RemoveAt(i);
        ApplyPhotoFilter();
        if (PhotoResults.Items.Count > 0)
        {
            PhotoResults.SelectedIndex = Math.Clamp(firstIndex, 0, PhotoResults.Items.Count - 1);
            (PhotoResults.ItemContainerGenerator.ContainerFromIndex(PhotoResults.SelectedIndex) as ListViewItem)?.Focus();
        }
        PhotoStatus.Text = $"{gone.Count:#,0} photo(s) moved to the Recycle Bin" +
                           (result.Failed.Count > 0 ? $" · {result.Failed.Count:#,0} not deleted" : "");
        ReportFailures("Delete", result);
    }

    private void ReportFailures(string action, FileOpResult result)
    {
        if (result.Failed.Count == 0) return;
        string text = string.Join("\n", result.Failed.Take(10).Select(f => $"{Path.GetFileName(f.File)}: {f.Error}"))
                      + (result.Failed.Count > 10 ? $"\n… and {result.Failed.Count - 10:#,0} more" : "");
        MessageBox.Show(this, text, $"{action}: {result.Failed.Count:#,0} file(s) failed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------- Shared row actions ----------

    private static GeoPlace? PlaceOf(object? item) => item switch
    {
        NameResult n => n.Place,
        ReverseResult r => r.Place,
        _ => null,
    };

    private GeoPlace? SelectedPlace() =>
        PlaceOf(Tabs.SelectedItem == ReverseTab ? ReverseResults.SelectedItem : NameResults.SelectedItem);

    private void CopyCoordinates_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlace() is { } p) Clipboard.SetText(p.Coordinates);
    }

    private void CopyName_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlace() is { } p) Clipboard.SetText(p.Name);
    }

    private void NearThis_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlace() is not { } p) return;
        Tabs.SelectedItem = ReverseTab;
        CoordBox.Text = p.Coordinates;
        RunReverseLookup(p.Latitude, p.Longitude);
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedPlace() is { } p)
        {
            Clipboard.SetText(p.Coordinates);
            QueryText.Text = $"Copied {p.Name}: {p.Coordinates}";
        }
    }
}
