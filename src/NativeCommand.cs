namespace Sc3Mixer;

// These are SC3 firmware indicators, not a voltage measurement or a Windows effect.
internal sealed record PanelState(byte Mode, byte Note, byte Rgb, bool Power)
{
    // Both rows are indexed left to right on the SC3 (4 = Db, 5 = D, 10 = E).
    internal static readonly string[] Notes = ["A", "Bb", "B", "C", "Db", "D", "Ab", "G", "Gb", "F", "E", "Eb"];
    internal static readonly string[] Voices = ["Male", "Female", "Robot", "Monster", "Baby", "Elder"];
    internal bool Electric => Mode == 28;
    internal bool Voice => Mode is >= 21 and <= 26;

    internal bool Active(Pad pad) => pad switch
    {
        Pad.Electric => Electric,
        Pad.Voice => Voice,
        Pad.Lights => Rgb != 0,
        Pad.Power => Power,
        _ => false
    };
    internal string Status(Pad pad) => pad switch
    {
        Pad.Electric when Electric => Tr("KeyName", Notes[Note]),
        Pad.Voice when Voice => Voices[Mode - 21],
        Pad.Lights when Rgb != 0 => Lighting.StockName(Rgb),
        Pad.Power => Power ? Tr("PowerIsOn") : Tr("PowerIsOff"),
        _ => Tr("Disabled")
    };
}

// A one-shot intent tied to the last observed device, state and physical press.
// No profile, shortcut or automatic reconnection can issue a power command.
internal sealed class NativeCommand
{
    internal Pad Pad { get; }
    internal long Created { get; }
    private readonly int generation;
    private readonly byte sequence, version;
    private readonly PanelState initial;
    private readonly bool turnOff;

    private NativeCommand(Pad pad, Reading r, bool off, long now)
    {
        Pad = pad;
        Created = now;
        generation = r.Generation;
        sequence = r.Extension!.Sequence;
        version = r.Extension.Version;
        initial = r.Extension.Panel!;
        turnOff = off;
    }

    internal static bool Ready(Reading r, long now) =>
        r.Link == Link.Patched && r.Extension is { Panel: not null, Ticks: > 10 } &&
        now - r.SampledAt is >= 0 and < 350;

    internal static NativeCommand? Effect(Pad pad, Reading r, bool off, long now) =>
        pad is Pad.Electric or Pad.Voice or Pad.Lights && Ready(r, now) &&
        (!off || r.Extension!.Panel!.Active(pad)) ? new(pad, r, off, now) : null;

    internal static bool StillValid(Reading before, Reading current, long now) =>
        before.Extension is { Panel: not null, Ticks: > 10 } && Ready(current, now)
        && now - before.SampledAt is >= 0 and < 30000
        && before.Generation == current.Generation && before.Extension.Sequence == current.Extension!.Sequence
        && before.Extension.Version == current.Extension.Version
        && before.Extension.Panel.Power == current.Extension.Panel!.Power;

    internal static NativeCommand? AfterConfirmation(Reading before, Reading current, bool accepted, long now) =>
        accepted && StillValid(before, current, now)
            ? new(Pad.Power, current, current.Extension!.Panel!.Power, now) : null;

    internal byte[]? Encode(DeckReport? report, int device, int mask, long now)
    {
        if (mask is < 0 or > 15 || device != generation || now - Created is < 0 or >= 300 ||
            report is not { Panel: not null, Ticks: > 10 } || report.Version != version || report.Sequence != sequence || report.Panel != initial)
            return null;
        if (Pad == Pad.Power)
            return [3, 0x48, 0xD5, turnOff ? (byte)0xCD : (byte)0xCC, 0x16];
        byte op = Pad switch
        {
            Pad.Electric => turnOff ? (byte)0x7A : (byte)0x7B,
            Pad.Voice => turnOff ? (byte)0x79 : (byte)0x78,
            Pad.Lights => turnOff ? (byte)0x76 : (byte)0x75,
            _ => throw new InvalidOperationException()
        };
        return [3, 0x4B, version, op, 0x16];
    }

    internal bool Observed(PanelState state) => Pad switch
    {
        Pad.Power => state.Power != initial.Power,
        Pad.Electric => turnOff ? !state.Electric : state.Electric && (!initial.Electric || state.Note != initial.Note),
        Pad.Voice => turnOff ? !state.Voice : state.Voice && state.Mode != initial.Mode,
        Pad.Lights => turnOff ? state.Rgb == 0 : state.Rgb != initial.Rgb,
        _ => false
    };
}
