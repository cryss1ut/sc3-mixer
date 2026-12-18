using System.Windows;
using System.Windows.Controls;
using Sc3Mixer;
using static Logic;
using static Sc3Mixer.Localization;

internal static class MixerPositionChecks
{
    internal static void Run(Library library, Reading k3, Action<Window, string> render)
    {
        var empty = new Strip(null, [], false);
        var silent = new Snapshot([empty, empty, empty, empty], [], Tr("SessionCount", 1), []);
        var main = new MainWindow(library);
        main.MixerTab.IsChecked = true;
        var cards = main.Cards.Children.Cast<ChannelCard>().ToArray();
        var physical = main.ConsoleDeck.Face.Children.OfType<Slider>().ToArray();
        var reading = k3 with { Slots = [14, 16, 19, 12], Message = Tr("K3Held") };
        main.ShowSnapshot(silent);
        Verify(cards.All(c => c.Percent.Text == "—"), "missing audio and USB show no invented percentage");
        main.ShowReading(reading);
        Verify(cards.Select(c => c.Percent.Text).SequenceEqual(["52%", "39%", "61%", "45%"]) &&
            cards.Zip(physical).All(p => Math.Abs(p.First.Level.Value - p.Second.Value) < 0.001) &&
            cards.All(c => !c.Mute.IsEnabled && c.Activity.Text == Tr("FaderPreview")),
            "silent mixer immediately matches all four positions, independent of fixed K3 gains");
        main.ShowSnapshot(silent);
        Verify(cards.All(c => c.Level.Value > 0) && silent.Strips.All(s => s.Level == null),
            "empty Windows refresh preserves the display without creating pending levels");
        render(main, "mix-waiting");

        var active = silent with
        {
            Strips = [new(0,["game.exe"],false),new(32,["brave.exe"],false,true),
            new(74,[],false),empty]
        };
        main.ShowSnapshot(active);
        Verify(cards.Select(c => c.Percent.Text).SequenceEqual(["0%", "32%", "61%", "45%"]) &&
            cards[0].Mute.IsEnabled && cards[1].Activity.Text == Tr("Muted") &&
            cards[2].Activity.Text == Tr("FaderPreview"),
            "live zero and mute take precedence, absent apps preview the launch fader");
        main.ShowReading(Reading.Offline("offline"));
        Verify(cards[3].Percent.Text == "—" && cards[3].Level.Value == 0 && cards[1].Level.Value == 32 &&
            cards[2].Percent.Text == "74%" && cards[2].Activity.Text == Tr("OnLaunch"),
            "disconnect clears only the fader preview and restores the pending value");
        main.ShowReading(reading with { Generation = reading.Generation + 1, Slots = [22, 17, 9, 20] });
        Verify(cards[3].Percent.Text == "71%" && cards[0].Percent.Text == "0%",
            "reconnect refreshes the resting fader without overriding an active zero");

        var other = new MainWindow(library);
        other.ShowReading(reading);
        var browser = (ChannelCard)other.Cards.Children[1];
        Verify(browser.Percent.Text == "39%", "USB can arrive before the first Windows snapshot");
        other.ShowSnapshot(silent);
        other.ShowReading(Reading.Decode(null, [17], false));
        Verify(browser.Percent.Text == "55%" && other.Cards.Children.Cast<ChannelCard>().Count(c => c.Level.Value > 0) == 1,
            "stock SC3 previews only the LINE IN assignment");

        var mapped = library.Current.Channels[0] with { Slot = 2, Limit = 40 };
        ChannelLevel Display(Channel c, SourceMode mode = SourceMode.Four) =>
            ChannelLevel.Display(empty, c, mode, reading);
        Verify(Display(mapped).Text == "25%" && Math.Abs(Display(mapped).Value!.Value - 19 * 40d / 31) < 0.001,
            "preview uses the remapped slot and the channel ceiling");
        Verify(Display(mapped with { Master = true }).Value == null && Display(mapped with { Enabled = false }).Value == null &&
            Display(mapped, SourceMode.Screen).Value == null && Display(mapped, SourceMode.LineIn).Value == null &&
            ChannelLevel.Display(empty, mapped, SourceMode.Four, reading with { Slots = [9, 2, -1, 8] }).Value == null &&
            ChannelLevel.Display(empty, mapped, SourceMode.Four, reading with
            {
                Extension = reading.Extension! with
                {
                    Jacks = reading.Extension.Jacks! with { Seen = 11, Held = 2 }
                }
            }).Value == null,
            "missing master output, disabled, screen-only, unreported and invalid faders have no preview");
    }
}
