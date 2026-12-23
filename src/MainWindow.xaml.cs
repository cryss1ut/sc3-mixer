using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Sc3Mixer;

public partial class MainWindow : Window
{
    private Library library;
    private Profile Profile => library.Current;
    private readonly CancellationTokenSource stop = new();
    private readonly Movement movement = new();
    private readonly ChannelCard[] cards = new ChannelCard[4];
    private readonly Mixer mixer;
    private readonly Forms.NotifyIcon tray = new();
    private Reading last = Reading.Offline(Tr("FindingDevice"));
    private Snapshot? snapshot;
    private readonly UpdateHistory usbHistory = new(), audioHistory = new();
    private bool paused;
    private bool closeToTray;
    private bool exitRequested;
    private EditWindow? editor;
    private RoutingWindow? routing;
    private Action<Reading>? inspect;

    internal MainWindow(Library saved, bool closeToTray = false, bool firstRun = false)
    {
        library = saved;
        InitializeComponent();
        DeckLights.IsChecked = Appearance.LoadAnimation(Appearance.AnimationPath);
        TitleBar.SizeChanged += (_, _) =>
        {
            ProfileGlyph.Visibility = TitleBar.ActualWidth < 1040 ? Visibility.Collapsed : Visibility.Visible;
            BrandTitle.Visibility = TitleBar.ActualWidth < 1010 ? Visibility.Collapsed : Visibility.Visible;
        };
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        hotkeys = new Hotkeys(this, pad => Trigger(pad, Tr("Keys")));
        mixer = new Mixer(Profile, s => Dispatcher.InvokeAsync(() => ShowSnapshot(s)),
            message => Dispatcher.InvokeAsync(() => AudioInfo.Text = message), static () => new AudioDevices(), () => snapshot);
        actionHost = new WindowsActionHost(mixer, () => Profile);
        mixer.Meter = (values, volume, outputPeak) => Dispatcher.InvokeAsync(() =>
        {
            meterVolume = volume;
            meterOutputPeak = outputPeak;
            for (int i = 0; i < 4; i++) cards[i].Meter(values[i]);
            ShowMeters(values);
        }, DispatcherPriority.Background);
        IsVisibleChanged += (_, _) => MeterDemand();
        StateChanged += (_, _) => MeterDemand();
        for (int i = 0; i < cards.Length; i++)
        {
            int index = i;
            cards[i] = new ChannelCard(i, v => mixer.SetLevel(index, v), () => Edit(index),
                state => mixer.SetMute(index, state));
            Cards.Children.Add(cards[i]);
        }
        PrepareLighting();
        PrepareDeck();
        RenderProfile();
        if (firstRun) MixerTab.IsChecked = true;
        SetCloseBehavior(closeToTray);
        SourceInitialized += Start;
        Closing += (_, e) =>
        {
            if (!this.closeToTray || exitRequested || !tray.Visible) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => { CancelNative(); stop.Cancel(); hotkeys.Dispose(); tray.Visible = false; tray.Dispose(); };
    }

    private void SetCloseBehavior(bool enabled)
    {
        closeToTray = enabled;
        WindowButtons.CloseButton.ToolTip = enabled ? Tr("HideToTray") : Tr("Close");
    }

    internal void AllowExit() => exitRequested = true;

    private void Start(object? sender, EventArgs args)
    {
        SourceInitialized -= Start;
        hotkeys.Start(Profile);
        CheckKeys();
        tray.Text = "SC3 Mixer";
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        tray.ContextMenuStrip = new Forms.ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add(Tr("OpenMixer"), null, (_, _) => Restore());
        tray.ContextMenuStrip.Items.Add(Tr("Exit"), null, (_, _) =>
        {
            if (paused) { Restore(); return; }
            AllowExit();
            Close();
        });
        tray.DoubleClick += (_, _) => Restore();
        tray.BalloonTipClicked += (_, _) => Restore();
        tray.Visible = true;
        var token = stop.Token;
        var dispatch = new ReadingDispatch(ResetUsbInput, ShowReading);
        _ = Task.Factory.StartNew(() => mixer.Run(token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        _ = Task.Factory.StartNew(() => HidMonitor.Run(
            r => Dispatcher.InvokeAsync(() => dispatch.Receive(r, Environment.TickCount64), DispatcherPriority.Normal), token, CurrentIndicators,
            TakeNative, () => holdMask, () => inspectingUsb, CurrentZoneFrame, () => meterMode, CurrentHostLevel, () => zoneRevision),
            token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void ResetUsbInput()
    {
        movement.Reset();
        micEdge.Reset();
        lineEdge.Reset();
        sync.Reset();
        mixer.ObserveFaders(null);
    }

    internal void Restore()
    {
        if (exitRequested || stop.IsCancellationRequested) return;
        if (paused && OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible) is Window dialog)
        {
            dialog.Activate();
            return;
        }
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void HideToTray(object sender, RoutedEventArgs e) => Hide();

    internal void ShowSnapshot(Snapshot s)
    {
        audioHistory.Received(Environment.TickCount64);
        if (snapshot?.OutputToken != s.OutputToken)
        {
            meterVolume = meterOutputPeak = 0;
            int master = Array.FindIndex(Profile.Channels, c => c.Master);
            if (master >= 0)
            {
                lightLevels = (int[])lightLevels.Clone();
                lightLevels[master] = 0;
                cards[master].Meter(0);
            }
        }
        snapshot = s;
        ShowMeters(lightLevels);
        RefreshMasterMute();
        editor?.RefreshApps(s.Available, s.AutoApps, s.Locations);
        routing?.RefreshApps(s.Available, s.AutoApps, s.Locations);
        UpdateLamps();
        AudioInfo.Text = s.Info;
        RefreshChannels();
        ConsoleDeck.UpdatePositions(Profile, last, snapshot);
    }

    private void RenderProfile(bool sameProfile = false)
    {
        ProfileName.Text = library.Selected;
        Profiles.ToolTip = Tr("ProfilesPrefix") + library.Selected;
        System.Windows.Automation.AutomationProperties.SetName(Profiles, Profiles.ToolTip.ToString());
        for (int i = 0; i < 4; ++i) cards[i].Present(Profile.Channels[i]);
        ResetDeck();
        ResetLights(resume: !sameProfile);
        ResetLightingPage(keepDraft: sameProfile);
        movement.Reset();
        DisplayStatus();
    }

    internal void ShowReading(Reading reading)
    {
        if (reading.Link is Link.Stock or Link.Patched) usbHistory.Received(Environment.TickCount64);
        bool changed = reading.Link != last.Link || last.Message != reading.Message;
        bool switchMode = (reading.Extension is { Ticks: > 0 }) != (last.Extension is { Ticks: > 0 })
            || reading.Extension?.Version != last.Extension?.Version;
        bool levelsChanged = reading.Extension?.Jacks != last.Extension?.Jacks ||
            !reading.Slots.SequenceEqual(last.Slots);
        bool newDevice = reading.Generation != last.Generation;
        if (newDevice || reading.Link != Link.Patched) zoneFrame = null;
        last = reading;
        mixer.ObserveFaders(paused || reading.Link is not (Link.Stock or Link.Patched) ? null : reading);
        ConsoleDeck.Meter(reading.Extension?.Meters, reading.Extension?.Routing, reading.Extension?.HostLevel > 0);
        if (LightingTab.IsChecked == true && lightingEditor != null) lightingEditor.Update(reading);
        else previewPositions.Observe(reading);
        UpdateNative(reading);
        AdvanceStock(reading);
        if (switchMode) SelectPad(selected);
        if (switchMode || newDevice)
        {
            MeterDemand();
            if (reading.Extension?.Zones == true) RenderLights();
        }
        if (changed) DisplayStatus();
        else if (levelsChanged) RefreshChannels();
        ReadButtons(reading);
        if (paused) inspect?.Invoke(reading);
        else movement.Accept(reading, Profile, mixer.SetLevel);
    }

    private void DisplayStatus()
    {
        var mode = Profile.Mode.Resolve(last.Link);
        for (int i = 0; i < cards.Length; ++i) cards[i].ShowSource(Profile.Channels[i], mode);
        RefreshChannels();
        bool connected = last.Link is Link.Stock or Link.Patched;
        bool mismatch = connected && Profile.Mode == SourceMode.Four && mode == SourceMode.Screen;
        StatusLight.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, !connected ? "Hint" : mismatch ? "Warning" : "Online");
        Connection.SetResourceReference(ForegroundProperty, mismatch ? "Warning" : "Hint");
        string source = mode switch
        {
            SourceMode.Four => "",
            SourceMode.LineIn => Profile.Channels.Single(c => c.Slot == 3) is { Enabled: true } line
                ? "   ·   LINE IN → " + line.Caption : Tr("LineDisabled"),
            _ => Tr("ScreenControl")
        };
        Connection.Text = "FIFINE SC3   ·   " + last.Message + source;
        Connection.ToolTip = mismatch ? Tr("AutoForLine")
            : last.Extension?.Jacks != null ? Tr("LevelsInSettings")
            : Tr("HardwareStillWorks");
    }

    private void Apply(Library next)
    {
        bool sameProfile = next.Selected == library.Selected;
        if (!sameProfile && lightingEditor?.HasDraft == true &&
            MessageBox.Show(this, Tr("DiscardLightDraft"), Tr("Lighting"), MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            next.Save(ProfileStore.FilePath);
            library = next;
            mixer.Configure(Profile);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, Tr("ProfileSaveFailed"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RenderProfile(sameProfile);
    }

    private bool Dialog(Window window, Action<Reading>? update = null)
    {
        actionRun?.Cancel();
        paused = true;
        inspect = update;
        try
        {
            window.Owner = this;
            inspect?.Invoke(last);
            return window.ShowDialog() == true;
        }
        finally
        {
            paused = false;
            inspect = null;
            movement.Reset();
        }
    }

    private void Edit(int index)
    {
        var dialog = new EditWindow(Profile, index, snapshot?.Available ?? [], snapshot?.AutoApps ?? [], locations: snapshot?.Locations);
        editor = dialog;
        try
        {
            if (Dialog(dialog, dialog.Update)) Apply(library.Update(dialog.Result));
        }
        finally { editor = null; }
    }

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(Profile, library.Selected, launch: LaunchOptions.Load(),
            saved: library, hasLightDraft: lightingEditor?.HasDraft == true);
        bool saved = Dialog(dialog, dialog.Update);
        if (dialog.PendingUpdate != null) { ExitForUpdate(dialog.PendingUpdate); return; }
        WatchUpdates();
        if (!saved) return;
        if (dialog.Restored is { } restored)
        {
            ActivateRestoredSettings(restored);
            return;
        }
        SetCloseBehavior(dialog.Launch.CloseToTray);
        DeckLights.IsChecked = dialog.AnimateDeck;
        var next = dialog.Result;
        if (next != Profile) Apply(library.Update(next));
        if (dialog.ChosenLanguage != Preference) ChangeLanguage(dialog.ChosenLanguage);
    }

    internal void ActivateRestoredSettings(MixerSettings restored)
    {
        library = restored.Library;
        restored.Palette.Apply();
        if (restored.AnimateDeck is bool animate) DeckLights.IsChecked = animate;
        SetCloseBehavior(restored.CloseToTray);
        mixer.Configure(Profile);
        // Even a profile with the same name can now have different actions and lights.
        RenderProfile();
        if (restored.Language != Preference) ChangeLanguage(restored.Language);
    }

    // Refresh labels without restarting the device monitor or replaying audio commands.
    internal void ChangeLanguage(string preference)
    {
        ApplyLanguage(preference);
        ShowUpdate(available);
        if (tray.ContextMenuStrip is { } menu)
        {
            menu.Items[0].Text = Tr("OpenMixer");
            menu.Items[1].Text = Tr("Exit");
        }
        SetCloseBehavior(closeToTray);
        ResetLightingPage(keepDraft: true);
        Profiles.ToolTip = Tr("ProfilesPrefix") + library.Selected;
        System.Windows.Automation.AutomationProperties.SetName(Profiles, Profiles.ToolTip.ToString());
        filling = true;
        ActionChoice.ItemsSource = Binding.Actions;
        KeyChoice.ItemsSource = Binding.Keys.Select(Binding.Shortcut).ToArray();
        Notice.Text = RecentAction.Text = "";
        ConsoleDeck.Present(Profile);
        for (int i = 0; i < cards.Length; ++i)
            cards[i].Present(Profile.Channels[i]);
        SelectPad(selected);
        CheckKeys();
        DisplayStatus();
        ConsoleDeck.UpdatePositions(Profile, last, snapshot);
        UpdateLamps();
    }

    private void Manage(object sender, RoutedEventArgs e)
    {
        var dialog = new ProfileWindow(library);
        if (Dialog(dialog)) Apply(dialog.Result);
    }

    private void Routing(object sender, RoutedEventArgs e)
    {
        routing = new RoutingWindow(Profile, snapshot?.Available ?? [], snapshot?.AutoApps ?? [], snapshot?.Locations);
        try
        {
            if (Dialog(routing)) Apply(library.Update(routing.Result));
        }
        finally { routing = null; }
    }

    private volatile bool inspectingUsb;

    private void Inspect(object sender, RoutedEventArgs e)
    {
        var dialog = new MonitorWindow();
        void Refresh()
        {
            long now = Environment.TickCount64;
            dialog.Diagnostics(snapshot?.Output, usbHistory.Count(now), audioHistory.Count(now));
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Refresh();
        Refresh();
        timer.Start();
        inspectingUsb = true;
        try { Dialog(dialog, dialog.Update); }
        finally { timer.Stop(); inspectingUsb = false; }
    }
}
