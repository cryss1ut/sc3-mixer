using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Sc3Mixer;

public partial class Deck : UserControl
{
    private readonly Dictionary<Pad, Button> keys = [];
    private readonly SolidColorBrush[] rims = new SolidColorBrush[12];
    private readonly SolidColorBrush[] diffusers = new SolidColorBrush[12];
    private readonly Dictionary<Pad, TextBlock> symbols = [];
    private readonly Slider[] faders = new Slider[4];
    private readonly Border[] guards = new Border[4];
    private readonly Border[,] leds = new Border[2, 9];
    private readonly Dictionary<(Pad, int), Border> points = [];
    private PanelState? panel;
    private readonly TextBlock[] levels = new TextBlock[4];
    private readonly int[] positions = [-1, -1, -1, -1];
    private readonly int[] channels = new int[4];
    private readonly bool[] manual = new bool[4];
    private bool syncing;
    internal event Action<Pad, bool>? Press;
    internal event Action<int, int>? Volume;
    internal event Action<int>? Edit;
    internal static readonly string[] Colors = ["#FF9AF3", "#FF98BA", "#FFAFAD", "#FFCC8F"];
    private static readonly Brush[] VU = [Paint("#71F85F"), Paint("#FFB327"), Paint("#FF315B")];
    private static readonly Brush Off = Paint("#424348");
    private static readonly Brush DarkFace = Paint("#202024");
    private static readonly Brush PowerFace = Paint("#FFD499");
    private static readonly Brush MutedFace = Paint("#443047");

    private static Brush Paint(string value)
    {
        var b = (Brush)new BrushConverter().ConvertFromString(value)!;
        b.Freeze();
        return b;
    }

    private T Put<T>(T element, double x, double y) where T : FrameworkElement
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        Face.Children.Add(element);
        return element;
    }

    private TextBlock Label(string value, double x, double y, double w, double font = 12) =>
        Put(new TextBlock { Text = value, Width = w, FontSize = font, TextAlignment = TextAlignment.Center }, x, y);

    private Border Bar(double x, double y, double w, double h, string color, double radius = 0) =>
        Put(new Border { Background = Paint(color), Width = w, Height = h, CornerRadius = new(radius) }, x, y);

    private void Key(Pad pad, string title, double x, double y, double w, double h, string color, bool solid = false)
    {
        var led = (Color)ColorConverter.ConvertFromString(color);
        var rim = rims[(int)pad] = new SolidColorBrush(led);
        var diffuser = diffusers[(int)pad] = new SolidColorBrush(Diffuse(led, solid));
        var button = Put(new Button
        {
            Width = w,
            Height = h,
            Background = solid ? diffuser : DarkFace,
            BorderBrush = rim,
            Foreground = solid ? Brushes.Black : diffuser,
            Style = (Style)FindResource("Keycap"),
            FontSize = 14,
            FontWeight = solid ? FontWeight.FromOpenTypeWeight(350) : FontWeights.Medium
        }, x, y);
        if (pad is >= Pad.A and <= Pad.D)
        {
            var stack = new StackPanel { Width = w - 24 };
            var header = new DockPanel();
            var symbol = new TextBlock
            {
                FontSize = 12.5,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                VerticalAlignment = VerticalAlignment.Center
            };
            symbols[pad] = symbol;
            DockPanel.SetDock(symbol, Dock.Right);
            header.Children.Add(symbol);
            header.Children.Add(new TextBlock { Text = "CUSTOM", FontSize = 11 });
            stack.Children.Add(header);
            stack.Children.Add(new TextBlock { Text = title, FontSize = 23, TextAlignment = TextAlignment.Center, Margin = new(0, -2, 0, 3) });
            button.Content = stack;
        }
        else button.Content = new TextBlock { Text = title, TextAlignment = TextAlignment.Center };
        if (pad == Pad.Lights)
        {
            button.FontFamily = new FontFamily("Segoe MDL2 Assets");
            button.FontSize = 25;
        }
        keys[pad] = button;
        AutomationProperties.SetName(button, Binding.Names[(int)pad]);
        button.Click += (_, _) => Press?.Invoke(pad, false);
        button.PreviewMouseRightButtonDown += (_, e) => { e.Handled = true; Press?.Invoke(pad, true); };
    }

    private void Lights(Pad pad, string[] names, double x, double top, bool below)
    {
        double w = 143d / names.Length;
        for (int i = 0; i < names.Length; i++)
        {
            double left = x + w * i;
            int n = i + (below ? names.Length : 0);
            points[(pad, n)] = Bar(left + w / 2 - 2.7, top + (below ? 17 : 1), 5.4, 5.4, "#788299", 3);
            Label(names[i], left, top + (below ? 0 : 7), w, 11);
        }
    }

    public Deck()
    {
        InitializeComponent();
        Key(Pad.Power, "48V", 39, 43, 115, 59, "#65F3FF");
        Key(Pad.Lights, "\uE706", 670, 43, 115, 59, "#FFF276");
        Lights(Pad.Electric, PanelState.Notes[..6], 25, 115, false);
        Lights(Pad.Electric, PanelState.Notes[6..], 25, 214, true);
        Lights(Pad.Voice, PanelState.Voices[..3], 656, 115, false);
        Lights(Pad.Voice, PanelState.Voices[3..], 656, 214, true);
        Key(Pad.Electric, "ELECTRIC", 39, 141, 115, 70, "#8DC5FF");
        Key(Pad.Voice, "CHANGE\nVOICE", 670, 141, 115, 70, "#FFE288");
        Key(Pad.A, "A", 39, 256, 115, 74, "#C597FF");
        Key(Pad.B, "B", 670, 256, 115, 74, "#FFD08A");
        Key(Pad.C, "C", 39, 363, 115, 74, "#FF8AF2");
        Key(Pad.D, "D", 670, 363, 115, 74, "#FFAD89");
        for (int side = 0; side < 2; side++)
            for (int i = 0; i < 9; i++)
            {
                var led = Bar(407 + (side == 0 ? -1 : 1) * (20 + i * 20.8), 49, 10, 18, "#424348", 6);
                led.SetResourceReference(ToolTipProperty, "Text.MeterUnavailable");
                leds[side, i] = led;
            }
        for (int i = 0; i < 4; i++) AddFader(i);
    }

    private void AddFader(int i)
    {
        // Keep the thumb clear of the label and bottom button, including at 0%.
        const int travel = 184, thumb = 88;
        double center = 238 + i * 116;
        Bar(center - 6, 124, 12, travel + 8, "#46464B", 6);
        Bar(center - 5, 124, 10, travel + 7, "#080809", 5);
        for (int j = 0; j <= 16; j++)
        {
            double len = j % 8 == 0 ? 32 : j % 4 == 0 ? 26 : 20;
            double y = 127 + j * travel / 16d;
            Bar(center + 14, y, len, 2, "#D8DBDD");
            Bar(center - 14 - len, y, len, 2, "#D8DBDD");
        }
        if (i < 3)
        {
            Label("+", center + 49, 114, 18, 17);
            Label("−", center + 49, 114 + travel, 18, 17);
        }
        var slider = Put(new Slider { Style = (Style)FindResource("DeckSlider"), Height = travel + thumb }, center - 44, 84);
        faders[i] = slider;
        levels[i] = Label("", center - 48, 365, 96, 12.5);
        levels[i].FontWeight = FontWeights.Medium;
        slider.ValueChanged += (_, e) =>
        {
            if (syncing || !slider.IsEnabled || !IsLoaded) return;
            manual[i] = true;
            Volume?.Invoke(channels[i], (int)Math.Round(e.NewValue));
        };
        // A disabled slider also blocks keyboard and automation writes. Keep right-click
        // and the explanation available on a transparent surface above it.
        var guard = guards[i] = Put(new Border
        {
            Background = Brushes.Transparent,
            Width = 88,
            Height = slider.Height,
            Visibility = Visibility.Collapsed
        }, center - 44, 84);
        guard.Child = new TextBlock
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Text = "\uE72E",
            FontSize = 12,
            Foreground = Paint("#CACBD2"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new(0, 9, 0, 0)
        };
        void Configure(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            Edit?.Invoke(channels[i]);
        }
        slider.PreviewMouseRightButtonDown += Configure;
        guard.PreviewMouseRightButtonDown += Configure;
        Key(Pad.Mic + i, i == 2 ? "MIC\nMONITOR" : "MUTE", center - 45, 388, 90, 62, Colors[i], true);
    }

    internal void Present(Profile profile)
    {
        syncing = true;
        for (int i = 0; i < 4; i++)
        {
            int slot = Binding.PhysicalOrder[i];
            int channel = channels[i] = Array.FindIndex(profile.Channels, c => c.Slot == slot);
            var c = profile.Channels[channel];
            levels[i].Text = ChannelCard.Slots[slot];
            faders[i].Maximum = c.Limit;
            faders[i].ToolTip = Tr("FaderTooltip", c.Caption, c.Limit);
            guards[i].ToolTip = Tr("LockedTooltip", c.Caption);
            AutomationProperties.SetName(faders[i], Tr("VolumeLabel") + c.Caption);
            positions[i] = -1;
            manual[i] = false;
        }
        syncing = false;
        RefreshKeys(profile);
    }

    internal void RefreshKeys(Profile profile)
    {
        foreach (var (pad, button) in keys)
        {
            if (!Binding.Assignable(pad))
            {
                var hint = pad switch
                {
                    Pad.Electric or Pad.Voice => Tr("RightClickOff"),
                    Pad.Power => Tr("PowerTooltip"),
                    _ => Tr("RightClickStatus")
                };
                button.ToolTip = Binding.Names[(int)pad] + Tr("NativeButton") + hint;
                continue;
            }
            var binding = profile.Get(pad);
            if (symbols.TryGetValue(pad, out var symbol))
                symbol.Text = binding.Action switch
                {
                    Operation.Shortcut => "\uE765",
                    Operation.Launch => "\uE8A7",
                    Operation.SwitchOutput => "\uE7F5",
                    Operation.Macro => "\uE8FD",
                    Operation.Previous => "\uE892",
                    Operation.Next => "\uE893",
                    Operation.PlayPause => "\uE768\uE769",
                    Operation.Stop => "\uE71A",
                    Operation.ToggleMute or Operation.ToggleMasterMute => "\uE74F",
                    Operation.Quieter => "\uE993",
                    Operation.Louder => "\uE995",
                    _ => ""
                };
            button.ToolTip = $"{Binding.Names[(int)pad]}   ·   {binding.Describe(profile)}\n" +
                (binding.Key != 0 ? Binding.Shortcut(binding.Key) + "\n" : "") + Tr("RightClickEdit");
        }
    }

    internal void ShowPanel(PanelState? next)
    {
        if (panel == next) return;
        panel = next;
        foreach (var ((pad, n), point) in points)
        {
            bool on = panel?.Active(pad) == true && n == (pad == Pad.Voice ? panel.Mode - 21 : panel.Note);
            point.Background = on ? Brushes.White : Paint("#788299");
            point.RenderTransformOrigin = new Point(.5, .5);
            point.RenderTransform = on ? new ScaleTransform(1.7, 1.7) : Transform.Identity;
        }
        foreach (var pad in new[] { Pad.Electric, Pad.Voice, Pad.Power })
        {
            var button = keys[pad];
            bool on = panel?.Active(pad) == true;
            // A live hardware indicator overrides the light behind the lettering.
            bool power = on && pad == Pad.Power;
            button.Background = power ? PowerFace : DarkFace;
            button.Foreground = power ? Brushes.Black : on ? Brushes.White : diffusers[(int)pad];
            button.BorderBrush = on ? Brushes.White : rims[(int)pad];
        }
    }

    internal void UpdatePositions(Profile profile, Reading reading, Snapshot? audio, PreviewPositions? preview = null)
    {
        syncing = true;
        var mode = profile.Mode.Resolve(reading.Link);
        for (int i = 0; i < 4; i++)
        {
            var c = profile.Channels[channels[i]];
            int raw = mode.Uses(c) ? reading.Slots[c.Slot] : -1;
            var slider = faders[i];
            if (preview != null && profile.Mode.SupportsDeck() && c.Enabled)
            {
                int? current = LightPlayer.FaderPosition(reading, i);
                int? step = current ?? preview[i];
                slider.Opacity = current != null ? 1 : step != null ? .48 : 0;
                if (step == null)
                {
                    guards[i].Visibility = Visibility.Collapsed;
                    continue;
                }
                raw = step.Value;
            }
            bool locked = profile.LockDeck && raw >= 0;
            bool editable = !locked;
            if (slider.IsEnabled != editable) slider.IsEnabled = editable;
            guards[i].Visibility = locked && slider.Opacity == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (raw != positions[i] || locked || preview != null) manual[i] = false;
            positions[i] = raw;
            if (!locked && slider.IsMouseCaptureWithin) continue;
            slider.Value = raw < 0 || manual[i] ? audio?.Strips[channels[i]].Level ?? 0 : raw * c.Limit / 31d;
        }
        syncing = false;
    }

    internal DeckMeters? DisplayedMeters { get; private set; }
    private MeterMode? displayedRouting;
    internal static Brush MeterInk(bool on, int segment) => on ? VU[segment < 5 ? 0 : segment < 7 ? 1 : 2] : Off;
    private bool displayedHost;
    internal void Meter(DeckMeters? meters, MeterMode? routing = null, bool host = false)
    {
        // Channel assignments do not determine the SC3's input/output lights.
        if (DisplayedMeters == meters && displayedRouting == routing && displayedHost == host) return;
        bool connectionChanged = DisplayedMeters.HasValue != meters.HasValue || displayedRouting != routing || displayedHost != host;
        displayedHost = host;
        DisplayedMeters = meters;
        displayedRouting = routing;
        for (int side = 0; side < 2; side++)
            for (int i = 0; i < 9; i++)
            {
                if (connectionChanged)
                    leds[side, i].SetResourceReference(ToolTipProperty,
                        meters == null ? "Text.MeterUnavailable" :
                        routing is > MeterMode.Native ? "Text.Layout" + routing :
                        side == 0 ? "Text.MeterInput" : host ? "Text.MeterWindows" : "Text.MeterOutput");
                leds[side, i].Background = MeterInk(meters?.IsLit(side, i) == true, i);
            }
    }

    internal void OnMeterClick(Action open)
    {
        foreach (var led in leds)
        {
            led.Cursor = System.Windows.Input.Cursors.Hand;
            led.MouseLeftButtonUp += (_, _) => open();
        }
    }

    internal void LightPreview()
    {
        for (int i = 0; i < 4; i++)
        {
            faders[i].IsHitTestVisible = faders[i].Focusable = false;
            guards[i].IsHitTestVisible = false;
        }
        foreach (var (pad, key) in keys) key.ToolTip = Binding.Names[(int)pad];
    }

    internal void SelectLights(int mask)
    {
        foreach (var (pad, key) in keys)
            key.Tag = (mask & 1 << (int)pad) != 0 ? "selected" : null;
    }

    // Side lettering and the lower key faces let the LED color through. Keep
    // enough ambient light for legibility without ever swapping text colors.
    private static Color Diffuse(Color led, bool solid)
    {
        double luma = .2126 * led.R + .7152 * led.G + .0722 * led.B;
        double floor = solid ? 127 : 160;
        return luma >= floor ? led : Lighting.Mix(led, Brushes.White.Color, (floor - luma) / (255 - luma));
    }

    internal void Illuminate(Color[] colors)
    {
        for (int i = 0; i < rims.Length; i++)
        {
            var led = colors[i];
            if (rims[i].Color == led) continue;
            rims[i].Color = led;
            diffusers[i].Color = Diffuse(led, (Pad)i is >= Pad.Mic and <= Pad.LineOut);
        }
    }

    internal void Select(Pad pad)
    {
        foreach (var (id, b) in keys) b.Tag = id == pad ? "selected" : null;
    }

    internal void ShowMute(Profile profile, Snapshot? audio)
    {
        foreach (var pad in symbols.Keys)
            keys[pad].Background = profile.Get(pad).IsMuted(audio) ? MutedFace : DarkFace;
    }

    internal void Flash(Pad pad)
    {
        var key = keys[pad];
        if (key.IsLoaded && key.Template.FindName("PressRing", key) is Border ring)
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(.95, 0, TimeSpan.FromMilliseconds(240))
            { FillBehavior = FillBehavior.Stop });
    }
}
