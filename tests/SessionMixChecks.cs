using System.Runtime.InteropServices;
using Sc3Mixer;
using static Logic;

internal static class SessionMixChecks
{
    private sealed class Session(string id, string exe, int initial) : IAppSession
    {
        public string Id => id;
        public string Exe => exe;
        public string Path { get; set; } = "";
        internal bool RejectMute { get; init; }
        public bool Muted
        {
            get => Disconnected ? throw new COMException() : field;
            set
            {
                if (RejectMute) throw new COMException();
                field = value;
            }
        }
        internal float Signal { get; init; }
        public float Peak() => Signal;
        internal int Writes { get; private set; }
        internal bool Disconnected { get; set; }
        public int Level
        {
            get => Disconnected ? throw new COMException() : field;
            set { field = value; Writes++; }
        } = initial;
    }

    private sealed class Audio(Session session) : IMixerAudio
    {
        public IReadOnlyList<IAppSession> Sessions => [session];
        public int Errors => 0;
        public IOutputVolume? Output { get; set; }
        public bool RefreshOutput(bool enabled) => false;
        private int refreshes;
        internal Action<int>? Refreshing { get; init; }
        public void Refresh() => Refreshing?.Invoke(++refreshes);
        public void Dispose() { }
    }

    private static void VolumeMeter(Profile profile)
    {
        var session = new Session("music", "Spotify.exe", 100) { Signal = 1 };
        var device = new TestOutput { Level = 40 };
        var audio = new Audio(session) { Output = device };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Snapshot? latest = null;
        var seen = new List<int>();
        var mixer = new Mixer(profile, s => latest = s, error => throw new Exception(error), () => audio)
        {
            MeterVisible = true, TrackMeterVolume = true
        };
        mixer.Meter = (peaks, volume, outputPeak) =>
        {
            if (seen.Count >= 4 && peaks[2] != 11) throw new Exception("Master change altered channel bar");
            seen.Add(MeterSignal.Encode(MeterSource.Highest, latest, peaks, 40, volume, outputPeak) - 1);
            switch (seen.Count)
            {
                case 1: mixer.SetLevel(2, 0); break;
                case 2: mixer.SetLevel(2, 25); break;
                case 3: mixer.SetLevel(2, 50); break;
                case 4: mixer.SetLevel(2, 100); break;
                case 5: device.Level = 20; break;
                case 6: device.Muted = true; break;
                case 7: device.Muted = false; break;
                case 8: audio.Output = null; break;
                default: stop.Cancel(); break;
            }
        };
        mixer.Run(stop.Token);
        Verify(seen.SequenceEqual([9, 0, 2, 5, 9, 5, 0, 5, 0]) && session.Writes == 4 && device.Level == 20,
            "K7 steady audio follows fader, wheel, master mute and missing output with only four requested writes");
    }

    private static void FaderPeaks()
    {
        var music = new Session("a", "music.exe", 39) { Signal = 0.34f };
        var lower = new Session("b", "second.exe", 100) { Signal = 0.01f };
        var muted = new Session("c", "muted.exe", 100) { Signal = 1, Muted = true };
        var lost = new Session("d", "lost.exe", 100) { Signal = 1, Disconnected = true };
        Verify(Mixer.SessionBars([music, lower, muted, lost], 0) == 4 &&
            Mixer.SessionBars([muted, lost], 11) == 0, "K7 pairs each peak with its own fader before taking the maximum");
        Snapshot state = new([new(null, [], false), new(null, [], false),
            new(39, ["music.exe"], false), new(null, [], false)], [], "", []);
        int[] heights = [0, 10, 25, 50, 75, 100];
        var readings = heights.Select(level =>
        {
            music.Level = level;
            int height = Mixer.SessionBars([music], 0);
            return MeterSignal.Encode(MeterSource.Channel3, state, [0, 0, height, 0]) - 1;
        });
        Verify(readings.SequenceEqual([0, 1, 2, 4, 6, 7]), "K7 same 0.34 peak follows the channel with Windows scaling off");
        music.Level = 0;
        Verify(Mixer.SessionBars([music], 11) == 0 && Mixer.SessionBars([lower], 6) == 5,
            "K7 zero cuts the bar immediately while natural decay stays smooth");
        var master = state with { Strips = [.. state.Strips.Take(3), new(20, [], false, OutputName: "Default")] };
        Verify(MeterSignal.Encode(MeterSource.Channel4, master, [0, 0, 0, 2], 40, 20, 11) == 6 &&
            MeterSignal.Encode(MeterSource.Channel4, master, [0, 0, 0, 2], 0, 20, 11) == 3,
            "K7 master fader uses the reference exactly once");
    }

    internal static void Run(Profile profile)
    {
        VolumeMeter(profile);
        FaderPeaks();
        NewSessionFaders(profile);
        var longMix = new SessionMix(profile);
        var longDeck = new DeckLink();
        var motion = new Movement();
        var player = new LightPlayer();
        var wave = LightScene.Wave;
        var level = new Session("browser", "brave.exe", 45);
        longMix.Refresh([level]);
        var hardware = new DeckReport(0, 0, 0, 78, new PanelState(27, 0, 1, false), new JackLevels(15, 17, 8, 13, 15, 15), true, true);
        var reading = new Reading(Link.Patched, [15, 17, 8, 13], "", Extension: hardware);
        int[] peaks = [0, 0, 0, 0];
        int changes = 0;
        for (long ms = 0; ms < 1800000; ms += HidMonitor.ExtendedPeriodMs)
        {
            if (ms % 1000 == 0)
            {
                if (ms % 60000 == 0) level = new Session(ms.ToString(), "brave.exe", 45);
                longMix.Refresh([level]);
                if (longMix.Read(MasterVolume.Read(null), 0).Strips[1] is not { Level: 45, Muted: false } || level.Writes != 0)
                    throw new Exception("unexpected change on session recreation");
            }
            longDeck.Observe(hardware);
            var frame = Lighting.Frame(player.Render(wave, profile, null, peaks, ms));
            if (ms > 0 && longDeck.Command(0, ms, 15, frame) is not { Length: 41 }) throw new Exception("lost frame");
            motion.Accept(reading, profile, (_, _) => changes++);
        }
        Verify(changes == 0, "30 simulated minutes, 45000 frames, Brave session changes, no spontaneous fader writes");

        var config = profile.Change(1, profile.Channels[1] with { Limit = 65, Folders = [@"D:\XboxGames\Manual"] });
        var mix = new SessionMix(config);
        Snapshot Read() => mix.Read(MasterVolume.Read(null), 0);
        mix.Refresh([]);
        Verify(Read().Strips.All(s => !s.Available && s.Level == null), "silence at startup has no measured level");
        mix.SetLevel(1, 0);
        Verify(Read().Strips[1] is { Level: 0, Available: false }, "an explicit zero survives a silent channel");
        var first = new Session("one", "BRAVE.exe", 40);
        var second = new Session("two", "brave.exe", 60) { Muted = true };
        mix.Refresh([first, second]);
        Verify(Read().Strips[1] is { Available: true, Level: 0, Active.Length: 1, SomeMuted: true } &&
            first.Level == 0 && second.Level == 0, "a queued zero reaches both sessions exactly once");
        first.Level = 12;
        mix.Refresh([first, second]);
        Verify(Read().Strips[1] is { Level: 12, Mixed: true } && first.Writes == 2 && second.Writes == 1,
            "refresh preserves external volume changes");
        mix.Mute(1, null);
        mix.SetLevel(1, 95);
        Verify(Read().Strips[1] is { Level: 65, Muted: true, Mixed: false }, "channel limit and whole-group mute");
        mix.Mute(1, null);
        mix.Mute(1, null);
        Verify(Read().Strips[1].Muted, "two fast toggles respect the pending mute");
        first.Disconnected = true;
        Verify(Read().Strips[1] is { Level: 65, Available: true, Muted: true },
            "one disappearing session does not block the rest");
        mix.Mute(1, null);
        Verify(!Read().Strips[1].Muted && !second.Muted, "broken mute getter does not block a healthy session");
        var game = new Session("three", "demo.exe", 48) { Path = @"D:\XboxGames\Automatic\demo.exe" };
        mix.Refresh([game]);
        Verify(Read().AutoApps.SequenceEqual(["demo.exe"]), "game detected by library");
        mix.Mute(0, true);
        game.Path = @"D:\XboxGames\Manual\demo.exe";
        mix.Refresh([game]);
        var routed = Read();
        Verify(!game.Muted && routed.AutoApps.Length == 0 && game.Level == 65 && !routed.Strips[0].Available,
            "a folder takes precedence and an old mute cannot follow the session to another channel");
        var replacement = new Session("three", "brave.exe", 30);
        mix.Refresh([]);
        mix.Refresh([replacement]);
        Verify(Read().Strips[1].Level == 65 && replacement.Writes == 1, "an expired ID can be reused by a new session");

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var mixer = new Mixer(config, snapshot =>
        {
            if (snapshot.Strips[1].Level == 52) stop.Cancel();
        }, message => throw new Exception(message), () => new Audio(replacement));
        mixer.SetLevel(1, 18);
        // Stopping the worker must not cancel an already published asynchronous continuation.
        var midway = mixer.Readback(CancellationToken.None);
        mixer.SetLevel(1, 52);
        mixer.Run(stop.Token);
        Verify(midway.GetAwaiter().GetResult().Strips[1].Level == 18 && replacement.Level == 52,
            "macro readback observes earlier commands and excludes later ones");

        CheckMacro(config, false).GetAwaiter().GetResult();
        CheckMacro(config, true).GetAwaiter().GetResult();
    }

    private static void NewSessionFaders(Profile profile)
    {
        var mix = new SessionMix(profile);
        var output = MasterVolume.Read(null);
        long now = Environment.TickCount64;
        var position = new Reading(Link.Patched, [20, 17, 18, 13], "", Generation: 1, SampledAt: now,
            Extension: new DeckReport(0, 0, 0, 75, new PanelState(27, 0, 1, false),
                new JackLevels(20, 17, 7, 13, 15, 15), true));
        var faders = new LaunchFaders(position with { SampledAt = now - 40 }, position);
        var browser = new Session("existing", "brave.exe", 24);
        var song = new Session("music1", "spotify.exe", 100);
        mix.Refresh([browser], faders);
        mix.Read(output, 0);
        mix.Refresh([browser, song], faders);
        Verify(mix.Read(output, 0).Strips[2].Level == 58 && song.Writes == 1 && browser.Writes == 0,
            "new Spotify session uses the resting fader, existing browser is untouched");
        song.Level = 35;
        var quiet = new Session("music2", "spotify.exe", 7) { Muted = true };
        mix.Refresh([browser, song, quiet], faders);
        mix.Read(output, 0);
        mix.Refresh([browser, song, quiet], faders);
        mix.Read(output, 0);
        Verify(song.Level == 35 && song.Writes == 2 && quiet.Level == 58 && quiet.Writes == 1 && quiet.Muted,
            "new sessions can rise to the fader without unmuting or resetting a neighbour");
        mix.SetLevel(2, 15);
        mix.Read(output, 0);
        mix.Refresh([browser], faders);
        mix.Refresh([browser, song], faders);
        Verify(mix.Read(output, 0).Strips[2].Level == 58, "reopened Spotify follows the fader over an old software level");
        var limited = profile.Change(2, profile.Channels[2] with { Limit = 70 });
        Verify(faders.Level(limited, 2, now) == 41 && faders.Level(profile, 2, now + 800) == null &&
            faders.Level(profile with { Mode = SourceMode.Screen }, 2, now) == null &&
            faders.Level(profile with { Mode = SourceMode.LineIn }, 2, now) == null &&
            (faders with { Latest = position with { Generation = 2 } }).Level(profile, 2, now) == null &&
            (faders with { Latest = position with { Slots = [20, 17, 31, 13] } }).Level(profile, 2, now) == null,
            "fader launch respects limits, mode, age, reconnect and ADC spikes");
        var master = profile.Change(2, profile.Channels[2] with { Master = true });
        Verify(faders.Level(master, 2, now) == null, "launch sync never adjusts the master output");
    }

    private static async Task CheckMacro(Profile profile, bool cancel)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var item = new Session("one", "brave.exe", 38) { RejectMute = !cancel };
        var audio = new Audio(item)
        {
            // Initial enumeration, macro readback, then its first write.
            Refreshing = n => { if (cancel && n == 3) run.Cancel(); }
        };
        var mixer = new Mixer(profile, _ => { }, message => throw new Exception(message), () => audio);
        IActionHost host = new WindowsActionHost(mixer, () => profile);
        ActionStep level = new("Level", Channel: 1, Value: 83), mute = new("Mute", Channel: 1);
        int steps = 0;
        var action = ActionCatalog.Run(cancel ? [level, mute] : [mute, level], host, _ => steps++, run.Token);
        var worker = Task.Run(() => mixer.Run(stop.Token));
        try
        {
            bool stopped = false;
            try { await action; }
            catch (OperationCanceledException) when (cancel) { stopped = true; }
            catch (InvalidOperationException) when (!cancel) { stopped = true; }
            await mixer.Readback(stop.Token);
            Verify(stopped && steps == 1 && item.Level == 38 && !item.Muted, cancel
                ? "cancelling during refresh leaves no delayed macro write"
                : "a rejected mute stops the macro before the next level change");
        }
        finally
        {
            stop.Cancel();
            await worker;
        }
    }
}
