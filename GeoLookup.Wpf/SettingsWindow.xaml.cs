using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Navigation;
using GeoLookup.Geo;

namespace GeoLookup;

/// <summary>Choose GeoNames sources (folders, zips, txt files) and the index cache folder.</summary>
public partial class SettingsWindow : Window
{
    private readonly ObservableCollection<string> _sources;

    /// <summary>The edited settings (valid when the dialog returns true).</summary>
    public AppSettings Result { get; private set; }
    /// <summary>True when the user asked to rebuild the index even if nothing changed.</summary>
    public bool ForceRebuild { get; private set; }

    private sealed record PartRow(SourcePart Part)
    {
        public string KindText => Part.Kind == SourceKind.Ignored && Part.Note.Length > 0 ? $"Not used ({Part.Note})" : Part.KindText;
        public string Name => Part.Name;
        public string Folder => Path.GetDirectoryName(Part.FilePath) ?? "";
        public string SizeText => Part.Size switch
        {
            >= 1 << 30 => $"{Part.Size / (double)(1 << 30):0.0} GB",
            >= 1 << 20 => $"{Part.Size / (double)(1 << 20):0.0} MB",
            _ => $"{Part.Size / 1024.0:0} KB",
        } + (Part.ZipEntry is not null ? " (unzipped)" : "");
    }

    public SettingsWindow(AppSettings current, GeoIndex? index)
    {
        InitializeComponent();
        Result = current.Clone();
        _sources = new ObservableCollection<string>(Result.ResolvedSources);
        _sources.CollectionChanged += (_, _) => Analyse();
        SourceList.ItemsSource = _sources;
        CacheBox.Text = current.CacheDirectory;

        var cache = new FileInfo(current.CacheFile);
        IndexInfo.Text = (index is null ? "No index loaded." :
                $"Current index: {index.Places.Count:#,0} places from {string.Join(" + ", index.Sources.Select(s => $"{s.File} ({s.Count:#,0})"))}.") +
            (cache.Exists ? $"\nCache: {cache.FullName} ({cache.Length / (double)(1 << 20):0} MB, saved {cache.LastWriteTime:yyyy-MM-dd HH:mm})." : "\nNo cache file yet.");
        Analyse();
    }

    /// <summary>Shows what the current source list resolves to.</summary>
    private void Analyse()
    {
        var set = GeoSources.Resolve(_sources);
        PartsList.ItemsSource = set.Parts.Select(p => new PartRow(p)).ToList();
        int places = set.Places.Count();
        ProblemsText.Text = string.Join("\n", set.Problems.Select(p => "⚠ " + p));
        ProblemsText.Visibility = set.Problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Title = $"Settings – GeoNames sources and index ({places} place table{(places == 1 ? "" : "s")})";
    }

    private void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths.Select(Path.GetFullPath))
            if (!_sources.Contains(p, StringComparer.OrdinalIgnoreCase)) _sources.Add(p);
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add GeoNames files",
            Filter = "GeoNames files (*.zip;*.txt)|*.zip;*.txt|All files|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) == true) Add(dlg.FileNames);
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Add a folder with GeoNames files", Multiselect = true };
        if (dlg.ShowDialog(this) == true) Add(dlg.FolderNames);
    }

    private void Download_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new DownloadWindow { Owner = this };
        if (dlg.ShowDialog() != true) return;
        Add([dlg.Folder]);
        Analyse(); // the folder may already have been listed, with fewer files in it
    }

    private void SourceList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped) Add(dropped);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in SourceList.SelectedItems.Cast<string>().ToList()) _sources.Remove(s);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        int i = SourceList.SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= _sources.Count) return;
        _sources.Move(i, j);
        SourceList.SelectedIndex = j;
    }

    private void Defaults_Click(object sender, RoutedEventArgs e)
    {
        var defaults = File.Exists(AppSettings.DefaultsFile)
            ? System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppSettings.DefaultsFile), AppSettings.JsonOptions) ?? new()
            : new AppSettings();
        _sources.Clear();
        Add(defaults.ResolvedSources);
    }

    private void BrowseCache_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for the index cache" };
        if (dlg.ShowDialog(this) == true) CacheBox.Text = dlg.FolderName;
    }

    private void OpenCache_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(Collect().CacheFile)!;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e) =>
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });

    private AppSettings Collect() => new() { Sources = [.. _sources], CacheDirectory = CacheBox.Text.Trim() };

    private bool Validate()
    {
        var set = GeoSources.Resolve(_sources);
        if (set.Places.Any()) return true;
        MessageBox.Show(this, "The sources contain no GeoNames place table, so there would be nothing to look up.\n\n" +
                              "Add e.g. a country zip (DK.zip) or cities1000.zip.", "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!Validate()) return;
        Result = Collect();
        DialogResult = true;
    }

    private void Rebuild_Click(object sender, RoutedEventArgs e)
    {
        if (!Validate()) return;
        Result = Collect();
        ForceRebuild = true;
        DialogResult = true;
    }
}
