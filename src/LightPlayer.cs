using System.Windows.Media;

namespace Sc3Mixer;

// Only reads the mixer's existing level meters. No audio capture or recording.
internal sealed class LightPlayer
{
    private readonly long[] presses = Enumerable.Repeat(-100000L, 12).ToArray();
    private readonly Color[] colors = new Color[12];
    internal void Press(Pad pad) => presses[(int)pad] = Environment.TickCount64;

    // Physical order, independent of channel assignment and fixed jack gains.
    internal static int AutoFader(Pad pad) => pad switch
    {
        >= Pad.Mic and <= Pad.LineOut => pad - Pad.Mic,
        >= Pad.A and <= Pad.D => pad - Pad.A,
        Pad.Voice or Pad.Lights => 3,
        _ => 0
    };

    internal static int? FaderPosition(Reading? reading, int physical)
    {
        int slot = Binding.PhysicalOrder[physical];
        int raw = reading?.Slots[slot] ?? -1;
        if (reading?.Extension?.Jacks is { } j && (j.Seen & (1 << slot)) == 0) return null;
        return raw is >= 0 and <= 31 ? raw : null;
    }

    internal Color[] Render(LightScene scene, Profile profile, Snapshot? audio, int[] peaks, long now,
        int previewMute = 0, Reading? reading = null)
    {
        Sample(scene, profile, audio, peaks, now, reading, colors);
        return ApplyMute(scene, profile, audio, colors, previewMute);
    }

    private void Sample(LightScene scene, Profile profile, Snapshot? audio, int[] peaks, long now,
        Reading? reading, Color[] target)
    {
        double seconds = now / 1000d;
        double max = 0;
        for (int i = 0; i < 4; i++)
            max = Math.Max(max, MeterSignal.Channel(audio, peaks, i) / 11d);
        for (int i = 0; i < target.Length; ++i)
        {
            Pad pad = (Pad)i;
            bool bottom = pad is >= Pad.Mic and <= Pad.LineOut;
            double level = max;
            if (scene.Keys[i].Effect == LightEffect.Fader)
            {
                level = (FaderPosition(reading, scene.Keys[i].Fader ?? AutoFader(pad)) ?? 0) / 31d;
            }
            else if (bottom)
            {
                int slot = Binding.PhysicalOrder[i - 4];
                int channel = Array.FindIndex(profile.Channels, c => c.Slot == slot);
                level = MeterSignal.Channel(audio, peaks, channel) / 11d;
            }
            target[i] = Lighting.Sample(scene.Keys[i], i, seconds, level, (now - presses[i]) / 1000d);
        }
    }

    private static Color[] ApplyMute(LightScene scene, Profile profile, Snapshot? audio, Color[] target, int previewMute = 0)
    {
        for (int i = 0; i < target.Length; i++)
        {
            Pad pad = (Pad)i;
            if (Binding.Assignable(pad) && profile.Get(pad).IsMuted(audio) || (previewMute & 1 << i) != 0)
                target[i] = Lighting.Rgb(scene.Keys[i].MuteColor);
        }
        return target;
    }

    // The Deck tab holds the unmuted colors. USB frames and the lighting editor
    // continue to advance. Stock modes 3 and 4 cycle palettes within a single mode.
    internal sealed class Still
    {
        private readonly Color[] held = new Color[12], display = new Color[12];
        private LightScene? captured;
        private int? stockMode;

        internal Color[] Render(LightPlayer player, LightScene? custom, int rgb, Profile profile,
            Snapshot? audio, int[] peaks, long now, Reading reading)
        {
            if (captured == null || (custom == null ? stockMode != rgb : !ReferenceEquals(captured, custom)))
            {
                stockMode = custom == null ? rgb : null;
                captured = custom ?? Lighting.StockPreview(rgb, now);
                player.Sample(captured, profile, audio, peaks, now, reading, held);
            }
            held.CopyTo(display, 0);
            return ApplyMute(captured, profile, audio, display);
        }
    }
}

// One explicit stock-mode request at a time. Stop on lost confirmation, a
// device change, a physical key press or any unexpected mode transition.
internal sealed class StockSelection(int target, Reading initial)
{
    private readonly int generation = initial.Generation;
    private readonly byte? sequence = initial.Extension?.Sequence;
    private int current = initial.Extension?.Panel?.Rgb ?? -1;
    private long sent = -1;
    internal bool Done { get; private set; }
    internal bool Failed { get; private set; }

    internal NativeCommand? Step(Reading reading, long now)
    {
        if (Done) return null;
        if (!NativeCommand.Ready(reading, now) || generation != reading.Generation ||
            initial.Extension?.Version != reading.Extension?.Version || sequence != reading.Extension?.Sequence ||
            current < 0 || target is < 0 or > 11)
        {
            Failed = Done = true;
            return null;
        }
        int observed = reading.Extension!.Panel!.Rgb;
        if (sent >= 0)
        {
            bool expired = now - sent >= 1300;
            if (!expired && observed == current) return null;
            if (expired || observed != (target == 0 ? 0 : current % 11 + 1))
            {
                Failed = Done = true;
                return null;
            }
            current = observed;
            sent = -1;
        }
        if (current == target)
        {
            Done = true;
            return null;
        }
        sent = now;
        return NativeCommand.Effect(Pad.Lights, reading, target == 0, now);
    }
}
