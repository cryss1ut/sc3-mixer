using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sc3Mixer;

// Only the read-only preview can use these positions during a dropout.
internal sealed class PreviewPositions
{
    private readonly int?[] steps = new int?[4];
    private int generation;
    private Link link;

    internal int? this[int physical] => steps[physical];

    internal void Observe(Reading sample)
    {
        if (sample.Link is not (Link.Stock or Link.Patched)) return;
        if (generation != sample.Generation || sample.Link != link) Array.Clear(steps);
        generation = sample.Generation;
        link = sample.Link;
        for (int i = 0; i < steps.Length; i++)
            if (LightPlayer.FaderPosition(sample, i) is int step) steps[i] = step;
    }
}

public partial class LightingPage : UserControl
{
    private readonly PreviewPositions positions;
    private Profile profile;
    internal event Action? SaveRequested;
    private readonly LightPlayer preview = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly Button[] stockRows = new Button[12];
    private readonly int[] quiet = new int[4];
    private Reading reading;
    private Snapshot? audio;
    private int[] peaks;
    private bool filling = true;
    private bool invalidColor;
    private int selected = LightScene.All, endpoint;
    private readonly int muteBindings;
    private int MuteSelection => selected & muteBindings;
    private LightControls controls;
    private int MuteColor => MuteSelection == 0 ? 0 : draft.Keys[System.Numerics.BitOperations.TrailingZeroCount((uint)MuteSelection)].MuteColor;
    private double saturation, value;
    private LightScene draft;
    private int? chosen;
    private LightStyle Current => draft.Keys[System.Numerics.BitOperations.TrailingZeroCount((uint)selected)];
    internal LightScene? Result => Custom.IsChecked == true ? draft : null;
    // Built-in mode suspends the last saved scheme without destroying its colors.
    internal LightScene? SavedLighting => Result ?? (profile.Lighting is { } saved ? saved with { Enabled = false } : null);
    internal int? StockTarget => EditingMeters || Custom.IsChecked == true ? null : chosen;
    private int StockStep => chosen ?? reading.Extension?.Panel?.Rgb ?? 1;
    internal bool HasDraft => invalidColor || chosen != null || SavedLighting != profile.Lighting ||
        LayoutChoice != profile.MeterLayout || SourceChoice != profile.MeterSource || FullScaleChoice != profile.MeterFullScale;
    internal Profile ApplySection(Profile current) => EditingMeters
        ? current with { MeterLayout = LayoutChoice, MeterSource = SourceChoice, MeterFullScale = FullScaleChoice }
        : current with { Lighting = SavedLighting };

    // Rebuild bindings, translated lists and channel names from the new profile.
    // Only the user's unsaved choices carry over, never the old profile or device state.
    internal void Resume(LightingPage old, bool discardSection)
    {
        if (!discardSection || old.EditingMeters)
        {
            draft = old.draft;
            chosen = old.chosen;
            Stock.IsChecked = old.Stock.IsChecked;
            Custom.IsChecked = old.Custom.IsChecked;
            SetSelection(old.selected, false);
            if ((old.endpoint == 2 && MuteSelection != 0) || (old.endpoint == 1 && controls.Colors == 2))
            {
                endpoint = old.endpoint;
                filling = true;
                ReadColor();
                filling = false;
            }
            if (old.invalidColor && endpoint == old.endpoint)
            {
                filling = true;
                Hex.Text = old.Hex.Text;
                Red.Text = old.Red.Text;
                Green.Text = old.Green.Text;
                Blue.Text = old.Blue.Text;
                filling = false;
                invalidColor = true;
            }
        }
        if (!discardSection || !old.EditingMeters)
        {
            SourceBox.SelectedIndex = old.SourceBox.SelectedIndex;
            FullScale.Value = old.FullScale.Value;
            FollowVolume.IsChecked = old.FollowVolume.IsChecked;
            MeterChoices.Children.OfType<RadioButton>().Single(b => (MeterMode)b.Tag == old.LayoutChoice).IsChecked = true;
        }
        if (old.EditingMeters) MetersTab.IsChecked = true;
        RefreshStock();
    }

    internal LightingPage(Profile profile, Reading initial, PreviewPositions? history = null)
    {
        this.profile = profile;
        positions = history ?? new();
        foreach (var pad in Enum.GetValues<Pad>())
            if (Binding.Assignable(pad) && profile.Get(pad).Action is Operation.ToggleMute or Operation.ToggleMasterMute)
                muteBindings |= 1 << (int)pad;
        draft = profile.Lighting is { } saved ? saved with { Enabled = true } : LightScene.Wave;
        reading = initial;
        peaks = quiet;
        InitializeComponent();
        BuildMeterChoices();
        KeyList.ItemsSource = Binding.Names;
        KeyList.SelectionChanged += (_, _) =>
        {
            if (!filling && KeyList.SelectedIndex >= 0) SetSelection(1 << KeyList.SelectedIndex);
        };
        PreviewDeck.Present(profile);
        PreviewDeck.LightPreview();
        PreviewDeck.Press += (pad, right) =>
        {
            preview.Press(pad);
            int bit = 1 << (int)pad;
            bool toggle = Result != null && !EditingMeters && (right || Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            int next = toggle ? selected ^ bit : bit;
            SetSelection(next == 0 ? bit : next);
        };
        EffectBox.ItemsSource = Enum.GetNames<LightEffect>().Select(s => Tr("Fx" + s)).ToArray();
        for (int i = 0; i < 12; i++)
        {
            int step = i;
            var style = Lighting.Stock(i);
            var row = MakeSwatch(Lighting.StockName(i), style);
            row.Click += (_, _) => { chosen = step; RefreshStock(); };
            stockRows[i] = row;
            StockChoices.Children.Add(row);
        }
        foreach (var preset in LightPreset.All)
        {
            var button = MakeSwatch(Tr("Preset" + preset.Key), preset.Style);
            button.Click += (_, _) => ApplyPreset(preset);
            Swatches.Children.Add(button);
        }
        Spectrum.SizeChanged += (_, _) => PositionPicker();
        Stock.IsChecked = profile.Lighting?.Enabled != true;
        Custom.IsChecked = profile.Lighting?.Enabled == true;
        SetSelection(selected, false);
        Update(initial);
        timer.Tick += (_, _) => PaintPreview();
        IsVisibleChanged += (_, _) => timer.IsEnabled = IsVisible && IsLoaded;
        Loaded += (_, _) => timer.IsEnabled = IsVisible;
        Unloaded += (_, _) => timer.Stop();
    }

    private Button MakeSwatch(string name, LightStyle style)
    {
        var line = new DockPanel { LastChildFill = true };
        bool solid = LightControls.For(style.Effect).Colors < 2;
        var gradient = new LinearGradientBrush(Lighting.Rgb(style.First), Lighting.Rgb(solid ? style.First : style.Last), 0);
        if (style.Effect is LightEffect.Wave or LightEffect.Spectrum)
        {
            gradient.GradientStops.Clear();
            for (int i = 0; i <= 6; i++) gradient.GradientStops.Add(new(Lighting.Hue(i / 6d), i / 6d));
        }
        line.Children.Add(new Border { Background = gradient, Width = 27, Height = 14, CornerRadius = new(5), Margin = new(0, 0, 9, 0) });
        line.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = line,
            ToolTip = name,
            FontSize = 13,
            Height = 37,
            Margin = new(0, 2, 5, 3),
            Padding = new(9, 5, 9, 5)
        };
        button.SizeChanged += (_, _) => line.Width = Math.Max(0, button.ActualWidth - 20);
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    internal void Update(Reading r)
    {
        var previous = reading.Extension;
        bool rejectionChanged = reading.ZoneRejected != r.ZoneRejected;
        if (previous != null && previous.Sequence != r.Extension?.Sequence &&
            r.Extension is { } e && DeckSync.Identify(e.Key) is { } pad) preview.Press(pad);
        if (previous?.Panel is { } before && r.Extension?.Panel is { } after && before.Power != after.Power)
            preview.Press(Pad.Power);
        reading = r;
        ShowFaderPosition();
        if (r.Extension?.Meters.HasValue != previous?.Meters.HasValue)
            CurrentMeterCaption.SetResourceReference(TextBlock.TextProperty,
                r.Extension?.Meters != null ? "Text.MeterNow" : "Text.MeterUnavailable");
        PreviewDeck.Meter(r.Extension?.Meters, r.Extension?.Routing, r.Extension?.HostLevel > 0);
        PreviewDeck.ShowPanel(r.Extension?.Panel);
        positions.Observe(r);
        PreviewDeck.UpdatePositions(profile, r, audio, positions);
        if (rejectionChanged || previous?.Panel?.Rgb != r.Extension?.Panel?.Rgb || previous?.Version != r.Extension?.Version)
            RefreshStock();
    }

    internal void Meters(int[] levels, Snapshot? snapshot)
    {
        audio = snapshot;
        peaks = levels;
        if (EditingMeters) UpdateOverview();
    }

    private void PaintPreview()
    {
        var scene = EditingMeters ? (profile.Lighting?.Enabled == true ? profile.Lighting : null) : Result;
        long now = Environment.TickCount64;
        scene ??= Lighting.StockPreview(EditingMeters ? reading.Extension?.Panel?.Rgb ?? 1 : StockStep, now);
        PreviewDeck.Illuminate(preview.Render(scene, profile, audio, peaks, now,
            !EditingMeters && endpoint == 2 && Result != null ? MuteSelection : 0, reading));
    }

    private void RefreshStock()
    {
        for (int i = 0; i < stockRows.Length; ++i)
        {
            bool active = i == StockStep;
            stockRows[i].SetResourceReference(BackgroundProperty, active ? "Tint" : "Raised");
            stockRows[i].SetResourceReference(ForegroundProperty, active ? "Accent" : "Ink");
        }
        UpdateHint();
        PaintPreview();
    }

    private void UpdateHint()
    {
        bool hardware = profile.Mode.SupportsDeck() && reading.Extension?.Panel != null;
        Commit.IsEnabled = EditingMeters || !invalidColor && (StockTarget == null || hardware);
        Feedback.Text = EditingMeters ? MeterHint(hardware) : invalidColor ? Tr("InvalidLightColor") :
            Result != null && reading.ZoneRejected ? Tr("ZoneRejected") :
            Result == null ? Tr(hardware ? "NativeSaveHint" : "NoRgbLink") :
            Tr(hardware && reading.Extension?.Zones == true ? "ZoneSaveHint" : "ZonePreviewHint");
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        chosen = null;
        SetSelection(selected, false);
    }

    private void ChooseGroup(object sender, RoutedEventArgs e) =>
        SetSelection(int.Parse((string)((RadioButton)sender).Tag, CultureInfo.InvariantCulture));

    internal void SetSelection(int mask, bool custom = true)
    {
        if (mask is <= 0 or > LightScene.All) return;
        selected = mask;
        if (custom)
        {
            PresetsTab.IsChecked = true;
            Custom.IsChecked = true;
        }
        bool edit = Custom.IsChecked == true;
        NativeOptions.Visibility = edit ? Visibility.Collapsed : Visibility.Visible;
        ZoneOptions.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;
        PreviewDeck.SelectLights(edit ? mask : 0);
        string? group = null;
        foreach (var option in new[] { SelectAll, SelectSides, SelectBottom, SelectPads })
        {
            bool match = edit && mask.ToString(CultureInfo.InvariantCulture) == (string)option.Tag;
            option.IsChecked = match;
            if (match) group = option.Content.ToString();
        }
        int count = System.Numerics.BitOperations.PopCount((uint)mask);
        ZoneCount.Text = edit ? count + " / 12" : "";
        SelectedTitle.Text = group ?? (count == 1 ? Binding.Names[System.Numerics.BitOperations.TrailingZeroCount((uint)mask)]
            : Tr("ZoneSelected", count));
        RefreshControls();
        RefreshStock();
    }

    internal void ApplyPreset(LightPreset preset)
    {
        if (Result == null) SetSelection(LightScene.All);
        draft = draft.Change(selected, old => preset.Style with { MuteColor = old.MuteColor });
        RefreshControls();
        PaintPreview();
    }

    private void RefreshControls()
    {
        filling = true;
        var style = Current;
        bool single = System.Numerics.BitOperations.PopCount((uint)selected) == 1;
        int index = System.Numerics.BitOperations.TrailingZeroCount((uint)selected);
        KeyList.SelectedIndex = single ? index : -1;
        SelectedTitle.Visibility = VisibleIf(!single);
        string auto = Tr("Auto");
        var faders = Binding.PhysicalOrder.Select(slot => ChannelCard.Slots[slot]).ToArray();
        if (single) auto += " · " + faders[LightPlayer.AutoFader((Pad)index)];
        FaderBox.ItemsSource = new[] { auto }.Concat(faders).ToArray();
        UpdateSelectionInfo(style);
        controls = LightControls.For(style.Effect);
        for (int i = 0; i < draft.Keys.Length; i++)
            if ((selected & (1 << i)) != 0) controls = controls.Common(LightControls.For(draft.Keys[i].Effect));
        endpoint = controls.Colors > 0 ? 0 : -1;
        Speed.Visibility = SpeedLabel.Visibility = VisibleIf(controls.Speed);
        Brightness.Visibility = BrightnessLabel.Visibility = VisibleIf(controls.Brightness);
        bool showFirst = controls.Colors == 2 || controls.Colors == 1 && MuteSelection != 0;
        First.Visibility = VisibleIf(showFirst);
        Second.Visibility = VisibleIf(controls.Colors == 2);
        Mute.Visibility = VisibleIf(MuteSelection != 0);
        ColorButtons.Visibility = VisibleIf(showFirst || MuteSelection != 0);
        EffectHint.Text = EffectBox.SelectedIndex < 0 ? Tr("LightCommon") : style.Effect switch
        {
            LightEffect.Wave => Tr("LightWaveHint"),
            LightEffect.Spectrum => Tr("LightSpectrumHint"),
            LightEffect.Audio => Tr("LightAudioHint"),
            LightEffect.Fader => Tr("LightFaderHint"),
            _ => ""
        };
        EffectHint.Visibility = VisibleIf(EffectHint.Text.Length != 0);
        Speed.Value = style.Speed;
        Brightness.Value = style.Brightness;
        ShowPercent();
        ReadColor();
        filling = false;
    }

    private void UpdateSelectionInfo(LightStyle style)
    {
        bool mixed = false, mixedEffects = false, mixedFaders = false;
        int? mute = null;
        var options = LightControls.For(style.Effect);
        for (int i = 0; i < draft.Keys.Length; i++)
        {
            if ((selected & (1 << i)) == 0) continue;
            var other = draft.Keys[i];
            mixedEffects |= other.Effect != style.Effect;
            mixedFaders |= style.Effect == LightEffect.Fader && other.Fader != style.Fader;
            mixed |= mixedEffects || options.Speed && other.Speed != style.Speed ||
                options.Brightness && other.Brightness != style.Brightness ||
                options.Colors > 0 && other.First != style.First || options.Colors > 1 && other.Last != style.Last;
            if ((MuteSelection & (1 << i)) != 0)
            {
                mute ??= other.MuteColor;
                mixed |= mute != other.MuteColor;
            }
        }
        ZoneCount.Text = (Result != null && (mixed || mixedFaders) ? Tr("LightMixed") + "   " : "") +
            (Result == null ? "" : System.Numerics.BitOperations.PopCount((uint)selected) + " / 12");
        EffectBox.SelectedIndex = mixedEffects ? -1 : (int)style.Effect;
        MixedEffect.Visibility = EffectBox.SelectedIndex < 0 ? Visibility.Visible : Visibility.Collapsed;
        FaderOptions.Visibility = VisibleIf(!mixedEffects && style.Effect == LightEffect.Fader);
        FaderBox.SelectedIndex = mixedFaders ? -1 : (style.Fader ?? -1) + 1;
        MixedFader.Visibility = VisibleIf(mixedFaders);
        ShowFaderPosition();
        if (Commit.IsEnabled) UpdateHint();
    }

    private void ShowFaderPosition()
    {
        if (FaderOptions.Visibility != Visibility.Visible) return;
        int physical = FaderBox.SelectedIndex - 1;
        if (physical == -1 && System.Numerics.BitOperations.PopCount((uint)selected) == 1)
            physical = LightPlayer.AutoFader((Pad)System.Numerics.BitOperations.TrailingZeroCount((uint)selected));
        PositionReadout.Text = physical < 0 ? "" : LightPlayer.FaderPosition(reading, physical) is int step
            ? $"{LaunchFaders.Scale(step, 100)}%" : Tr("NoData");
    }

    private static Visibility VisibleIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void FaderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (filling || FaderBox.SelectedIndex < 0 || EffectBox.SelectedIndex != (int)LightEffect.Fader) return;
        int? fader = FaderBox.SelectedIndex == 0 ? null : FaderBox.SelectedIndex - 1;
        draft = draft.Change(selected, s => s with { Fader = fader });
        UpdateSelectionInfo(Current);
        PaintPreview();
    }

    private void EffectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (filling || EffectBox.SelectedIndex < 0) return;
        var type = (LightEffect)EffectBox.SelectedIndex;
        draft = draft.Change(selected, s => s with { Effect = type });
        RefreshControls();
        PaintPreview();
    }

    private void ShowPercent()
    {
        SpeedText.Text = Speed.Value + "%";
        BrightnessText.Text = Brightness.Value + "%";
    }

    private void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (filling) return;
        if (sender == Speed ? !controls.Speed : !controls.Brightness) return;
        draft = draft.Change(selected, s => sender == Speed ? s with { Speed = (int)Speed.Value } : s with { Brightness = (int)Brightness.Value });
        ShowPercent();
        UpdateSelectionInfo(Current);
    }

    private void PickEndpoint(object sender, RoutedEventArgs e)
    {
        int choice = int.Parse((string)((Button)sender).Tag, CultureInfo.InvariantCulture);
        if (choice == 2 ? MuteSelection == 0 : choice >= controls.Colors) return;
        endpoint = choice == 2 && endpoint == 2 && controls.Colors == 0 ? -1 : choice;
        filling = true;
        ReadColor();
        filling = false;
        PaintPreview();
    }

    private void ReadColor()
    {
        ColorPicker.Visibility = VisibleIf(endpoint >= 0);
        Color c = Lighting.Rgb(endpoint switch { 0 => Current.First, 1 => Current.Last, _ => MuteColor });
        UpdateFields(c, null);
        UpdateHue(c);
    }

    private void UpdateHue(Color c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B));
        double span = max - Math.Min(c.R, Math.Min(c.G, c.B));
        value = max / 255;
        saturation = max == 0 ? 0 : span / max;
        if (span > 0) Hue.Value = System.Drawing.Color.FromArgb(c.R, c.G, c.B).GetHue();
        PositionPicker();
    }

    private void PositionPicker()
    {
        HueFace.Background = new SolidColorBrush(Lighting.Hue(Hue.Value / 360));
        Canvas.SetLeft(CursorPoint, saturation * Spectrum.ActualWidth - 6.5);
        Canvas.SetTop(CursorPoint, (1 - value) * Spectrum.ActualHeight - 6.5);
    }

    private void Pick(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || Spectrum.ActualWidth == 0 || Spectrum.ActualHeight == 0) return;
        if (e is MouseButtonEventArgs) Spectrum.CaptureMouse();
        if (!Spectrum.IsMouseCaptured) return;
        var point = e.GetPosition(Spectrum);
        saturation = Math.Clamp(point.X / Spectrum.ActualWidth, 0, 1);
        value = 1 - Math.Clamp(point.Y / Spectrum.ActualHeight, 0, 1);
        FromPicker();
    }

    private void EndPick(object sender, MouseButtonEventArgs e) => Spectrum.ReleaseMouseCapture();
    private void HueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!filling && endpoint >= 0) FromPicker();
    }

    private void FromPicker()
    {
        PositionPicker();
        var c = Lighting.Mix(Colors.White, Lighting.Hue(Hue.Value / 360), saturation);
        ChangeColor(Lighting.Mix(Colors.Black, c, value), null);
    }

    private void Typed(object sender, TextChangedEventArgs e)
    {
        if (filling || endpoint < 0) return;
        if (sender == Hex)
        {
            string hex = Hex.Text.TrimStart('#');
            if (hex.Length == 6 && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
            {
                ChangeColor(Lighting.Rgb(rgb), sender);
                return;
            }
        }
        else if (byte.TryParse(Red.Text, out byte r) && byte.TryParse(Green.Text, out byte g) && byte.TryParse(Blue.Text, out byte b))
        {
            ChangeColor(Color.FromRgb(r, g, b), sender);
            return;
        }
        invalidColor = true;
        UpdateHint();
    }

    private void ChangeColor(Color c, object? field)
    {
        if (endpoint < 0) return;
        filling = true;
        int rgb = c.R << 16 | c.G << 8 | c.B;
        draft = draft.Change(endpoint == 2 ? MuteSelection : selected, s => endpoint switch
        {
            0 => s with { First = rgb },
            1 => s with { Last = rgb },
            _ => s with { MuteColor = rgb }
        });
        UpdateSelectionInfo(Current);
        if (field != null) UpdateHue(c);
        UpdateFields(c, field);
        filling = false;
        PaintPreview();
    }

    private void UpdateFields(Color c, object? field)
    {
        if (invalidColor)
        {
            invalidColor = false;
            UpdateHint();
        }
        if (field != Hex) Hex.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        if (field == null || field == Hex)
        {
            Red.Text = c.R.ToString();
            Green.Text = c.G.ToString();
            Blue.Text = c.B.ToString();
        }
        void Tint(Button button, int color, string label, int id)
        {
            Color paint = Lighting.Rgb(color);
            button.Background = new SolidColorBrush(paint);
            button.Foreground = paint.R * 299 + paint.G * 587 + paint.B * 114 > 144000 ? Brushes.Black : Brushes.White;
            button.Content = (endpoint == id ? "✓  " : "") + label;
        }
        bool fader = EffectBox.SelectedIndex == (int)LightEffect.Fader;
        Tint(First, Current.First, controls.Colors == 1 ? Tr("LightColor") : fader ? "0%" : "A", 0);
        Tint(Second, Current.Last, fader ? "100%" : "B", 1);
        Tint(Mute, MuteColor, controls.Colors == 0 ? Tr("LightMuteColor") : "Mute", 2);
        ColorLabel.Text = Tr(endpoint switch
        {
            2 => "MuteTint",
            0 when fader => "LightBottom",
            1 when fader => "LightTop",
            0 when controls.Colors == 1 => "LightColor",
            0 when EffectBox.SelectedIndex == (int)LightEffect.Audio => "LightQuiet",
            1 when EffectBox.SelectedIndex == (int)LightEffect.Audio => "LightLoud",
            0 when EffectBox.SelectedIndex == (int)LightEffect.Reactive => "LightPressed",
            1 when EffectBox.SelectedIndex == (int)LightEffect.Reactive => "LightIdle",
            0 => "LightFirst",
            _ => "LightLast"
        });
    }

    private void SaveScene(object sender, RoutedEventArgs e)
    {
        if (!Commit.IsEnabled || !EditingMeters && invalidColor) return;
        if (!EditingMeters) Result?.Validate();
        SaveRequested?.Invoke();
    }

    internal void Saved(Profile current, string message)
    {
        profile = current;
        if (!EditingMeters) chosen = null;
        RefreshStock();
        Feedback.Text = message;
    }
}
