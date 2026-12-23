using System.IO;
using Sc3Mixer;

static class Logic
{
    internal static void Verify(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException(scenario);
        Console.WriteLine("OK  " + scenario);
    }
    // Demo assignments belong to the tests, never to the first-run profile.
    internal static Profile Sample => AppRouting.Reassign(Profile.Default, new()
    {
        ["brave.exe"] = 1,
        ["Spotify.exe"] = 2,
        ["Discord.exe"] = 3,
        ["DiscordPTB.exe"] = 3,
        ["DiscordCanary.exe"] = 3
    });

    private static void TestLaunchOptions()
    {
        const string exe = @"C:\Program Files\Микшер\Sc3Mixer.exe";
        string? command = LaunchOptions.Command(exe);
        Verify(command == "\"" + exe + "\" --tray" && LaunchOptions.Command("Sc3Mixer.exe") == null &&
            LaunchOptions.Command(@"C:\bin\dotnet.exe") == null, "login quotes the installed executable and skips generic launchers");
        Verify(LaunchOptions.Registered(command, null) == false &&
            LaunchOptions.Registered(command, command?.ToUpperInvariant()) == true &&
            LaunchOptions.Registered(command, LaunchOptions.Command(@"D:\portable\Sc3Mixer.exe")) == false,
            "registration follows this copy and detects a moved executable");
        Verify(LaunchOptions.Registered(command, "\"unrelated.exe\" --tray") == null &&
            LaunchOptions.Registered(command, command + " --other") == null &&
            LaunchOptions.Registered(command, 7) == null && LaunchOptions.Registered(null, null) == null,
            "unrelated or unavailable login entries are protected");

        string file = Path.Combine(".build", "tray-" + Guid.NewGuid() + ".txt");
        try
        {
            Verify(!LaunchOptions.LoadCloseToTray(file), "first run keeps the original close behaviour");
            LaunchOptions.SaveCloseToTray(file, true);
            Verify(LaunchOptions.LoadCloseToTray(file), "close-to-tray choice survives a restart");
            LaunchOptions.SaveCloseToTray(file, false);
            Verify(!LaunchOptions.LoadCloseToTray(file) && !File.Exists(file + ".tmp"),
                "close-to-tray can be disabled again");
        }
        finally { File.Delete(file); }
    }

    internal static void Run()
    {
        Directory.CreateDirectory(".build");
        TestLaunchOptions();
        DispatchChecks.Run();
        ControlChecks.Run();
        BackupChecks.Run();
        UpdateChecks.Run().GetAwaiter().GetResult();
        ActionChecks.Run();
        const byte fc = Sc3Device.Four;
        var frame = new byte[] { 0, 0xA5, 0x5A, fc, 5, 255, 31, 0, 1, 21, 0x16 };
        var body = Sc3Device.Frame(frame, fc);
        Verify(Sc3Device.Positions(fc, body) is [31, 0, 1, 21], "four-fader HID packet");
        Verify(Sc3Device.Frame(frame, Sc3Device.LineIn) == null && Sc3Device.Frame(frame.AsSpan(0, 9), fc) == null,
            "stale and incomplete reports ignored");
        frame[10] = 0;
        Verify(Sc3Device.Frame(frame, fc) == null && Sc3Device.Positions(fc, [255, 32, 0, 0, 1]) == null,
            "bad terminator and out-of-range data ignored");
        Verify(Sc3Device.Positions(Sc3Device.LineIn, Convert.FromHexString("FF01000000A404")) is [9],
            "recorded SC3 LINE IN report");
        var profile = Sample;
        TestPicker(profile);
        FolderChecks.Run();
        TestDeck(profile);
        TestButtonReports(profile);
        TestPanelReports(profile);
        TestK3Faders(profile);
        LightingChecks.Run();
        TestMaster(profile);
        MasterMuteCheck.Run(profile);
        SessionMixChecks.Run(profile);
        var changes = new List<(int, int)>();
        var sensor = new Movement();
        void Accept(Reading input, Profile? selected = null) =>
            sensor.Accept(input, selected ?? profile, (i, v) => changes.Add((i, v)));
        Reading Read(params int[] steps) => Reading.Decode(steps, null, true);
        var stock = Reading.Decode([1, 2, 3, 4], [9], false);
        var moved = Reading.Decode([1, 2, 3, 4], [31], false);
        var forcedFour = profile with { Mode = SourceMode.Four };
        Accept(stock, forcedFour); Accept(moved, forcedFour); Accept(moved, forcedFour);
        Verify(stock.Link == Link.Stock && changes.Count == 0, "stock stub never drives four channels");
        sensor.Reset();
        Accept(stock); Accept(moved); Accept(moved);
        Verify(changes.SequenceEqual([(1, 100)]) && profile.Mode == SourceMode.Auto, "auto detects stock LINE IN");
        changes.Clear();
        Verify(SourceMode.Auto.Resolve(Link.Missing) == SourceMode.Screen &&
            SourceMode.Auto.Resolve(Link.Unknown) == SourceMode.Screen &&
            SourceMode.Auto.Resolve(Link.Patched) == SourceMode.Four &&
            SourceMode.Screen.Resolve(Link.Patched) == SourceMode.Screen &&
            SourceMode.LineIn.Resolve(Link.Patched) == SourceMode.LineIn &&
            SourceMode.Four.Resolve(Link.Stock) == SourceMode.Screen, "USB modes, missing device and overrides");
        var single = profile with { Mode = SourceMode.LineIn };
        sensor.Reset();
        Accept(stock, single); Accept(moved, single); Accept(moved, single);
        Verify(changes.SequenceEqual([(1, 100)]), "stock LINE IN drives only the chosen channel");
        changes.Clear();
        var baseline = Read(5, 5, 5, 5);
        var all = Read(31, 10, 0, 20);
        Accept(baseline); Accept(all); Accept(baseline); Accept(baseline);
        Verify(changes.Count == 0, "no initial volume jump or one-frame spikes");
        Accept(all); Accept(all);
        Verify(changes.SequenceEqual([(0, 32), (1, 65), (2, 0), (3, 100)]), "independent channels in patch order");
        changes.Clear();
        sensor.Reset();
        var physical = new[] { Read(15, 16, 24, 13), Read(15, 8, 24, 13), Read(15, 8, 24, 3),
            Read(15, 8, 8, 3), Read(5, 8, 8, 3) };
        foreach (var sample in physical) { Accept(sample); Accept(sample); }
        Verify(changes.SequenceEqual([(0, 26), (1, 10), (2, 26), (3, 16)]),
            "SC3 left to right: MIC games, LINE IN Brave, HEADPHONE Spotify, LINE OUT Discord");
        changes.Clear();
        Accept(baseline with { Generation = 2 }); Accept(baseline with { Generation = 2 });
        Verify(changes.Count == 0, "USB reconnect resets baseline");
        var limited = profile.Change(0, profile.Channels[0] with { Slot = 0, Limit = 75 });
        Verify(limited.Channels[3].Slot == 1, "permutation after learning");
        sensor.Reset();
        Accept(baseline, limited); Accept(all, limited); Accept(all, limited);
        Verify(changes[0] == (0, 75), "per-channel ceiling");
        Verify(profile.Match("BRAVE.EXE", "") == 1 && profile.Match("notbrave.exe", "") < 0 &&
            profile.Match("Discord.exe", @"d:\steamapps\common\x\Discord.exe") == 3,
            "exact case-insensitive matches and explicit priority");
        Verify(profile.Match("foo.exe", @"e:\Steam\steamapps\common\foo\foo.exe") == 0
            && profile.Match("foo.exe", @"e:\other\foo.exe") == -1, "game libraries");
        var routes = AppRouting.Reassign(profile, new() { ["foo.exe"] = 5, ["brave.exe"] = 2 });
        Verify(routes.Match("foo.exe", @"C:\XboxGames\foo.exe") == -1 && routes.Match("BRAVE.exe", "") == 2,
            "matrix exclusion and reassignment");
        Verify(Profile.ParseApps("\"C:\\Demo, Inc\\My app.exe\", \"Music;B.exe\"").SequenceEqual(["My app.exe", "Music;B.exe"]),
            "quoted paths and process names can contain commas or semicolons");
        try
        {
            profile.Change(1, profile.Channels[1] with { Apps = [@"C:\Apps\example.exe"] });
            throw new Exception("path stored as process name");
        }
        catch (InvalidDataException) { Verify(true, "a saved exe rule must match a process name, not a path"); }
        Verify(Profile.ParseApps("X.exe, x, Y; test.app.EXE").Length == 3, "deduplicated process names");
        bool caught = false;
        try { profile.Change(0, profile.Channels[0] with { Apps = ["Spotify.exe"] }); }
        catch (InvalidDataException) { caught = true; }
        Verify(caught, "duplicate across channels rejected");
        var levels = new Levels();
        var writes = new List<int>();
        levels.Request(2, 28, []);
        levels.Apply("A", 2, writes.Add); levels.Apply("A", 2, writes.Add); levels.Apply("B", 2, writes.Add);
        Verify(writes.SequenceEqual([28, 28]), "new sessions get last level once");
        var file = Path.GetFullPath(".build/check.json");
        Library.Default.Update(limited).Save(file);
        var reopened = ProfileStore.Load(file);
        Verify(reopened.Current.Channels[0].Limit == 75 && reopened.Profiles.Count == 3 &&
            reopened.Profiles["Наушники в SC3"].Channels.Where(c => c.Enabled).Select(c => c.Slot).SequenceEqual([1, 3, 0]) &&
            reopened.Profiles["MIC и наушники в SC3"].Channels.Where(c => c.Enabled).Select(c => c.Slot).SequenceEqual([3, 0]),
            "profile round-trip and hardware presets");
        Library.Default.Save(Path.GetFullPath(".build/calibrated-profile.json"));
    }

    private static void TestPicker(Profile profile)
    {
        Verify(Library.Default.Profiles.Values.All(p => p.Channels.All(c => c.Apps.Length == 0)),
            "no user-specific app assignments at first launch");
        var original = profile with { Excluded = ["firefox.exe"] };
        var apps = new AppSelection(original, 1, ["chrome.exe", "Custom.exe"]);
        apps.Refresh(["BRAVE.exe", "custom.EXE", "Other.exe", "myGame.exe"], ["myGame.exe"]);
        Verify(apps.SuggestedGroup() == "Браузеры" && apps.Find("Браузеры", "brave") is [{ Name: "Brave" }]
            && apps.Find("Музыка", "sPoTi") is [{ Name: "Spotify" }]
            && apps.Find(AppSelection.All, "Яндекс Музыка").Length == 1, "catalog names, categories, localized search and duplicates");
        Verify(apps.Find(AppSelection.Sessions, "").Length == 4 && apps.Find(AppSelection.SystemApps, "").Length == 5 &&
            apps.Find("Игры", "myGame.exe").Length == 1 && apps.Find(AppCatalog.Other, "custom").Length == 1,
            "audio sessions, registered names, automatic games and arbitrary EXEs");
        Verify(!apps.CanAddTogether("Spotify.exe") && !apps.CanAddTogether("firefox.EXE") && !apps.CanAddTogether("brave.exe"),
            "bulk assignment respects ownership and exclusions");
        apps.Add(["CHROME.exe", "chrome.exe", "Spotify.exe", "firefox.exe"]);
        var saved = apps.Commit(profile.Channels[1]);
        Verify(saved.Match("spotify.exe", "") == 1 && saved.Channels[2].Apps.Length == 0 &&
            saved.Channels[1].Apps.Length == 4 && saved.Excluded!.Length == 0 && original.Match("Spotify.exe", "") == 2,
            "transfer and explicit re-enable are staged until commit");
        apps.Remove("SPOTIFY.exe");
        Verify(apps.Commit(profile.Channels[1]).Match("Spotify.exe", "") == 2, "undo transfer preserves previous assignment");
        var file = Path.GetFullPath(".build/check-input.json");
        var old = System.Text.Json.JsonSerializer.SerializeToNode(Library.Default.Update(profile))!;
        foreach (var item in old["Profiles"]!.AsObject())
        {
            var stored = item.Value!.AsObject();
            stored.Remove("LockDeck");
            stored.Remove("HoldMask");
            foreach (var channel in stored["Channels"]!.AsArray())
            {
                channel!.AsObject().Remove("Master");
                channel.AsObject().Remove("MasterTitle");
            }
        }
        File.WriteAllText(file, old.ToJsonString());
        var legacy = ProfileStore.Load(file);
        Verify(legacy.Current is { LockDeck: true, Mode: SourceMode.Auto, HoldMask: 0 } && legacy.Current.Channels.All(c => !c.Master) && legacy.Current.Match("Brave.exe", "") == 1,
            "legacy mode 0 upgrades in memory without losing the user's apps");
        legacy.Update(profile with { Mode = SourceMode.Four, LockDeck = false }).Save(file);
        Verify(ProfileStore.Load(file).Current is { LockDeck: false, Mode: SourceMode.Four },
            "per-profile input and lock preferences persist");
    }

    internal sealed class TestOutput : IOutputVolume
    {
        public string Name => "Test";
        public int Level { get; set; } = 38;
        public bool Muted { get; set; }
        public float Signal { get; init; }
        public float Peak() => Signal;
    }

    private static void TestMaster(Profile profile)
    {
        var p = profile.Change(2, profile.Channels[2] with { Master = true, Limit = 72 }) with { HoldMask = 6 };
        Verify(p.Match("Spotify.exe", "") == -1 && p.Match("Brave.exe", "") == 1 &&
            p.Channels[2].Apps.Single() == "Spotify.exe", "master parks its apps and keeps other channels active");
        var save = Path.GetFullPath(".build/check-master.json");
        Library.Default.Update(p).Save(save);
        var reloaded = ProfileStore.Load(save).Current;
        Verify(reloaded.HoldMask == 6 && reloaded.Channels[2] is { Master: true, Limit: 72 }, "master and physical jack choices round-trip");
        var moved = p.Change(0, p.Channels[0] with { Master = true });
        Verify(moved.Channels.Count(c => c.Master) == 1 && moved.Match("Spotify.exe", "") == 2 &&
            moved.Match("game.exe", @"C:\XboxGames\game.exe") == -1, "moving master restores previous apps and suspends game detection");
        var keep = AppRouting.Reassign(p, new() { ["Spotify.exe"] = 4, ["Brave.exe"] = 1 });
        var transfer = AppRouting.Reassign(p, new() { ["SPOTIFY.exe"] = 1 });
        Verify(keep.Channels[2].Apps.Length == 1 && transfer.Channels[2].Apps.Length == 0 &&
            transfer.Match("Spotify.exe", "") == 1, "routing preserves parked apps unless explicitly moved");
        var output = new TestOutput();
        var initial = MasterVolume.Read(output);
        Verify(initial is { Level: 38, Available: true, Active.Length: 0 } && !MasterVolume.Read(null).Available,
            "master works without apps, missing output stays unavailable");
        MasterVolume.Apply(output, 72, 100, null, false);
        MasterVolume.Apply(output, 72, 0, null, true);
        var snapshot = new Snapshot([new(null, [], false), new(null, [], false), MasterVolume.Read(output), new(null, [], false)], [], "", []);
        Verify(output is { Level: 72, Muted: true } && DeckSync.Lights(p, snapshot) == 4,
            "master clamp, toggle and white lamp without a session");
        MasterVolume.Apply(output, 72, 9, null, false);
        MasterVolume.Apply(output, 72, 0, false, false);
        Verify(output is { Level: 9, Muted: false } && MasterVolume.Read(new TestOutput()).Level == 38,
            "explicit unmute and no volume replay on replacement device");
        try { (p with { HoldMask = 16 }).Validate(); throw new Exception("bad mask accepted"); }
        catch (InvalidDataException) { }
    }

    private static void TestK3Faders(Profile profile)
    {
        // Generated by the offline emulator, checked in check_deck_k3.py.
        var link = new DeckLink();
        var motion = new Movement();
        var changes = new List<(int, int)>();
        var samples = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "K3Reports.hex"));
        foreach (var sample in samples)
        {
            var report = new byte[257];
            Convert.FromHexString(sample).CopyTo(report, 0);
            link.Observe(DeckReport.Parse(report));
            var slots = Sc3Device.Positions(Sc3Device.Four, Sc3Device.Frame(report, Sc3Device.Four));
            var reading = Reading.Decode(slots, null, true);
            for (int repeat = 0; repeat < 2; repeat++)
                motion.Accept(reading, profile, (channel, level) => changes.Add((channel, level)));
        }
        Verify(changes.SequenceEqual([(0, 0), (2, 97)]),
            "K3 fader motion drives games and music independently of the held device levels");
        var k3 = link.Confirmed ?? throw new Exception("K3 not detected");
        Verify(k3 is { Model: "K3", Jacks: { Held: 6, Mic: 17, Headphone: 8 } } &&
            link.Command(3, 1000, 6) is [3, 0x4b, 0x33, 3, 0x16] && link.Command(3, 1040, 6) == null &&
            link.Command(3, 1080, 0) is [3, 0x4b, 0x33, 0x40, 0x16], "K3 levels, LED lease, acknowledged hold and release");
        var master = profile.Change(0, profile.Channels[0] with { Master = true });
        changes.Clear();
        motion.Reset();
        void Sample(int mic, int? seen)
        {
            var ext = seen == null ? null : k3 with { Jacks = k3.Jacks! with { Seen = (byte)seen, Held = 0 } };
            var input = new Reading(Link.Patched, [11, mic, 8, 24], "", Extension: ext);
            motion.Accept(input, master, (channel, level) => changes.Add((channel, level)));
        }
        Sample(0, null); // The first report has not yet established the revision.
        Sample(0, 13);
        Sample(0, 13);
        Sample(31, 15);
        Sample(31, 15);
        Verify(changes.Count == 0, "an unseen K3 slot cannot set master volume on its first valid reading");
        Sample(15, 15);
        Sample(15, 15);
        Verify(changes.SequenceEqual([(0, 48)]), "the next real movement controls the initialized K3 slot");
        var legacy = k3 with { Jacks = null };
        link.Observe(legacy);
        link.Observe(legacy);
        Verify(link.Command(1, 1100, 15) is [3, 0x4b, 0x32, 1, 0x16] && link.Command(1, 1120, 15) == null,
            "panel receives LED only even with K3 preferences");
        var partial = k3 with { Jacks = k3.Jacks! with { Seen = 3, Held = 0 } };
        link.Observe(partial);
        Verify(link.Command(1, 1150, 15) == null, "no commands on version change");
        link.Observe(partial);
        Verify(link.Command(1, 1200, 15) != null && link.Command(1, 1220, 15) is [3, 0x4b, 0x33, 0x43, 0x16] &&
            link.Command(1, 1240, 15) == null && link.Command(-1, 1260, 15) == null, "K3 waits for seen ADC slots and rate limits retries");
        for (int mask = 0; mask < 16; mask++)
        {
            var desired = mask ^ 15;
            var frame = k3 with { Jacks = k3.Jacks! with { Held = (byte)mask } };
            var d = new DeckLink();
            d.Observe(frame); d.Observe(frame);
            d.Command(0, 0, desired);
            if (d.Command(0, 40, desired) is not [3, 0x4b, 0x33, var op, 0x16] || op != (0x40 | desired))
                throw new Exception("K3 mask mismatch");
        }
        foreach (var (index, value) in new (int, byte)[] { (12, 50), (16, 0), (21, 32), (24, 255), (25, 1), (26, 16), (27, 0), (28, 0), (29, 1) })
        {
            var broken = new byte[257];
            Convert.FromHexString(samples[0]).CopyTo(broken, 0);
            broken[index] = value;
            if (DeckReport.Parse(broken) != null) throw new Exception("invalid K3 accepted");
        }
        var actual = Reading.Decode([11, 0, 30, 24], null, true) with { Extension = k3, SampledAt = 1000 };
        var fx = NativeCommand.Effect(Pad.Voice, actual, false, 1000)!;
        Verify(fx.Encode(k3, 0, 1, 1010) is [3, 0x4b, 0x33, 0x78, 0x16] && fx.Encode(legacy, 0, 1, 1010) == null &&
            NativeCommand.AfterConfirmation(actual, actual with { Extension = legacy }, true, 1010) == null,
            "K3 effects and power confirmation bound to same revision, all masks and bad reports checked");
    }

    private static void TestButtonReports(Profile profile)
    {
        var wire = new byte[257];
        Convert.FromHexString("00A55AFC05FF1016190F16").CopyTo(wire, 0);
        var link = new DeckLink();
        link.Observe(DeckReport.Parse(wire));
        link.Observe(DeckReport.Parse(wire));
        Verify(link.Command(15, 1000) == null, "no LED requests to current four-fader firmware");
        Convert.FromHexString("4B3113FE0050").CopyTo(wire, 11);
        var f = DeckReport.Parse(wire) ?? throw new Exception("button-only marker missing");
        Verify(f == new DeckReport(19, 254, 0, 80) && Sc3Device.Positions(Sc3Device.Four,
            Sc3Device.Frame(wire, Sc3Device.Four)) is [16, 22, 25, 15], "button-only binary report preserves four positions");
        link.Observe(f);
        Verify(link.Command(1, 1000) == null, "single button-only response cannot arm output");
        link.Observe(f);
        Verify(link.Command(-1, 1000) == null && link.Command(16, 1000) == null &&
            link.Command(1, 1000) is [3, 0x4b, 0x31, 1, 0x16] && link.Command(1, 1100) == null &&
            link.Command(2, 1101) is [3, 0x4b, 0x31, 2, 0x16] && link.Command(2, 1300) != null,
            "button-only mask bounds, rate limit, immediate change, keepalive");
        foreach (var (index, value) in new (int, byte)[] { (3, 7), (4, 9), (7, 32), (10, 22 + 1), (11, 75 + 1), (13, 42), (15, 16), (16, 81), (42, 1) })
        {
            var broken = wire.ToArray();
            broken[index] = value;
            link.Observe(DeckReport.Parse(broken));
            if (DeckReport.Parse(broken) != null || link.Command(7, 2000) != null) throw new Exception("invalid frame accepted");
        }
        Verify(DeckReport.Parse(wire[..16]) == null, "invalid and truncated extensions fail closed");
        var sync = new DeckSync();
        Pad? Sample(byte key, byte seq, int generation = 1, byte ticks = 40) =>
            sync.Accept(Reading.Decode([16, 22, 25, 15], null, true) with
            { Extension = new(key, seq, 0, ticks), Generation = generation });
        Verify(Sample(13, 254) == null && Sample(19, 255) == Pad.A && Sample(19, 255) == null &&
            Sample(12, 0) == Pad.B && Sample(18, 1) == Pad.C && Sample(13, 2) == Pad.D &&
            Sample(17, 3) == Pad.Mic && Sample(22, 4) == Pad.LineIn && Sample(15, 5) == Pad.Monitor &&
            Sample(14, 6) == Pad.LineOut && Sample(21, 7) == null && Sample(17, 8, 2) == null &&
            Sample(22, 9, 2, 0) == null && Sample(19, 10, 2) == null, "button-only press sequence, wrap, 48V, reconnect and lease expiry");
        var strips = Enumerable.Range(0, 4).Select(n => new Strip(50, ["example.exe"], false)).ToArray();
        var audio = new Snapshot(strips, [], "", []);
        for (int mask = 0; mask < 16; mask++)
        {
            for (int i = 0; i < 4; i++) strips[i] = strips[i] with { Muted = (mask & (1 << i)) != 0 };
            if (DeckSync.Lights(profile, audio) != mask) throw new Exception("LED order");
        }
        strips[2] = strips[2] with { Muted = false, SomeMuted = true };
        Verify(DeckSync.Lights(profile, audio) == 11 &&
            DeckSync.Lights(profile.Assign(Pad.Mic, new(Operation.ToggleMute, 2)), audio) == 10 &&
            DeckSync.Lights(profile.Assign(Pad.LineOut, new(Operation.Next)), audio) == 3 &&
            DeckSync.Lights(profile with { Mode = SourceMode.Screen }, audio) == -1, "16 masks, partial mute, remaps and screen mode");
    }

    private static void TestPanelReports(Profile profile)
    {
        var wire = new byte[257];
        Convert.FromHexString("00A55AFC05FF1016190F164B3213FE00501B040200").CopyTo(wire, 0);
        var report = DeckReport.Parse(wire) ?? throw new Exception("panel report");
        var r = Reading.Decode([16, 22, 25, 15], null, true) with { Generation = 7, Extension = report, SampledAt = 1000 };
        var state = report.Panel!;
        var link = new DeckLink();
        var buttonsOnly = report with { Panel = null };
        link.Observe(buttonsOnly);
        link.Observe(report);
        Verify(link.Command(0, 1000) == null && state == new PanelState(27, 4, 2, false), "button-only to panel must re-confirm");
        link.Observe(report);
        Verify(link.Command(5, 1001) is [3, 0x4b, 0x32, 5, 0x16], "panel lease has its own marker");
        foreach (var (index, value) in new (int, byte)[] { (12, 51), (17, 0), (17, 29), (18, 12), (19, 12), (20, 2), (21, 1) })
        {
            var broken = wire.ToArray();
            broken[index] = value;
            if (DeckReport.Parse(broken) != null) throw new Exception("invalid panel state");
        }
        foreach (var pad in new[] { Pad.Power, Pad.Electric, Pad.Voice, Pad.Lights })
        {
            var legacy = profile with { Buttons = new() { [pad] = new(Operation.Next, 0, 0x71) } };
            if (legacy.Validate().Get(pad) != new Binding(Operation.None)) throw new Exception("legacy hotkey used");
            try { legacy.Assign(pad, new(Operation.Next)); throw new Exception("native assignment accepted"); }
            catch (InvalidDataException) { }
        }
        Verify(Enum.GetValues<Pad>().Count(Binding.Assignable) == 8, "four native buttons ignore legacy actions, reject rebinding");
        foreach (var (pad, op, off, s) in new (Pad, byte, byte, PanelState)[]{
            (Pad.Lights,0x75,0x76,state),(Pad.Electric,0x7b,0x7a,state with {Mode=28}),
            (Pad.Voice,0x78,0x79,state with {Mode=21}) })
        {
            var f = report with { Panel = s };
            foreach (bool hold in new[] { false, true })
            {
                var cmd = NativeCommand.Effect(pad, r with { Extension = f }, hold, 1000)!;
                if (cmd.Encode(f, 7, 0, 1050) is not [3, 0x4b, 0x32, var code, 0x16] || code != (hold ? off : op))
                    throw new Exception("wrong native frame");
            }
        }
        Verify(NativeCommand.Effect(Pad.Power, r, false, 1000) == null &&
            NativeCommand.Effect(Pad.Electric, r, true, 1000) == null &&
            NativeCommand.Effect(Pad.Voice, r with { Extension = buttonsOnly }, false, 1000) == null,
            "panel effects and RGB, no phantom through effect path, no hold while off");
        NativeCommand? Confirm(Reading last, bool ok = true, long time = 1010) =>
            NativeCommand.AfterConfirmation(r, last, ok, time);
        var on = report with { Panel = state with { Power = true } };
        var powered = r with { Extension = on };
        Verify(Confirm(r, false) == null && Confirm(r with { Generation = 8 }) == null &&
            Confirm(powered) == null && Confirm(r with { Extension = buttonsOnly }) == null &&
            Confirm(r, true, 1350) == null && Confirm(r with { SampledAt = 31000 }, true, 31000) == null &&
            Confirm(r with { Extension = report with { Sequence = 0 } }) == null, "48V cancellation, reconnect, changed state, stale reading, timeout and press");
        var enable = Confirm(r)!;
        var disable = NativeCommand.AfterConfirmation(powered, powered, true, 1010)!;
        Verify(enable.Encode(report, 7, 0, 1100) is [3, 0x48, 0xd5, 0xcc, 0x16] &&
            disable.Encode(on, 7, 0, 1100) is [3, 0x48, 0xd5, 0xcd, 0x16] &&
            enable.Encode(buttonsOnly, 7, 0, 1100) == null && enable.Encode(null, 7, 0, 1100) == null &&
            enable.Encode(on, 7, 0, 1100) == null && enable.Encode(report, 8, 0, 1100) == null &&
            enable.Encode(report, 7, -1, 1100) == null && enable.Encode(report, 7, 0, 1310) == null &&
            enable.Encode(report with { Ticks = 0 }, 7, 0, 1100) == null &&
            enable.Observed(on.Panel!) && !enable.Observed(state), "48V directional frames, recheck before write, actual feedback");
    }

    private static void TestDeck(Profile profile)
    {
        var up = Convert.FromHexString("FF03000000580B580B070000000000000000000100");
        var off = Convert.FromHexString("FF0300000000000000070000000000000000000100");
        Verify(SwitchEdge.Mic(up, 22) == false && SwitchEdge.Mic(off, 22) == true &&
            SwitchEdge.Mic(off, 0) == null && SwitchEdge.Mic([255], 22) == null, "MIC ADC captures, zero and truncated");
        int[]? ReadLine(string hex) => Sc3Device.Positions(Sc3Device.LineIn, Convert.FromHexString(hex));
        Verify(SwitchEdge.Line(ReadLine("FF01000000BC07"), 15) == false &&
            SwitchEdge.Line(ReadLine("FF010000000000"), 15) == true && SwitchEdge.Line([0], 0) == null &&
            SwitchEdge.Line([15], 14) == null, "LINE IN MUTE vs fader position and stale replies");
        var edge = new SwitchEdge();
        int Edges(int position, int device, params bool?[] states) => states.Count(s => edge.Accept(s, position, device));
        Verify(Edges(22, 1, false, false, true, false, false) == 0 &&
            Edges(22, 1, true, true, true, true, false, false, false) == 2, "one event per stable press, no repeats");
        Verify(Edges(22, 2, true, true) == 0 && Edges(22, 2, null, false, false) == 0 &&
            Edges(0, 2, true, true) == 0 && Edges(7, 2, true, false, false) == 0, "reconnect, dropped USB, zero, fader motion");
        Verify(profile.Get(Pad.Mic) == new Binding(Operation.ToggleMute, 0, Hardware: true)
            && profile.Get(Pad.LineIn) == new Binding(Operation.ToggleMute, 1, Hardware: true)
            && Enum.GetValues<Pad>().Count(p => profile.Get(p).Hardware) == 2, "only left two USB mutes by default");
        Verify(Media.Code(profile.Get(Pad.A).Action) == 0xB1 && Media.Code(profile.Get(Pad.B).Action) == 0xB0 &&
            Media.Code(profile.Get(Pad.C).Action) == 0xB3 && Media.Code(Operation.Stop) == 0xB2 &&
            profile.Get(Pad.D) == new Binding(Operation.ToggleMute, 3), "media keys and Discord");
        string file = Path.GetFullPath(".build/deck-test.json");
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(Library.Default,
            new System.Text.Json.JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
        var old = ProfileStore.Load(file);
        var binding = new Binding(Operation.ToggleMute, 2, 0x71);
        var edited = old.Current.Assign(Pad.A, binding);
        var changed = edited.Change(2, edited.Channels[2] with { Slot = 3 });
        var routed = AppRouting.Reassign(changed, new() { ["Spotify.exe"] = 2 });
        old.Update(routed).Save(file);
        Verify(ProfileStore.Load(file).Current.Get(Pad.A) == binding && old.Current.Buttons == null &&
            routed.Get(Pad.LineIn).Channel == 2, "legacy profiles, isolated assignments, slot swap and routing");
        bool rejected = false;
        try { edited.Assign(Pad.B, binding); }
        catch (InvalidDataException) { rejected = true; }
        Verify(rejected, "duplicate shortcut rejected");
        rejected = false;
        try { edited.Assign(Pad.B, new(Operation.Next, Hardware: true)); }
        catch (InvalidDataException) { rejected = true; }
        Verify(rejected, "unobserved physical key rejected");
    }
}
