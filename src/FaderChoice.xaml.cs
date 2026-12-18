using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Sc3Mixer;

// A held jack keeps its hardware gain while the same physical fader still reports to Windows.
public partial class FaderChoice : UserControl
{
    private readonly string[] Devices = [Tr("LineOut"), Tr("Microphone"), Tr("Headphones"), Tr("LineIn")];
    private static readonly string[] Icons = ["\uE767", "\uE720", "\uE7F6", "\uE896"];
    private readonly int slot;
    internal bool Hold => WindowsOnly.IsChecked == true;

    internal FaderChoice(Channel channel, bool hold, Action changed)
    {
        InitializeComponent();
        slot = channel.Slot;
        Title.Text = ChannelCard.Slots[slot];
        Symbol.Text = Icons[slot];
        Symbol.SetResourceReference(ForegroundProperty, "Channel" + Array.IndexOf(Binding.PhysicalOrder, slot));
        string device = Devices[slot];
        WindowsOnly.Content = !channel.Enabled ? Tr("NoAction") :
            channel.Master ? Tr("WindowsOnly") : Tr("ChannelOnly", channel.Caption);
        WithDevice.Content = !channel.Enabled ? Tr("DeviceOnly", device) :
            channel.Master ? Tr("WindowsDevice", device) : Tr("ChannelDevice", channel.Caption, device);
        WindowsOnly.ToolTip = Tr("HoldHint");
        WithDevice.ToolTip = Tr("FollowHint", device);
        if (!channel.Enabled)
        {
            WindowsOnly.ToolTip = Tr("DisabledHint", channel.Caption);
            WithDevice.ToolTip = Tr("DeviceHint", device, channel.Caption);
        }
        foreach (var option in new[] { WindowsOnly, WithDevice })
        {
            AutomationProperties.SetName(option, $"{Title.Text} · {option.Content}");
            option.IsChecked = (option == WindowsOnly) == hold;
            option.Checked += (_, _) => changed();
        }
    }

    internal void Present(JackLevels? jacks, int position, bool savedHold, bool showDetails, bool pendingMode)
    {
        bool seen = jacks != null && (jacks.Seen & (1 << slot)) != 0 && position >= 0;
        bool changed = Hold != savedHold || pendingMode;
        string notice = "";
        if (seen)
        {
            int target = jacks!.Level(slot);
            bool pickup = jacks.Pickup(slot, position);
            if (!changed && jacks.IsHeld(slot) != Hold)
                notice = Tr("Unconfirmed");
            else if (!changed && pickup)
                notice = position > target
                    ? Tr("PickupDown", position, target)
                    : Tr("PickupUp", position, target);
            else if (changed && !Hold && jacks.IsHeld(slot) && position != target)
                notice = Tr("PickupAfterSave");
            string state = jacks.IsHeld(slot) ? Tr("LevelHeld") :
                pickup ? Tr("PickupPending") : Tr("LevelFollows");
            Details.Text = Tr("Levels", position, target, state);
        }
        else
        {
            Details.Text = Tr("NoPosition");
            if (jacks != null) notice = Tr("WaitingForPosition");
        }
        Details.Visibility = showDetails ? Visibility.Visible : Visibility.Collapsed;
        Feedback.Text = notice;
        Feedback.Visibility = notice.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(WindowsOnly, $"{WindowsOnly.ToolTip} {notice} {Details.Text}");
        AutomationProperties.SetHelpText(WithDevice, $"{WithDevice.ToolTip} {notice} {Details.Text}");
    }
}
