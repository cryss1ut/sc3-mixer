using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Sc3Mixer;

public partial class SettingsWindow
{
    private readonly MixerSettings stored;
    private readonly bool hasDraft;
    private string SettingsDirectory => Path.GetDirectoryName(file)!;
    internal MixerSettings? Restored { get; private set; }

    private bool Unsaved => hasDraft || Appearance.Current != initial || ChosenLanguage != Preference ||
        Launch != initialLaunch || Result != original || UpdateChoice != stored.Updates || AnimateDeck != stored.AnimateDeck;

    private void OpenSettingsFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            Process.Start(new ProcessStartInfo(SettingsDirectory) { UseShellExecute = true });
        }
        catch (Exception ex) when (FileError(ex)) { ShowError(ex); }
    }

    private void ExportSettings(object sender, RoutedEventArgs e)
    {
        BackupStatus.Visibility = Visibility.Collapsed;
        if (Unsaved && MessageBox.Show(this, Tr("BackupSavedOnly"), Tr("BackupExport"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var picker = new SaveFileDialog
        {
            Title = Tr("BackupExport"),
            Filter = "SC3 Mixer (*.json)|*.json",
            FileName = $"SC3Mixer-{DateTime.Now:yyyy-MM-dd-HHmmss}.sc3.json",
            DefaultExt = ".json",
            OverwritePrompt = true
        };
        try
        {
            if (picker.ShowDialog(this) != true) return;
            SettingsBackup.Export(picker.FileName, stored, SettingsDirectory);
            BackupStatus.Text = Tr("BackupCreated", picker.FileName);
            BackupStatus.Visibility = Visibility.Visible;
            BackupStatus.BringIntoView();
        }
        catch (Exception ex) when (FileError(ex)) { ShowError(ex); }
    }

    private void ImportSettings(object sender, RoutedEventArgs e)
    {
        BackupStatus.Visibility = Visibility.Collapsed;
        var picker = new OpenFileDialog
        {
            Title = Tr("BackupImport"),
            Filter = "SC3 Mixer (*.json)|*.json",
            CheckFileExists = true
        };
        try
        {
            if (picker.ShowDialog(this) != true) return;
            var plan = SettingsBackup.Read(picker.FileName, stored);
            var review = new ImportWindow(plan, stored.AutoStart.HasValue, Unsaved) { Owner = this };
            if (review.ShowDialog() != true) return;
            plan = plan with { Settings = plan.Settings with { AutoStart = review.Startup } };
            SettingsBackup.Restore(SettingsDirectory, stored, plan,
                enabled => LaunchOptions.RestoreStartup(stored.AutoStart, enabled));
            Restored = plan.Settings;
            DialogResult = true;
        }
        catch (Exception ex) when (FileError(ex)) { ShowError(ex); }
    }

    private static bool FileError(Exception ex) => ex is IOException or InvalidDataException or JsonException or
        UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception
        or ArgumentException or NotSupportedException;

    private void ShowError(Exception ex) =>
        MessageBox.Show(this, ex is JsonException ? Tr("BackupInvalid") : ex.Message, Tr("BackupTitle"),
            MessageBoxButton.OK, MessageBoxImage.Warning);
}

internal sealed class ImportWindow : ToolWindow
{
    private readonly CheckBox startup = new() { Content = Tr("StartWindows"), Margin = new(0, 12, 0, 4) };
    internal bool? Startup => startup.IsEnabled ? startup.IsChecked : null;

    internal ImportWindow(ImportPlan plan, bool loginAvailable, bool unsaved)
        : base(Tr("BackupReview"), Tr("BackupReplace"), 568, 522)
    {
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        var settings = plan.Settings;
        var library = settings.Library;
        var panel = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new(0, 0, 0, 14)
        };
        Body.Children.Add(scroll);
        void Line(string text, string color = "Hint") => panel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Margin = new(0, 4, 8, 6),
            Foreground = (System.Windows.Media.Brush)FindResource(color)
        });

        static string Short(string name) => name.Length > 60 ? name[..60] + "…" : name;
        Line(Tr("BackupProfiles", library.Profiles.Count, Short(library.Selected)), "Accent");
        var profiles = library.Profiles.Keys.Select(Short);
        if (library.Profiles.Count > 1)
            Line(string.Join("   ·   ", profiles), "Ink");
        startup.IsEnabled = !plan.ProfilesOnly && loginAvailable && settings.AutoStart.HasValue;
        if (plan.ProfilesOnly) Line(Tr("BackupProfilesOnly"));
        else
        {
            Line($"{Tr("Theme")} · {settings.Palette.Title}     {Tr("Language")} · {Choices.Single(c => c.Code == settings.Language).Name}");
            Line(Tr(settings.CloseToTray ? "CloseToTray" : "BackupExit"));
            if (settings.Updates is { } updates)
                Line(Tr("Updates") + " · " + Tr(!updates.Automatic ? "UpdateManual" :
                    updates.IncludeBeta ? "UpdateBeta" : "UpdateStable"));
            if (startup.IsEnabled)
            {
                startup.IsChecked = settings.AutoStart;
                panel.Children.Add(startup);
            }
            else Line(Tr("BackupKeepLogin"));
        }
        if (library.Profiles.Values.Any(p => p.Channels.Any(c => c.Folders?.Length > 0) ||
            p.Buttons?.Values.Any(b => b?.Custom == true) == true))
            Line(Tr("BackupPaths"), "Warning");
        if (unsaved) Line(Tr("BackupDiscard"), "Warning");
        Line(Tr("BackupTrust"));
        Actions(Tr("BackupApply"), () => DialogResult = true, defaultAccept: false);
    }
}
