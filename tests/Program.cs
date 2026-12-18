using System.IO;
using Sc3Mixer;

try
{
    Run(args);
}
catch (Exception error)
{
    // Report failed assertions to CI without opening a Windows crash dialog.
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}

static void Run(string[] args)
{
    if (args is ["--patcher-input", var input])
    {
        PatcherChecks.TestInput(input);
        return;
    }
    if (args is ["--k3-status"] or ["--k3-motion"])
    {
        try { K3Check.Run(args[0] == "--k3-motion"); }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine(ex.Message);
            Environment.ExitCode = 1;
        }
        return;
    }

    if (args.Contains("--switches"))
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        int total = 0, mic = 0, line = 0, changes = 0;
        var left = new SwitchEdge();
        var right = new SwitchEdge();
        HidMonitor.Run(r =>
        {
            if (++total == 1) Console.WriteLine($"{r.Message}, MIC {r.Slots[1]}, LINE IN {r.Slots[3]}");
            if (r.MicMuted.HasValue) mic++;
            if (r.LineMuted.HasValue) line++;
            if (left.Accept(r.MicMuted, r.Slots[1], r.Generation)) changes++;
            if (right.Accept(r.LineMuted, r.Slots[3], r.Generation)) changes++;
        }, timeout.Token);
        Console.WriteLine($"USB reports {total}, valid MIC states {mic}, LINE IN states {line}, edges {changes}");
        return;
    }

    if (args.Contains("--watch"))
    {
        using var device = Sc3Device.Open();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var movement = new Movement();
        var profile = Profile.Default;
        var seen = new HashSet<int>();
        var previous = new int[] { -1, -1, -1, -1 };
        int valid = 0, missing = 0;
        long last = 0;
        // Collect only input events. No Core Audio session is opened in this mode.
        while (timer.ElapsedMilliseconds < 120000)
        {
            var slots = Sc3Device.Positions(Sc3Device.Four, device.Query(Sc3Device.Four));
            if (slots is null)
            {
                if (++missing > 20) throw new IOException("USB read errors");
                continue;
            }
            if (valid++ == 0)
            {
                slots.CopyTo(previous, 0);
                Console.WriteLine($"Start {string.Join(',', slots)}");
            }
            movement.Accept(Reading.Decode(slots, null, true), profile, (channel, level) =>
            {
                int slot = profile.Channels[channel].Slot;
                int step = (int)Math.Round(level * 31 / 100d);
                if (Math.Abs(previous[slot] - step) < 2) return;
                seen.Add(slot);
                last = timer.ElapsedMilliseconds;
                Console.WriteLine($"{last} ms  slot {slot}  {previous[slot]} -> {step}  all {string.Join(',', slots)}");
                previous[slot] = step;
            });
            if (seen.Count == 4 && timer.ElapsedMilliseconds - last > 2300) break;
            Thread.Sleep(26);
        }
        Console.WriteLine($"Observed {seen.Count} inputs, {valid} replies, {missing} missing.");
        return;
    }

    if (args.Contains("--device"))
    {
        using var device = Sc3Device.Open();
        for (int i = 0; i < 4; i++)
        {
            foreach (var source in new[] { Sc3Device.Four, Sc3Device.LineIn })
            {
                var body = device.Query(source);
                Console.WriteLine($"{source:X2} {Convert.ToHexString(body ?? [])} -> {string.Join(',', Sc3Device.Positions(source, body) ?? [])}");
            }
        }
    }
    if (args.Contains("--check-profile"))
    {
        var userProfile = ProfileStore.Load(ProfileStore.FilePath);
        Logic.Verify(userProfile.Current.Channels.Length == 4, "existing library and all saved profiles parsed without writes");
    }
    if (args.Contains("--action-outputs"))
    {
        var devices = OutputSwitch.List();
        Console.WriteLine($"Active playback devices: {devices.Length}");
        Logic.Verify(devices.All(d => d.Valid) && devices.Select(d => d.Id).Distinct().Count() == devices.Length, "output enumeration and unique endpoint IDs");
        OutputSwitch.Probe();
        Logic.Verify(true, "Windows playback policy interface available, no endpoint writes");
    }
    if (args.Contains("--output-info"))
    {
        using var audio = new AudioDevices();
        audio.RefreshOutput(true);
        if (audio.Output == null) Console.WriteLine("No default playback device available.");
        else
        {
            var strip = MasterVolume.Read(audio.Output);
            Console.WriteLine($"Default playback · volume {strip.Level}% · mute {strip.Muted} · meter {audio.Output.Peak():F3}");
            Logic.Verify(strip.Available && strip.Level is >= 0 and <= 100 && audio.RefreshOutput(true), "read default endpoint and confirm stable ID");
        }
    }
    if (args.Contains("--audio"))
    {
        using var audio = new AudioDevices();
        for (int i = 0; i < 2; i++)
        {
            audio.Refresh();
            Console.WriteLine($"Outputs {audio.Outputs}, sessions {audio.Sessions.Count}, errors {audio.Errors}");
            foreach (var s in audio.Sessions) Console.WriteLine($"{s.Exe} {s.Level}%");
        }
    }
    if (args.Contains("--preview")) Preview.Run();
    if (args.Contains("--live")) Preview.Run(true);
    if (args.Length == 0 || args.Contains("--logic"))
    {
        Logic.Run();
        PatcherChecks.Run();
    }
    if (args.Contains("--session")) SessionCheck.Run();
}
