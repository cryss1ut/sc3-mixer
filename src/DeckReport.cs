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

// 0xFC ends at index 10. Buttons add 6 bytes, panel reports add 10 and K3 adds 18.
// Index 0 is the HID report ID.
internal sealed record DeckReport(byte Key, byte Sequence, byte Mask, byte Ticks, PanelState? Panel = null, JackLevels? Jacks = null)
{
    internal byte Version => (byte)(Jacks != null ? 0x33 : Panel == null ? 0x31 : 0x32);
    internal string Model => $"K{(char)Version}";
    internal static DeckReport? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 257 || bytes is not
            [0, 0xA5, 0x5A, 0xFC, 5, 0xFF, <= 31, <= 31, <= 31, <= 31, 0x16, 0x4B, 0x31 or 0x32 or 0x33,
                0 or (>= 11 and <= 22), _, <= 15, <= 80, ..])
            return null;
        PanelState? state = null;
        if (bytes[12] >= 0x32)
        {
            if (bytes[17..21] is not [>= 11 and <= 28, <= 11, <= 11, <= 1]) return null;
            state = new(bytes[17], bytes[18], bytes[19], bytes[20] == 1);
        }
        JackLevels? jacks = null;
        if (bytes[12] == 0x33)
        {
            if (bytes[21..29] is not [<= 31, <= 31, <= 31, <= 31, <= 15, <= 15, 0x46, 0x33]
                || (bytes[26] & ~bytes[25]) != 0 || (bytes[16] == 0 && bytes[26] != 0)) return null;
            jacks = new(bytes[21], bytes[22], bytes[23], bytes[24], bytes[25], bytes[26]);
        }
        if (bytes[(jacks != null ? 29 : state == null ? 17 : 21)..].ContainsAnyExcept((byte)0)) return null;
        return new(bytes[13], bytes[14], bytes[15], bytes[16], state, jacks);
    }
}

internal sealed class DeckLink
{
    private DeckReport? previous;
    private long next, nextHold;
    private int requested = -1;
    private int sent = -1;
    internal DeckReport? Confirmed { get; private set; }

    internal void Observe(DeckReport? report)
    {
        Confirmed = previous?.Version == report?.Version ? report : null;
        previous = report;
        if (Confirmed == null) sent = requested = -1;
    }

    // LED lease only after two valid reports from the same revision.
    internal byte[]? Command(int mask, long now, int holdMask = 0)
    {
        if (mask is < 0 or > 15 || Confirmed == null)
        {
            sent = requested = -1;
            return null;
        }
        if (sent != mask || now >= next)
        {
            sent = mask;
            next = now + 180;
            return [3, 0x4B, Confirmed.Version, (byte)mask, 0x16];
        }
        if (Confirmed is not { Jacks: { } jacks, Ticks: > 10 } || holdMask is < 0 or > 15) return null;
        int target = holdMask & jacks.Seen;
        if (target == jacks.Held || (target == requested && now < nextHold)) return null;
        requested = target;
        nextHold = now + 220;
        return [3, 0x4B, 0x33, (byte)(0x40 | target), 0x16];
    }
}

// The standalone identity checker only links the read-only Sc3Device file.
internal sealed partial class Sc3Device
{
    private readonly DeckLink deck = new();
    internal DeckReport? Extension => deck.Confirmed;
    internal int[]? ReadDeck(int indicatorMask, NativeCommand? native = null, int generation = 0, int holdMask = 0)
    {
        byte[]? body;
        var now = Environment.TickCount64;
        var packet = native?.Encode(deck.Confirmed, generation, indicatorMask, now) ?? deck.Command(indicatorMask, now, holdMask);
        if (packet is { } command)
        {
            command.CopyTo(output, 4);
            body = Exchange(Four);
        }
        else body = Query(Four);
        deck.Observe(body == null ? null : DeckReport.Parse(input));
        return Positions(Four, body);
    }
}
