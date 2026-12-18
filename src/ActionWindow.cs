using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Sc3Mixer;

// The working list contains immutable steps. Cancelling never changes the profile.
internal sealed class ActionWindow : ToolWindow
{
    private readonly Profile profile;
    private readonly Pad pad;
    private readonly Binding original;
    private readonly List<ActionStep> steps;
    private readonly bool macro;
    private readonly TextBox title = new() { MaxLength = 40 };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 10), FontSize = 13 };
    private readonly StackPanel options = new();
    private readonly StackPanel rows = new();
    private readonly TextBlock counter = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    private readonly ScrollViewer stepScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ScrollViewer editorScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Func<OutputChoice[]> listOutputs;
    private readonly Func<string[]> listPrograms;
    private OutputChoice[]? devices;
    private int index;
    private Button? recording;
    private Button? up, down, remove, add;
    private ActionStep Current => steps[index];
    internal Binding Result { get; private set; }

    internal ActionWindow(Profile profile, Pad pad, Binding binding, Func<OutputChoice[]>? outputs = null,
        Func<string[]>? programs = null) :
        base($"{Binding.Names[(int)pad]}   ·   {Binding.Actions[(int)binding.Action]}",
            binding.Action == Operation.Macro ? Tr("MacroIntro")
                : Tr("ActionIntro"),
            binding.Action == Operation.Macro ? 846 : 566, binding.Action == Operation.Macro ? 620 : 510, false)
    {
        this.profile = profile;
        this.pad = pad;
        original = Result = binding;
        macro = binding.Action == Operation.Macro;
        listPrograms = programs ?? InstalledPrograms.Paths;
        listOutputs = outputs ?? OutputSwitch.List;
        steps = binding.Steps?.ToList() ?? [new(macro ? "Shortcut" : binding.Action.ToString())];
        MinHeight = 340;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        Add(error, Dock.Bottom);
        Actions(Tr("Save"), Save);
        if (macro) BuildList();
        editorScroll.Content = options;
        Body.Children.Add(new Border
        {
            Background = (Brush)FindResource("Surface"),
            Padding = new(18, 16, 18, 16),
            CornerRadius = new(15),
            Child = editorScroll
        });
        PreviewKeyDown += OnRecord;
        Deactivated += (_, _) => EndRecording();
        Select(0);
    }

    private TextBlock Label(string text, bool heading = false) => new()
    {
        Text = text,
        Foreground = heading ? (Brush)FindResource("Ink") : hint,
        FontWeight = FontWeights.SemiBold,
        FontSize = heading ? 16 : 13,
        Margin = new(0, options.Children.Count == 0 ? 0 : 14, 0, 7),
        TextWrapping = TextWrapping.Wrap
    };

    private void Hint(string text) => options.Children.Add(new TextBlock
    { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = hint, FontSize = 13, Margin = new(0, 10, 0, 0), LineHeight = 19 });

    private ComboBox Choice(string label, string[] values, int selected, Action<int> change)
    {
        options.Children.Add(Label(label));
        var c = new ComboBox { ItemsSource = values, SelectedIndex = selected };
        if (selected < 0)
        {
            var placeholder = new TextBlock
            {
                Text = values.Length == 0 ? Tr("NoDevices") : Tr("ChooseFromList"),
                Foreground = hint,
                Margin = new(13, 0, 35, 0),
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            var container = new Grid();
            container.Children.Add(c);
            container.Children.Add(placeholder);
            c.IsEnabled = values.Length > 0;
            c.SelectionChanged += (_, _) => placeholder.Visibility = c.SelectedIndex < 0 ? Visibility.Visible : Visibility.Collapsed;
            options.Children.Add(container);
        }
        else options.Children.Add(c);
        AutomationProperties.SetName(c, label);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) change(c.SelectedIndex); };
        return c;
    }

    private void BuildList()
    {
        var left = new DockPanel { Width = 342, Margin = new(0, 0, 20, 0) };
        Add(left, Dock.Left);
        static void Top(DockPanel parent, UIElement item)
        {
            DockPanel.SetDock(item, Dock.Top);
            parent.Children.Add(item);
        }
        Top(left, Label(Tr("MacroName")));
        title.Text = original.Title ?? Tr("NewMacro");
        AutomationProperties.SetName(title, Tr("MacroName"));
        Top(left, title);
        var head = new DockPanel { Margin = new(0, 17, 0, 9) };
        add = Button(Tr("AddStep"), AddStep);
        add.Margin = new(0);
        add.SetResourceReference(ForegroundProperty, "Accent");
        DockPanel.SetDock(add, Dock.Right);
        head.Children.Add(add);
        counter.Foreground = hint;
        head.Children.Add(counter);
        Top(left, head);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 10, 0, 0) };
        DockPanel.SetDock(tools, Dock.Bottom);
        left.Children.Add(tools);
        tools.Children.Add(up = Button(Tr("MoveUp"), () => Move(-1)));
        tools.Children.Add(down = Button(Tr("MoveDown"), () => Move(1)));
        tools.Children.Add(remove = Button(Tr("Delete"), () => { steps.RemoveAt(index); Select(Math.Min(index, steps.Count - 1)); }));
        remove.SetResourceReference(ForegroundProperty, "Danger");
        stepScroll.Content = rows;
        left.Children.Add(stepScroll);
    }

    internal void AddStep()
    {
        if (steps.Count >= ActionCatalog.MaxSteps) return;
        steps.Add(new("Delay", Value: 500));
        Select(steps.Count - 1);
    }

    internal void Move(int delta)
    {
        int to = index + delta;
        if (to < 0 || to >= steps.Count) return;
        (steps[index], steps[to]) = (steps[to], steps[index]);
        Select(to);
    }

    internal void Change(ActionStep step)
    {
        steps[index] = step;
        error.Text = "";
        if (macro) DrawRows();
    }

    private void DrawRows()
    {
        rows.Children.Clear();
        counter.Text = Tr("StepCount", steps.Count, ActionCatalog.MaxSteps);
        up!.IsEnabled = index > 0;
        down!.IsEnabled = index < steps.Count - 1;
        remove!.IsEnabled = steps.Count > 1;
        add!.IsEnabled = steps.Count < ActionCatalog.MaxSteps;
        for (int i = 0; i < steps.Count; i++)
        {
            int target = i;
            var step = steps[i];
            var row = Button("", () => Select(target));
            row.Margin = new(0, 0, 3, 5);
            row.Padding = new(10, 9, 10, 9);
            row.SetResourceReference(BackgroundProperty, i == index ? "Tint" : "Surface");
            var inner = new DockPanel { Width = 294 };
            inner.Children.Add(new TextBlock
            {
                Text = $"{i + 1:00}",
                Foreground = i == index ? accent : hint,
                Width = 35,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13
            });
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = step.Definition.Name, Foreground = i == index ? accent : (Brush)FindResource("Ink") });
            string summary = step.Summary(profile);
            if (summary != step.Definition.Name)
                content.Children.Add(new TextBlock
                {
                    Text = summary,
                    Foreground = hint,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = FontWeights.Normal,
                    Margin = new(0, 3, 0, 0)
                });
            inner.Children.Add(content);
            row.Content = inner;
            row.ToolTip = summary;
            AutomationProperties.SetName(row, Tr("StepLabel", i + 1, step.Definition.Name, summary));
            rows.Children.Add(row);
        }
    }

    internal void Select(int selected)
    {
        index = selected;
        error.Text = "";
        EndRecording();
        options.Children.Clear();
        editorScroll.ScrollToTop();
        if (macro)
        {
            DrawRows();
            var active = (Button)rows.Children[index];
            if (IsLoaded) Dispatcher.InvokeAsync(() => active.BringIntoView());
            options.Children.Add(Label(Tr("Step", index + 1), true));
            Choice(Tr("Action"), ActionCatalog.All.Select(s => s.Name).ToArray(),
                Array.IndexOf(ActionCatalog.All, Current.Definition), i =>
                {
                    var definition = ActionCatalog.All[i];
                    Change(new(definition.Id, Value: definition.Editor == StepEditor.Delay ? 500 : 0));
                    Select(index);
                });
        }
        switch (Current.Definition.Editor)
        {
            case StepEditor.Chord: KeyEditor(); break;
            case StepEditor.App: AppEditor(); break;
            case StepEditor.Outputs: OutputEditor(); break;
            case StepEditor.Delay:
                Number(Tr("Duration"));
                Hint(Tr("DurationHint"));
                break;
            case StepEditor.Channel:
            case StepEditor.Level:
                Choice(Tr("Channel"), profile.Channels.Select(c => c.Caption).ToArray(), Current.Channel,
                    i => Change(Current with { Channel = i }));
                if (Current.Definition.Editor == StepEditor.Level)
                {
                    Number(Tr("VolumePercent"));
                    Hint(Tr("VolumeHint"));
                }
                else Hint(Tr("ChannelStepHint"));
                break;
            default: Hint(Tr("NoParameters")); break;
        }
    }

    private void Number(string name)
    {
        options.Children.Add(Label(name));
        var box = new TextBox { Text = Current.Value < 0 ? "" : Current.Value.ToString(), MaxLength = 5 };
        AutomationProperties.SetName(box, name);
        box.TextChanged += (_, _) => Change(Current with { Value = int.TryParse(box.Text, out int n) ? n : -1 });
        options.Children.Add(box);
    }

    private void KeyEditor()
    {
        var shortcut = Current.Chord ?? new KeyChord(0, ModifierKeys.None);
        var record = new Button { Content = Tr("RecordShortcut") };
        record.Margin = new(0, macro ? 12 : 0, 0, 2);
        record.SetResourceReference(ForegroundProperty, "Accent");
        record.SetResourceReference(BackgroundProperty, "Tint");
        record.Click += (_, _) =>
        {
            if (recording != null) { EndRecording(); return; }
            recording = record;
            record.Focus();
            record.Content = Tr("PressKeys");
        };
        record.LostKeyboardFocus += (_, _) => EndRecording();
        options.Children.Add(record);
        options.Children.Add(Label(Tr("Modifiers")));
        var toggles = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        foreach (var (flag, name, _) in KeyChord.Mods)
        {
            var box = new CheckBox { Content = name, IsChecked = shortcut.Modifiers.HasFlag(flag) };
            box.Click += (_, _) =>
            {
                shortcut = shortcut with { Modifiers = box.IsChecked == true ? shortcut.Modifiers | flag : shortcut.Modifiers & ~flag };
                Change(Current with { Chord = shortcut });
            };
            toggles.Children.Add(box);
        }
        options.Children.Add(toggles);
        Choice(Tr("MainKey"), KeyChord.Keys.Select(KeyChord.Name).ToArray(), Array.IndexOf(KeyChord.Keys, shortcut.Key),
            i => { shortcut = shortcut with { Key = KeyChord.Keys[i] }; Change(Current with { Chord = shortcut }); });
        Hint(Tr("ShortcutHint"));
    }

    private void EndRecording()
    {
        if (recording != null) recording.Content = Tr("RecordShortcut");
        recording = null;
    }

    private void OnRecord(object sender, KeyEventArgs e)
    {
        if (recording == null) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { EndRecording(); return; }
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (e.IsRepeat || !KeyChord.Keys.Contains(vk)) return;
        Change(Current with { Chord = new(vk, Keyboard.Modifiers) });
        Select(index);
    }

    private void AppEditor()
    {
        options.Children.Add(Label(Tr("App"), !macro));
        var app = new TextBlock
        {
            Text = Current.App ?? Tr("NoFile"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 78,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = Current.App
        };
        options.Children.Add(app);
        var choose = Button(Tr("ChooseExeFile"), () =>
        {
            var picker = new OpenFileDialog { Filter = Tr("WindowsAppFilter"), CheckFileExists = true };
            if (picker.ShowDialog(this) != true) return;
            Change(Current with { App = picker.FileName });
            Select(index);
        });
        choose.Margin = new(0, 12, 0, 0);
        options.Children.Add(choose);
        var paths = listPrograms();
        if (paths.Length > 0)
            Choice(Tr("RegisteredApps"), paths.Select(Path.GetFileName).Cast<string>().ToArray(),
                Array.FindIndex(paths, p => string.Equals(p, Current.App, StringComparison.OrdinalIgnoreCase)), i =>
                {
                    Change(Current with { App = paths[i] });
                    app.Text = paths[i];
                    app.ToolTip = app.Text;
                });
        Hint(Tr("LaunchHint"));
    }

    private void OutputEditor()
    {
        try { devices ??= listOutputs(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            devices = [];
            error.Text = Tr("OutputReadFailed");
        }
        void Pick(string name, OutputChoice? selected, Action<OutputChoice> update)
        {
            var items = devices.ToList();
            if (selected != null && items.All(d => d.Id != selected.Id)) items.Add(selected);
            var names = items.Select((d, i) => (devices.Any(a => a.Id == d.Id) ? "" : Tr("Disconnected")) + d.Name +
                (items.Count(a => a.Name == d.Name) > 1 ? $" ({i + 1})" : "")).ToArray();
            Choice(name, names, items.FindIndex(d => d.Id == selected?.Id), i => update(items[i]));
        }
        Pick(Tr("FirstOutput"), Current.First, d => Change(Current with { First = d }));
        Pick(Tr("SecondOutput"), Current.Second, d => Change(Current with { Second = d }));
        var refresh = Button(Tr("RefreshList"), () => { devices = null; Select(index); });
        refresh.Margin = new(0, 12, 0, 0);
        options.Children.Add(refresh);
        Hint(devices.Length < 2 ? Tr("NeedOutputs")
            : Tr("OutputHint"));
    }

    internal Binding Collect()
    {
        var result = original with { Steps = steps.ToArray(), Title = macro ? title.Text.Trim() : null };
        profile.Assign(pad, result);
        return result;
    }

    private void Save()
    {
        if (recording != null) { EndRecording(); return; }
        for (int i = 0; i < steps.Count; ++i)
        {
            try { steps[i].Validate(new HashSet<int>()); }
            catch (InvalidDataException ex) { Select(i); error.Text = ex.Message; return; }
        }
        try { Result = Collect(); DialogResult = true; }
        catch (InvalidDataException ex) { error.Text = ex.Message; }
    }
}
