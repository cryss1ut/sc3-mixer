using System.Windows;

namespace Sc3Mixer;

public partial class MainWindow
{
    internal StagedUpdate? PendingUpdate { get; private set; }
    private ReleaseInfo? available;
    private CancellationTokenSource? schedule;
    private UpdatePreferences? watching;

    internal void WatchUpdates()
    {
        var preferences = UpdatePreferences.Load(Path.GetDirectoryName(ProfileStore.FilePath)!);
        if (preferences == watching)
        {
            if (available != null && !UpdateReminder.Load().Show(available.Version, DateTimeOffset.UtcNow))
                ShowUpdate(null);
            return;
        }
        watching = preferences;
        schedule?.Cancel();
        schedule?.Dispose();
        ShowUpdate(null);
        if (!preferences.Automatic) return;
        schedule = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        _ = CheckDaily(preferences.IncludeBeta, schedule.Token);
    }

    private async Task CheckDaily(bool includeBeta, CancellationToken token)
    {
        try
        {
            // Keep network work out of the USB/audio loops and away from startup.
            await Task.Delay(TimeSpan.FromSeconds(8), token);
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var release = await GitHubUpdates.Default.CheckAsync(includeBeta, token);
                    if (token.IsCancellationRequested) return;
                    if (release != null && UpdateReminder.Load().Show(release.Version, DateTimeOffset.UtcNow))
                    {
                        ShowUpdate(release);
                        if (!IsVisible || WindowState == WindowState.Minimized)
                            tray.ShowBalloonTip(5000, "SC3 Mixer", Tr("UpdateAvailable", release.Version),
                                System.Windows.Forms.ToolTipIcon.Info);
                    }
                    else ShowUpdate(null);
                }
                catch (Exception ex) when (GitHubUpdates.ExpectedError(ex))
                {
                    // Offline checks are deliberately quiet. A manual check shows the reason.
                }
                await Task.Delay(TimeSpan.FromDays(1), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal void ShowUpdate(ReleaseInfo? release)
    {
        available = release;
        UpdateNotice.Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
        if (release != null) UpdateNotice.Content = Tr("UpdateAvailable", release.Version);
    }

    private void OpenUpdate(object sender, RoutedEventArgs e)
    {
        if (available is not { } release || watching == null || paused) return;
        var login = LaunchOptions.Load(anyCopy: true);
        var saved = new MixerSettings(library, Appearance.Current.Id, Preference, closeToTray, login.AutoStart, watching,
            DeckLights.IsChecked == true);
        var review = new UpdateWindow(saved, watching.IncludeBeta, lightingEditor?.HasDraft == true, release);
        if (Dialog(review) && review.PendingUpdate != null) ExitForUpdate(review.PendingUpdate);
        else WatchUpdates();
    }

    private void ExitForUpdate(StagedUpdate update)
    {
        PendingUpdate = update;
        AllowExit();
        Close();
    }
}
