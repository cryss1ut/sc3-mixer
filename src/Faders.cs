using System.ComponentModel;

namespace Sc3Mixer;

internal enum Link { Missing, Stock, Patched, Unknown }
internal sealed record Reading(Link Link, int[] Slots, string Message, int Generation = 0,
    bool? MicMuted = null, bool? LineMuted = null, DeckReport? Extension = null, long SampledAt = 0,
    bool ZoneRejected = false)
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
    // Only older builds infer button presses from changes in gain.
    internal static bool NeedGains(DeckReport? report, bool inspect) => report == null || inspect;

    internal static void Run(Action<Reading> send, CancellationToken token, Func<int>? indicators = null,
        Func<NativeCommand?>? take = null, Func<int>? holdMask = null, Func<bool>? inspect = null,
        Func<byte[]?>? lighting = null, Func<MeterMode>? meterMode = null, Func<byte>? hostLevel = null,
        Func<int>? zoneRevision = null)
    {
        int generation = 0;
        var cadence = new ControlCadence();
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var device = Sc3Device.Open();
                device.LimitTransfers();
                cadence.Open();
                generation++;
                bool live = false;
                int failures = 0;
                long nextProbe = 0;
                int[]? four = null;
                while (!token.IsCancellationRequested)
                {
                    long start = Environment.TickCount64;
                    if (live || Environment.TickCount64 >= nextProbe)
                    {
                        four = device.ReadDeck(indicators?.Invoke() ?? -1, take?.Invoke(), generation, holdMask?.Invoke() ?? 0,
                            lighting?.Invoke(), meterMode?.Invoke() ?? MeterMode.Native, hostLevel?.Invoke() ?? 0,
                            zoneRevision?.Invoke() ?? 0);
                        if (device.ExtendedDevice && four == null)
                        {
                            // Never fall through to the legacy gain probes here.
                            // A new connection also needs two complete snapshots.
                            if (++failures >= 5) throw new IOException(Tr("UsbRetry"));
                            if (live) { generation++; live = false; }
                            nextProbe = 0;
                            token.WaitHandle.WaitOne(ControlCadence.Recheck(failures));
                            continue;
                        }
                        live |= four != null && (four is not [1, 2, 3, 4] || device.Extension != null);
                        nextProbe = Environment.TickCount64 + 750;
                    }
                    bool gains = NeedGains(device.Extension, inspect?.Invoke() == true);
                    var single = gains ? Sc3Device.Positions(Sc3Device.LineIn, device.Query(Sc3Device.LineIn)) : null;
                    var reading = Reading.Decode(four, live ? null : single, live);
                    if (reading.Link == Link.Patched)
                    {
                        var adc = gains ? device.Query(Sc3Device.MicAdc) : null;
                        reading = reading with
                        {
                            MicMuted = SwitchEdge.Mic(adc, device.Extension?.Jacks?.Mic ?? reading.Slots[1]),
                            LineMuted = SwitchEdge.Line(single, device.Extension?.Jacks?.LineIn ?? reading.Slots[3]),
                            Extension = device.Extension,
                            ZoneRejected = device.ZoneRejected,
                            Message = device.Extension switch
                            {
                                { Zones: true } when device.ZoneRejected => Tr("ZoneRejected"),
                                { Ticks: > 0, Jacks: { } j } => Tr(j.Held == 0 ? "K3Faders" : "K3Held").Replace("K3", device.Extension.Model),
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
                        send(reading with { Generation = generation, SampledAt = start });
                        failures = 0;
                    }
                    if (device.Extension is { } activeDeck)
                    {
                        int delay = cadence.Delay(start, Environment.TickCount64, reading.Slots, activeDeck);
                        token.WaitHandle.WaitOne(delay);
                    }
                    else if (reading.Link != Link.Patched) token.WaitHandle.WaitOne(26);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
            {
                send(Reading.Offline(ex.Message));
                token.WaitHandle.WaitOne(cadence.Retry());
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

// Only a newly detected application session may use a resting fader. Requiring
// two recent samples keeps a stale position or one ADC spike out of the mix.
internal sealed record LaunchFaders(Reading? Previous, Reading Latest)
{
    internal int? Level(Profile profile, int channel, long now)
    {
        var c = profile.Channels[channel];
        if (Previous is not { } before || c.Master ||
            before.Link != Latest.Link || before.Generation != Latest.Generation ||
            before.Extension?.Version != Latest.Extension?.Version ||
            now - Latest.SampledAt is < 0 or > 350 || Latest.SampledAt - before.SampledAt is <= 0 or > 350 ||
            !profile.Mode.Resolve(Latest.Link).Uses(c)) return null;
        int slot = c.Slot, step = Latest.Slots[slot];
        static bool Seen(Reading reading, int slot) =>
            reading.Extension?.Jacks is not { } jacks || (jacks.Seen & (1 << slot)) != 0;
        return step is >= 0 and <= 31 && step == before.Slots[slot] && Seen(before, slot) && Seen(Latest, slot)
            ? Scale(step, c.Limit) : null;
    }

    internal static int Scale(int step, int limit) => (step * limit + 15) / 31;
}

// Use the initial position as a baseline, so reconnect never changes active sessions.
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
            set(i, LaunchFaders.Scale(step, channel.Limit));
        }
    }
}
