using System.Windows;
using System.Windows.Controls;

namespace Sc3Mixer;

public partial class SettingsWindow
{
    internal UpdatePreferences UpdateChoice => new(AutoUpdates.IsChecked == true, UpdateChannel.SelectedIndex == 1);
    internal StagedUpdate? PendingUpdate { get; private set; }

    private void CheckForUpdates(object sender, RoutedEventArgs e)
    {
        var review = new UpdateWindow(stored, UpdateChoice.IncludeBeta, Unsaved) { Owner = this };
        if (review.ShowDialog() != true) return;
        PendingUpdate = review.PendingUpdate;
        DialogResult = true;
    }
}

internal sealed class UpdateWindow : ToolWindow
{
    private readonly CancellationTokenSource stop = new();
    private readonly StackPanel content = new();
    private readonly MixerSettings current;
    private readonly bool unsaved;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 12) };
    internal StagedUpdate? PendingUpdate { get; private set; }

    internal UpdateWindow(MixerSettings settings, bool includeBeta, bool hasDraft, ReleaseInfo? offer = null)
        : base(Tr("Updates"), $"SC3 Mixer  v{GitHubUpdates.Installed}     ·     " +
            Tr(includeBeta ? "UpdateBeta" : "UpdateStable"), 585, 512)
    {
        current = settings;
        unsaved = hasDraft;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Add(status, Dock.Bottom);
        Body.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content, Margin = new(0, 0, 0, 12)
        });
        Closed += (_, _) => stop.Cancel();
        if (offer != null) Present(offer);
        else
        {
            Message(Tr("UpdateChecking"), false);
            Loaded += async (_, _) => await CheckAsync(includeBeta);
        }
    }

    private void Message(string text, bool error)
    {
        MinHeight = 220;
        Height = Math.Min(254, SystemParameters.WorkArea.Height);
        content.Children.Clear();
        Buttons.Children.Clear();
        var close = Button(Tr("Close"), Close);
        close.IsCancel = true;
        Buttons.Children.Add(close);
        content.Children.Add(Label(text, error ? "Warning" : "Ink", 16));
    }

    private async Task CheckAsync(bool includeBeta)
    {
        try
        {
            var offer = await GitHubUpdates.Default.CheckAsync(includeBeta, stop.Token);
            if (stop.IsCancellationRequested) return;
            if (offer == null) Message(Tr("UpdateCurrent"), false);
            else Present(offer);
        }
        catch (Exception ex) when (GitHubUpdates.ExpectedError(ex))
        {
            if (!stop.IsCancellationRequested) Message(ErrorText(ex), true);
        }
    }

    private static string ErrorText(Exception error) => Tr(error is InvalidDataException or System.Text.Json.JsonException
        or System.Security.Cryptography.CryptographicException or FormatException ? "UpdateInvalid" : "UpdateError");

    private TextBlock Label(string text, string color, double size = 14)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 8, 10) };
        label.SetResourceReference(ForegroundProperty, color);
        return label;
    }

    private void Present(ReleaseInfo release)
    {
        if (Height < 422)
        {
            double target = Math.Min(512, SystemParameters.WorkArea.Height);
            if (IsLoaded) Top = Math.Max(SystemParameters.WorkArea.Top, Top - (target - Height) / 2);
            Height = target;
        }
        content.Children.Clear();
        Buttons.Children.Clear();
        var header = new DockPanel();
        var languages = new ComboBox
        {
            Width = 120, ItemsSource = new[] { "English", "Русский" }, SelectedIndex = CurrentCode == "ru" ? 1 : 0
        };
        System.Windows.Automation.AutomationProperties.SetName(languages, Tr("UpdateNotesLanguage"));
        DockPanel.SetDock(languages, Dock.Right);
        header.Children.Add(languages);
        header.Children.Add(Label($"SC3 Mixer  {release.Version}", "Accent", 21));
        content.Children.Add(header);
        var notes = Label("", "Ink");
        notes.Margin = new(0, 14, 8, 16);
        notes.LineHeight = 21;
        void SetNotes() => notes.Text = languages.SelectedIndex == 1 ? release.Russian : release.English;
        SetNotes();
        languages.SelectionChanged += (_, _) => SetNotes();
        content.Children.Add(notes);
        content.Children.Add(Label(Tr("UpdateInstallHint", Math.Ceiling(release.Size / 1048576d)), "Hint", 13));
        if (!string.Equals(AppContext.BaseDirectory.TrimEnd('\\'), Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SC3 Mixer"),
            StringComparison.OrdinalIgnoreCase))
            content.Children.Add(Label(Tr("UpdatePortable"), "Warning", 13));
        if (unsaved) status.Text = Tr("UpdateUnsaved");
        var later = Button(Tr("UpdateLater"), () => Remind(release, false));
        later.IsCancel = true;
        Buttons.Children.Add(Button(Tr("UpdateSkip"), () => Remind(release, true)));
        Buttons.Children.Add(later);
        var install = new Button
        {
            Content = Tr("UpdateInstall"), Style = (Style)FindResource("Primary"), IsEnabled = !unsaved
        };
        install.Click += async (_, _) => await InstallAsync(release);
        Buttons.Children.Add(install);
    }

    private void Remind(ReleaseInfo release, bool skip)
    {
        try
        {
            new UpdateReminder(release.Version, skip ? null : DateTimeOffset.UtcNow.AddDays(1)).Save();
            Close();
        }
        catch (Exception ex) when (GitHubUpdates.ExpectedError(ex)) { status.Text = Tr("UpdatePrefsError"); }
    }

    private async Task InstallAsync(ReleaseInfo release)
    {
        Buttons.Children.Clear();
        var cancel = Button(Tr("Cancel"), Close);
        cancel.IsCancel = true;
        Buttons.Children.Add(cancel);
        var bar = new ProgressBar { Height = 6, Maximum = 100, Foreground = accent, Margin = new(0, 4, 0, 8) };
        content.Children.Clear();
        content.Children.Add(Label(Tr("UpdateDownloading"), "Ink", 17));
        content.Children.Add(bar);
        var progress = new Progress<int>(p => { bar.Value = p; status.Text = $"{p}%"; });
        StagedUpdate? downloaded = null;
        bool saving = false;
        try
        {
            downloaded = await GitHubUpdates.Default.DownloadAsync(release, StagedUpdate.Root, progress, stop.Token);
            if (stop.IsCancellationRequested) return;
            saving = true;
            SettingsBackup.SavePrevious(Path.GetDirectoryName(ProfileStore.FilePath)!, current);
            PendingUpdate = downloaded;
            downloaded = null;
            DialogResult = true;
        }
        catch (Exception ex) when (GitHubUpdates.ExpectedError(ex))
        {
            if (stop.IsCancellationRequested) return;
            status.Text = "";
            Message(saving ? Tr("UpdateBackupError") : ErrorText(ex), true);
        }
        finally { downloaded?.Dispose(); }
    }
}
