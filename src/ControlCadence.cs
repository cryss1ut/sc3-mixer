namespace Sc3Mixer;

// The first fader movement needs two samples. Take the second at the original
// 40 ms cadence and keep that cadence across short pauses in a slow sweep.
internal sealed class ControlCadence
{
    internal const int Idle = 64, Active = 40, Quiet = 24;
    private const int MotionHoldMs = 750;
    private int[]? previous;
    private byte lastKey;
    private long activeUntil;
    private int errors, successes;
    private bool identified;

    internal void Open()
    {
        previous = null;
        successes = 0;
    }

    internal int Delay(long start, long end, int[] slots, DeckReport status)
    {
        identified = true;
        if (++successes >= 4) errors = 0;
        if (previous == null || !slots.AsSpan().SequenceEqual(previous) || lastKey != status.Sequence)
            activeUntil = end + MotionHoldMs;
        previous = slots;
        lastKey = status.Sequence;
        int interval = end < activeUntil ? Active : Idle;
        return (int)Math.Max(Quiet, interval - Math.Max(0, end - start));
    }

    internal static int Recheck(int misses) => misses switch { 1 => 65, 2 => 95, _ => 160 };

    // An isolated failure has time for one clean reconnect before a typical
    // display lease expires. Repeated failures or a missing deck back off.
    internal int Retry() => !identified ? 1800 : ++errors switch { 1 => 150, 2 => 480, _ => 1800 };
}
