using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Sc3Mixer;

internal static class Preview
{
    internal static void Run(bool live = false)
    {
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                var app = Sc3Mixer.Program.Initialize("ru");
                var library = Library.Default.Update(Logic.Sample);
                var profile = library.Current;
                var main = new MainWindow(live ? library.Update(profile with { Mode = SourceMode.Screen }) : library);
                if (live)
                {
                    main.Opacity = 0;
                    main.ShowActivated = false;
                    main.ShowInTaskbar = false;
                    string usb = "", audio = "";
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        usb = main.Connection.Text;
                        audio = main.AudioInfo.Text;
                        main.Close();
                    };
                    timer.Start();
                    app.Run(main);
                    Logic.Verify(usb.Contains("LINE IN") || usb.Contains("четыре фейдера"), "UI: " + usb);
                    Logic.Verify(audio.Contains("Windows"), "UI: " + audio);
                    return;
                }
                PatcherChecks.Preview(Render);
                BackupChecks.Preview(Render);
                UpdateChecks.Preview(Render);
                var state = Reading.Decode([15, 16, 24, 13], null, true) with
                {
                    MicMuted = false,
                    LineMuted = false,
                    Extension = new DeckReport(18, 7, 8, 66),
                    Message = Sc3Mixer.Localization.Tr("ButtonFaders")
                };
                main.ShowReading(state);
                var sessions = new Snapshot([new(null, [], false), new(63, ["brave.exe"], false),
                    new(48, ["Spotify.exe"], false), new(84, ["Discord.exe"], false, true)],
                    [], "Аудиосеансы Windows · 4", []);
                main.ShowSnapshot(sessions);
                ((ChannelCard)main.Cards.Children[1]).Meter(6);
                ((ChannelCard)main.Cards.Children[2]).Meter(8);
                main.ShowMeters([0, 6, 8, 0]);
                Logic.Verify(main.ActionChoice.SelectedIndex == (int)Operation.PlayPause && main.Hardware.IsChecked == false,
                    "CUSTOM C maps to playback independently of legacy gain detection");
                Render(main, "main");
                FirstRunChecks.Run(Render);
                TestFaders(main, state, sessions, library);
                var mute = new MainWindow(library) { Width = 990, Height = 750 };
                mute.ShowReading(state);
                mute.SelectPad(Pad.LineIn);
                Logic.Verify(mute.TargetChoice.SelectedIndex == 1 && mute.Hardware.IsChecked == true,
                    "LINE IN on deck targets browser and USB");
                Render(mute, "mute");
                var narrow = new MainWindow(library, closeToTray: true);
                Logic.Verify((string)narrow.WindowButtons.CloseButton.ToolTip == "Скрыть в трей" &&
                    (string)main.WindowButtons.CloseButton.ToolTip == "Закрыть", "title bar explains the selected close action");
                narrow.Width = narrow.MinWidth;
                narrow.Height = narrow.MinHeight;
                narrow.ProfileName.Text = new string('Ш', 28);
                Render(narrow, "narrow");
                FirstRunChecks.VerifyFooter(narrow, narrow.Summary);
                var title = narrow.TitleBar;
                var tabEnd = narrow.AppsButton.TranslatePoint(new Point(narrow.AppsButton.ActualWidth, 0), title).X;
                var profileStart = narrow.Profiles.TranslatePoint(new Point(), title).X;
                var buttonsEnd = narrow.WindowButtons.TranslatePoint(new Point(narrow.WindowButtons.ActualWidth, 0), title).X;
                Logic.Verify(profileStart - tabEnd >= 64 && buttonsEnd <= title.ActualWidth + 1 &&
                    narrow.ProfileName.ActualWidth > 100 && narrow.WindowButtons.ShowMinimize,
                    "Long profile leaves room to drag the smallest window and keeps caption buttons visible");
                Logic.Verify(!WindowChrome.GetIsHitTestVisibleInChrome(title)
                    && WindowChrome.GetIsHitTestVisibleInChrome(narrow.MixerTab)
                    && WindowChrome.GetIsHitTestVisibleInChrome(narrow.Profiles)
                    && WindowChrome.GetIsHitTestVisibleInChrome(narrow.WindowButtons.SizeButton),
                    "Title bar drags outside clickable controls");
                var panelReading = state with
                {
                    Extension = new DeckReport(11, 8, 0, 74, new PanelState(23, 4, 5, false)),
                    Message = Sc3Mixer.Localization.Tr("PanelFaders"),
                    Generation = 3,
                    SampledAt = Environment.TickCount64
                };
                var k3 = panelReading with
                {
                    Extension = panelReading.Extension! with { Jacks = new(15, 17, 8, 13, 15, 6) },
                    Message = Sc3Mixer.Localization.Tr("K3Held")
                };
                var feedback = new MainWindow(library);
                feedback.ShowReading(panelReading);
                string originalNotice = feedback.Notice.Text;
                feedback.ShowReading(panelReading with { Extension = panelReading.Extension! with { Key = 13, Sequence = 9 } });
                Logic.Verify(feedback.RecentAction.Text.Contains("CUSTOM D") && feedback.Notice.Text == originalNotice &&
                    feedback.PadChoice.SelectedIndex == (int)Pad.C, "Hardware feedback leaves the selected binding intact");
                ActionChecks.Preview(library, k3, sessions, Render);
                Render(MasterMuteCheck.Preview(library, k3, sessions), "master-mute");
                var fx = new MainWindow(library);
                fx.ShowReading(state);
                void ClickPad(Pad pad, bool right = false)
                {
                    var key = fx.ConsoleDeck.Face.Children.OfType<System.Windows.Controls.Button>()
                        .Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == Sc3Mixer.Binding.Names[(int)pad]);
                    if (right)
                        key.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
                        { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
                    else key.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                }
                foreach (var pad in new[] { Pad.Power, Pad.Electric, Pad.Voice, Pad.Lights }) ClickPad(pad);
                ClickPad(Pad.Voice, right: true);
                Logic.Verify(!fx.TryAction.IsEnabled && fx.AssignmentPanel.Visibility == Visibility.Collapsed
                    && fx.ResetKey.Visibility == Visibility.Collapsed && fx.TakeNative() == null, "Button-only reports for native keys show information only");
                fx.ShowReading(panelReading with { SampledAt = Environment.TickCount64 });
                foreach (Pad pad in Enum.GetValues<Pad>())
                {
                    fx.PadChoice.SelectedIndex = (int)pad;
                    Logic.Verify(fx.TakeNative() == null && (fx.AssignmentPanel.Visibility == Visibility.Visible) == Binding.Assignable(pad),
                        "Selection without running command: " + pad);
                }
                ClickPad(Pad.C, right: true);
                Logic.Verify(fx.PadChoice.SelectedIndex == (int)Pad.C && fx.ActionChoice.SelectedIndex == (int)Operation.PlayPause,
                    "Right-click selects the binding without playback");
                fx.ShowReading(panelReading with { SampledAt = Environment.TickCount64 });
                ClickPad(Pad.Voice);
                var action = fx.TakeNative();
                Logic.Verify(action?.Encode(panelReading.Extension, 3, 0, Environment.TickCount64) is [3, 0x4b, 0x32, 0x78, 0x16]
                    && fx.TakeNative() == null && !fx.TryAction.IsEnabled, "Panel on-screen voice click to one packet");
                fx.ShowReading(panelReading with
                {
                    SampledAt = Environment.TickCount64,
                    Extension = panelReading.Extension! with { Panel = new(24, 4, 5, false) }
                });
                Logic.Verify(fx.PanelValue.Text == "Monster" && fx.TryAction.IsEnabled, "Panel panel follows device response");
                fx.ShowReading(panelReading with { SampledAt = Environment.TickCount64 });
                fx.SelectPad(Pad.Voice);
                Logic.Verify(fx.PanelValue.Text == "Robot" && fx.TryAction.IsEnabled &&
                    fx.EffectOff.Visibility == Visibility.Visible, "Panel native voice panel reads state");
                Render(fx, "native");
                foreach (var (pad, mode, off) in new[] { (Pad.Voice, 23, 0x79), (Pad.Electric, 28, 0x7a) })
                {
                    var active = panelReading with { Extension = panelReading.Extension! with { Panel = new((byte)mode, 4, 5, false) } };
                    fx.ShowReading(active with { SampledAt = Environment.TickCount64 });
                    ClickPad(pad == Pad.Voice ? Pad.Electric : Pad.Voice, right: true);
                    ClickPad(Pad.Lights, right: true);
                    ClickPad(Pad.Power, right: true);
                    Logic.Verify(fx.TakeNative() == null, "Right-click leaves other effects, lights and power alone");
                    ClickPad(pad, right: true);
                    var command = fx.TakeNative();
                    ClickPad(pad, right: true);
                    Logic.Verify(command?.Encode(active.Extension, 3, 0, Environment.TickCount64) is [3, 0x4b, 0x32, var op, 0x16]
                        && op == off && fx.TakeNative() == null && !fx.TryAction.IsEnabled, pad + " right-click sends one off packet");
                    fx.ShowReading(panelReading with
                    {
                        SampledAt = Environment.TickCount64,
                        Extension = panelReading.Extension! with { Panel = new(0, 4, 5, false) }
                    });
                    ClickPad(pad, right: true);
                    Logic.Verify(fx.TakeNative() == null && fx.PanelValue.Text == "Выключено" && fx.TryAction.IsEnabled &&
                        fx.EffectOff.Visibility == Visibility.Collapsed, pad + " right-click while off stays off");
                }
                var tones = new MainWindow(library);
                string[] expected = ["A", "Bb", "B", "C", "Db", "D", "Ab", "G", "Gb", "F", "E", "Eb"];
                for (byte note = 0; note < expected.Length; note++)
                {
                    string label = expected[note];
                    tones.ShowReading(panelReading with
                    {
                        SampledAt = Environment.TickCount64,
                        Extension = panelReading.Extension! with { Panel = new(28, note, 1, false) }
                    });
                    tones.SelectPad(Pad.Electric);
                    var dot = tones.ConsoleDeck.Face.Children.OfType<System.Windows.Controls.Border>()
                        .Single(b => b.Width == 5.4 && b.Background == Brushes.White);
                    var printed = tones.ConsoleDeck.Face.Children.OfType<System.Windows.Controls.TextBlock>()
                        .Single(t => t.Text == label && System.Windows.Controls.Canvas.GetTop(t) == (note < 6 ? 122 : 214));
                    Logic.Verify(tones.PanelValue.Text == "Тональность " + label &&
                        System.Windows.Controls.Canvas.GetTop(dot) == (note < 6 ? 116 : 231) &&
                        Math.Abs(System.Windows.Controls.Canvas.GetLeft(dot) + dot.Width / 2 - (25 + 143d * (note % 6 + .5) / 6)) < .01 &&
                        Math.Abs(System.Windows.Controls.Canvas.GetLeft(dot) + dot.Width / 2 -
                            System.Windows.Controls.Canvas.GetLeft(printed) - printed.Width / 2) < .01,
                        "Panel ELECTRIC panel light and label " + note + " = " + label);
                }
                tones.ShowReading(panelReading with
                {
                    SampledAt = Environment.TickCount64,
                    Extension = panelReading.Extension! with { Panel = new(28, 10, 1, false) }
                });
                Render(tones, "electric");
                var power = new PowerWindow(panelReading);
                Logic.Verify(power.ResizeMode == ResizeMode.NoResize &&
                    WindowChrome.GetWindowChrome(power).ResizeBorderThickness == new Thickness(0),
                    "Power confirmation keeps its fixed size");
                Logic.Verify(power.Cancel.IsDefault && power.Cancel.IsCancel && !power.Accept.IsDefault &&
                    !power.Accept.IsEnabled, "48V defaults to Cancel");
                power.Confirm.IsChecked = true;
                Logic.Verify(power.Accept.IsEnabled, "explicit equipment acknowledgement");
                power.Update(Reading.Offline("disconnected"));
                power.Update(panelReading);
                Logic.Verify(!power.Accept.IsEnabled && !power.Confirm.IsEnabled, "48V dialog invalidated across disconnect");
                Render(new PowerWindow(panelReading), "power");
                var mix = new MainWindow(library);
                mix.MixerTab.IsChecked = true;
                mix.ShowReading(k3);
                mix.ShowSnapshot(sessions);
                var musicCard = (ChannelCard)mix.Cards.Children[2];
                int TicksOn() => musicCard.Ticks.Children.Cast<Grid>().Count(g => ((Border)g.Children[0]).Height > 2);
                mix.DeckLights.IsChecked = false;
                musicCard.Meter(8);
                Logic.Verify(TicksOn() == 8 && mix.DeckLights.Visibility == Visibility.Collapsed,
                    "the Mixer tab retains animated ticks and hides the Deck control");
                musicCard.Meter(6);
                Logic.Verify(TicksOn() == 6 && musicCard.Level.Value == 48 && musicCard.Percent.Text == "48%",
                    "mixer meters still follow the audio with a static Deck");
                Render(mix, "mix");
                string[] apps = ["game.exe", "brave.exe", "Spotify.exe"];
                var edit = new EditWindow(profile, 2, apps, ["game.exe"], ["AIMP.exe", "msedge.exe"]);
                edit.Update(state);
                Render(edit, "edit");
                TestEditor(edit, profile, apps);
                FolderChecks.Preview(profile, Render);
                var master = new EditWindow(profile, 1, apps, [], []) { Width = 896 };
                master.Update(k3);
                master.Target.SelectedIndex = 1;
                var configured = master.BuildProfile(80);
                Logic.Verify(master.AppPicker.Visibility == Visibility.Collapsed && master.MasterInfo.Visibility == Visibility.Visible &&
                    configured.Channels[1] is { Master: true, Limit: 80, Caption: "Система", Title: "Браузеры" } && configured.Match("brave.exe", "") == -1,
                    "master selection hides application controls and keeps the fader and limit");
                Render(master, "master-channel");
                master.Target.SelectedIndex = 0;
                Logic.Verify(master.BuildProfile(80).Match("brave.exe", "") == 1, "back to apps restores previous channel");
                var masterMixer = new MainWindow(library.Update(configured));
                masterMixer.MixerTab.IsChecked = true;
                masterMixer.ShowReading(k3);
                var output = sessions.Strips.ToArray();
                output[1] = new(53, [], false, OutputName: "Наушники (USB Audio)");
                masterMixer.ShowSnapshot(sessions with { Strips = output });
                var card = (ChannelCard)masterMixer.Cards.Children[1];
                Logic.Verify(card.Mute.IsEnabled && card.Level.IsEnabled && card.Activity.Text == output[1].OutputName && card.Level.Value == 53,
                    "Windows master displays default device and enables controls without a session");
                Render(masterMixer, "master-mix");
                output[1] = new(null, [], false);
                masterMixer.ShowSnapshot(sessions with { Strips = output });
                Logic.Verify(!card.Mute.IsEnabled && !card.Level.IsEnabled, "master disabled without output");
                LightingChecks.Preview(k3, Render);
                FaderChoiceChecks.Run(profile, k3, Render);
                MixerPositionChecks.Run(library, k3, Render);
                var monitor = new MonitorWindow();
                monitor.Update(k3);
                Render(monitor, "monitor");
                Render(new ProfileWindow(library), "profiles");
                Render(new RoutingWindow(profile, apps, []), "routes");
                var settings = new SettingsWindow(profile);
                settings.Update(k3);
                var updates = new SettingsWindow(profile);
                updates.UpdatesPage.IsChecked = true;
                Render(updates, "settings-updates");
                var transfer = new SettingsWindow(profile);
                transfer.BackupPage.IsChecked = true;
                Render(transfer, "settings-transfer");
                Render(settings, "settings");
                Logic.Verify(((RadioButton)settings.Themes.Children[0]).IsChecked == true,
                    "separate settings windows cannot clear the selected theme");
                Logic.Verify(settings.ProjectNotice.Visibility == Visibility.Visible,
                    "the project notice is visible in the settings footer");
                settings.SaveError.Text = "Save failed";
                Logic.Verify(settings.ProjectNotice.Visibility == Visibility.Collapsed &&
                    settings.SaveError.Visibility == Visibility.Visible, "a save error takes priority over the project notice");
                settings.SaveError.Text = "";
                Logic.Verify(settings.ProjectNotice.Visibility == Visibility.Visible,
                    "clearing an error restores the independent project notice");
                for (int i = 0; i < Appearance.Options.Length; i++)
                {
                    var palette = Appearance.Options[i];
                    ((System.Windows.Controls.RadioButton)settings.Themes.Children[i]).IsChecked = true;
                    Logic.Verify(Appearance.Current == palette && ((SolidColorBrush)main.Background).Color == Palette.Paint(palette.Canvas).Color,
                        "Live theme preview on existing main window: " + palette.Title);
                    var themed = new MainWindow(library);
                    themed.ShowReading(k3 with { SampledAt = Environment.TickCount64, Extension = k3.Extension! with { Panel = new(11, 4, 1, false) } });
                    themed.ShowSnapshot(sessions);
                    themed.ShowMeters([0, 5, 8, 0]);
                    Render(themed, palette.Id);
                    var themedMixer = new MainWindow(library);
                    themedMixer.ShowReading(k3);
                    themedMixer.MixerTab.IsChecked = true;
                    themedMixer.ShowSnapshot(sessions);
                    var music = (ChannelCard)themedMixer.Cards.Children[2];
                    Logic.Verify(((SolidColorBrush)music.Percent.Foreground).Color == Palette.Paint(palette.Channels[2]).Color
                        && ((ChannelCard)themedMixer.Cards.Children[3]).Activity.Text == "Без звука",
                        "Channel colors and mute state: " + palette.Title);
                    Render(themedMixer, palette.Id + "-mix");
                    Render(new SettingsWindow(), palette.Id + "-settings");
                    Render(new EditWindow(profile, 1, apps, [], ["chrome.exe"]), palette.Id + "-edit");
                    Render(new RoutingWindow(profile, apps, []), palette.Id + "-routes");
                }
                settings.Close();
                Logic.Verify(Appearance.Current == Appearance.Options[0], "Cancel restores previous theme");
                string pref = Path.GetFullPath(".build/check-theme.txt");
                Appearance.Save(pref, Appearance.Options[1]);
                Logic.Verify(Appearance.Load(pref) == Appearance.Options[1], "Preference survives restart independently of audio profiles");
                File.WriteAllText(pref, "unknown");
                Logic.Verify(Appearance.Load(pref) == Appearance.Options[0], "Unknown theme falls back safely");
                LanguageChecks.Run(k3, sessions, Render);
                app.Shutdown();
            }
            catch (Exception ex) { failure = ex; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (failure != null)
        {
            Console.Error.WriteLine(failure);
            Environment.ExitCode = 1;
        }
    }

    private static void TestFaders(MainWindow main, Reading reading, Snapshot sessions, Library library)
    {
        var sliders = main.ConsoleDeck.Face.Children.OfType<System.Windows.Controls.Slider>().ToArray();
        bool Editable(params bool[] expected) => sliders.Select(s => s.IsEnabled).SequenceEqual(expected);
        Logic.Verify(sliders.Length == 4 && Editable(false, false, false, false) &&
            main.Cards.Children.OfType<ChannelCard>().All(c => c.Level.IsEnabled) &&
            Math.Abs(sliders[2].Value - 24 * 100d / 31) < 0.001, "USB faders are read-only and show hardware positions while the mixer remains editable");
        var labels = main.ConsoleDeck.Face.Children.OfType<System.Windows.Controls.TextBlock>()
            .Where(t => ChannelCard.Slots.Contains(t.Text)).ToArray();
        Logic.Verify(labels.Length == 4 && sliders.All(s => System.Windows.Controls.Canvas.GetTop(s) + s.Height <
            labels.Min(System.Windows.Controls.Canvas.GetTop)), "even at zero no deck handle overlaps its label");
        var guard = main.ConsoleDeck.Face.Children.OfType<System.Windows.Controls.Border>()
            .First(b => b.Width == sliders[0].Width && b.Height == sliders[0].Height);
        var deck = new Deck();
        deck.Present(library.Current);
        deck.UpdatePositions(library.Current, reading, sessions);
        int right = -1;
        deck.Edit += i => right = i;
        var target = deck.Face.Children.OfType<System.Windows.Controls.Border>().First(b => b.Width == sliders[0].Width && b.Height == sliders[0].Height);
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
        { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
        Logic.Verify(guard.Visibility == Visibility.Visible && right == 0, "locked fader still opens channel settings on right-click");
        main.ShowReading(Reading.Offline("offline"));
        Logic.Verify(Editable(true, true, true, true) && sliders[2].Value == 48 && guard.Visibility == Visibility.Collapsed,
            "disconnect unlocks and restores Windows levels");
        main.ShowReading(Reading.Decode(null, [10], false));
        Logic.Verify(Editable(true, false, true, true), "only LINE IN locked on stock");
        main.ShowReading(reading);
        Logic.Verify(Editable(false, false, false, false), "reconnect locks physical faders again");
        main.ConsoleDeck.UpdatePositions(library.Current with { LockDeck = false }, reading, sessions);
        Logic.Verify(Editable(true, true, true, true), "user may unlock the deck");
        main.ConsoleDeck.UpdatePositions(library.Profiles["Наушники в SC3"], reading, sessions);
        Logic.Verify(Editable(false, false, true, false), "unassigned hardware channel stays screen-editable");
        var prefs = new SettingsWindow(library.Current);
        prefs.Update(reading);
        Logic.Verify(prefs.Launch == new LaunchOptions(false, false), "login and close-to-tray are opt-in");
        prefs.CloseToTray.IsChecked = true;
        Logic.Verify(prefs.Launch == new LaunchOptions(false, true) && prefs.Result == library.Current,
            "changing the close action leaves startup, channels and jack holds untouched");
        prefs.AutoStart.IsChecked = true;
        prefs.CloseToTray.IsChecked = false;
        Logic.Verify(prefs.Launch == new LaunchOptions(true, false) && prefs.Result == library.Current,
            "changing login alone leaves the profile and close action untouched");
        prefs.AutoStart.IsChecked = false;
        var limited = new SettingsWindow(library.Current, launch: new LaunchOptions(null, true)) { Height = 640 };
        Logic.Verify(!limited.AutoStart.IsEnabled && limited.CloseToTray.IsEnabled && limited.Launch == new LaunchOptions(null, true),
            "an unavailable startup entry does not block the rest of the settings");
        Render(limited, "settings-small");
        Logic.Verify(limited.GeneralView.ScrollableHeight == 0, "general settings fit a 640-pixel window");
        Logic.Verify(prefs.SourceChoice.Items.Cast<string>().SequenceEqual(
            ["Авто (рекомендуется)", "Все 4 фейдера", "Только фейдер LINE IN", "Без управления с пульта"]),
            "input modes have descriptive labels");
        var autoText = prefs.SourceDescription.Text;
        prefs.SourceChoice.SelectedIndex = 1;
        prefs.Update(Reading.Decode(null, [10], false));
        Logic.Verify(prefs.Result.Mode == SourceMode.Four && prefs.SourceDescription.Text != autoText &&
            prefs.SourceStatus.Text.Contains("только LINE IN"), "four-fader description and stock device warning");
        prefs.SourceChoice.SelectedIndex = 2;
        Logic.Verify(prefs.Result.Mode == SourceMode.LineIn && prefs.SourceDescription.Text.Contains("LINE IN") &&
            prefs.SourceStatus.Text.Contains(library.Current.Channels.Single(c => c.Slot == 3).Title), "LINE IN shows its channel");
        prefs.SourceChoice.SelectedIndex = 3;
        Logic.Verify(prefs.Result.Mode == SourceMode.Screen && !prefs.LockDeck.IsEnabled, "settings apply an explicit screen mode");
        var screenText = prefs.SourceDescription.Text;
        var connectedText = prefs.SourceStatus.Text;
        prefs.Update(Reading.Offline("offline"));
        Logic.Verify(screenText.Contains("мышью и горячими клавишами") && prefs.SourceDescription.Text == screenText &&
            prefs.SourceStatus.Text != connectedText, "connection updates leave mode help intact");
        prefs.Update(reading);
        prefs.DeckPage.IsChecked = true;
        Render(prefs, "settings-pc");
        prefs.SourceChoice.SelectedIndex = 0;
        prefs.LockDeck.IsChecked = false;
        Logic.Verify(!prefs.Result.LockDeck && prefs.Result.Mode == SourceMode.Auto &&
            library.Current.LockDeck && prefs.SourceStatus.Text.Contains("четырёх"), "input preferences are staged with live status");
    }

    private static void TestEditor(EditWindow edit, Profile profile, string[] apps)
    {
        static void Click(System.Windows.Controls.Button b) =>
            b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        System.Windows.Controls.Button FirstButton(System.Windows.Controls.ItemsControl items)
        {
            items.UpdateLayout();
            var container = items.ItemContainerGenerator.ContainerFromIndex(0);
            while (container is not System.Windows.Controls.Button) container = VisualTreeHelper.GetChild(container, 0);
            return (System.Windows.Controls.Button)container;
        }
        Logic.Verify((string)edit.Category.SelectedItem == "Музыка" && edit.Results.Items.Count >= 5,
            "music editor opens on a suggested category");
        edit.Search.Text = "Firefox";
        Logic.Verify(edit.Results.Items.Count == 1 && edit.Category.SelectedIndex == 0, "typing searches outside the suggested category");
        Click(FirstButton(edit.Results));
        Logic.Verify(edit.BuildProfile(100).Match("firefox.exe", "") == 2, "clicking a catalog entry adds the application");
        edit.Search.Text = "brave";
        Click(FirstButton(edit.Results));
        Logic.Verify(edit.BuildProfile(100).Match("brave.exe", "") == 2 && profile.Match("brave.exe", "") == 1,
            "move button keeps edits local until saved");
        Click(FirstButton(edit.Results));
        Logic.Verify(edit.BuildProfile(100).Match("brave.exe", "") == 1, "second click undoes a move");
        Click(FirstButton(edit.SelectedList));
        Logic.Verify(edit.BuildProfile(100).Match("Spotify.exe", "") == -1, "remove a selected app across searches");
        edit.Search.Text = "customtool.exe, another";
        Click(edit.Manual);
        Logic.Verify(edit.BuildProfile(79).Match("ANOTHER.exe", "") == 2 &&
            edit.BuildProfile(79).Match("customtool.EXE", "") == 2 && edit.BuildProfile(79).Channels[2].Limit == 79,
            "advanced manual EXE entry and limits are preserved");
        edit.Category.SelectedItem = AppSelection.Sessions;
        edit.RefreshApps(["fresh.exe"], []);
        Logic.Verify(edit.Results.Items.Count == 1 && edit.Results.Items[0] is AppRow { App.Exe: "fresh.exe" },
            "audio sessions refresh in the open picker");
        edit.Category.SelectedItem = "Браузеры";
        Click(edit.Bulk);
        Logic.Verify(edit.BuildProfile(100).Match("chrome.exe", "") == 2 && edit.BuildProfile(100).Match("brave.exe", "") == 1,
            "bulk-add never moves existing assignments");
        Render(new EditWindow(profile, 3, apps, [], []) { Width = 780, Height = 480 }, "edit-small");
    }

    private static void Render(Window window, string name)
    {
        // The title bar now lives inside the window content.
        int w = (int)(window.Width - window.BorderThickness.Left - window.BorderThickness.Right);
        int h = (int)(window.Height - window.BorderThickness.Top - window.BorderThickness.Bottom);
        var root = window.Content as FrameworkElement ?? throw new InvalidOperationException($"Missing preview content for {name}");
        window.Content = null;
        var holder = new System.Windows.Controls.Border
        { Background = window.Background, Child = root, Width = w, Height = h };
        System.Windows.Documents.TextElement.SetForeground(holder, window.Foreground);
        System.Windows.Documents.TextElement.SetFontSize(holder, window.FontSize);
        System.Windows.Documents.TextElement.SetFontFamily(holder, window.FontFamily);
        holder.Measure(new Size(w, h));
        holder.Arrange(new Rect(0, 0, w, h));
        holder.UpdateLayout();
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(holder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        System.IO.Directory.CreateDirectory(".build");
        using var output = System.IO.File.Create($".build/{name}.png");
        encoder.Save(output);
        Console.WriteLine($"UI: {name}");
    }
}
