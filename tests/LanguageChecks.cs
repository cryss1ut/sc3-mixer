using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Shell;
using Sc3Mixer;
using static Logic;
using static Sc3Mixer.Localization;

internal static class LanguageChecks
{
    internal static void Run(Reading k3, Snapshot sessions, Action<Window, string> render)
    {
        var baseline = ReadCatalog("ru");
        string file = Path.GetFullPath(".build/check-language.txt");
        File.WriteAllText(file, "unknown");
        static string AtLaunch(string path, string culture) =>
            ResolveLanguage(LoadPreference(path), CultureInfo.GetCultureInfo(culture));
        Verify(LoadPreference(file) == Automatic && AtLaunch(file, "zh-CN") == "zh-Hans" &&
            AtLaunch(file, "uk-UA") == "uk" && AtLaunch(file, "fr-FR") == "en" &&
            ResolveLanguage(Automatic, CultureInfo.InvariantCulture) == "en",
            "unknown preference follows Windows UI, with English for unsupported or missing languages");

        var prefs = Path.GetFullPath(".build/check-languages");
        Directory.CreateDirectory(prefs);
        string language = Path.Combine(prefs, "language.txt");
        if (File.Exists(language)) File.Delete(language);
        Verify(AtLaunch(language, "es-MX") == "es" && AtLaunch(language, "ru-RU") == "ru" &&
            AtLaunch(language, "ja-JP") == "ja" && AtLaunch(language, "de-DE") == "en" && !File.Exists(language),
            "without an override each launch checks Windows again and makes no permanent choice");
        var existing = Library.Default.Update(Sample with { HoldMask = 15 });
        var live = new MainWindow(existing);
        live.ShowReading(k3);
        live.ShowSnapshot(sessions);
        var original = existing.Current.Channels[2];
        var picker = new SettingsWindow(existing.Current, file: Path.Combine(prefs, "theme.txt"));
        picker.LanguageChoice.SelectedValue = "ja";
        Verify(picker.ChosenLanguage == "ja" && CurrentCode == "ru" && picker.Result == existing.Current &&
            (string)picker.SaveSettings.Content == "保存" && WindowChrome.GetIsHitTestVisibleInChrome(picker.LanguageChoice),
            "language selection is reachable, staged and independent of the current profile");
        picker.Close();
        Verify(CurrentCode == "ru" && !File.Exists(language), "closing language selection cancels it");
        var save = new SettingsWindow(existing.Current, file: Path.Combine(prefs, "theme.txt"));
        save.LanguageChoice.SelectedValue = "uk";
        Verify(save.SavePreferences() && AtLaunch(language, "ru-RU") == "uk" && save.Result == existing.Current &&
            !File.Exists(Path.Combine(prefs, "profile.json")), "language-only Save writes its own preference and leaves audio alone");
        save.Close();
        live.ChangeLanguage(LoadPreference(language));
        var system = new SettingsWindow(existing.Current, file: Path.Combine(prefs, "theme.txt"));
        system.LanguageChoice.SelectedValue = Automatic;
        Verify(system.SavePreferences() && AtLaunch(language, "ja-JP") == "ja" && AtLaunch(language, "pt-BR") == "en" &&
            LoadPreference(language) == Automatic && system.Result == existing.Current,
            "selecting Windows again clears a manual preference and follows future Windows changes");
        system.Close();
        live.ChangeLanguage(Automatic);
        var same = new SettingsWindow(existing.Current, file: Path.Combine(prefs, "theme.txt"));
        Verify(same.ChosenLanguage == Automatic && same.LanguageChoice.SelectedItem.ToString() == Tr("FollowWindows") &&
            same.SavePreferences() && LoadPreference(language) == Automatic,
            "saving other settings keeps automatic language selection");
        same.LanguageChoice.SelectedValue = CurrentCode;
        Verify(same.SavePreferences() && LoadPreference(language) == CurrentCode,
            "a manual choice can pin the same language as Windows");
        same.Close();

        foreach (var option in Languages.Skip(1).Append(Languages[0]))
        {
            string code = option.Code;
            var translated = ReadCatalog(code);
            Verify(baseline.Keys.ToHashSet().SetEquals(translated.Keys) && translated.Values.All(t => !string.IsNullOrWhiteSpace(t)),
                code + " has all " + baseline.Count + " translations");
            foreach (var (key, value) in translated)
            {
                static string[] Tokens(string s) => Regex.Matches(s, @"\{\d+[^}]*\}").Select(m => m.Value).Order().ToArray();
                if (!Tokens(value).SequenceEqual(Tokens(baseline[key])))
                    throw new InvalidDataException(code + "." + key);
                _ = CompositeFormat.Parse(value);
            }
            SaveLanguage(file, code);
            Verify(AtLaunch(file, "ja-JP") == code && AtLaunch(file, "es-ES") == code, code + " persists for all profiles");
            live.ChangeLanguage(code);
            Verify(live.ProfileName.Text == existing.Selected && ((ChannelCard)live.Cards.Children[2]).Heading.Text == original.Caption &&
                live.ActionChoice.SelectedIndex == (int)Operation.PlayPause && (string)live.ActionChoice.SelectedItem == translated["PlayPause"] &&
                ActionCatalog.Find("Launch").Name == translated["LaunchApp"] &&
                AutomationProperties.GetName(live.DeckTab) == translated["Deck"] && live.TakeNative() == null,
                code + " updates the open window and macros, keeps profile labels and sends no SC3 command");

            var library = Library.Default.Update(Sample with { HoldMask = 6 });
            var profile = library.Current;
            var settings = new SettingsWindow(profile);
            settings.Update(k3);
            Verify(settings.ProjectNotice.Text == translated["ProjectNotice"] &&
                settings.ProjectNotice.Text.Contains("SC3 Mixer") && settings.ProjectNotice.Text.Contains("FIFINE"),
                code + " identifies SC3 Mixer as independent in settings");
            var row = (FaderChoice)settings.JackChoices.Children[2];
            Verify(settings.Title == translated["Settings"] && settings.ChosenLanguage == code &&
                settings.LanguageChoice.SelectedItem.ToString() == option.Name && settings.Result == profile &&
                (string)row.WindowsOnly.Content == Tr("ChannelOnly", translated["Music"]) &&
                Appearance.Options[0].Title == translated["Graphite"], code + " localized settings and default names");
            var editor = new EditWindow(Profile.Default, 2, [], [], []);
            var apps = new AppSelection(profile, 1, []);
            Verify((string)editor.Category.SelectedItem == translated["Music"] && apps.Find(translated["Browsers"], "brave") is [{ Exe: "brave.exe" }] &&
                apps.Find(translated["Music"], "spotify") is [{ Exe: "Spotify.exe" }] &&
                AppCatalog.Groups.Contains(translated["Video"]) && apps.Find(AppSelection.All, "Yandex Music").Length == 1,
                code + " translated categories keep app search and filtering intact");
            var warning = new PowerWindow(k3);
            Verify(!warning.Accept.IsEnabled && warning.Cancel.IsDefault && warning.Title == translated["PhantomPower"] &&
                ((string)warning.Confirm.Content).Contains("48"), code + " translated power warning still requires confirmation");
            if (code != "ru")
            {
                render(settings, "settings-" + code);
                var backup = new MixerSettings(library, "graphite", Automatic, true, true);
                render(new ImportWindow(new(backup, false), true, false), "backup-" + code);
                render(warning, "power-" + code);
                render(editor, "edit-" + code);
                var deck = new MainWindow(library);
                deck.ShowReading(k3 with { Message = Tr("K3Held") });
                deck.ShowSnapshot(sessions with { Info = Tr("SessionCount", 4) });
                render(deck, "deck-" + code);
            }
        }
    }
}
