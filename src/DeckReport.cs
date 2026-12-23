namespace Sc3Mixer;

// USB slot order differs from both LED order and physical panel order.
internal sealed record JackLevels(byte LineOut, byte Mic, byte Headphone, byte LineIn, byte Seen, byte Held)
{
    internal int Level(int slot) => slot switch
    {
        0 => LineOut,
        1 => Mic,
        2 => Headphone,
        3 => LineIn,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    internal bool IsHeld(int slot) => (Held & (1 << slot)) != 0;
    internal bool Pickup(int slot, int position) => !IsHeld(slot) && position >= 0 && position != Level(slot);
    internal string Status(int slot, int position) =>
        IsHeld(slot) ? Tr("HeldLevel", Level(slot)) :
        Pickup(slot, position) ? Tr("ReturnFader", position, Level(slot)) :
        (Seen & (1 << slot)) == 0 ? Tr("WaitingFader") : Tr("FollowingLevel", Level(slot));
}

// Stable profile and K6 wire values. The upper three spare bits of the
// display lease select a routing of the two native (monochrome) LED banks.
internal enum MeterMode : byte
{
    Native = 0, Off = 1, MirrorOutput = 2, MirrorInput = 3,
    Swap = 4, InputOnly = 5, OutputOnly = 6, Peak = 7
}

// The display driver uses two 9-bit banks, starting at the centre.
internal readonly record struct DeckMeters(int Input, int Output)
{
    internal bool IsLit(int side, int index) => ((side == 0 ? Input : Output) & (1 << index)) != 0;

    // Illustrations only. Live USB masks have already been routed by the SC3.
    internal DeckMeters Preview(MeterMode mode) => mode switch
    {
        MeterMode.Off => default,
        MeterMode.MirrorOutput => new(Output, Output),
        MeterMode.MirrorInput => new(Input, Input),
        MeterMode.Swap => new(Output, Input),
        MeterMode.InputOnly => new(Input, 0),
        MeterMode.OutputOnly => new(0, Output),
        MeterMode.Peak => new(Input | Output, Input | Output),
        _ => this
    };
}

// 0xFC ends at index 10. Buttons add 6 bytes, panel reports add 10,
// K3/K4 add 18 and K5/K6 add 22 plus a two-byte terminator.
// K7 echoes the current host source byte after the K5 terminator.
// Index 0 is the HID report ID.
internal sealed record DeckReport(byte Key, byte Sequence, byte Mask, byte Ticks, PanelState? Panel = null, JackLevels? Jacks = null,
    bool Zones = false, bool CustomActive = false, DeckMeters? Meters = null, MeterMode? Routing = null,
    byte? HostLevel = null)
{
    internal byte Version => (byte)(HostLevel != null ? 0x37 : Routing != null ? 0x36 : Meters != null ? 0x35 : Zones ? 0x34 : Jacks != null ? 0x33 : Panel == null ? 0x31 : 0x32);
    internal string Model => $"K{(char)Version}";
    internal static DeckReport? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 257 || bytes is not
            [0, 0xA5, 0x5A, 0xFC, 5, 0xFF, <= 31, <= 31, <= 31, <= 31, 0x16, 0x4B, >= 0x31 and <= 0x37,
                0 or (>= 11 and <= 22), _, _, <= 80, ..])
            return null;
        bool zones = bytes[12] >= 0x34;
        MeterMode? routing = null;
        if (bytes[12] >= 0x36)
        {
            if (bytes[15] >= 128 && (bytes[15] & 15) != 0) return null;
            routing = bytes[16] == 0 ? MeterMode.Native : (MeterMode)((bytes[15] >> 4) & 7);
        }
        else if ((bytes[15] & (zones ? 0x70 : 0xF0)) != 0) return null;
        PanelState? state = null;
        if (bytes[12] >= 0x32)
        {
            if (bytes[17..21] is not [>= 11 and <= 28, <= 11, <= 11, <= 1]) return null;
            state = new(bytes[17], bytes[18], bytes[19], bytes[20] == 1);
        }
        JackLevels? jacks = null;
        if (bytes[12] >= 0x33)
        {
            if (bytes[21..29] is not [<= 31, <= 31, <= 31, <= 31, <= 15, <= 15, 0x46, _] || bytes[28] != bytes[12]
                || (bytes[26] & ~bytes[25]) != 0 || (bytes[16] == 0 && bytes[26] != 0)) return null;
            jacks = new(bytes[21], bytes[22], bytes[23], bytes[24], bytes[25], bytes[26]);
        }
        DeckMeters? meters = null;
        int end = jacks != null ? 29 : state == null ? 17 : 21;
        if (bytes[12] >= 0x35)
        {
            if (bytes[29..35] is not [_, <= 1, _, <= 1, 0x16, 0]) return null;
            meters = new(bytes[29] | bytes[30] << 8, bytes[31] | bytes[32] << 8);
            end = 35;
        }
        byte? host = null;
        if (bytes[12] == 0x37)
        {
            if (bytes[35] > 10) return null;
            host = bytes[16] == 0 ? (byte)0 : bytes[35];
            end = 36;
        }
        if (bytes[end..].ContainsAnyExcept((byte)0)) return null;
        return new(bytes[13], bytes[14], (byte)(bytes[15] & 15), bytes[16], state, jacks,
            zones, bytes[15] >= 128 && bytes[16] != 0, meters, routing, host);
    }
}

internal sealed class DeckLink
{
    private DeckReport? previous;
    private long next, nextHold;
    private int requested = -1;
    private int sent = -1;
    private int unconfirmed;
    private int zoneRevision;
    internal bool ZoneRejected { get; private set; }
    internal DeckReport? Confirmed { get; private set; }
    internal bool ExtendedDevice { get; private set; }

    internal int[]? ObservePacket(byte[]? body, ReadOnlySpan<byte> input)
    {
        var report = body == null ? null : DeckReport.Parse(input);
        ExtendedDevice |= report != null || (body != null && input.Length > 11 && input[11] == 0x4B);
        Observe(report);
        // Never reinterpret a damaged extension as legacy motion.
        if (ExtendedDevice && Confirmed == null) return null;
        return Sc3Device.Positions(Sc3Device.Four, body);
    }

    internal void Observe(DeckReport? report)
    {
        Confirmed = previous?.Version == report?.Version ? report : null;
        previous = report;
        // Replies contain the preceding display state. Allow several polls
        // before falling back to the short, built-in lease on missing ACK.
        if (custom && Confirmed is { Zones: true, CustomActive: false })
        {
            if (++unconfirmed >= 6) ZoneRejected = true;
        }
        else unconfirmed = 0;
        if (Confirmed == null) sent = requested = -1;
    }

    // LED lease only after two valid reports from the same revision.
    private bool custom;
    private MeterMode lastMode;
    private byte lastHost;
    internal byte[]? Command(int mask, long now, int holdMask = 0, byte[]? frame = null, MeterMode mode = MeterMode.Native,
        byte host = 0, int revision = 0)
    {
        if (mask is < 0 or > 15 || Confirmed == null)
        {
            sent = requested = -1;
            return null;
        }
        // A zone update replaces one poll. A pending hold mask takes priority
        // over animation, but never over a lease renewal.
        // An explicit save is a new attempt even if there was no intervening
        // native frame. Animation ticks must never automatically retry.
        if (frame == null || revision != zoneRevision)
        {
            zoneRevision = revision;
            ZoneRejected = false;
            unconfirmed = 0;
        }
        bool zones = !ZoneRejected && Confirmed.Zones && frame is { Length: 36 } && frame.All(b => b <= 20);
        // Software mute is already tinted by the renderer. The SC3 still
        // overlays its own active hardware indicators, including phantom power.
        if (zones) mask = 0;
        if (Confirmed.Routing == null || !Enum.IsDefined(mode)) mode = MeterMode.Native;
        if (Confirmed.HostLevel == null || host > 10) host = 0;
        bool renew = sent != mask || now >= next || custom != zones || lastMode != mode;
        if (!renew && Confirmed is { Jacks: { } jacks, Ticks: > 10 } && holdMask is >= 0 and <= 15)
        {
            int target = holdMask & jacks.Seen;
            if (target != jacks.Held && (target != requested || now >= nextHold))
            {
                requested = target;
                nextHold = now + 220;
                return [3, 0x4B, Confirmed.Version, (byte)(0x40 | target), 0x16];
            }
        }
        if (!renew && !zones && lastHost == host) return null;
        sent = mask;
        lastHost = host;
        lastMode = mode;
        custom = zones;
        next = now + 180;
        byte control = (byte)((byte)mode | (host << 3));
        if (!zones && control != 0) return [4, 0x4B, Confirmed.Version, (byte)mask, control, 0x16];
        if (!zones) return [3, 0x4B, Confirmed.Version, (byte)mask, 0x16];
        return [39, 0x4B, Confirmed.Version, (byte)(0x80 | control), .. frame!, 0x16];
    }
}

// The standalone identity checker only links the read-only Sc3Device file.
internal sealed partial class Sc3Device
{
    private readonly DeckLink deck = new();
    internal DeckReport? Extension => deck.Confirmed;
    internal bool ExtendedDevice => deck.ExtendedDevice;
    internal bool ZoneRejected => deck.ZoneRejected;
    internal int[]? ReadDeck(int indicatorMask, NativeCommand? native = null, int generation = 0, int holdMask = 0,
        byte[]? frame = null, MeterMode mode = MeterMode.Native, byte host = 0, int revision = 0)
    {
        byte[]? body;
        var now = Environment.TickCount64;
        var packet = native?.Encode(deck.Confirmed, generation, indicatorMask, now) ??
            deck.Command(indicatorMask, now, holdMask, frame, mode, host, revision);
        if (packet is { } command)
        {
            Array.Clear(output, 4, output.Length - 4);
            command.CopyTo(output, 4);
            body = Exchange(Four);
        }
        else body = Query(Four);
        return deck.ObservePacket(body, input);
    }
}
