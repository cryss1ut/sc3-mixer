using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using Sc3Mixer;
using Localization = Sc3Mixer.Localization;
using static Logic;

internal static class LightingChecks
{
    private static MainWindow OpenPage(Profile profile, Reading reading, out LightingPage page)
    {
        var host = new MainWindow(Library.Default.Update(profile));
        host.ShowReading(reading);
        host.LightingTab.IsChecked = true;
        page = (LightingPage)host.LightingHost.Content;
        return host;
    }

    internal static void Preview(Reading k3, Action<Window, string> render)
    {
        CheckLegends(render);
        CheckControls(k3, render);
        var builtIn = OpenPage(Sample, k3, out var stock);
        stock.Update(k3);
        Verify(stock.Result == null && stock.StockTarget == null, "opening lighting sends no command");
        render(OpenPage(Sample, k3, out _), "rgb-stock");
        stock.MetersTab.IsChecked = true;
        Verify(stock.EditingMeters && stock.LayoutChoice == MeterMode.Native &&
            stock.MeterChoices.Children.Count == 8 && stock.Feedback.Text == Sc3Mixer.Localization.Tr("MeterPreviewOnly"),
            "meter layout on older hardware has a preview-only notice");
        var choices = stock.MeterChoices.Children.OfType<RadioButton>().ToArray();
        choices.Single(b => (MeterMode)b.Tag == MeterMode.MirrorOutput).IsChecked = true;
        Verify(stock.LayoutChoice == MeterMode.MirrorOutput && stock.Result == null && stock.StockTarget == null &&
            stock.SavedLighting == null && Sample.MeterLayout == MeterMode.Native,
            "draft meter layout leaves stock lighting and the current profile intact");
        builtIn.MixerTab.IsChecked = true;
        builtIn.LightingTab.IsChecked = true;
        var k6 = MeterReading(k3) with { Extension = DeckReport.Parse(K6Frame()), Message = k3.Message.Replace("K3", "K6") };
        builtIn.ShowReading(k6);
        Verify(stock.LayoutChoice == MeterMode.MirrorOutput && stock.EditingMeters &&
            stock.PreviewDeck.DisplayedMeters == new DeckMeters(255, 255), "K6 routed feedback on lighting page");
        render(builtIn, "lighting-meters");
        choices.Single(b => (MeterMode)b.Tag == MeterMode.Off).IsChecked = true;
        Verify(stock.PreviewDeck.DisplayedMeters == new DeckMeters(255, 255) &&
            builtIn.ConsoleDeck.DisplayedMeters == stock.PreviewDeck.DisplayedMeters, "draft never replaces real K6 lamps");
        stock.Discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(builtIn.LightingHost.Content is LightingPage { LayoutChoice: MeterMode.Native }, "cancel drops the meter layout");
        var k7 = k6 with { Extension = DeckReport.Parse(K7Frame()), Message = k6.Message.Replace("K6", "K7") };
        CheckDeckAnimation(k7, render);
        CheckLightingRecovery(k7);
        CheckDrafts(k7);
        var host = OpenPage(Sample with { MeterSource = MeterSource.Highest }, k7, out var meters);
        meters.MetersTab.IsChecked = true;
        Verify(meters.SourceBox.Items.Count == 6 && meters.SourceChoice == MeterSource.Highest &&
            !meters.NeedsHostSupport && meters.LayoutChoice == MeterMode.Native, "K7 separate peak source and layout");
        meters.SourceBox.SelectedIndex = 4;
        Verify(meters.SourceChoice == MeterSource.Channel3 && meters.SavedLighting == null &&
            meters.PreviewDeck.DisplayedMeters == new DeckMeters(7, 255), "K7 picks channel 3 and still mirrors actual LEDs");
        meters.SourceBox.SelectedIndex = 0;
        Verify(meters.SourceChoice == MeterSource.Device && meters.StockTarget == null, "K7 native output remains available");
        meters.SourceBox.SelectedIndex = 1;
        render(host, "lighting-peaks");
        Verify(meters.FullScaleChoice == 0 && meters.ScaleOptions.Visibility == Visibility.Visible &&
            meters.ReferenceOptions.Visibility == Visibility.Collapsed, "K7 old profiles retain unscaled meters");
        meters.FollowVolume.IsChecked = true;
        Verify(meters.FullScaleChoice == 40 && meters.ScaleText.Text == "40%" &&
            meters.ReferenceOptions.Visibility == Visibility.Visible, "K7 Windows volume reference starts at 40 percent");
        var full = OpenPage(Sample with { MeterSource = MeterSource.Highest, MeterFullScale = 40 }, k7, out var savedMeter);
        savedMeter.MetersTab.IsChecked = true;
        var playback = new Snapshot([new(35, ["game.exe"], false), new(15, ["brave.exe"], false),
            new(85, ["spotify.exe"], false), new(0, [], false)], [], "", [], new(20, [], false, OutputName: "SC3"));
        full.ShowSnapshot(playback);
        full.DeckLights.IsChecked = false;
        full.ShowMeters([3, 1, 8, 0]);
        Verify(savedMeter.ExampleText.Text.Contains("20%") && savedMeter.ExampleText.Text.Contains('5') &&
            savedMeter.PreviewDeck.DisplayedMeters == new DeckMeters(7, 255), "pausing the Deck button lights leaves K7 meter levels and preview intact");
        Verify(savedMeter.FullScaleChoice == 40, "K7 stored reference shown in lighting settings");
        render(full, "lighting-volume");
        meters.FullScale.Value = 23;
        meters.SourceBox.SelectedIndex = 0;
        Verify(meters.ScaleOptions.Visibility == Visibility.Collapsed, "K7 hides Windows settings for device source");
        meters.SourceBox.SelectedIndex = 4;
        var layouts = meters.MeterChoices.Children.OfType<RadioButton>().ToArray();
        layouts.Single(b => (MeterMode)b.Tag == MeterMode.InputOnly).IsChecked = true;
        Verify(meters.ScaleOptions.Visibility == Visibility.Collapsed, "K7 input-only hides volume reference");
        layouts.Single(b => (MeterMode)b.Tag == MeterMode.Native).IsChecked = true;
        Verify(meters.FullScaleChoice == 23 && meters.ScaleOptions.Visibility == Visibility.Visible &&
            meters.PreviewDeck.DisplayedMeters == new DeckMeters(7, 255), "K7 preserves draft and physical LED feedback");
        var smallHost = OpenPage(Sample with { MeterSource = MeterSource.Channel3, MeterFullScale = 23 }, k7, out var smallMeter);
        smallMeter.MetersTab.IsChecked = true;
        smallHost.Width = smallHost.MinWidth;
        smallHost.Height = smallHost.MinHeight;
        render(smallHost, "lighting-volume-small");
        Verify(smallMeter.FullScale.ActualWidth >= 80, "K7 adjustable reference fits the smallest window");
        meters.Update(k6);
        Verify(meters.NeedsHostSupport, "K6 cannot control meter length");
        var main = OpenPage(Sample, k3, out var editor);
        editor.Update(k3);
        editor.SetSelection(LightScene.Sides);
        editor.ApplyPreset(LightPreset.All[0]);
        editor.SetSelection(1 << (int)Pad.A);
        editor.Hex.Text = "#DC218A";
        Verify(editor.Result!.Keys[0].First == 0xdc218a && editor.Result.Keys[1].First != 0xdc218a,
            "selecting one key leaves the others untouched");
        editor.Hex.Text = "XYZ";
        Verify(!editor.Commit.IsEnabled, "partial RGB input blocks save");
        editor.Hex.Text = "1122EE";
        editor.SetSelection(LightScene.Bottom);
        editor.EffectBox.SelectedIndex = (int)LightEffect.Solid;
        editor.Red.Text = "188";
        editor.Green.Text = "63";
        editor.Blue.Text = "202";
        editor.Mute.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        editor.Hex.Text = "#AB1242";
        var scene = editor.Result!;
        Verify(editor.Commit.IsEnabled && scene.Keys.Skip(4).Take(4).All(k => k.First == 0xbc3fca && k.MuteColor == 0xab1242) &&
            scene.Keys[0].First == 0x1122ee && scene.Keys[11].Effect == LightEffect.Gradient && Sample.Lighting == null,
            "RGB, HEX and per-zone Mute, cancel never modifies profile");
        editor.SetSelection(LightScene.Sides);
        main.MixerTab.IsChecked = true;
        main.LightingTab.IsChecked = true;
        Verify(main.LightingHost.Content == editor && editor.Result == scene, "navigation keeps the lighting draft");
        var k5 = MeterReading(k3);
        main.ShowReading(k5);
        main.ShowMeters([0, 11, 0, 0]);
        Verify(main.ConsoleDeck.DisplayedMeters == new DeckMeters(0, 255) &&
            editor.PreviewDeck.DisplayedMeters == new DeckMeters(0, 255), "browser peaks cannot overwrite K5 lamps");
        render(main, "rgb-zones");
        main.ShowReading(k5 with { Extension = k5.Extension! with { Meters = new(0, 0) } });
        Verify(main.ConsoleDeck.DisplayedMeters == new DeckMeters(0, 0) &&
            editor.PreviewDeck.DisplayedMeters == new DeckMeters(0, 0), "fixed faders, K5 meters go dark in silence");
        main.ShowReading(Reading.Offline("offline"));
        Verify(main.ConsoleDeck.DisplayedMeters == null && editor.PreviewDeck.DisplayedMeters == null,
            "disconnect clears hardware meters on both pages");
        editor.Discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(main.LightingHost.Content is LightingPage { Result: null }, "cancel drops the unsaved draft");
        var restore = new LightingPage(Sample with { Lighting = scene }, k3);
        restore.Stock.IsChecked = true;
        Verify(restore.SavedLighting is { Enabled: false } kept && kept.Keys.SequenceEqual(scene.Keys),
            "built-in mode retains a saved zone scheme");
        var reopened = new LightingPage(Sample with { Lighting = restore.SavedLighting }, k3);
        Verify(reopened.Result == null, "built-in mode survives reopening");
        reopened.SetSelection(LightScene.All);
        Verify(reopened.Result is { Enabled: true } reactivated && reactivated.Keys.SequenceEqual(scene.Keys),
            "re-enable zones without rebuilding the scene");
        var compact = OpenPage(Sample with { Lighting = scene }, k3, out var small);
        compact.Width = compact.MinWidth;
        compact.Height = compact.MinHeight;
        small.SetSelection(1 << (int)Pad.A);
        render(compact, "rgb-small");
        var compactMeters = OpenPage(Sample with { Lighting = scene }, k6, out var smallMeters);
        compactMeters.Width = compactMeters.MinWidth;
        compactMeters.Height = compactMeters.MinHeight;
        smallMeters.MetersTab.IsChecked = true;
        render(compactMeters, "lighting-meters-small");
    }

    private static void CheckDrafts(Reading k7)
    {
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var offline = Reading.Offline("offline");
        var page = new LightingPage(Sample, offline);
        Click((Button)page.StockChoices.Children[4]);
        Verify(page.StockTarget == 4 && !page.Commit.IsEnabled, "stock mode change waits for hardware");
        page.MetersTab.IsChecked = true;
        page.SourceBox.SelectedIndex = 1;
        var saved = page.ApplySection(Sample);
        Verify(page.StockTarget == null && page.Commit.IsEnabled && page.ButtonEditor.Visibility == Visibility.Collapsed &&
            saved.MeterSource == MeterSource.Highest && saved.Lighting == Sample.Lighting,
            "offline meter save cannot send or discard the pending stock RGB selection");
        page.Saved(saved, "saved");
        page.PresetsTab.IsChecked = true;
        Verify(page.StockTarget == 4 && !page.Commit.IsEnabled, "pending built-in selection preserved across meter save");
        page.Update(k7);
        page.SetSelection(1);
        page.EffectBox.SelectedIndex = (int)LightEffect.Solid;
        page.Hex.Text = "#13579B";
        page.Hex.Text = "XYZ";
        page.Update(offline);
        page.Update(k7);
        int commits = 0;
        page.SaveRequested += () => commits++;
        Click(page.Commit);
        Verify(!page.Commit.IsEnabled && commits == 0 && page.Hex.Text == "XYZ",
            "reconnect cannot silently commit the last valid color");
        page.Hex.Text = "#13579B";
        page.Red.Text = "999";
        page.Update(k7 with { Extension = k7.Extension! with { Panel = k7.Extension.Panel! with { Rgb = 2 } } });
        Verify(!page.Commit.IsEnabled, "RGB changes do not clear invalid input");
        page.MetersTab.IsChecked = true;
        page.SourceBox.SelectedIndex = 4;
        Verify(page.Commit.IsEnabled && page.ApplySection(saved).Lighting == null,
            "an unfinished color does not block or leak into meter edits");
        page.PresetsTab.IsChecked = true;
        Verify(!page.Commit.IsEnabled, "the invalid field is still blocked on return");
        page.Red.Text = "19";
        var rebound = saved.Assign(Pad.A, new Binding(Operation.ToggleMasterMute));
        var next = new LightingPage(rebound, k7);
        next.Resume(page, false);
        Verify(next.HasDraft && next.Hex.Text == "#13579B" && next.Mute.Visibility == Visibility.Visible &&
            next.SourceChoice == MeterSource.Channel3 && next.ApplySection(rebound).MeterSource == MeterSource.Highest,
            "fresh mute bindings keep the unsaved RGB draft and isolate pending meter choices");
        next.KeyList.SelectedIndex = (int)Pad.D;
        Verify(next.KeyList.SelectedIndex == (int)Pad.D && next.ZoneCount.Text.Contains("1 / 12"),
            "individual key selection works without pinpointing a small preview");
        next.MetersTab.IsChecked = true;
        var cancel = new LightingPage(rebound, k7);
        cancel.Resume(next, true);
        Verify(cancel.EditingMeters && cancel.SourceChoice == MeterSource.Highest && cancel.Result!.Keys[0].First == 0x13579B,
            "cancel only discards the active meter tab");
        var host = OpenPage(Sample, k7, out var translated);
        translated.SetSelection(1);
        translated.EffectBox.SelectedIndex = (int)LightEffect.Solid;
        translated.Hex.Text = "#FEDCBA";
        string previous = Localization.Preference;
        try
        {
            host.ChangeLanguage("en");
            var english = (LightingPage)host.LightingHost.Content;
            Verify(english.SourceBox.Items[1].ToString() == Localization.Tr("MeterMax") &&
                english.EffectBox.SelectedItem.ToString() == Localization.Tr("FxSolid") &&
                english.Result!.Keys[0].First == 0xFEDCBA, "language switch translates lighting lists and retains edits");
        }
        finally { host.ChangeLanguage(previous); }
    }

    private static byte[] K6Frame()
    {
        // Same as diagnostics/check_deck_k6.py, plus the HID report ID.
        byte[] report = new byte[257];
        Convert.FromHexString("00a55afc05ff0b110818164b360000a0501b0001000b1108180f0f4636ff00ff001600").CopyTo(report, 0);
        return report;
    }

    private static byte[] K7Frame()
    {
        byte[] report = new byte[257];
        Convert.FromHexString("00a55afc05ff0b110818164b37000009501b0001000b1108180f0f46370700ff0016000900").CopyTo(report, 0);
        return report;
    }

    private static void CheckK7()
    {
        var k7 = DeckReport.Parse(K7Frame())!;
        Verify(k7 is { Model: "K7", HostLevel: 9, Mask: 9, Routing: MeterMode.Native, Meters: { Input: 7, Output: 255 } },
            "K7 offline device reply including source feedback");
        foreach (var pos in new[] { 28, 33, 35, 36 })
        {
            var invalid = K7Frame();
            invalid[pos] ^= 128;
            Verify(DeckReport.Parse(invalid) == null, $"K7 rejects invalid firmware reply at byte {pos}");
        }
        Snapshot state = new([new(99, ["game.exe"], false, true), new(10, ["browser.exe"], false),
            new(65, ["player.exe"], false), new(90, [], false)], [], "", []);
        int[] levels = [11, 3, 10, 11];
        Verify(MeterSignal.Encode(MeterSource.Device, state, levels) == 0 &&
            MeterSignal.Encode(MeterSource.Highest, state, levels) == 9 &&
            MeterSignal.Encode(MeterSource.Channel1, state, levels) == 1 &&
            MeterSignal.Encode(MeterSource.Channel2, state, levels) == 3 &&
            MeterSignal.Encode(MeterSource.Channel3, state, levels) == 9 &&
            MeterSignal.Encode(MeterSource.Channel4, state, levels) == 1, "K7 10/11 to 8/9, maximum ignores muted and missing sessions");
        state.Strips[2] = state.Strips[2] with { Level = 1 };
        Verify(MeterSignal.Encode(MeterSource.Channel3, state, levels) == 9 &&
            MeterSignal.Encode(MeterSource.Highest, state, [0, 0, 0, 0]) == 1 &&
            MeterSignal.Encode(MeterSource.Channel3, state, [0, 0, 11, 0]) == 10, "K7 post-fader peaks ignore stale snapshot volume, silence and full scale");
        int[] maximum = [0, 0, 11, 0];
        Verify(new[] { 0, 10, 20, 40, 100 }.Select(v => MeterSignal.Encode(MeterSource.Highest, state, maximum, 40, v) - 1)
            .SequenceEqual([0, 2, 5, 9, 9]), "K7 proportional volume, 40 percent reference, single rounding");
        Verify(MeterSignal.Encode(MeterSource.Channel3, state, levels, 40, 70) == 9 &&
            MeterSignal.Encode(MeterSource.Channel3, state, [0, 0, 0, 0], 40, 70) == 1 &&
            MeterSignal.Encode(MeterSource.Device, state, maximum, 40, 0) == 0 &&
            MeterSignal.Encode(MeterSource.Highest, state, maximum, 0, 0) == 10,
            "K7 peaks still move above the reference, silence, native output and opt-out are preserved");
        for (int reference = 1; reference <= 100; ++reference)
        for (int bars = 0; bars <= 11; ++bars)
        {
            int previous = 1;
            int[] signal = [0, 0, bars, 0];
            int normal = MeterSignal.Encode(MeterSource.Highest, state, signal);
            for (int volume = 0; volume <= 100; ++volume)
            {
                int encoded = MeterSignal.Encode(MeterSource.Highest, state, signal, reference, volume);
                if (encoded < previous || encoded > normal || volume >= reference && encoded != normal ||
                    volume == 0 && encoded != 1) throw new Exception("Invalid meter scaling");
                previous = encoded;
            }
        }
        Verify(true, "K7 all 121200 peak, system volume and reference combinations");
        var link = new DeckLink();
        var k6 = DeckReport.Parse(K6Frame());
        link.Observe(k6);
        link.Observe(k6);
        Verify(link.Command(5, 0, 15, host: 9) is [3, 0x4b, 0x36, 5, 22], "K7 peaks never sent to K6");
        link.Observe(k7);
        Verify(link.Command(5, 10, 15, host: 9) == null, "K7 double identification");
        link.Observe(k7);
        Verify(link.Command(9, 20, 15, host: 9) is [4, 0x4b, 0x37, 9, 72, 22] &&
            link.Command(9, 60, 15, host: 9) == null &&
            link.Command(9, 100, 15, host: 1) is [4, 0x4b, 0x37, 9, 8, 22] &&
            link.Command(9, 140, 15, host: 0) is [3, 0x4b, 0x37, 9, 22], "K7 frame coalescing, silence and immediate native restore");
        var rgb = new byte[36];
        for (byte level = 0; level <= 10; level++)
            foreach (var mode in Enum.GetValues<MeterMode>())
            {
                var packet = link.Command(9, 200, 15, rgb, mode, level)!;
                if (packet.Length != 41 || packet[3] != (128 | level << 3 | (int)mode) || !packet[4..^1].SequenceEqual(rgb))
                    throw new Exception("K7 RGB or layout mismatch");
            }
        Verify(link.Command(9, 250, 0, rgb, MeterMode.Peak, 1) is [3, 0x4b, 0x37, 64, 22],
            "K7 all RGB layouts and jack hold priority while peaks change");
    }

    private static void CheckK6(DeckReport k5, byte[] frame)
    {
        var k6 = DeckReport.Parse(K6Frame())!;
        Verify(k6 is { Model: "K6", Routing: MeterMode.MirrorOutput, CustomActive: true, Mask: 0 } &&
            k6.Meters == new DeckMeters(255, 255), "K6 emulated reply, mirrored output independent of mute");
        var link = new DeckLink();
        link.Observe(k5);
        link.Observe(k5);
        Verify(link.Command(9, 0, mode: MeterMode.Off) is [3, 0x4b, 0x35, 9, 0x16] &&
            link.Command(9, 40, 0, frame, MeterMode.Swap) is [39, 0x4b, 0x35, 0x80, .., 0x16],
            "K6 modes never reach K5");
        link.Observe(k6);
        Verify(link.Command(0, 80, mode: MeterMode.Off) == null, "K6 needs two confirmations");
        link.Observe(k6);
        Verify(link.Command(4, 120, 0, frame, MeterMode.MirrorOutput) is [39, 0x4b, 0x36, 0x82, .., 0x16] &&
            link.Command(4, 160, 0, frame, MeterMode.MirrorOutput) is [3, 0x4b, 0x36, 0x40, 0x16],
            "K6 keeps jack control priority");
        foreach (var mode in Enum.GetValues<MeterMode>())
        {
            var raw = K6Frame();
            raw[15] = (byte)(13 | (int)mode << 4);
            var parsed = DeckReport.Parse(raw)!;
            Verify(parsed.Routing == mode && parsed.Mask == 13 && !parsed.CustomActive &&
                link.Command(13, 200, 15, null, mode)!.SequenceEqual(mode == MeterMode.Native ?
                    new byte[] { 3, 0x4b, 0x36, 13, 0x16 } : [4, 0x4b, 0x36, 13, (byte)mode, 0x16]) &&
                link.Command(13, 240, 15, frame, mode)!.SequenceEqual(new byte[] { 39, 0x4b, 0x36, (byte)(128 + (int)mode) }
                    .Concat(frame).Append((byte)0x16)), $"K6 layout {mode} with mute or RGB");
        }
        var invalid = K6Frame();
        invalid[15] |= 1;
        Verify(DeckReport.Parse(invalid) == null, "K6 rejects malformed combined flags");
        invalid[15] = 0x10;
        invalid[16] = invalid[26] = 0;
        Verify(DeckReport.Parse(invalid)?.Routing == MeterMode.Native, "K6 expired lease returns to native");
        invalid[28] = 0x35;
        Verify(DeckReport.Parse(invalid) == null, "K6 rejects K5 tail");
    }

    private static Reading MeterReading(Reading previous)
    {
        // Same frame as diagnostics/check_deck_k5.py, including the HID report ID.
        byte[] report = new byte[257];
        Convert.FromHexString("00a55afc05ff0b110818164b35000000501b0001000b1108180f0f46350000ff001600").CopyTo(report, 0);
        return previous with
        {
            Message = previous.Message.Replace("K3", "K5"),
            Extension = DeckReport.Parse(report),
            Slots = [11, 17, 8, 24]
        };
    }

    private static void CheckControls(Reading k3, Action<Window, string> render)
    {
        var main = OpenPage(Sample, k3, out var dialog);
        dialog.SetSelection(1 << (int)Pad.A);
        static bool Shown(UIElement element) => element.Visibility == Visibility.Visible;
        foreach (var effect in Enum.GetValues<LightEffect>())
        {
            dialog.EffectBox.SelectedIndex = (int)effect;
            var style = new LightStyle(effect, 0xee2288, 0x2299dd);
            bool Changes(LightStyle other)
            {
                for (int i = 1; i <= 25; i++)
                {
                    Color SampleAt(LightStyle s) => Lighting.Sample(s, i % 12, i * .21, i / 30d, i * .04);
                    if (SampleAt(style) != SampleAt(other)) return true;
                }
                return false;
            }
            bool first = Changes(style with { First = 0x99ff22 });
            bool second = Changes(style with { Last = 0x99ff22 });
            Verify(Shown(dialog.Speed) == Changes(style with { Speed = 82 }) &&
                Shown(dialog.Brightness) == Changes(style with { Brightness = 28 }) &&
                Shown(dialog.ColorPicker) == first && Shown(dialog.Second) == second &&
                Shown(dialog.First) == second && !Shown(dialog.Mute) &&
                Shown(dialog.FaderOptions) == (effect == LightEffect.Fader), "only relevant controls for " + effect);
        }

        dialog.EffectBox.SelectedIndex = (int)LightEffect.Fader;
        dialog.FaderBox.SelectedIndex = 3;
        Verify(dialog.Result!.Keys[0].Fader == 2 && dialog.Result.Keys.Skip(1).All(s => s.Fader == null),
            "a position source can be assigned to an individual button");
        dialog.Update(Reading.Offline("offline"));
        Verify(dialog.PositionReadout.Text == Localization.Tr("NoData"), "missing fader is distinct from a measured zero");
        dialog.Update(k3 with { Slots = [14, 17, 0, 3], Extension = null });
        Verify(dialog.PositionReadout.Text == "0%", "physical fader readout can show a measured zero");
        dialog.Update(k3);
        dialog.SetSelection(LightScene.Bottom);
        dialog.EffectBox.SelectedIndex = (int)LightEffect.Fader;
        Verify(dialog.FaderBox.SelectedIndex == 0, "automatic faders follow the physical row");
        var faderPreview = OpenPage(Sample with { Lighting = dialog.Result }, MeterReading(k3), out var faderPage);
        faderPage.SetSelection(1);
        render(faderPreview, "lighting-fader");

        dialog.SetSelection(LightScene.All);
        dialog.EffectBox.SelectedIndex = (int)LightEffect.Spectrum;
        Verify(!Shown(dialog.ColorPicker) && !Shown(dialog.First) && !Shown(dialog.Second) && Shown(dialog.Mute),
            "spectrum has no palette until explicitly editing a mute color");
        dialog.Mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.Hex.Text = "#070809";
        Verify(Shown(dialog.ColorPicker) && dialog.Result!.Keys.All(s => s.Effect == LightEffect.Spectrum) &&
            dialog.Result.Keys[(int)Pad.Mic].MuteColor == 0x070809 && dialog.Result.Keys[(int)Pad.A].MuteColor == 0xffffff,
            "mute tint affects only mute bindings and leaves spectrum running");
        dialog.Mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(!Shown(dialog.ColorPicker), "mute preview closes without changing the effect");
        dialog.SetSelection(1 << (int)Pad.A);
        dialog.EffectBox.SelectedIndex = (int)LightEffect.Solid;
        dialog.SetSelection((1 << (int)Pad.A) | (1 << (int)Pad.B));
        Verify(!Shown(dialog.Speed) && Shown(dialog.Brightness) && !Shown(dialog.ColorPicker),
            "mixed selection only has shared controls");
        dialog.Hex.Text = "123456";
        Verify(dialog.Result!.Keys[0].Effect == LightEffect.Solid && dialog.Result.Keys[1].Effect == LightEffect.Spectrum,
            "hidden picker cannot change effects");
        dialog.SetSelection(LightScene.All);
        dialog.EffectBox.SelectedIndex = (int)LightEffect.Spectrum;
        dialog.Update(k3);
        Verify(main.LightingTab.IsChecked == true && main.DeckTab.IsChecked == false && main.MixerTab.IsChecked == false,
            "separate windows cannot clear the active lighting tab");
        render(main, "lighting-spectrum");
    }

    private static void CheckLightingRecovery(Reading k7)
    {
        var profile = Sample with { Lighting = LightScene.Wave, HoldMask = 15 };
        var live = k7 with { Slots = [19, 14, 17, 11], Generation = 4 };
        var window = OpenPage(profile, live, out var page);
        var sliders = page.PreviewDeck.Face.Children.OfType<Slider>().ToArray();
        bool Match() => sliders.Select(s => (int)Math.Round(s.Value)).SequenceEqual([45, 35, 55, 61]);
        Verify(Match(), "lighting preview uses the physical positions on first paint");

        var link = new DeckLink();
        byte[]? Poll(long time) => link.Command(0, time, 15, window.CurrentZoneFrame());
        link.Observe(live.Extension);
        link.Observe(live.Extension);
        Verify(Poll(0) is [39, ..], "a confirmed deck gets custom colors even with the window hidden");
        link.Observe(null);
        window.ShowReading(live with { Extension = null });
        window.RenderLights();
        Verify(Poll(45) == null, "an invalid extension blocks writes");
        link.Observe(live.Extension);
        window.ShowReading(live with { Extension = null });
        window.RenderLights();
        Verify(Poll(120) == null, "a single good report cannot authorize a write");
        link.Observe(live.Extension);
        Verify(Poll(184) is [39, 0x4B, 0x37, ..], "two fresh reports resume RGB without switching to native");
        window.ShowReading(live);

        var missing = Reading.Offline("offline");
        window.ShowReading(missing);
        Verify(window.CurrentZoneFrame() == null && Match() && sliders.All(s => s.Opacity is > 0 and < 1),
            "disconnect clears the USB frame but dims the last known preview positions");
        window.ShowReading(live with { Generation = 5, Slots = [0, 14, 17, 11] });
        Verify(sliders[3].Value == 0 && sliders[3].Opacity == 1, "an actual zero is visible immediately");

        var hidden = new MainWindow(Library.Default.Update(profile));
        hidden.ShowReading(live);
        hidden.ShowReading(missing);
        hidden.LightingTab.IsChecked = true;
        var first = (LightingPage)hidden.LightingHost.Content;
        var last = first.PreviewDeck.Face.Children.OfType<Slider>().Last();
        Verify(Math.Round(last.Value) == 61 && last.Opacity is > 0 and < 1,
            "first open during a dropout retains the fourth fader");
        hidden.ShowReading(live with { Generation = 5, Slots = [-1, 14, 17, 11] });
        Verify(last.Opacity == 0, "another device generation cannot inherit previous positions");
    }

    private static void CheckDeckAnimation(Reading k7, Action<Window, string> render)
    {
        var profile = Sample with { Lighting = LightScene.Wave };
        var deck = new MainWindow(Library.Default.Update(profile));
        deck.ShowReading(k7);
        deck.DeckLights.IsChecked = false;
        var keys = deck.ConsoleDeck.Face.Children.OfType<Button>().ToArray();
        Color[] Rims() => keys.Select(k => ((SolidColorBrush)k.BorderBrush).Color).ToArray();
        var mutedKey = keys.Single(k => System.Windows.Automation.AutomationProperties.GetName(k) == Binding.Names[(int)Pad.Monitor]);
        Snapshot Playing(bool mute) => new([new(null, [], false), new(54, ["brave.exe"], false),
            new(65, ["Spotify.exe"], false, mute), new(null, [], false)], [], "Windows · 2", []);
        deck.ShowSnapshot(Playing(true));
        var first = deck.RenderLights(320, true);
        var still = Rims();
        var second = deck.RenderLights(1750, true);
        Verify(first != null && second != null && !first.SequenceEqual(second) && still.SequenceEqual(Rims()) &&
            deck.DeckLights.Visibility == Visibility.Visible, "paused Deck holds all 12 colors while USB frames keep advancing");
        Verify(((SolidColorBrush)mutedKey.BorderBrush).Color == Colors.White, "pause during mute shows the mute color");
        deck.ShowSnapshot(Playing(false));
        deck.ShowMeters([0, 3, 7, 0]);
        deck.RenderLights(3000, true);
        var unmuted = Rims();
        Verify(((SolidColorBrush)mutedKey.BorderBrush).Color == Lighting.Sample(profile.Lighting.Keys[(int)Pad.Monitor],
            (int)Pad.Monitor, .320), "unmute while paused recovers the original frame");
        deck.ShowSnapshot(Playing(true));
        deck.RenderLights(4000, true);
        Verify(still.SequenceEqual(Rims()), "mute overlays a paused frame without moving any other color");
        deck.ShowSnapshot(Playing(false));
        deck.LightingTab.IsChecked = true;
        Verify(deck.DeckLights.Visibility == Visibility.Collapsed, "lighting editor has no Deck pause control");
        deck.DeckTab.IsChecked = true;
        deck.RenderLights(4750, true);
        Verify(unmuted.SequenceEqual(Rims()) && deck.TakeNative() == null, "switching tabs preserves a paused frame without native commands");
        render(deck, "deck-static");
        deck.DeckLights.IsChecked = true;
        deck.RenderLights(5000, true);
        Verify(!unmuted.SequenceEqual(Rims()), "resuming returns to the current live frame");
        deck.DeckLights.IsChecked = false;
        deck.RenderLights(5500, true);
        Verify(!unmuted.SequenceEqual(Rims()), "a new pause takes a new sample");

        var player = new LightPlayer();
        var held = new LightPlayer.Still();
        var initial = held.Render(player, null, 3, profile, null, [0, 0, 0, 0], 500, k7).ToArray();
        Verify(initial.SequenceEqual(held.Render(player, null, 3, profile, null, [0, 0, 0, 0], 6400, k7)) &&
            held.Render(player, null, 5, profile, null, [0, 0, 0, 0], 6500, k7).All(c => c == Colors.Red),
            "stock palette cycles stay still, but selecting a different mode changes the preview");
        foreach (var effect in Enum.GetValues<LightEffect>())
        {
            var scene = LightScene.Wave.Change(LightScene.All, s => s with { Effect = effect });
            var sample = held.Render(player, scene, 1, profile, Playing(false), [0, 1, 2, 0], 50, k7).ToArray();
            var moved = k7 with { Slots = [31, 31, 31, 31] };
            if (!sample.SequenceEqual(held.Render(player, scene, 1, profile, Playing(false), [11, 10, 9, 0], 3950, moved)))
                throw new Exception("Paused effect changed: " + effect);
        }
        Verify(true, "all Deck effects stay still across time, audio and fader changes");
    }

    private static void CheckLegends(Action<Window, string> render)
    {
        var deck = new Deck();
        deck.Present(Sample);
        var buttons = deck.Face.Children.OfType<Button>().ToArray();
        var bottom = buttons.Where(b => Canvas.GetTop(b) == 388).ToArray();
        var sides = buttons.Except(bottom).ToArray();
        var frames = new Color[12];
        var previous = new Color[8];
        bool smooth = true;
        for (int step = 0; step < 720; step++)
        {
            Array.Fill(frames, Lighting.Hue(step / 720d));
            deck.Illuminate(frames);
            for (int i = 0; i < sides.Length; i++)
            {
                var color = ((SolidColorBrush)sides[i].Foreground).Color;
                if (step > 0) smooth &= Math.Abs(color.R - previous[i].R) <= 8 && Math.Abs(color.G - previous[i].G) <= 8
                    && Math.Abs(color.B - previous[i].B) <= 8;
                previous[i] = color;
            }
            if (bottom.Any(b => b.Foreground != Brushes.Black)) throw new Exception("bottom ink changed");
        }
        Verify(bottom.Length == 4 && bottom.All(b => b.FontWeight == FontWeight.FromOpenTypeWeight(350)),
            "four bottom buttons keep thin black ink throughout the rainbow");
        Verify(sides.Length == 8 && smooth, "side lettering has no abrupt contrast switches");
        Array.Fill(frames, Colors.Black);
        deck.Illuminate(frames);
        Verify(bottom.All(b => ((SolidColorBrush)b.Background).Color.R >= 120) &&
            sides.All(b => ((SolidColorBrush)b.Foreground).Color.R >= 150), "dark LEDs keep the legends readable");
        var wave = LightScene.Wave.Keys[0];
        for (int i = 0; i < frames.Length; i++) frames[i] = Lighting.Sample(wave, i, 2.2);
        deck.Illuminate(frames);
        render(new Window
        {
            Width = 860,
            Height = 535,
            Background = new SolidColorBrush(Color.FromRgb(17, 18, 21)),
            FontFamily = new FontFamily("Segoe UI"),
            Content = deck
        }, "deck-legends");
        foreach (var b in sides.Where(b => b.Content is StackPanel))
        {
            var stack = (StackPanel)b.Content;
            var header = (DockPanel)stack.Children[0];
            Verify(header.Children.OfType<TextBlock>().Append((TextBlock)stack.Children[1]).All(t => t.Foreground == b.Foreground),
                "CUSTOM name, icon and letter share the same light");
        }
    }

    internal static void Run()
    {
        var wave = LightScene.Wave;
        CheckZoneMasks(wave);
        var scene = wave.Change(LightScene.Sides, s => s with { Effect = LightEffect.Gradient });
        scene = scene.Change(1 << 5, s => s with { Effect = LightEffect.Solid, First = 0xff713b, MuteColor = 0xfe0011 });
        string path = Path.GetFullPath(".build/check-lighting.json");
        var saved = Library.Default.Update(Sample with { HoldMask = 15 });
        saved.Update(saved.Current with { MeterSource = MeterSource.Channel3, MeterLayout = MeterMode.Swap }).Save(path);
        var routed = ProfileStore.Load(path);
        Verify(routed.Current is { MeterSource: MeterSource.Channel3, MeterLayout: MeterMode.Swap, Lighting: null } &&
            routed.Profiles.Values.Count(p => p.MeterSource != MeterSource.Device) == 1, "K7 peak source and layout persist per profile");
        Verify(routed.Current.MeterFullScale == 0 && !File.ReadAllText(path).Contains("MeterFullScale"),
            "K7 old profile format without reference");
        routed.Update(routed.Current with { MeterFullScale = 27 }).Save(path);
        var adjusted = ProfileStore.Load(path);
        Verify(adjusted.Current is { MeterFullScale: 27, HoldMask: 15, MeterSource: MeterSource.Channel3 } &&
            adjusted.Profiles.Values.Count(p => p.MeterFullScale > 0) == 1, "K7 reference persists only on this profile");
        foreach (int invalid in new[] { -1, 101 })
        {
            try { (Sample with { MeterFullScale = invalid }).Validate(); throw new Exception("Accepted invalid reference"); }
            catch (InvalidDataException) { }
        }
        saved.Save(path);
        Verify(!File.ReadAllText(path).Contains("Lighting") && ProfileStore.Load(path).Current.Lighting == null,
            "old profiles default to device lighting, no stock mode switch");
        Verify(!File.ReadAllText(path).Contains("MeterLayout") && ProfileStore.Load(path).Current.MeterLayout == MeterMode.Native,
            "old profiles keep the native meter layout");
        saved.Update(saved.Current with { MeterLayout = MeterMode.Off }).Save(path);
        var noMeters = ProfileStore.Load(path);
        Verify(noMeters.Current.MeterLayout == MeterMode.Off && noMeters.Current.Lighting == null &&
            noMeters.Profiles.Values.Count(p => p.MeterLayout != MeterMode.Native) == 1, "meter layout persists per profile without RGB");
        saved.Update(saved.Current with { Lighting = scene }).Save(path);
        var loaded = ProfileStore.Load(path);
        Verify(loaded.Current.HoldMask == 15 && loaded.Current.Lighting!.Keys.SequenceEqual(scene.Keys) &&
            loaded.Profiles.Values.Count(p => p.Lighting != null) == 1 && wave.Keys.All(k => k.Effect == LightEffect.Wave),
            "independent lighting and jack settings survive save and reload");
        var player = new LightPlayer();
        var faderStyle = new LightStyle(LightEffect.Fader, 0x0000ff, 0xff0000, Brightness: 100);
        var byPosition = wave.Change(LightScene.All, _ => faderStyle).Change(1, s => s with { Fader = 2 });
        saved.Update(saved.Current with { Lighting = byPosition }).Save(path);
        Verify(ProfileStore.Load(path).Current.Lighting!.Keys.SequenceEqual(byPosition.Keys),
            "physical fader sources and endpoints survive a profile round trip");
        var positions = new Reading(Link.Patched, [31, 0, 19, 9], "");
        var lights = player.Render(byPosition, Sample, null, [11, 0, 0, 0], 350, reading: positions);
        Verify(lights[4] == Colors.Blue && lights[7] == Colors.Red && lights[0] == lights[6]
            && lights[5] == Lighting.Mix(Colors.Blue, Colors.Red, 9 / 31d) && lights[6] == Lighting.Mix(Colors.Blue, Colors.Red, 19 / 31d),
            "silent fader effect follows physical travel, including remapped sources");
        var savedLights = lights.ToArray();
        Verify(player.Render(byPosition, Sample, null, [0, 11, 9, 11], 2350, reading: positions).SequenceEqual(savedLights)
            && !(faderStyle with { Fader = 4 }).Valid, "peaks and time cannot change the fader effect");
        var colors = player.Render(scene, Sample, null, [0, 0, 0, 0], 350, 1 << 5).ToArray();
        Verify(colors[5] == Lighting.Rgb(0xfe0011), "per-key mute color");
        var audioFx = wave.Change(LightScene.All, _ => new LightStyle(LightEffect.Audio, 0x0000ff, 0xff0000));
        var noApps = new Snapshot(Enumerable.Repeat(new Strip(null, [], false), 4).ToArray(), [], "", []);
        var stale = player.Render(audioFx, Sample, noApps, [11, 0, 0, 0], 350).ToArray();
        Verify(stale.SequenceEqual(player.Render(audioFx, Sample, noApps, [0, 0, 0, 0], 350)),
            "disappearing sessions leave neither the sides nor the bottom row lit at the previous peak");
        var frame = Lighting.Frame(colors);
        Verify(frame.Length == 36 && frame.All(b => b <= 20) && frame[18] == 20 && frame[19] == 1 && frame[20] == 0,
            "LINE IN occupies its own bounded RBG triplet");
        // V22's native LED buffer in wire order, independent of the Pad enum.
        Pad[] wire = [Pad.B, Pad.Voice, Pad.Lights, Pad.D, Pad.LineOut, Pad.Monitor,
            Pad.LineIn, Pad.Mic, Pad.C, Pad.A, Pad.Electric, Pad.Power];
        for (int i = 0; i < wire.Length; i++)
        {
            var c = new Color[12];
            c[(int)wire[i]] = Color.FromRgb(255, 51, 153);
            byte[] expected = new byte[36];
            expected[3 * i] = 20;
            expected[3 * i + 1] = 12;
            expected[3 * i + 2] = 4;
            Verify(Lighting.Frame(c).SequenceEqual(expected), $"isolated K4 LED for {wire[i]} at byte {3 * i}");
        }
        foreach (var fx in Enum.GetValues<LightEffect>())
        {
            var style = new LightStyle(fx, 0xff1133, 0x1177cc);
            var samples = Enumerable.Range(0, 30).Select(i => Lighting.Sample(style, 4, i * .2, i / 30d, i * .1));
            if (samples.Distinct().Count() == 1 && fx is not (LightEffect.Solid or LightEffect.Off)) throw new Exception(fx.ToString());
        }
        byte[] report = new byte[257];
        Convert.FromHexString(File.ReadLines(Path.Combine(AppContext.BaseDirectory, "K3Reports.hex")).First()).CopyTo(report, 0);
        var k3 = DeckReport.Parse(report)!;
        var deck = new DeckLink();
        deck.Observe(k3);
        deck.Observe(k3);
        Verify(deck.Command(6, 0, 15, frame) is [3, 0x4B, 0x33, 6, 0x16] &&
            !HidMonitor.NeedGains(k3, false) && HidMonitor.NeedGains(k3, true) && HidMonitor.NeedGains(null, false),
            "K3 never receives custom RGB, normal extended polling needs no gain requests");
        report[12] = 0x34;
        Verify(DeckReport.Parse(report) == null, "mismatched zone marker");
        report[28] = 0x34;
        var k4 = DeckReport.Parse(report)!;
        deck.Observe(k4);
        Verify(deck.Command(0, 40, 15, frame) == null, "zone commands wait for two K4 confirmations");
        deck.Observe(k4);
        var packet = deck.Command(0, 80, 15, frame);
        Verify(packet is [39, 0x4b, 0x34, 128, .., 0x16] && packet[4..^1].SequenceEqual(frame)
            && deck.Command(0, 120, 15, frame) is [3, 0x4b, 0x34, 0x4f, 0x16]
            && deck.Command(0, 160, 15, null) is [3, 0x4b, 0x34, 0, 0x16], "K4 animation, priority for jack control, immediate native restore");
        for (int i = 0; i < 7; i++)
        {
            deck.Command(0, 200 + i * 40, 6, frame);
            deck.Observe(k4);
        }
        Verify(deck.ZoneRejected && deck.Command(0, 650, 6, frame) is [3, 0x4B, 0x34, 0, 0x16],
            "K4 without RGB acknowledgment returns to built-in lighting");
        Verify(deck.Command(0, 700, 6, frame) is not [39, ..] && deck.ZoneRejected &&
            deck.Command(0, 740, 6, frame, revision: 1) is [39, ..] && !deck.ZoneRejected,
            "explicit zone save recovers after missing acknowledgments without racing a null frame");
        report[12] = report[28] = 0x35;
        Verify(DeckReport.Parse(report) == null, "reject a truncated K5 meter extension");
        report[33] = 0x16;
        for (int bit = 0; bit < 18; bit++)
        {
            Array.Clear(report, 29, 4);
            int side = bit / 9, pos = bit % 9;
            report[29 + side * 2 + pos / 8] = (byte)(1 << (pos % 8));
            var read = DeckReport.Parse(report)?.Meters;
            if (read == null || Enumerable.Range(0, 18).Any(i => read.Value.IsLit(i / 9, i % 9) != (i == bit)))
                throw new Exception("K5 LED bit order");
        }
        var k5 = DeckReport.Parse(report)!;
        var link5 = new DeckLink();
        link5.Observe(k4);
        link5.Observe(k5);
        Verify(k5.Model == "K5" && link5.Command(0, 0, 15, frame) == null, "K5 needs two matching confirmations");
        link5.Observe(k5);
        Verify(link5.Command(0, 40, 15, frame) is [39, 0x4b, 0x35, 128, .., 0x16] &&
            link5.Command(0, 80, 15, frame) is [3, 0x4b, 0x35, 0x4f, 0x16], "K5 zones and jack holds");
        foreach (int i in new[] { 28, 30, 32, 33, 34, 35, 256 })
        {
            var invalid = report.ToArray();
            invalid[i] ^= 0x80;
            Verify(DeckReport.Parse(invalid) == null, $"K5 rejects invalid meter data at {i}");
        }
        CheckK6(k5, frame);
        CheckK7();
        var gaps = new UpdateHistory();
        gaps.Received(100);
        gaps.Received(150);
        Verify(gaps.Count(3149) == 0 && gaps.Count(3150) == 1, "an ongoing update gap is visible");
        gaps.Received(3700);
        Verify(gaps.Count(3900) == 1, "no double counting after a stall");
        var start = Reading.Decode([15, 16, 24, 13], null, true) with { Extension = k3, SampledAt = 100 };
        var cycle = new StockSelection(4, start);
        Verify(cycle.Step(start, 100)?.Pad == Pad.Lights && cycle.Step(start, 150) == null, "stock selection waits for confirmation");
        cycle.Step(start with { Generation = 99 }, 155);
        Verify(cycle.Failed, "stop on device change");
        var late = new StockSelection(4, start);
        late.Step(start, 100);
        var delayed = start with { SampledAt = 4100, Extension = k3 with { Panel = k3.Panel! with { Rgb = (byte)(k3.Panel!.Rgb % 11 + 1) } } };
        Verify(late.Step(delayed, 4100) == null && late.Failed, "late RGB acknowledgment cannot advance the sequence");
        for (int from = 0; from < 12; from++)
            for (int to = 0; to < 12; to++)
            {
                var r = start with { Extension = k3 with { Panel = k3.Panel! with { Rgb = (byte)from } } };
                var request = new StockSelection(to, r);
                int step = from, count = 0;
                while (request.Step(r, r.SampledAt) is NativeCommand next)
                {
                    if (next.Pad != Pad.Lights || ++count > 11) throw new Exception("unbounded selection");
                    step = to == 0 ? 0 : step % 11 + 1;
                    r = r with { Extension = k3 with { Panel = k3.Panel! with { Rgb = (byte)step } } };
                }
                if (!request.Done || request.Failed || step != to) throw new Exception("stock mode");
            }
        Verify(true, "all 144 stock mode transitions including off and wrap");
    }

    private static void CheckZoneMasks(LightScene original)
    {
        for (int mask = 1; mask <= LightScene.All; ++mask)
        {
            var scene = original.Change(mask, k => k with { First = 0xff00ff });
            for (int key = 0; key < 12; ++key)
                if ((scene.Keys[key].First == 0xff00ff) != ((mask & (1 << key)) != 0))
                    throw new Exception($"Zone mask {mask} selected the wrong key {key}");
        }
        Verify(original.Keys.All(k => k.First != 0xff00ff), "all 4095 nonempty zone masks leave the source scene untouched");
        foreach (var preset in LightPreset.All)
        {
            var next = original.Change(LightScene.Sides, _ => preset.Style);
            next.Validate();
            if (!next.Keys.Skip(4).Take(4).SequenceEqual(original.Keys.Skip(4).Take(4)))
                throw new Exception($"Preset {preset.Key} overwrote the bottom row");
        }
        Verify(true, "every preset works on the side group without overwriting bottom buttons");
    }
}
