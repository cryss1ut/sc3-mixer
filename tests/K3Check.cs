using System.IO;
using System.Diagnostics;
using Sc3Mixer;

// No Core Audio writes or native button requests. Motion mode requests only
// the temporary all-fader hold and an empty LED overlay on a confirmed K3.
internal static class K3Check
{
    internal static void Run(bool motion)
    {
        if (Process.GetProcesses().Any(p => p.ProcessName is "Sc3Mixer" or "upgrade_flash" ||
            p.ProcessName.StartsWith("MV_AP82xx", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("USB in use.");
        using var sc3 = Sc3Device.Open();
        int valid = 0, k3 = 0;
        int[]? raw = null;
        for (int n = 0; n < 32; n++)
        {
            raw = sc3.ReadDeck(-1);
            if (raw != null) valid++;
            if (sc3.Extension?.Jacks != null) k3++;
            sc3.Query(Sc3Device.LineIn);
        }
        var state = sc3.Extension;
        Console.WriteLine($"FC {valid}/32, K3 {k3}/31, {state}");
        if (raw == null || state?.Jacks is not { } jacks || k3 < 28) throw new IOException("No stable K3 response.");
        Console.WriteLine($"Raw USB {string.Join(',', raw)}, MIC and LINE IN digital gains {Gains(sc3)}");
        if (!motion) return;
        if (state.Ticks != 0 || state.Panel is not { Power: false } || jacks is not { Seen: 15, Held: 0 })
            throw new IOException("Expected idle K3, all four faders observed and 48V off.");
        var start = Enumerable.Range(0, 4).Select(jacks.Level).ToArray();
        if (!raw.SequenceEqual(start)) throw new IOException("Pickup pending, check levels first.");
        var gains = Gains(sc3);
        var timer = Stopwatch.StartNew();
        int[] low = start.ToArray(), high = start.ToArray();
        int count = 0;
        long lastMove = 0, deadline = 240000;
        int moved = 0;
        while (timer.ElapsedMilliseconds < deadline)
        {
            raw = sc3.ReadDeck(0, holdMask: 15);
            var report = sc3.Extension;
            if (raw == null || report is not { Panel.Power: false, Jacks: { Seen: 15 } observed })
                throw new IOException("Lost K3 status, stop test.");
            if (observed.Held != 15 || report.Ticks == 0)
            {
                if (count > 0 || timer.ElapsedMilliseconds > 1800) throw new IOException("No hold acknowledgement.");
                Thread.Sleep(20);
                continue;
            }
            if (observed != (jacks with { Held = 15 })) throw new IOException($"Jack level changed: {observed}");
            if (count++ == 0) Console.WriteLine("All four holds acknowledged. Ready for motion.");
            if (Gains(sc3) != gains) throw new IOException("Digital gain changed.");
            for (int i = 0; i < 4; i++)
            {
                if (raw[i] < low[i] || raw[i] > high[i]) lastMove = timer.ElapsedMilliseconds;
                low[i] = Math.Min(low[i], raw[i]);
                high[i] = Math.Max(high[i], raw[i]);
                if (high[i] - low[i] >= 3 && (moved & (1 << i)) == 0)
                {
                    moved |= 1 << i;
                    deadline = Math.Min(330000, timer.ElapsedMilliseconds + 90000);
                    Console.WriteLine($"{timer.ElapsedMilliseconds} ms: {ChannelCard.Slots[i]} {start[i]} -> {raw[i]}, jack {observed.Level(i)}");
                }
            }
            if (moved == 15 && timer.ElapsedMilliseconds - lastMove > 6000) break;
            Thread.Sleep(14);
        }
        Console.WriteLine($"Samples {count}. All held levels and digital gain readings unchanged.");
        foreach (int i in Sc3Mixer.Binding.PhysicalOrder)
            Console.WriteLine($"{ChannelCard.Slots[i]}: start {start[i]}, min {low[i]}, max {high[i]}, final {raw![i]}");
        // Stop sending heartbeats. Verify timeout and any pending pickup.
        Thread.Sleep(1500);
        for (int n = 0; n < 4; n++) raw = sc3.ReadDeck(-1);
        Console.WriteLine($"After timeout {sc3.Extension}, positions {string.Join(',', raw ?? [])}");
        if (sc3.Extension is not { Ticks: 0, Jacks.Held: 0 }) throw new IOException("Lease did not expire.");
        if (count == 0 || Enumerable.Range(0, 4).Any(i => high[i] - low[i] < 3))
            throw new IOException("Motion incomplete.");
    }

    private static (int Mic, int Line) Gains(Sc3Device sc3)
    {
        var adc = sc3.Query(Sc3Device.MicAdc);
        var line = Sc3Device.Positions(Sc3Device.LineIn, sc3.Query(Sc3Device.LineIn));
        if (adc is not { Length: 21 } || adc[0] != 255 || adc[1] != 3 || adc[5] != adc[7] || adc[6] != adc[8] || line == null)
            throw new IOException("Missing digital gain feedback.");
        return (adc[5] + 256 * adc[6], 132 * line[0]);
    }
}
