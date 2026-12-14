using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Velopack;
using Velopack.Sources;

namespace GeoLookup;

public partial class AboutWindow : Window
{
    private const string BuyMeACoffeeUrl = "https://www.buymeacoffee.com/phejndorf";

    public AboutWindow()
    {
        InitializeComponent();
        AppIcon.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.OrderByDescending(f => f.PixelWidth).First();
        VersionText.Text = $"Version {typeof(AboutWindow).Assembly.GetName().Version?.ToString(3)}";
    }

    private static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e) => Open(e.Uri.AbsoluteUri);

    private void Coffee_Click(object sender, RoutedEventArgs e) => Open(BuyMeACoffeeUrl);

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        var manager = new UpdateManager(new GithubSource(MainWindow.RepoUrl, accessToken: null, prerelease: false));
        if (!manager.IsInstalled)
        {
            MessageBox.Show(this, "Updates work in the installed app, not in a development build.", "Check for updates");
            return;
        }
        UpdateButton.IsEnabled = false;
        try
        {
            var update = await manager.CheckForUpdatesAsync();
            if (update is null)
            {
                MessageBox.Show(this, "You have the latest version.", "Check for updates");
                return;
            }
            if (MessageBox.Show(this, $"Version {update.TargetFullRelease.Version} is available. Download and install it now?",
                    "Check for updates", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            await manager.DownloadUpdatesAsync(update);
            manager.ApplyUpdatesAndRestart(update);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"The update check failed: {ex.Message}", "Check for updates", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            UpdateButton.IsEnabled = true;
        }
    }
}
