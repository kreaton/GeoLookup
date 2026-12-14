using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Navigation;
using GeoLookup.Geo;

namespace GeoLookup;

/// <summary>Downloads GeoNames files into a folder; on success <see cref="Folder"/> holds where they went.</summary>
public partial class DownloadWindow : Window
{
    private CancellationTokenSource? _cts;

    public string Folder => FolderBox.Text.Trim().Trim('"');

    public DownloadWindow(string? files = null)
    {
        InitializeComponent();
        FilesBox.Text = files ?? string.Join(" ", GeoNamesDownload.StarterFiles);
        FolderBox.Text = AppSettings.DownloadDirectory;
    }

    private string[] Files => FilesBox.Text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private void AddFile_Click(object sender, RoutedEventArgs e)
    {
        string file = (string)((Hyperlink)sender).Tag;
        if (!Files.Contains(file, StringComparer.OrdinalIgnoreCase)) FilesBox.Text = (FilesBox.Text.Trim() + " " + file).Trim();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for GeoNames files" };
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        var files = Files;
        if (files.Length == 0 || Folder.Length == 0) return;
        _cts = new CancellationTokenSource();
        DownloadButton.IsEnabled = FilesBox.IsEnabled = FolderBox.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        var progress = new Progress<(string File, long Done, long? Total)>(p =>
        {
            Progress.IsIndeterminate = p.Total is null;
            if (p.Total is > 0) Progress.Value = 100.0 * p.Done / p.Total.Value;
            StatusText.Text = $"{p.File}: {p.Done / 1048576.0:0.0}" + (p.Total is > 0 ? $" of {p.Total.Value / 1048576.0:0.0} MB" : " MB");
        });
        try
        {
            await GeoNamesDownload.DownloadAsync(files, Folder, progress, _cts.Token);
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusText.Text = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
                ? "A file wasn't found on GeoNames. Check the name (e.g. DK.zip, cities1000.zip)."
                : $"Download failed: {ex.Message}";
        }
        finally
        {
            _cts = null;
            if (IsLoaded) { DownloadButton.IsEnabled = FilesBox.IsEnabled = FolderBox.IsEnabled = true; Progress.Visibility = Visibility.Hidden; }
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e) =>
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
}
