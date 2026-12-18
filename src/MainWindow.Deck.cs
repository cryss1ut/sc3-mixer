using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sc3Mixer;

public partial class MainWindow
{
    private readonly Hotkeys hotkeys;
    private readonly SwitchEdge micEdge = new(), lineEdge = new();
    private readonly DeckSync sync = new();
    private volatile int indicators = -1, holdMask;
    private long uiAlive;

    private int CurrentIndicators() =>
        Environment.TickCount64 - Volatile.Read(ref uiAlive) < 500 ? indicators : -1;

    private void UpdateLamps()
    {
        holdMask = Profile.HoldMask;
        indicators = DeckSync.Lights(Profile, snapshot);
        ConsoleDeck.ShowMute(Profile, snapshot);
        RenderLights();
    }
    private readonly TextBlock[] titles = new TextBlock[4], numbers = new TextBlock[4], subtitles = new TextBlock[4];
    private readonly Border[,] bars = new Border[4, 11];
    private readonly int[] lastPeaks = [-1, -1, -1, -1];
    private readonly Button[] strips = new Button[4];
    private readonly System.Windows.Threading.DispatcherTimer actionTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private Pad selected = Pad.C;
    private bool filling;

    private void PrepareDeck()
    {
        ConsoleDeck.Press += (pad, rightClick) =>
        {
            SelectPad(pad);
            if (rightClick)
            {
                if (pad is Pad.Electric or Pad.Voice && panel?.Active(pad) == true)
                    PressNative(off: true);
                return;
            }
            if (Binding.Assignable(pad)) Trigger(pad, "Deck");
            else PressNative(false);
        };
        ConsoleDeck.Edit += Edit;
        ConsoleDeck.Volume += mixer.SetLevel;
        PreviewKeyDown += (_, e) => { if (Media.OwnChord) e.Handled = true; };
        ActionChoice.ItemsSource = Binding.Actions;
        KeyChoice.ItemsSource = Binding.Keys.Select(Binding.Shortcut).ToArray();
        PadChoice.ItemsSource = Binding.Names;
        actionTimer.Tick += (_, _) => { RecentAction.Text = ""; actionTimer.Stop(); };
        Closed += (_, _) => actionTimer.Stop();

        for (int i = 0; i < 4; i++)
        {
            int position = i;
            var stack = new StackPanel();
            var slot = new DockPanel();
            var icon = new TextBlock
            {
                Text = "\uE70F",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontWeight = FontWeights.Normal,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            };
            icon.SetResourceReference(ForegroundProperty, "Hint");
            DockPanel.SetDock(icon, Dock.Right);
            slot.Children.Add(icon);
            var physical = new TextBlock { Text = ChannelCard.Slots[Binding.PhysicalOrder[i]], FontSize = 12 };
            physical.SetResourceReference(ForegroundProperty, "Channel" + i);
            slot.Children.Add(physical);
            stack.Children.Add(slot);
            var row = new DockPanel { Margin = new(0, 5, 0, 1) };
            numbers[i] = new TextBlock { FontSize = 15, Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(numbers[i], Dock.Right);
            row.Children.Add(numbers[i]);
            titles[i] = new TextBlock { FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis };
            row.Children.Add(titles[i]);
            stack.Children.Add(row);
            subtitles[i] = new TextBlock
            {
                FontSize = 13,
                Margin = new(0, 0, 0, 11),
                FontWeight = FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subtitles[i].SetResourceReference(ForegroundProperty, "Hint");
            stack.Children.Add(subtitles[i]);
            var meter = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            for (int j = 0; j < 11; j++)
            {
                bars[i, j] = new Border { Margin = new(0, 0, 2, 0), Height = 4, CornerRadius = new(2) };
                meter.Children.Add(bars[i, j]);
            }
            stack.Children.Add(meter);
            strips[i] = new Button { Content = stack, Margin = new(4, 0, 4, 0), Padding = new(14, 12, 14, 14) };
            strips[i].SetResourceReference(BackgroundProperty, "Surface");
            strips[i].SizeChanged += (_, _) => stack.Width = Math.Max(20, strips[position].ActualWidth - 28);
            strips[i].Click += (_, _) => Edit(ChannelIndex(position));
            Summary.Children.Add(strips[i]);
        }
    }

    private void PadChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && PadChoice.SelectedIndex >= 0) SelectPad((Pad)PadChoice.SelectedIndex);
    }

    private int ChannelIndex(int position) => Array.FindIndex(Profile.Channels, c => c.Slot == Binding.PhysicalOrder[position]);

    private void ResetDeck()
    {
        CancelNative();
        micEdge.Reset();
        lineEdge.Reset();
        sync.Reset();
        snapshot = null;
        UpdateLamps();
        ConsoleDeck.Present(Profile);
        RecentAction.Text = "";
        ConsoleDeck.UpdatePositions(Profile, last, snapshot);
        ShowMeters([0, 0, 0, 0]);
        hotkeys.Update(Profile);
        filling = true;
        TargetChoice.ItemsSource = Profile.Channels.Select((c, i) => $"{i + 1}   ·   {c.Caption}").ToArray();
        SelectPad(selected);
    }

    private static readonly Strip EmptyStrip = new(null, [], false);

    private void RefreshChannels()
    {
        var mode = Profile.Mode.Resolve(last.Link);
        for (int i = 0; i < 4; i++)
        {
            int channel = ChannelIndex(i);
            var c = Profile.Channels[channel];
            var s = snapshot?.Strips[channel] ?? EmptyStrip;
            var display = ChannelLevel.Display(s, c, mode, last);
            cards[channel].Refresh(s, display);
            titles[i].Text = c.Caption;
            numbers[i].Text = s.Muted ? "MUTE" : display.Text;
            numbers[i].SetResourceReference(ForegroundProperty, s.Muted ? "Danger" : s.Level == null ? "Hint" : "Ink");
            bool usb = mode.Uses(c);
            string app = AppCatalog.Name(s.Active.FirstOrDefault() ?? c.Apps.FirstOrDefault() ?? "");
            string status = s.SomeMuted ? Tr("PartlyMuted") :
                s.Active.Length > 0 ? (s.Active.Length > 1 ? app + "  +" + (s.Active.Length - 1) : app) :
                c.AutoGames ? Tr("WaitingGame") : app.Length > 0 ? Tr("Waiting") + app :
                c.Folders is { Length: > 0 } ? Tr("FolderLabel") + FolderRule.Name(c.Folders[0]) : Tr("AddApplication");
            if (c.Master) status = s.OutputName == null ? Tr("NoWindowsOutput") : Tr("MasterLevel");
            if (last.Extension?.Jacks is { } jack && jack.Pickup(c.Slot, last.Slots[c.Slot]))
                status = jack.Status(c.Slot, last.Slots[c.Slot]);
            subtitles[i].Text = usb ? status : Tr("ScreenPrefix") + status;
            string hardware = last.Extension?.Jacks is { } levels ? $"\nSC3 · {levels.Status(c.Slot, last.Slots[c.Slot])}" : "";
            if (display.Preview) hardware += "\n" + Tr("FaderPreviewHint");
            strips[i].ToolTip = Tr("EditTooltip", c.Caption, (usb ? ChannelCard.Slots[c.Slot] : Tr("Screen")), subtitles[i].Text, hardware);
            AutomationProperties.SetName(strips[i], Tr("ConfigurePrefix") + c.Caption);
        }
    }

    internal void ShowMeters(int[] peaks)
    {
        lightLevels = peaks;
        UpdateHostLevel();
        lightingEditor?.Meters(peaks, snapshot);
        for (int i = 0; i < 4; i++)
        {
            int ch = ChannelIndex(i);
            int level = MeterSignal.Channel(snapshot, peaks, ch);
            int old = lastPeaks[i];
            if (level == old) continue;
            for (int j = 0; j < 11; j++)
                if (old < 0 || (j < old) != (j < level))
                    bars[i, j].SetResourceReference(Border.BackgroundProperty, j < level ? "Channel" + i : "Edge");
            lastPeaks[i] = level;
        }
    }

    private void ReadButtons(Reading r)
    {
        Volatile.Write(ref uiAlive, Environment.TickCount64);
        ConsoleDeck.UpdatePositions(Profile, r, snapshot);
        if (!Profile.Mode.SupportsDeck() || r.Link != Link.Patched)
        {
            micEdge.Reset();
            lineEdge.Reset();
            sync.Reset();
            return;
        }
        var key = sync.Accept(r);
        if (key is Pad pressed)
        {
            lightPlayer.Press(pressed);
            if (pressed == Pad.Lights && r.Extension?.Zones == true) SuspendZones();
        }
        // A modal dialog suppresses actions, but the physical RGB key still
        // returns lighting control to the device.
        if (paused)
        {
            micEdge.Reset();
            lineEdge.Reset();
            return;
        }
        if (r.Extension != null)
        {
            // Never combine a reported button press with the inferred gain edge.
            micEdge.Reset();
            lineEdge.Reset();
            if (key is Pad.Electric or Pad.Voice or Pad.Lights)
                ConsoleDeck.Flash(key.Value);
            else if (key is Pad id && Profile.Get(id).Action != Operation.None &&
                (id is not (Pad.Mic or Pad.LineIn) || Profile.Get(id).Hardware))
                Trigger(id, "USB");
            return;
        }
        if (micEdge.Accept(r.MicMuted, r.Slots[1], r.Generation)) Physical(Pad.Mic);
        if (lineEdge.Accept(r.LineMuted, r.Slots[3], r.Generation)) Physical(Pad.LineIn);
    }

    private void Physical(Pad pad)
    {
        if (Profile.Get(pad).Hardware) Trigger(pad, "USB");
    }

    internal void SelectPad(Pad pad)
    {
        selected = pad;
        ConsoleDeck.Select(pad);
        filling = true;
        PadChoice.SelectedIndex = (int)pad;
        bool editable = Binding.Assignable(pad);
        ResetKey.Visibility = AssignmentPanel.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        DevicePanel.Visibility = editable ? Visibility.Collapsed : Visibility.Visible;
        EffectOff.Visibility = Visibility.Collapsed;
        if (!editable)
        {
            Notice.Text = "";
            TryAction.ToolTip = null;
            PresentNative();
            filling = false;
            return;
        }
        var binding = Profile.Get(pad);
        ActionChoice.SelectedIndex = (int)binding.Action;
        EditAction.Visibility = binding.Custom ? Visibility.Visible : Visibility.Collapsed;
        ActionSummary.Text = binding.Custom ? binding.Summary(Profile) : "";
        EditAction.ToolTip = ActionSummary.Text + Tr("EditParameters");
        TargetChoice.SelectedIndex = binding.Channel;
        TargetChoice.Visibility = ChannelLabel.Visibility = binding.UsesChannel ? Visibility.Visible : Visibility.Collapsed;
        OutputTarget.Visibility = binding.Action == Operation.ToggleMasterMute ? Visibility.Visible : Visibility.Collapsed;
        KeyChoice.SelectedIndex = Array.IndexOf(Binding.Keys, binding.Key);
        Hardware.Visibility = pad is Pad.Mic or Pad.LineIn ? Visibility.Visible : Visibility.Collapsed;
        Hardware.IsChecked = binding.Hardware;
        bool connected = last.Extension is { Ticks: > 0 } && Profile.Mode.SupportsDeck();
        SourceHint.Text = pad switch
        {
            Pad.Mic or Pad.LineIn when !binding.Hardware => Tr("HardwareOnly"),
            Pad.Mic or Pad.LineIn when !connected => Tr("UsbNeedsFader"),
            <= Pad.D when connected => Tr("RightClickPad"),
            <= Pad.D => Tr("SoftwareOnly"),
            _ when connected => Tr("AlsoNative"),
            _ => Tr("SoftwareOnly")
        };
        TryAction.Content = binding.Action == Operation.None ? Tr("NothingAssigned") : Tr("RunAction");
        TryAction.ToolTip = binding.Describe(Profile);
        TryAction.IsEnabled = binding.Action != Operation.None;
        Notice.Text = binding.Action switch
        {
            Operation.Shortcut => Tr("ShortcutEditHint"),
            Operation.Launch => Tr("ChangeAppHint"),
            Operation.SwitchOutput => Tr("SwitchHint"),
            Operation.Macro => Tr("EditMacroHint"),
            Operation.ToggleMasterMute => Tr("MasterKeepsApps"),
            Operation.PlayPause or Operation.Previous or Operation.Next or Operation.Stop => Tr("ActivePlayer"),
            _ => ""
        };
        RefreshMasterMute();
        CheckKeys();
        filling = false;
    }

    private void RefreshMasterMute()
    {
        if (Profile.Get(selected).Action != Operation.ToggleMasterMute) return;
        var output = snapshot?.Output;
        bool available = output?.Available == true;
        OutputDevice.Text = output?.OutputName ?? (snapshot == null ? Tr("FindingDevice") : Tr("NoOutput"));
        OutputState.Text = !available ? "" : output!.Muted ? Tr("SoundOff") : Tr("SoundOn", output.Level);
        OutputState.SetResourceReference(TextBlock.ForegroundProperty, output?.Muted == true ? "Warning" : "Hint");
        TryAction.IsEnabled = available;
        TryAction.Content = !available ? Tr("OutputUnavailable") : output!.Muted ? Tr("RestoreWindows") : Tr("MuteWindows");
    }

    private void CheckKeys()
    {
        if (hotkeys.Failed.Count != 0)
            Notice.Text = Tr("HotkeyBusy") + string.Join(", ", hotkeys.Failed.Select(p => Binding.Names[(int)p]));
    }

    private void BindingChanged(object sender, RoutedEventArgs e)
    {
        if (!Binding.Assignable(selected) || filling || !IsLoaded || ActionChoice.SelectedIndex < 0 || TargetChoice.SelectedIndex < 0 || KeyChoice.SelectedIndex < 0) return;
        var current = Profile.Get(selected);
        var action = (Operation)ActionChoice.SelectedIndex;
        var next = new Binding(action, TargetChoice.SelectedIndex, Binding.Keys[KeyChoice.SelectedIndex], Hardware.IsChecked == true);
        if (next.Custom && action != current.Action)
        {
            // Let the WPF dropdown release capture before showing a modal editor.
            var pad = selected;
            SelectPad(pad);
            Dispatcher.InvokeAsync(() => { if (!paused && selected == pad && IsVisible) EditCustom(next); });
            return;
        }
        SaveKey(next.Custom ? next with { Steps = current.Steps, Title = current.Title } : next);
    }

    private void EditAssignedAction(object sender, RoutedEventArgs e) => EditCustom(Profile.Get(selected));

    private void EditCustom(Binding binding)
    {
        if (!binding.Custom) return;
        var editor = new ActionWindow(Profile, selected, binding);
        if (Dialog(editor)) SaveKey(editor.Result);
        else SelectPad(selected);
    }

    private void DefaultKey(object sender, RoutedEventArgs e)
    {
        if (!Binding.Assignable(selected)) return;
        var copy = new Dictionary<Pad, Binding>(Profile.Buttons ?? []);
        copy.Remove(selected);
        SaveKey(null, copy);
    }

    private void SaveKey(Binding? binding, Dictionary<Pad, Binding>? reset = null)
    {
        try
        {
            actionRun?.Cancel();
            var profile = binding == null ? Profile with { Buttons = reset } : Profile.Assign(selected, binding);
            var next = library.Update(profile);
            next.Save(ProfileStore.FilePath);
            library = next;
            hotkeys.Update(Profile);
            ConsoleDeck.RefreshKeys(Profile);
            ResetLightingPage(keepDraft: true);
            UpdateLamps();
            SelectPad(selected);
            Notice.Text = Tr("Saved") + library.Selected;
            CheckKeys();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            SelectPad(selected);
            Notice.Text = ex.Message;
        }
    }

    private void ExecutePad(object sender, RoutedEventArgs e)
    {
        if (Binding.Assignable(selected)) Trigger(selected, "Deck");
        else PressNative(false);
    }

    private void Trigger(Pad pad, string source)
    {
        if (!Binding.Assignable(pad) || paused || stop.IsCancellationRequested) return;
        var binding = Profile.Get(pad);
        lightPlayer.Press(pad);
        ConsoleDeck.Flash(pad);
        string label = $"{(source == "Deck" ? Tr("Deck") : source)}   ·   {binding.Describe(Profile)}";
        if (binding.Custom)
        {
            _ = RunCustom(pad, binding);
            return;
        }
        var s = binding.UsesChannel ? snapshot?.Strips[binding.Channel] : null;
        switch (binding.Action)
        {
            case Operation.None:
                label = Tr("AssignAction");
                break;
            case Operation.ToggleMasterMute:
                if (snapshot?.Output?.Available == true) mixer.ToggleMasterMute();
                else label = Tr("NoOutputDevice");
                break;
            case Operation.ToggleMute:
                if (s?.Available == true) mixer.ToggleMute(binding.Channel);
                else label = Profile.Channels[binding.Channel].Master ? Tr("NoOutputDevice") : Tr("NoSession") + Profile.Channels[binding.Channel].Caption;
                break;
            case Operation.Louder:
            case Operation.Quieter:
                if (s?.Level is int level) mixer.SetLevel(binding.Channel, level + (binding.Action == Operation.Louder ? 5 : -5));
                else label = Tr("NoLevel") + Profile.Channels[binding.Channel].Caption;
                break;
            default:
                if (!Media.Send(binding.Action)) label = Tr("MediaRejected");
                break;
        }
        if (source == "Deck") Notice.Text = label;
        else
        {
            RecentAction.Text = Binding.Names[(int)pad] + "   ·   " + label;
            actionTimer.Stop();
            actionTimer.Start();
        }
    }
}
