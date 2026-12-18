namespace Sc3Mixer;

internal sealed class DeckSync
{
    private byte? previous;
    private int generation;

    internal static int Lights(Profile profile, Snapshot? audio)
    {
        if (!profile.Mode.SupportsDeck()) return -1;
        if (audio == null) return 0;
        int mask = 0;
        for (int i = 0; i < 4; i++)
        {
            var b = profile.Get(Pad.Mic + i);
            if (b.IsMuted(audio))
                mask |= 1 << i;
        }
        return mask;
    }

    internal void Reset() => previous = null;
    internal Pad? Accept(Reading reading)
    {
        // First frame, timeout, profile changes and reconnect are baselines.
        if (reading.Extension is not { Ticks: > 0 } f || reading.Link != Link.Patched)
        {
            Reset();
            return null;
        }
        bool newKey = generation == reading.Generation && previous.HasValue && previous != f.Sequence;
        previous = f.Sequence;
        generation = reading.Generation;
        if (!newKey) return null;
        return Identify(f.Key);
    }

    internal static Pad? Identify(byte code) => code switch
    {
        // Physical A, B, C, D measured in that order. Sample numbers differ.
        19 => Pad.A,
        12 => Pad.B,
        18 => Pad.C,
        13 => Pad.D,
        17 => Pad.Mic,
        22 => Pad.LineIn,
        15 => Pad.Monitor,
        14 => Pad.LineOut,
        20 => Pad.Electric,
        11 => Pad.Voice,
        16 => Pad.Lights,
        _ => null // including phantom power
    };
}
