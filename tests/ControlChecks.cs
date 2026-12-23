using Sc3Mixer;

static class ControlChecks
{
    internal static void Run()
    {
        var deck = new DeckLink();
        byte[] report = new byte[257];
        Convert.FromHexString("00a55afc05ff0b110818164b37000009501b0001000b1108180f0f46370700ff00160009").CopyTo(report, 0);
        int[]? Read() => deck.ObservePacket(Sc3Device.Frame(report, Sc3Device.Four), report);
        Logic.Verify(Read() == null && deck.ExtendedDevice && Read() is [11,17,8,24], "two complete replies before taking control");
        var status = deck.Confirmed!;
        report[8] = 0;
        report[60] = 21;
        Logic.Verify(Read() == null && deck.ExtendedDevice && deck.Confirmed == null, "bad extension suppresses false zero and legacy gain probes");
        report[60] = 0;
        report[8] = 8;
        Logic.Verify(Read() == null && Read() is [11,17,8,24], "two clean readings after a corrupt tail");
        Array.Clear(report, 11, 246);
        Logic.Verify(Read() == null && Read() == null && deck.ExtendedDevice, "losing all extension bytes never downgrades a connected deck");
        deck = new DeckLink();
        Logic.Verify(Read() is [11,17,8,24] && !deck.ExtendedDevice, "a legacy deck still works on a fresh handle");

        var cadence = new ControlCadence();
        Logic.Verify(cadence.Retry() == 1800, "avoid spinning on a missing device");
        cadence.Open();
        int reads = 0;
        for (long now = 0; now < 60000; )
        {
            int delay = cadence.Delay(now, now+17, [11,17,8,24], status with { Ticks = (byte)(now % 80) });
            now += 17 + delay;
            reads++;
        }
        Logic.Verify(reads is >= 935 and < 955, $"idle minute uses {reads} exchanges, meter noise does not accelerate polling");
        Logic.Verify(cadence.Delay(60000,60016,[11,17,9,24], status) == ControlCadence.Active-16 &&
            cadence.Delay(60100,60214,[11,17,9,24], status) >= ControlCadence.Quiet &&
            cadence.Delay(61000,61016,[11,17,9,24], status with { Sequence = 1 }) == ControlCadence.Active-16,
            "motion and key bursts settle promptly without back-to-back transfers");
        Logic.Verify(cadence.Delay(61550, 61566, [11,17,9,24], status with { Sequence = 1 }) == 24 &&
            cadence.Delay(62200, 62216, [11,17,9,24], status with { Sequence = 1 }) == 48,
            "short pauses in a sweep retain fast sampling, sustained rest restores the idle interval");
        Logic.Verify(cadence.Retry() == 150 && cadence.Retry() == 480 && cadence.Retry() == 1800, "bounded recovery for repeated failures");

        using var fired = new ManualResetEventSlim();
        int calls = 0;
        using var watch = new TransferDeadline(() => { Interlocked.Increment(ref calls); fired.Set(); });
        watch.Begin();
        Logic.Verify(fired.Wait(2000) && watch.End() && calls == 1, "stalled transaction gets one cancellation request and is rejected");
        watch.Begin();
        bool late = watch.End();
        Thread.Sleep(TransferDeadline.LimitMs+40);
        Logic.Verify(!late && calls == 1, "completed transaction disarms watchdog without late cancellation");
    }
}
