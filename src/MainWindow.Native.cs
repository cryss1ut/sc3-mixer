using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sc3Mixer;

public partial class MainWindow
{
    private NativeCommand? outbound, waiting;
    private bool ready;
    private PanelState? panel;

    internal NativeCommand? TakeNative() => Interlocked.Exchange(ref outbound, null);

    private void CancelNative()
    {
        Interlocked.Exchange(ref outbound, null);
        waiting = null;
    }

    private void UpdateNative(Reading r)
    {
        var now = Environment.TickCount64;
        bool active = Profile.Mode.SupportsDeck() && NativeCommand.Ready(r, now);
        var state = r.Extension?.Panel;
        bool refresh = active != ready || panel != state;
        if (state != null && panel != null && panel.Power != state.Power) lightPlayer.Press(Pad.Power);
        ready = active;
        panel = state;
        if (refresh) ConsoleDeck.ShowPanel(panel);

        if (waiting is { } sent)
        {
            bool success = active && sent.Observed(state!);
            if (!active || success || now - sent.Created >= 1800)
            {
                if (selected == sent.Pad)
                    Notice.Text = success ? "SC3   ·   " + state!.Status(sent.Pad)
                        : Tr("NoConfirmation");
                CancelNative();
                refresh = true;
            }
        }
        if (refresh && !Binding.Assignable(selected)) PresentNative();
    }

    private void PresentNative()
    {
        bool power = selected == Pad.Power;
        EditLighting.Visibility = selected == Pad.Lights ? Visibility.Visible : Visibility.Collapsed;
        bool available = ready && Profile.Mode.SupportsDeck() && NativeCommand.Ready(last, Environment.TickCount64);
        var active = panel?.Active(selected) == true;
        PanelValue.Text = panel?.Status(selected) ?? Tr("NoData");
        PanelValue.SetResourceReference(ForegroundProperty, panel == null ? "Hint" : power && active ? "Warning" : "Accent");
        PanelHelp.Text = selected switch
        {
            Pad.Power => Tr("PowerInfo"),
            Pad.Electric => Tr("ElectricInfo"),
            Pad.Voice => Tr("VoiceInfo"),
            _ => Tr("LightInfo")
        };
        PanelLink.Text = last.Extension switch
        {
            null => Tr("RequiresPanel"),
            { Panel: null } => Tr("PhysicalButtonOnly"),
            _ when !Profile.Mode.SupportsDeck() => Tr("SelectAuto"),
            _ when !available => Tr("WaitingForSC3"),
            _ when selected is Pad.Electric or Pad.Voice => Tr("PadOffHint"),
            _ => ""
        };
        TryAction.Content = !available ? Tr("Unavailable") : selected switch
        {
            Pad.Power => active ? Tr("PowerOffPrompt") : Tr("PowerOnPrompt"),
            Pad.Electric => active ? Tr("NextKey") : Tr("EnableElectric"),
            Pad.Voice => active ? Tr("NextVoice") : Tr("EnableVoice"),
            _ => active ? Tr("NextRgb") : Tr("EnableLight")
        };
        TryAction.IsEnabled = EffectOff.IsEnabled = available && waiting == null;
        EffectOff.Visibility = !power && active && available ? Visibility.Visible : Visibility.Collapsed;
        EffectOff.Content = selected == Pad.Lights ? Tr("DisableLight") : Tr("DisableEffect");
    }

    private void NativeOff(object sender, RoutedEventArgs e) => PressNative(true);

    private void PressNative(bool off)
    {
        if (paused || waiting != null || stockSelection != null || stop.IsCancellationRequested) return;
        if (!Profile.Mode.SupportsDeck() || !NativeCommand.Ready(last, Environment.TickCount64))
        {
            ready = false;
            PresentNative();
            return;
        }
        NativeCommand? command;
        if (selected == Pad.Power)
        {
            if (off) return;
            var before = last;
            var warning = new PowerWindow(before);
            bool accepted = Dialog(warning, warning.Update);
            command = NativeCommand.AfterConfirmation(before, last, accepted, Environment.TickCount64);
        }
        else command = NativeCommand.Effect(selected, last, off, Environment.TickCount64);
        if (command == null || stop.IsCancellationRequested)
        {
            Notice.Text = Tr("CommandFailed");
            return;
        }
        if (selected == Pad.Lights && last.Extension?.Zones == true) SuspendZones();
        lightPlayer.Press(selected);
        ConsoleDeck.Flash(selected);
        Notice.Text = Tr("WaitingReply");
        waiting = command;
        Interlocked.Exchange(ref outbound, command);
        PresentNative();
    }
}

internal sealed class PowerWindow : ToolWindow
{
    private readonly Reading before;
    private readonly TextBlock reason = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    internal readonly Button Accept, Cancel;
    internal readonly CheckBox Confirm;
    private bool invalid;

    internal PowerWindow(Reading reading) : base(Tr("PhantomPower"),
        reading.Extension!.Panel!.Power ? Tr("PowerReportedOn")
                                        : Tr("PowerReportedOff"), 538, 395, resizable: false)
    {
        before = reading;
        reason.SetResourceReference(ForegroundProperty, "Warning");
        bool on = before.Extension!.Panel!.Power;
        Add(new TextBlock
        {
            Text = (on ? Tr("PowerOffWarning")
                       : Tr("PowerOnWarning")) +
                   Tr("PowerClickWarning"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 21
        }, Dock.Top);
        Confirm = new CheckBox
        {
            Content = on ? Tr("ConfirmPowerOff") : Tr("ConfirmPowerOn"),
            Margin = new(0, 17, 0, 0)
        };
        Add(Confirm, Dock.Top);
        Body.Children.Add(reason);
        Cancel = Button(Tr("Cancel"), Close);
        Cancel.IsDefault = Cancel.IsCancel = true;
        Buttons.Children.Add(Cancel);
        Accept = Button(on ? Tr("PowerOff") : Tr("PowerOn"), () =>
        {
            if (!invalid && Confirm.IsChecked == true) DialogResult = true;
        });
        Accept.IsEnabled = false;
        Accept.Background = Brushes.LightSalmon;
        Accept.Foreground = Brushes.Black;
        Accept.Margin = new(0);
        Buttons.Children.Add(Accept);
        Confirm.Checked += (_, _) => Accept.IsEnabled = !invalid;
        Confirm.Unchecked += (_, _) => Accept.IsEnabled = false;
        Loaded += (_, _) => Cancel.Focus();
    }

    internal void Update(Reading r)
    {
        if (invalid) return;
        var now = Environment.TickCount64;
        if (NativeCommand.StillValid(before, r, now)) return;
        invalid = true;
        Accept.IsEnabled = Confirm.IsEnabled = false;
        reason.Text = Tr("PowerExpired");
    }
}
