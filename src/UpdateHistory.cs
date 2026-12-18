namespace Sc3Mixer;

// Only timestamps of successful UI updates are needed. Sleep, a blocked UI
// and a disconnected device can all contribute, so these are gaps, not faults.
internal sealed class UpdateHistory
{
    private long? previous;
    private int gaps;
    internal void Received(long now)
    {
        gaps = Count(now);
        previous = now;
    }

    internal int Count(long now) => gaps + (previous is long time && now - time >= 3000 ? 1 : 0);
}
