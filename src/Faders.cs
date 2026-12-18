using System.ComponentModel;

namespace Sc3Mixer;

internal enum Link { Missing, Stock, Patched, Unknown }
internal sealed record Reading(Link Link, int[] Slots, string Message, int Generation = 0,
    bool? MicMuted = null, bool? LineMuted = null, DeckReport? Extension = null, long SampledAt = 0)
{
    internal static Reading Offline(string message) => new(Link.Missing, [-1, -1, -1, -1], message);
    internal static Reading Decode(int[]? four, int[]? single, bool seenLive)
    {
        if (four is { Length: 4 } && (seenLive || four is not [1, 2, 3, 4]))
            return new(Link.Patched, four, Tr("FourAvailable"));
        if (single is [var position])
            return new(Link.Stock, [-1, -1, -1, position], Tr("LineOnly"));
        return new(Link.Unknown, [-1, -1, -1, -1], Tr("NoPositions"));
    }
}

internal static class HidMonitor
{
    internal static void Run(Action<Reading> send, CancellationToken token, Func<int>? indicators = null,
        Func<NativeCommand?>? take = null, Func<int>? holdMask = null)
    {
        int generation = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var device = Sc3Device.Open();
                generation++;
                bool live = false;
                int failures = 0;
                long nextProbe = 0;
                int[]? four = null;
                while (!token.IsCancellationRequested)
                {
                    if (live || Environment.TickCount64 >= nextProbe)
                    {
                        four = device.ReadDeck(indicators?.Invoke() ?? -1, take?.Invoke(), generation, holdMask?.Invoke() ?? 0);
                        live |= four != null && (four is not [1, 2, 3, 4] || device.Extension != null);
                        nextProbe = Environment.TickCount64 + 750;
                    }
                    long sample = Environment.TickCount64;
                    var single = Sc3Device.Positions(Sc3Device.LineIn, device.Query(Sc3Device.LineIn));
                    var reading = Reading.Decode(four, live ? null : single, live);
                    if (reading.Link == Link.Patched)
                    {
                        var adc = device.Query(Sc3Device.MicAdc);
                        reading = reading with
                        {
                            MicMuted = SwitchEdge.Mic(adc, device.Extension?.Jacks?.Mic ?? reading.Slots[1]),
                            LineMuted = SwitchEdge.Line(single, device.Extension?.Jacks?.LineIn ?? reading.Slots[3]),
                            Extension = device.Extension,
                            Message = device.Extension switch
                            {
                                { Ticks: > 0, Jacks: { } j } => j.Held == 0 ? Tr("K3Faders") : Tr("K3Held"),
                                { Ticks: > 0, Panel: not null } => Tr("PanelFaders"),
                                { Ticks: > 0 } => Tr("ButtonFaders"),
                                { } ext => Tr("NativeFaders", ext.Model),
                                _ => reading.Message
                            }
                        };
                    }
                    if (reading.Link == Link.Unknown)
                    {
                        if (++failures >= 5) throw new IOException(reading.Message);
                    }
                    else
                    {
                        send(reading with { Generation = generation, SampledAt = sample });
                        failures = 0;
                    }
                    if (reading.Link != Link.Patched) token.WaitHandle.WaitOne(26);
                }
            }
            catch (Exception ex) when (ex is IOException or Win32Exception)
            {
                send(Reading.Offline(ex.Message));
                token.WaitHandle.WaitOne(1800);
            }
        }
    }
}

// Neither gain is a key code. Only accept a transition between stable states,
// with the independent USB position stationary and above zero.
internal sealed class SwitchEdge
{
    private bool? stable, previous;
    private int step, generation;

    internal static bool? Mic(byte[]? adc, int step)
    {
        if (step <= 0 || adc is not { Length: 21 } || adc[0] != 255 || adc[1] != 3 ||
            adc[5] != adc[7] || adc[6] != adc[8]) return null;
        return adc[5] == 0 && adc[6] == 0;
    }

    internal static bool? Line(int[]? gain, int step) =>
        step > 0 && gain is [var value] && (value == 0 || value == step) ? value == 0 : null;

    internal void Reset() => previous = stable = null;
    internal bool Accept(bool? state, int position, int device)
    {
        if (device != generation || position != step || position <= 0 || state == null) Reset();
        generation = device;
        step = position;
        bool fire = state.HasValue && position > 0 && state == previous && stable.HasValue && state != stable;
        if (state == previous) stable = state;
        previous = state;
        return fire;
    }
}

// Use the initial position as a baseline, so startup or reconnect never changes audio.
// The median rejects one-frame spikes without waiting for the end of a drag.
internal sealed class Movement
{
    private readonly int[] applied = new int[4], previous = new int[4], older = new int[4];
    private int initialized, generation;
    private Link link;
    private bool k3;

    internal void Reset() => initialized = 0;

    internal void Accept(Reading current, Profile profile, Action<int, int> set)
    {
        var jacks = current.Extension?.Jacks;
        if (link != current.Link || generation != current.Generation || k3 != (jacks != null))
            Reset();
        link = current.Link;
        generation = current.Generation;
        k3 = jacks != null;
        var mode = profile.Mode.Resolve(link);
        for (int i = 0; i < profile.Channels.Length; i++)
        {
            var channel = profile.Channels[i];
            int slot = channel.Slot, bit = 1 << slot;
            int value = current.Slots[slot];
            if (!mode.Uses(channel) || value is < 0 or > 31 || (jacks != null && (jacks.Seen & bit) == 0))
            {
                initialized &= ~bit;
                continue;
            }
            // K3 can start reporting the four ADC positions at different times.
            if ((initialized & bit) == 0)
            {
                initialized |= bit;
                applied[slot] = previous[slot] = older[slot] = value;
                continue;
            }
            int a = older[slot], b = previous[slot];
            int step = Math.Clamp(value, Math.Min(a, b), Math.Max(a, b));
            older[slot] = b;
            previous[slot] = value;
            if (applied[slot] == step) continue;
            applied[slot] = step;
            set(i, (step * channel.Limit + 15) / 31);
        }
    }
}
