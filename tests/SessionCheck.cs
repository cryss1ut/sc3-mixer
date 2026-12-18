using System.IO;
using System.Media;
using Sc3Mixer;

// Only this test process plays silent PCM. Never use another program as a test target.
internal static class SessionCheck
{
    internal static void Run()
    {
        using var buffer = new MemoryStream();
        var wave = new BinaryWriter(buffer);
        wave.Write("RIFF"u8); wave.Write(32036); wave.Write("WAVEfmt "u8);
        wave.Write(16); wave.Write((short)1); wave.Write((short)1); wave.Write(16000);
        wave.Write(32000); wave.Write((short)2); wave.Write((short)16);
        wave.Write("data"u8); wave.Write(32000); wave.Write(new byte[32000]);
        buffer.Position = 0;
        using var player = new SoundPlayer(buffer);
        player.PlayLooping();
        Thread.Sleep(500);
        using var audio = new AudioDevices();
        audio.Refresh();
        var own = audio.Sessions.First(s => s.Pid == Environment.ProcessId);
        int before = own.Level;
        bool muted = own.Muted;
        var channels = Profile.Default.Channels.Select(c => c with { Apps = [], AutoGames = false }).ToArray();
        channels[2] = channels[2] with { Apps = [own.Exe] };
        Logic.Verify(own.Exe.Equals("Checks.exe", StringComparison.OrdinalIgnoreCase)
            && audio.Sessions.All(s => s.Exe != own.Exe || s.Pid == own.Pid), "exclusive test process");
        using var stop = new CancellationTokenSource();
        var mixer = new Mixer(new(channels), _ => { }, msg => throw new Exception(msg), static () => new AudioDevices());
        mixer.MeterVisible = true;
        var job = Task.Run(() => mixer.Run(stop.Token));
        try
        {
            var movement = new Movement();
            var origin = Reading.Decode([12, 14, 16, 18], null, true);
            var moved = Reading.Decode([12, 14, 7, 18], null, true);
            foreach (var r in new[] { origin, moved, moved }) movement.Accept(r, new(channels), mixer.SetLevel);
            Logic.Verify(SpinWait.SpinUntil(() => own.Level == 23, 3000), "simulated USB movement -> Windows session 23%");
            mixer.SetMute(2, true);
            Logic.Verify(SpinWait.SpinUntil(() => own.Muted, 3000) && own.Level == 23, "mute preserves volume");
            mixer.SetMute(2, false);
            Logic.Verify(SpinWait.SpinUntil(() => !own.Muted, 3000), "unmute");
            var edge = new SwitchEdge();
            var mapping = Profile.Default.Assign(Pad.LineIn, new Binding(Operation.ToggleMute, 2, Hardware: true));
            void Sample(int gain)
            {
                if (edge.Accept(SwitchEdge.Line([gain], 15), 15, 1)) mixer.ToggleMute(mapping.Get(Pad.LineIn).Channel);
            }
            Sample(15); Sample(15); Sample(0); Sample(0); Sample(0);
            Logic.Verify(SpinWait.SpinUntil(() => own.Muted, 3000) && own.Level == 23,
                "LINE IN MUTE simulated gain change toggles the chosen Windows channel");
            Sample(15); Sample(15); Sample(15);
            Logic.Verify(SpinWait.SpinUntil(() => !own.Muted, 3000) && own.Level == 23,
                "second edge restores session without changing volume");
            mixer.ToggleMute(2);
            mixer.ToggleMute(2);
            mixer.SetLevel(2, 24);
            Logic.Verify(SpinWait.SpinUntil(() => own.Level == 24, 3000) && !own.Muted, "two rapid toggles cancel");
            Thread.Sleep(1300);
            mixer.SetLevel(2, 37);
            Logic.Verify(SpinWait.SpinUntil(() => own.Level == 37, 3000), "volume control after session refresh");
        }
        finally
        {
            stop.Cancel();
            try { job.GetAwaiter().GetResult(); }
            finally
            {
                own.Level = before;
                own.Muted = muted;
                player.Stop();
            }
        }
    }
}
