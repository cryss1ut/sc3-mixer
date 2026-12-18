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
        public float Peak() => 0;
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
        public IOutputVolume? Output => null;
        public bool RefreshOutput(bool enabled) => false;
        private int refreshes;
        internal Action<int>? Refreshing { get; init; }
        public void Refresh() => Refreshing?.Invoke(++refreshes);
        public void Dispose() { }
    }

    internal static void Run(Profile profile)
    {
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
