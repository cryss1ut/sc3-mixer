using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Sc3Mixer;

internal class ToolWindow : Window
{
    protected readonly DockPanel Body = new() { Margin = new Thickness(22, 14, 22, 22) };
    protected readonly StackPanel Buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    protected readonly Brush hint = (Brush)Application.Current.FindResource("Hint");
    protected readonly Brush accent = (Brush)Application.Current.FindResource("Accent");

    protected ToolWindow(string title, string subtitle, double width, double height, bool resizable = true)
    {
        Title = title;
        Width = width;
        Height = height;
        MinWidth = width - 32;
        MinHeight = height - 90;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Style = (Style)Application.Current.FindResource("Shell");
        ShowInTaskbar = false;
        Content = Body;
        var header = new DockPanel();
        var caption = new CaptionButtons { Margin = new(0, 0, -10, 0) };
        if (!resizable)
        {
            ResizeMode = ResizeMode.NoResize;
            caption.SizeButton.Visibility = Visibility.Collapsed;
        }
        DockPanel.SetDock(caption, Dock.Right);
        header.Children.Add(caption);
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 23,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        Add(header, Dock.Top);
        Add(new TextBlock { Text = subtitle, Foreground = hint, TextWrapping = TextWrapping.Wrap, Margin = new(0, 7, 0, 18) }, Dock.Top);
        Add(Buttons, Dock.Bottom);
    }

    protected void Add(UIElement element, Dock dock)
    {
        DockPanel.SetDock(element, dock);
        Body.Children.Add(element);
    }

    protected static Button Button(string text, Action run)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 7, 0), Padding = new(12, 8, 12, 8) };
        b.Click += (_, _) => run();
        return b;
    }

    protected void Actions(string primary, Action apply, bool cancel = true, bool defaultAccept = true)
    {
        if (cancel)
        {
            var back = Button(Tr("Cancel"), Close);
            back.IsCancel = true;
            Buttons.Children.Add(back);
        }
        var accept = Button(primary, apply);
        accept.IsDefault = defaultAccept;
        accept.Background = accent;
        accept.Foreground = (Brush)FindResource("OnAccent");
        accept.Margin = new(0);
        Buttons.Children.Add(accept);
    }
}

internal sealed class ProfileWindow : ToolWindow
{
    private readonly ListBox names = new()
    {
        Margin = new(0, 0, 0, 12),
        Background = Brushes.Transparent,
        Foreground = (Brush)Application.Current.FindResource("Ink"),
        BorderBrush = (Brush)Application.Current.FindResource("Edge"),
        Padding = new(6),
        FontSize = 16
    };
    private readonly TextBox name = new() { MaxLength = 28, Margin = new(0, 4, 0, 10) };
    private readonly Dictionary<string, Profile> profiles;
    internal Library Result { get; private set; }

    internal ProfileWindow(Library saved) : base(Tr("Profiles"),
        Tr("ProfilesHint"), 565, 505)
    {
        profiles = new(saved.Profiles, StringComparer.OrdinalIgnoreCase);
        Result = saved;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 18) };
        tools.Children.Add(Button(Tr("New"), () => Insert(Profile.Default)));
        tools.Children.Add(Button(Tr("Copy"), () => Insert(profiles[Selected])));
        tools.Children.Add(Button(Tr("Rename"), Rename));
        tools.Children.Add(Button(Tr("Delete"), Remove));
        Add(tools, Dock.Bottom);
        Add(name, Dock.Bottom);
        Add(new TextBlock { Text = Tr("ProfileNameHint"), Foreground = hint }, Dock.Bottom);
        Body.Children.Add(names);
        names.SelectionChanged += (_, _) => name.Text = names.SelectedItem as string ?? "";
        Refresh(saved.Selected);
        Actions(Tr("Apply"), () => { Result = new(Selected, profiles); DialogResult = true; });
    }

    private string Selected => (string)names.SelectedItem;
    private void Refresh(string current)
    {
        names.ItemsSource = profiles.Keys.ToList();
        names.SelectedItem = current;
    }
    private bool Valid(string text)
    {
        if (text.Length > 0 && !profiles.ContainsKey(text)) return true;
        MessageBox.Show(this, Tr("UniqueName"), Title);
        name.Focus();
        name.SelectAll();
        return false;
    }
    private void Insert(Profile source)
    {
        string text = name.Text.Trim();
        if (text == Selected)
        {
            int number = 1;
            string prefix = ReferenceEquals(profiles[Selected], source) ? Tr("Copy") : Tr("Profile");
            do { text = $"{prefix} {number++}"; } while (profiles.ContainsKey(text));
        }
        if (!Valid(text)) return;
        profiles.Add(text, source);
        Refresh(text);
    }
    private void Rename()
    {
        string text = name.Text.Trim();
        if (!Valid(text)) return;
        profiles.Add(text, profiles[Selected]);
        profiles.Remove(Selected);
        Refresh(text);
    }
    private void Remove()
    {
        if (profiles.Count == 1) { MessageBox.Show(this, Tr("NeedProfile"), Title); return; }
        if (MessageBox.Show(this, Tr("DeleteProfile", Selected), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        profiles.Remove(Selected);
        Refresh(profiles.Keys.First());
    }
}

internal sealed class RoutingWindow : ToolWindow
{
    private readonly Dictionary<string, int> routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DockPanel Panel, TextBlock Label)> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel rows = new();
    private readonly TextBlock empty;
    private readonly Profile profile;
    private readonly string[] titles;
    internal Profile Result { get; private set; }

    internal RoutingWindow(Profile profile, string[] apps, string[] automatic, SessionPath[]? locations = null)
        : base(Tr("Apps"), Tr("RoutingHint"), 910, 520)
    {
        this.profile = Result = profile;
        titles = profile.Channels.Select(c => c.Master ? Tr("Master") : c.Title).Concat([Tr("Auto"), Tr("Off")]).ToArray();
        var header = Row(Tr("App"), true);
        foreach (var title in titles)
            header.Cells.Children.Add(new TextBlock
            {
                Text = title,
                ToolTip = title,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        header.Panel.Margin = new(0, 0, 17, 8);
        Add(header.Panel, Dock.Top);
        empty = new TextBlock
        {
            Text = Tr("RoutingEmpty"),
            TextWrapping = TextWrapping.Wrap,
            Foreground = hint,
            Margin = new(20, 42, 20, 0),
            TextAlignment = TextAlignment.Center,
            MaxWidth = 490,
            LineHeight = 24
        };
        rows.Children.Add(empty);
        RefreshApps(apps, automatic, locations);
        Body.Children.Add(new ScrollViewer { Content = rows, Margin = new(0, 0, 0, 14), VerticalScrollBarVisibility = ScrollBarVisibility.Visible });
        Actions(Tr("Save"), () => { Result = BuildProfile(); DialogResult = true; });
    }

    internal Profile BuildProfile() => AppRouting.Reassign(profile, routes);

    internal void RefreshApps(string[] apps, string[] automatic, SessionPath[]? locations)
    {
        // Append new rows without replacing focused controls or discarding unsaved edits.
        var active = apps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = profile.Channels.SelectMany(c => c.Apps).Concat(active).Concat(profile.Excluded ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        foreach (string exe in all)
            if (!entries.ContainsKey(exe)) AddApp(exe);
        empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (exe, entry) in entries)
        {
            var (panel, label) = entry;
            label.Foreground = active.Contains(exe) ? accent : hint;
            panel.ToolTip = null;
            if (routes[exe] != AppRouting.Automatic) continue;
            var folders = (locations ?? []).Where(s => s.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))
                .Select(s => FolderRule.Owner(profile.Channels, s.Path)).Where(i => i >= 0).Distinct()
                .Select(i => profile.Channels[i].Caption).ToArray();
            if (folders.Length > 0) panel.ToolTip = Tr("FolderSources") + string.Join(", ", folders);
            else if (automatic.Contains(exe, StringComparer.OrdinalIgnoreCase)) panel.ToolTip = Tr("DetectedGame");
        }
    }

    private void AddApp(string exe)
    {
        int index = AppRouting.Column(profile, exe);
        routes[exe] = index;
        var row = Row(AppCatalog.Name(exe), false, exe);
        row.Panel.Background = entries.Count % 2 == 0 ? (Brush)FindResource("Surface") : Brushes.Transparent;
        for (int i = 0; i < titles.Length; ++i)
        {
            int column = i;
            if (i < 4 && profile.Channels[i].Master)
            {
                row.Cells.Children.Add(new TextBlock
                {
                    Text = "—",
                    Foreground = hint,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Tr("MasterHint")
                });
                continue;
            }
            var cell = new RadioButton
            {
                Style = (Style)FindResource("Route"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsChecked = index == i,
                ToolTip = $"{exe} · {titles[i]}",
                Cursor = System.Windows.Input.Cursors.Hand
            };
            System.Windows.Automation.AutomationProperties.SetName(cell, $"{exe} · {titles[i]}");
            cell.Checked += (_, _) => routes[exe] = column;
            row.Cells.Children.Add(cell);
        }
        entries.Add(exe, (row.Panel, row.Label));
        rows.Children.Add(row.Panel);
    }

    private (DockPanel Panel, UniformGrid Cells, TextBlock Label) Row(string text, bool active, string? exe = null)
    {
        var panel = new DockPanel { Height = 40 };
        var label = new TextBlock
        {
            Text = text,
            ToolTip = exe ?? text,
            Width = 194,
            Padding = new(8, 0, 8, 0),
            Foreground = active ? accent : hint,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        panel.Children.Add(label);
        var cells = new UniformGrid { Rows = 1, Columns = 6 };
        panel.Children.Add(cells);
        return (panel, cells, label);
    }
}

internal sealed class MonitorWindow : ToolWindow
{
    private readonly TextBlock switches = new() { Margin = new(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock deckStatus = new() { Margin = new(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock info = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 10) };
    private readonly ProgressBar[] bars = new ProgressBar[4];
    private readonly TextBlock[] values = new TextBlock[4];

    private readonly TextBlock history = new() { Margin = new(0, 9, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly TextBlock endpoint = new() { Margin = new(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    internal void Diagnostics(Strip? output, int usb, int audio)
    {
        history.Text = Tr("UpdateGaps", usb, audio);
        endpoint.Text = output?.OutputName == null ? Tr("NoOutput") :
            $"{output.OutputName}   ·   {output.Level}%{(output.Muted ? "   ·   Mute" : "")}";
        endpoint.ToolTip = endpoint.Text;
    }

    internal MonitorWindow() : base(Tr("UsbTest"),
        Tr("UsbTestHint"), 588, 556)
    {
        Add(info, Dock.Top);
        Actions(Tr("Done"), Close, false);
        var stack = new StackPanel();
        foreach (int i in Binding.PhysicalOrder)
        {
            var row = new DockPanel { Height = 37 };
            row.Children.Add(new TextBlock { Text = ChannelCard.Slots[i], Width = 108, VerticalAlignment = VerticalAlignment.Center });
            values[i] = new TextBlock { TextAlignment = TextAlignment.Right, Width = 75, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(values[i], Dock.Right);
            row.Children.Add(values[i]);
            bars[i] = new ProgressBar { Height = 11, Maximum = 31, Background = (Brush)FindResource("Edge"), Foreground = accent, BorderThickness = new(0) };
            row.Children.Add(bars[i]);
            stack.Children.Add(row);
        }
        stack.Children.Add(switches);
        stack.Children.Add(deckStatus);
        stack.Children.Add(history);
        stack.Children.Add(endpoint);
        Body.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }
    internal void Update(Reading r)
    {
        info.Text = r.Message;
        static string State(bool? value) => value switch { true => "MUTE", false => Tr("Sound"), _ => Tr("NoReading") };
        switches.Text = $"MIC   ·   {State(r.MicMuted)}        LINE IN   ·   {State(r.LineMuted)}";
        deckStatus.Text = r.Extension is { } ext
            ? $"{ext.Model}   ·   {ext.Sequence}   ·   " +
              (DeckSync.Identify(ext.Key) is Pad pad ? $"{Binding.Names[(int)pad]} ({ext.Key})" : "—") +
              (ext.CustomActive ? "   ·   RGB × 12" : $"   ·   LED {Convert.ToString(ext.Mask, 2).PadLeft(4, '0')}")
            : Tr("NoExtension");
        info.Foreground = r.Link == Link.Patched ? accent : (Brush)FindResource("Warning");
        for (int i = 0; i < 4; i++)
        {
            bars[i].Value = Math.Max(0, r.Slots[i]);
            values[i].Width = r.Extension?.Jacks == null ? 75 : 246;
            values[i].Text = r.Slots[i] < 0 ? "—" : r.Extension?.Jacks is { } jack
                ? $"{r.Slots[i]} / 31   ·   {jack.Status(i, r.Slots[i])}" : $"{r.Slots[i]} / 31";
        }
    }
}
