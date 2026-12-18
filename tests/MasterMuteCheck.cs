using System.IO;
using System.Windows;
using Sc3Mixer;
using static Logic;

// Exercise the real mixer queue without touching the user's default playback device.
internal static class MasterMuteCheck
{
    private sealed class TestAudio : IMixerAudio
    {
        public IReadOnlyList<IAppSession> Sessions { get; } = [];
        public int Errors => 0;
        public IOutputVolume? Output { get; private set; }
        internal IOutputVolume? Default { get; set; }
        public bool RefreshOutput(bool enabled)
        {
            var next = enabled ? Default : null;
            bool matched = next != null && ReferenceEquals(Output, next);
            Output = next;
            return matched;
        }
        public void Refresh() { }
        public void Dispose() { }
    }

    internal static MainWindow Preview(Library library, Reading reading, Snapshot sessions)
    {
        var assigned = library.Current.Assign(Pad.D, new(Operation.ToggleMasterMute, 3));
        var window = new MainWindow(library.Update(assigned));
        window.SelectPad(Pad.D);
        window.ShowReading(reading);
        window.ShowSnapshot(sessions);
        Verify(window.TargetChoice.Visibility == Visibility.Collapsed && !window.TryAction.IsEnabled &&
            window.OutputTarget.Visibility == Visibility.Visible, "global mute requires an output, never a channel");
        Strip device = new(65, [], false, OutputName: "Наушники (FIFINE SC3)");
        window.ShowSnapshot(sessions with { Output = device });
        Verify(window.TryAction.IsEnabled && (string)window.TryAction.Content == "Выключить звук Windows" &&
            window.OutputDevice.Text == device.OutputName && window.OutputState.Text.Contains("65%"),
            "CUSTOM shows the default output and the next mute action");
        window.ShowReading(reading with { Extension = reading.Extension! with { Key = 13, Sequence = 9 } });
        Verify(window.RecentAction.Text.Contains("CUSTOM D") && window.RecentAction.Text.Contains("Общий Mute Windows"),
            "USB CUSTOM D dispatches global mute without a master fader");
        window.ShowSnapshot(sessions with { Output = device with { Muted = true } });
        Verify((string)window.TryAction.Content == "Вернуть звук Windows" && window.OutputState.Text == "Звук выключен",
            "screen follows mute changes from the audio worker");
        window.SelectPad(Pad.LineOut);
        Verify(window.TargetChoice.Visibility == Visibility.Visible && window.OutputTarget.Visibility == Visibility.Collapsed,
            "returning to channel mute restores its target picker");
        window.SelectPad(Pad.D);
        return window;
    }

    internal static void Run(Profile profile)
    {
        CheckMeterReset(profile);
        var binding = new Binding(Operation.ToggleMasterMute, 3, 0x72);
        var configured = profile.Assign(Pad.D, binding);
        string file = Path.GetFullPath(".build/check-master-mute.json");
        Library.Default.Update(configured).Save(file);
        var loaded = ProfileStore.Load(file).Current;
        Verify(loaded.Get(Pad.D) == binding && !binding.UsesChannel && binding.Describe(loaded) == "Общий Mute Windows" &&
            loaded.Channels.All(c => !c.Master) && loaded.Match("Discord.exe", "") == 3,
            "CUSTOM master mute and hotkey round-trip independently of the four app channels");
        Verify((int)Operation.ToggleMute == 5 && (int)Operation.Louder == 7 && (int)Operation.ToggleMasterMute == 8 &&
            Binding.Actions.Length == Enum.GetValues<Operation>().Length, "old saved button IDs retain their meaning");

        var first = new TestOutput();
        var second = new TestOutput { Level = 47 };
        var audio = new TestAudio { Default = first };
        var bottom = configured.Assign(Pad.Monitor, new(Operation.ToggleMasterMute));
        var both = configured.Change(1, configured.Channels[1] with { Master = true, Limit = 30 });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        int step = 0;
        Mixer mixer = null!;
        mixer = new Mixer(configured, snapshot =>
        {
            switch (step++)
            {
                case 0:
                    Verify(snapshot.Output is { Available: true, Muted: false } && !binding.IsMuted(snapshot),
                        "default Windows output tracked with no sessions or master fader");
                    mixer.ToggleMasterMute();
                    break;
                case 1:
                    Verify(first is { Muted: true, Level: 38 } && binding.IsMuted(snapshot) &&
                        DeckSync.Lights(configured, snapshot) == 0 && DeckSync.Lights(bottom, snapshot) == 4,
                        "global mute affects only playback and lights only buttons bound to it");
                    mixer.ToggleMasterMute();
                    mixer.ToggleMasterMute();
                    break;
                case 2:
                    Verify(first is { Muted: true, Level: 38 }, "two quick default-output presses cancel");
                    mixer.ToggleMasterMute();
                    break;
                case 3:
                    Verify(!first.Muted && first.Level == 38, "second master mute restores sound at the same volume");
                    audio.Default = second;
                    mixer.ToggleMasterMute();
                    break;
                case 4:
                    Verify(!first.Muted && !second.Muted && snapshot.Output?.Level == 47,
                        "an output switch discards the in-flight mute");
                    audio.Default = null;
                    mixer.ToggleMasterMute();
                    break;
                case 5:
                    Verify(!binding.IsMuted(snapshot) && snapshot.Output?.Available == false && !second.Muted,
                        "missing endpoint clears the button state without a deferred mute");
                    audio.Default = second;
                    mixer.Configure(both);
                    break;
                case 6:
                    Verify(snapshot.Strips[1] is { Level: 47, Muted: false }, "newly available output keeps its own state");
                    mixer.ToggleMasterMute();
                    break;
                case 7:
                    Verify(snapshot.Strips[1] is { Muted: true, Level: 47 } && binding.IsMuted(snapshot) &&
                        DeckSync.Lights(both, snapshot) == 2, "master fader and CUSTOM share one state without clamping volume");
                    mixer.ToggleMute(1);
                    break;
                case 8:
                    Verify(!binding.IsMuted(snapshot) && !second.Muted, "unmute via master fader updates CUSTOM");
                    stop.Cancel();
                    break;
            }
        }, message => throw new Exception(message), () => audio);
        mixer.Run(stop.Token);
        if (step != 9) throw new Exception("incomplete master mute sequence");

        using var end = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        int count = 0;
        audio.Default = first;
        mixer = new Mixer(both, snapshot =>
        {
            if (++count == 1)
            {
                _ = mixer.Readback(end.Token);
                mixer.ToggleMasterMute();
                mixer.SetLevel(1, 25);
                audio.Default = second;
            }
            else if (count == 3) end.Cancel();
        }, message => throw new Exception(message), () => audio);
        mixer.Run(end.Token);
        Verify(count == 3 && second is { Muted: false, Level: 47 } && first is { Muted: false, Level: 38 },
            "commands queued before a refresh cannot follow the old output to a new one");
    }

    private static void CheckMeterReset(Profile profile)
    {
        var master = profile.Change(2, profile.Channels[2] with { Master = true });
        var audio = new TestAudio { Default = new TestOutput { Level = 1, Signal = 1 } };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Snapshot? current = null;
        var observed = new List<int>();
        var worker = new Mixer(master, s => current = s, msg => throw new Exception(msg), () => audio)
        {
            MeterVisible = true, TrackMeterVolume = true
        };
        worker.Meter = (peaks, level, source) =>
        {
            observed.Add(MeterSignal.Encode(MeterSource.Channel3, current, peaks, 1, level, source) - 1);
            if (observed.Count == 1)
            {
                audio.Default = new TestOutput { Level = 1, Signal = 0 };
                _ = worker.Readback(stop.Token);
            }
            else stop.Cancel();
        };
        worker.Run(stop.Token);
        Verify(observed.SequenceEqual([9, 0]), "K7 forgets the previous endpoint even when rounded bars and volume are identical");
    }
}
