using System.Windows;
using System.Windows.Controls;

namespace Sc3Mixer;

public partial class SettingsWindow : Window
{
    private readonly Palette initial = Appearance.Current;
    private readonly string file, languageFile;
    internal string ChosenLanguage => LanguageChoice.SelectedValue as string ?? Preference;
    internal bool AnimateDeck => DeckAnimation.IsChecked == true;
    private string AnimationPath => Path.Combine(SettingsDirectory, Appearance.AnimationFile);
    private readonly LaunchOptions initialLaunch;
    internal LaunchOptions Launch => new(AutoStart.IsEnabled ? AutoStart.IsChecked : null, CloseToTray.IsChecked == true);

    private readonly (SourceMode Mode, string Title, string Description)[] Sources =
    [
        (SourceMode.Auto, Tr("AutoRecommended"),
            Tr("AutoDescription")),
        (SourceMode.Four, Tr("Four"),
            Tr("FourDescription")),
        (SourceMode.LineIn, Tr("LineInOnly"),
            Tr("LineDescription")),
        (SourceMode.Screen, Tr("NoDeckControl"),
            Tr("ScreenDescription"))
    ];
    private readonly Profile original;
    private Reading last = Reading.Offline("");
    private readonly FaderChoice[] faders = new FaderChoice[4];
    private bool showLevels;
    private int ChosenMask => Binding.PhysicalOrder.Where(slot => faders[slot].Hold).Sum(slot => 1 << slot);
    internal Profile Result => original with
    {
        Mode = Sources[SourceChoice.SelectedIndex].Mode,
        LockDeck = LockDeck.IsChecked == true,
        HoldMask = ChosenMask
    };

    internal SettingsWindow(Profile? profile = null, string? name = null, string? file = null,
        LaunchOptions? launch = null, Library? saved = null, bool hasLightDraft = false)
    {
        this.file = file ?? Appearance.FilePath;
        languageFile = Path.Combine(Path.GetDirectoryName(this.file)!, "language.txt");
        InitializeComponent();
        LanguageChoice.ItemsSource = Choices;
        LanguageChoice.SelectedValue = Preference;
        // Show how to confirm even when the current UI language is unfamiliar.
        LanguageChoice.SelectionChanged += (_, _) =>
            SaveSettings.Content = ReadCatalog(ResolveLanguage(ChosenLanguage))["Save"];
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        initialLaunch = launch ?? new LaunchOptions(false, false);
        AutoStart.IsEnabled = initialLaunch.AutoStart.HasValue;
        AutoStart.IsChecked = initialLaunch.AutoStart == true;
        AutoStart.ToolTip = AutoStart.IsEnabled
            ? Tr("StartHidden")
            : Tr("StartupUnavailable");
        CloseToTray.IsChecked = initialLaunch.CloseToTray;
        original = profile ?? Profile.Default;
        string selected = name ?? Tr("DefaultProfile");
        var library = saved ?? new Library(selected, new() { [selected] = original });
        var login = saved == null ? initialLaunch.AutoStart : LaunchOptions.Load(anyCopy: true).AutoStart;
        var updates = UpdatePreferences.Load(SettingsDirectory);
        DeckAnimation.IsChecked = Appearance.LoadAnimation(AnimationPath);
        stored = new(library, initial.Id, Preference, initialLaunch.CloseToTray, login, updates, AnimateDeck);
        AutoUpdates.IsChecked = updates.Automatic;
        UpdateChannel.SelectedIndex = updates.IncludeBeta ? 1 : 0;
        InstalledVersion.Text = "v" + GitHubUpdates.Installed;
        hasDraft = hasLightDraft;
        FolderButton.ToolTip = SettingsDirectory;
        ProfileTitle.Text = Tr("ProfileLabel", name ?? Tr("DefaultProfile"));
        SourceChoice.ItemsSource = Sources.Select(s => s.Title).ToArray();
        LockDeck.IsChecked = original.LockDeck;
        foreach (int slot in Binding.PhysicalOrder)
        {
            var channel = original.Channels.Single(c => c.Slot == slot);
            faders[slot] = new FaderChoice(channel, (original.HoldMask & (1 << slot)) != 0, DescribeSource);
            JackChoices.Children.Add(faders[slot]);
        }
        SourceChoice.SelectionChanged += (_, _) => DescribeSource();
        SourceChoice.SelectedIndex = Array.FindIndex(Sources, s => s.Mode == original.Mode);
        WindowButtons.SizeButton.Visibility = Visibility.Collapsed;
        foreach (var palette in Appearance.Options)
        {
            var tile = new RadioButton
            {
                DataContext = palette,
                IsChecked = palette == initial,
                Style = (Style)FindResource("ThemeTile")
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, palette.Title);
            tile.Checked += (_, _) => { palette.Apply(); SaveError.Text = ""; };
            Themes.Children.Add(tile);
        }
        Closed += (_, _) => { if (DialogResult != true && Appearance.Current != initial) initial.Apply(); };
    }

    internal void Update(Reading r)
    {
        bool redraw = r.Link != last.Link || last.Extension?.Version != r.Extension?.Version
            || last.Extension?.Jacks != r.Extension?.Jacks || !last.Slots.SequenceEqual(r.Slots);
        last = r;
        if (redraw) DescribeSource();
    }

    private void ToggleLevels(object sender, RoutedEventArgs e)
    {
        showLevels = !showLevels;
        DescribeSource();
        if (showLevels && IsLoaded) Dispatcher.InvokeAsync(() => FaderSection.BringIntoView());
    }

    private void DescribeSource()
    {
        if (SourceChoice.SelectedIndex < 0) return;
        var (mode, _, description) = Sources[SourceChoice.SelectedIndex];
        var link = last.Link;
        SourceDescription.Text = description;
        DescribeFaders(mode);
        LockDeck.IsEnabled = mode != SourceMode.Screen;
        SourceStatus.Text = mode switch
        {
            _ when link is Link.Missing or Link.Unknown => Tr("PcAvailable"),
            SourceMode.Screen => Tr("NativeAvailable"),
            SourceMode.Four when link == Link.Stock => Tr("OnlyLineReported"),
            _ when mode.Resolve(link) == SourceMode.LineIn =>
                original.Channels.Single(c => c.Slot == 3) is { Enabled: true } c
                    ? Tr("LineAssignment", c.Caption)
                    : Tr("LineOff"),
            _ => Tr("AllReported")
        };
    }

    private void DescribeFaders(SourceMode mode)
    {
        var jacks = last.Extension?.Jacks;
        bool enabled = mode.SupportsDeck();
        bool available = jacks != null;
        bool show = showLevels && available && enabled;
        bool pendingMode = enabled && !original.Mode.SupportsDeck();
        JackChoices.IsEnabled = enabled;
        ShowLevels.Visibility = available && enabled ? Visibility.Visible : Visibility.Collapsed;
        ShowLevels.Content = show ? Tr("HideLevels") : Tr("ShowLevels");
        LevelHint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        JackHint.Text = !enabled
            ? Tr("EnableSeparate")
            : !available
                ? Tr("NeedK3")
                : Tr("SideHint");
        foreach (int slot in Binding.PhysicalOrder)
            faders[slot].Present(enabled ? jacks : null, last.Slots[slot], (original.HoldMask & (1 << slot)) != 0, show, pendingMode);
        bool changed = ChosenMask != original.HoldMask || pendingMode;
        JackNote.Text = !enabled ? Tr("NativeHint")
            : !available ? (last.Link == Link.Missing ? Tr("DeckDisconnected") : Tr("NativeLevels"))
            : changed ? Tr("SaveToApply")
            : original.Channels.Any(c => c.Master && c.Enabled)
                ? Tr("MasterAffectsAll")
                : Tr("KeepOpen");
        if (show) JackNote.Text += Tr("PowerLoss");
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (SavePreferences()) DialogResult = true;
    }

    internal bool SavePreferences()
    {
        bool themeSaved = false, languageSaved = false, updatesSaved = false, animationSaved = false;
        string updatesFile = Path.Combine(SettingsDirectory, UpdatePreferences.Name);
        string errorKey = "ThemeSaveFailed";
        try
        {
            if (Appearance.Current != initial)
            {
                Appearance.Save(file, Appearance.Current);
                themeSaved = true;
            }
            if (ChosenLanguage != Preference)
            {
                errorKey = "LanguageSaveFailed";
                SaveLanguage(languageFile, ChosenLanguage);
                languageSaved = true;
            }
            if (UpdateChoice != stored.Updates)
            {
                errorKey = "UpdatePrefsError";
                UpdatePreferences.Save(updatesFile, UpdateChoice);
                updatesSaved = true;
            }
            if (AnimateDeck != stored.AnimateDeck)
            {
                errorKey = "AnimationSaveFailed";
                Appearance.SaveAnimation(AnimationPath, AnimateDeck);
                animationSaved = true;
            }
            errorKey = "LaunchSaveFailed";
            Launch.SaveChanges(initialLaunch);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            SaveError.Text = Tr(errorKey);
            if (animationSaved)
            {
                try { Appearance.SaveAnimation(AnimationPath, stored.AnimateDeck ?? true); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    SaveError.Text = Tr("AnimationSaveFailed");
                }
            }
            if (updatesSaved)
            {
                try { UpdatePreferences.Save(updatesFile, stored.Updates!); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    SaveError.Text = Tr("UpdatePrefsError");
                }
            }
            if (themeSaved)
            {
                try { Appearance.Save(file, initial); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    SaveError.Text = Tr("LaunchRollbackFailed");
                }
            }
            if (languageSaved)
            {
                try { SaveLanguage(languageFile, Preference); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    SaveError.Text = Tr("LanguageSaveFailed");
                }
            }
            return false;
        }
    }
}
