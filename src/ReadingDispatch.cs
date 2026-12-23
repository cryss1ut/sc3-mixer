namespace Sc3Mixer;

// Runs on the UI thread, so age includes both USB latency and time in the dispatcher queue.
internal sealed class ReadingDispatch(Action reset, Action<Reading> show)
{
    private long? lastSample;
    private long lastDelivery;

    private static bool Expired(long elapsed) => elapsed is < 0 or >= 350;

    internal void Receive(Reading reading, long now)
    {
        bool connected = reading.Link is Link.Stock or Link.Patched;
        bool stale = connected && Expired(now - reading.SampledAt);
        if (!connected || stale || lastSample is long previous &&
            (Expired(reading.SampledAt - previous) || Expired(now - lastDelivery)))
        {
            reset();
            lastSample = null;
        }
        if (stale) return;
        if (connected)
        {
            lastSample = reading.SampledAt;
            lastDelivery = now;
        }
        show(reading);
    }
}
