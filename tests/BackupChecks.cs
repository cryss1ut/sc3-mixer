using System.IO;
using System.Text;
using System.Text.Json;
using Window = System.Windows.Window;
using Sc3Mixer;
using static Logic;

internal static class BackupChecks
{
    private static MixerSettings SampleBackup()
    {
        var scene = LightScene.Wave.Change(1, s => s with { First = 0xff2288, Effect = LightEffect.Fader, Fader = 2 });
        var edited = Sample.Change(0, Sample.Channels[0] with { Folders = [@"D:\Мои игры"] }) with
        {
            HoldMask = 15, MeterLayout = MeterMode.MirrorOutput, MeterSource = MeterSource.Highest,
            MeterFullScale = 40, Lighting = scene, Excluded = ["skip.exe"]
        };
        edited = edited.Assign(Pad.D, new(Operation.Macro, Key: 113, Steps:
        [
            new("Launch", App: @"E:\Players\music.exe"),
            new("SwitchOutput", First: new("old-a", "Output A"), Second: new("old-b", "Output B")),
            new("Mute", Channel: 3)
        ], Title: "Тишина"));
        var library = new Library("Studio 日本語", new() { ["Работа"] = Profile.Default, ["Studio 日本語"] = edited });
        return new(library, "night", "auto", true, true, new UpdatePreferences(false, true), AnimateDeck: false);
    }

    internal static void Run()
    {
        var root = Path.GetFullPath(Path.Combine(".build", "backup-tests", Guid.NewGuid().ToString("N")));
        var local = Directory.CreateDirectory(Path.Combine(root, "prefs")).FullName;
        var path = Path.Combine(root, "Моя копия.sc3.json");
        var profile = Path.Combine(local, "profile.json");
        var theme = Path.Combine(local, "theme.txt");
        var lang = Path.Combine(local, "language.txt");
        var tray = Path.Combine(local, "tray.txt");
        var animation = Path.Combine(local, Appearance.AnimationFile);
        Verify(Appearance.LoadAnimation(animation), "existing installations default to animated Deck lights");
        var old = new MixerSettings(Library.Default, "graphite", "uk", false, false);
        var expected = SampleBackup();
        SettingsBackup.Export(path, expected, local);
        string text = File.ReadAllText(path);
        var plan = SettingsBackup.Read(path, old);
        Verify(!plan.ProfilesOnly && JsonSerializer.Serialize(plan.Settings) == JsonSerializer.Serialize(expected),
            "settings backup preserves all profiles, selection, actions, paths, meter, RGB and app preferences");
        Verify(!text.Contains("--tray") && !text.Contains("Sc3Mixer.exe") && !text.Contains("Caption"),
            "export omits local startup commands and derived properties");
        Verify(LaunchOptions.Registered(LaunchOptions.Command(@"C:\New\Sc3Mixer.exe"),
            LaunchOptions.Command(@"C:\Old\Sc3Mixer.exe"), anyCopy: true) == true, "backup can recognize startup from another copy");

        old.Library.Save(profile);
        Localization.SaveLanguage(lang, old.Language);
        var previousBytes = File.ReadAllBytes(profile);
        string backupFolder = Path.Combine(local, "Backups");
        File.WriteAllText(backupFolder, "blocked");
        try { SettingsBackup.Restore(local, old, plan, _ => throw new Exception()); throw new Exception(); }
        catch (IOException)
        {
            Verify(File.ReadAllBytes(profile).SequenceEqual(previousBytes),
                "refuse to import if the safety copy cannot be written");
        }
        File.Delete(backupFolder);
        try { SettingsBackup.Export(profile, expected, local); throw new Exception("Overwrote profile.json"); }
        catch (InvalidDataException) { Verify(File.ReadAllBytes(profile).SequenceEqual(previousBytes), "cannot export over live profile"); }
        try { SettingsBackup.Restore(local, old, plan, _ => throw new IOException("login failed")); throw new Exception(); }
        catch (IOException ex) when (ex.Message == "login failed")
        {
            Verify(!File.Exists(tray) && !File.Exists(theme) && !File.Exists(animation) && Localization.LoadPreference(lang) == "uk"
                && File.ReadAllBytes(profile).SequenceEqual(previousBytes), "failed login update rolls back all settings files");
        }
        Directory.CreateDirectory(tray);
        try { SettingsBackup.Restore(local, old, plan, _ => throw new Exception()); throw new Exception(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Verify(!File.Exists(theme) && File.ReadAllBytes(profile).SequenceEqual(previousBytes) &&
                Localization.LoadPreference(lang) == "uk", "partial file failure restores original settings before touching login");
        }
        Directory.Delete(tray);
        Verify(!Directory.EnumerateFiles(local, "*.tmp").Any(), "failed restore leaves no scratch files");
        bool? requested = null;
        string previous = SettingsBackup.Restore(local, old, plan, enabled => requested = enabled);
        Verify(requested == true && !Appearance.LoadAnimation(animation) && UpdatePreferences.Load(local) == expected.Updates && ProfileStore.Load(profile).Current.Get(Pad.D).Steps![1].First?.Id == "old-a" &&
            Appearance.Load(theme).Id == "night" && Localization.LoadPreference(lang) == "auto" &&
            LaunchOptions.LoadCloseToTray(tray), "import applies validated data, including follow-Windows and startup intent");
        Verify(JsonSerializer.Serialize(SettingsBackup.Read(previous, expected).Settings) == JsonSerializer.Serialize(old),
            "automatic pre-import backup can restore earlier library and settings");
        var legacy = SettingsBackup.Read(profile, old);
        Verify(legacy.ProfilesOnly && legacy.Settings.Theme == old.Theme &&
            legacy.Settings.Library.Selected == expected.Library.Selected, "legacy profile.json imports profiles alone");
        SettingsBackup.Restore(local, expected, legacy, _ => throw new Exception("login touched by legacy file"));
        Verify(Appearance.Load(theme).Id == "night" && LaunchOptions.LoadCloseToTray(tray),
            "legacy import leaves local preferences alone");
        File.WriteAllText(path, text.Replace("\"AnimateDeck\"", "\"AnimateMixer\""));
        var previousBuild = SettingsBackup.Read(path, old);
        Verify(previousBuild.Settings.AnimateDeck == null && previousBuild.Settings.Library.Selected == expected.Library.Selected
            && !text.Contains("AnimateMixer"), "old mixer animation exports import without changing Deck lights");
        File.WriteAllText(path, text, new UTF8Encoding(true));
        Verify(SettingsBackup.Read(path, old).Settings.Library.Profiles.Count == 2, "accept UTF-8 BOM");

        void Reject(string data, string scenario)
        {
            File.WriteAllText(path, data);
            try { SettingsBackup.Read(path, old); throw new Exception("Accepted invalid backup: " + scenario); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { Verify(true, scenario); }
        }
        Reject("{", "reject incomplete JSON");
        Reject("{}", "reject missing settings");
        Reject(text.Replace("\"Version\": 1", "\"Version\": 9"), "reject future schema");
        Reject(text.Replace("\"Version\": 1", "\"Version\": 1, \"Version\": 1"), "reject ambiguous duplicate properties");
        Reject(text.Replace("\"night\"", "\"other\""), "reject unknown theme");
        Reject(text.Replace("\"Language\": \"auto\"", "\"Language\": \"?\""), "reject unknown language");
        Reject(text.Replace("\"Format\":", "\"Run\": \"abc\", \"Format\":"), "reject unexpected startup data");
        Reject(text.Replace("\"HoldMask\": 15", "\"HoldMask\": 16"), "validate every profile on import");
        Reject(text.Replace("\"Launch\"", "\"UnknownAction\""), "reject unsupported macros");
        Reject(text.Replace("\"Fader\": 2", "\"Fader\": 7"), "reject unknown fader in lighting");
        using (var stream = File.Create(path)) stream.SetLength(8 * 1024 * 1024 + 1);
        try { SettingsBackup.Read(path, old); throw new Exception(); }
        catch (InvalidDataException) { Verify(true, "reject oversized file before parsing"); }
        File.Delete(path);
    }

    internal static void Preview(Action<Window, string> render)
    {
        var sample = SampleBackup();
        var confirm = new ImportWindow(new(sample, false), true, true);
        Verify(confirm.Startup == true && new ImportWindow(new(sample, true), true, false).Startup == null &&
            new ImportWindow(new(sample, false), false, false).Startup == null, "startup control follows backup type and local permissions");
        render(confirm, "backup-review");
        var main = new MainWindow(Library.Default);
        var prior = Appearance.Current;
        main.ActivateRestoredSettings(sample with { Language = "en" });
        Verify(main.ProfileName.Text == sample.Library.Selected && main.DeckLights.IsChecked == false && Appearance.Current.Id == "night" &&
            Localization.CurrentCode == "en" && main.TakeNative() == null, "activate imported settings without replaying device actions");
        main.ActivateRestoredSettings(sample with { Language = "ru", Theme = prior.Id });
        Verify(main.ProfileName.Text == sample.Library.Selected && Localization.CurrentCode == "ru",
            "reimport updates the same profile without a restart");
        var prefs = Path.GetFullPath(Path.Combine(".build", "backup-tests", Guid.NewGuid().ToString("N"), "theme.txt"));
        var settings = new SettingsWindow(sample.Library.Current, file: prefs);
        settings.DeckAnimation.IsChecked = false;
        settings.DeckPage.IsChecked = true;
        settings.LockDeck.IsChecked = !sample.Library.Current.LockDeck;
        settings.UpdatesPage.IsChecked = true;
        settings.UpdateChannel.SelectedIndex = 1;
        settings.BackupPage.IsChecked = true;
        Verify(settings.BackupView.Visibility == System.Windows.Visibility.Visible &&
            new[] { settings.GeneralView, settings.DeckView, settings.UpdatesView }.All(v => v.Visibility == System.Windows.Visibility.Collapsed)
            && !settings.AnimateDeck && settings.Result.LockDeck != sample.Library.Current.LockDeck && settings.UpdateChoice.IncludeBeta,
            "switching settings pages keeps only one visible and retains unsaved changes on the other three");
        settings.Close();
        var canceled = new SettingsWindow(file: prefs);
        Verify(canceled.AnimateDeck && !canceled.UpdateChoice.IncludeBeta, "cancel forgets draft preferences across settings tabs");
        canceled.DeckAnimation.IsChecked = false;
        Verify(canceled.SavePreferences() && !new SettingsWindow(file: prefs).AnimateDeck, "Deck animation choice survives reopening");
    }
}
