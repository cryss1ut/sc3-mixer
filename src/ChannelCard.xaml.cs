using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace Sc3Mixer;

// A physical position fills a missing display value only. Never put it in a
// Strip or the mixer's pending levels, which would change a future app session.
internal readonly record struct ChannelLevel(double? Value, bool Preview)
{
    internal string Text => Value is double v ? $"{Math.Round(v)}%" : "—";

    internal static ChannelLevel Display(Strip strip, Channel channel, SourceMode mode, Reading reading)
    {
        if (strip.Level.HasValue || strip.Available || channel.Master || !mode.Uses(channel))
            return new(strip.Level, false);

        int slot = channel.Slot, step = reading.Slots[slot];
        if (step is < 0 or > 31 || (reading.Extension?.Jacks is { } jacks && (jacks.Seen & (1 << slot)) == 0))
            return new(null, false);
        return new(step * channel.Limit / 31d, true);
    }
}

public partial class ChannelCard : UserControl
{
    internal static readonly string[] Slots = ["LINE OUT", "MIC", "HEADPHONE", "LINE IN"];
    private string accent = "Accent";
    private int litBars;
    private bool assigned, master;
    private readonly Action<int> set;
    private readonly Action edit;
    private readonly Action<bool> toggle;
    private bool muted;
    private bool syncing;
    private long holdUntil;

    internal ChannelCard(int index, Action<int> set, Action edit, Action<bool> toggle)
    {
        this.set = set;
        this.toggle = toggle;
        this.edit = edit;
        InitializeComponent();
        ConfigureChannel.SizeChanged += (_, _) => UpdateConfigureLabel();
        SetResourceReference(ForegroundProperty, "Ink");
        ChannelNumber.Text = $"0{index + 1}";
        for (int i = 0; i < 11; i++)
        {
            var tick = new Grid();
            foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
            {
                var line = new Border { Height = 2, Width = i % 5 == 0 ? 23 : 12, HorizontalAlignment = side };
                line.SetResourceReference(Border.BackgroundProperty, "Edge");
                tick.Children.Add(line);
            }
            Ticks.Children.Add(tick);
        }
    }

    internal void Meter(int bars)
    {
        if (muted) bars = 0;
        if (bars == litBars) return;
        for (int i = 0; i < 11; i++)
        {
            bool lit = i >= 11 - bars;
            if (lit == (i >= 11 - litBars)) continue;
            var tick = (Grid)Ticks.Children[i];
            foreach (Border line in tick.Children)
            {
                line.SetResourceReference(Border.BackgroundProperty, lit ? accent : "Edge");
                line.Height = lit ? 4 : 2;
            }
        }
        litBars = bars;
    }

    internal void ShowSource(Channel c, SourceMode mode) =>
        Hardware.Text = mode.Uses(c) ? Slots[c.Slot] : Tr("Screen");

    internal void Present(Channel c)
    {
        accent = "Channel" + Array.IndexOf(Binding.PhysicalOrder, c.Slot);
        Level.SetResourceReference(ForegroundProperty, accent);
        ChannelNumber.SetResourceReference(ForegroundProperty, accent);
        Percent.SetResourceReference(ForegroundProperty, accent);
        Heading.Text = c.Caption;
        Heading.ToolTip = c.Caption;
        AutomationProperties.SetName(Level, Tr("VolumeLabel") + c.Caption);
        var names = c.Apps.Select(AppCatalog.Name).ToList();
        if (c.AutoGames) names.Insert(0, Tr("LibraryGames"));
        if (c.Folders is { Length: > 0 }) names.InsertRange(0, c.Folders.Select(f => Tr("FolderLabel") + FolderRule.Name(f)));
        master = c.Master;
        assigned = master || names.Count > 0;
        UpdateConfigureLabel();
        if (master) names = [Tr("MasterVolume")];
        Apps.Text = names.Count switch { 0 => Tr("NoApps"), 1 => names[0], _ => $"{names[0]}  +{names.Count - 1}" };
        Apps.ToolTip = master || c.Folders is not { Length: > 0 } ? string.Join(", ", names)
            : string.Join("\n", c.Folders.Concat(names.Skip(c.Folders.Length)));

        Level.ToolTip = Tr("VolumeCap", c.Limit);
        syncing = true;
        Level.Maximum = c.Limit;
        syncing = false;
        holdUntil = 0;
    }

    private void UpdateConfigureLabel()
    {
        string label = assigned ? Tr("Configure") : Tr("AddApplication");
        ConfigureChannel.Content = !assigned && ConfigureChannel.ActualWidth is > 0 and < 184 ? Tr("Add") : label;
        ConfigureChannel.ToolTip = label;
        AutomationProperties.SetName(ConfigureChannel, $"{label} · {Heading.Text}");
    }

    internal void Refresh(Strip strip, ChannelLevel display)
    {
        if (Level.IsMouseCaptureWithin || Environment.TickCount64 < holdUntil) return;
        syncing = true;
        muted = strip.Muted;
        if (muted || !strip.Available) Meter(0);
        Level.IsEnabled = !master || strip.OutputName != null;
        Mute.IsEnabled = strip.Available;
        Mute.Content = muted ? "\uE74F" : "\uE767";
        Mute.ToolTip = muted ? Tr("Unmute") : strip.SomeMuted ? Tr("MuteRest") : Tr("Mute");
        if (master) Mute.ToolTip = muted ? Tr("UnmuteWindows") : Tr("MuteWindows");
        AutomationProperties.SetName(Mute, $"{Mute.ToolTip} · {Heading.Text}");
        Mute.SetResourceReference(BackgroundProperty, muted ? "Danger" : strip.SomeMuted ? "Warning" : "Raised");
        Mute.SetResourceReference(ForegroundProperty, muted || strip.SomeMuted ? "OnAccent" : "Ink");
        Level.Value = display.Value ?? 0;
        Percent.Text = display.Text;
        Percent.SetResourceReference(ForegroundProperty, display.Preview ? "Hint" : accent);
        string? previewHint = display.Preview ? Tr("FaderPreviewHint") : null;
        Percent.ToolTip = previewHint;
        AutomationProperties.SetHelpText(Level, previewHint ?? "");
        Activity.Text = !assigned ? Tr("Unassigned") : strip.Active.Length == 0
            ? (display.Preview ? Tr("FaderPreview") : strip.Level == null ? Tr("WaitingAudio") : Tr("OnLaunch"))
            : muted ? Tr("Muted") : strip.SomeMuted ? Tr("PartlyMuted") : strip.Mixed ? Tr("MixedLevels") : strip.Active.Length == 1
                ? AppCatalog.Name(strip.Active[0]) : Tr("AppCount", strip.Active.Length);
        Activity.ToolTip = !assigned ? Tr("AssignAppHint")
            : display.Preview ? previewHint
            : strip.Mixed ? Tr("MixedHint")
            : strip.Active.Length == 0 ? Tr("PlayHint")
            : string.Join(", ", strip.Active);
        if (master)
        {
            Activity.Text = strip.OutputName == null ? Tr("NoOutput") : muted ? Tr("Muted") : strip.OutputName;
            Activity.ToolTip = strip.OutputName ?? Tr("ChooseOutput");
        }
        Activity.SetResourceReference(ForegroundProperty, strip.Available ? accent : "Hint");
        syncing = false;
    }

    private void LevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (syncing || !IsLoaded) return;
        int value = (int)Math.Round(e.NewValue);
        Percent.SetResourceReference(ForegroundProperty, accent);
        Percent.Text = $"{value}%";
        holdUntil = Environment.TickCount64 + 110;
        set(value);
    }

    private void Toggle(object sender, RoutedEventArgs e) => toggle(!muted);

    private void Configure(object sender, RoutedEventArgs e) => edit();
}
