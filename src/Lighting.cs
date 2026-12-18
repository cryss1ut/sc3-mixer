using System.Windows.Media;

namespace Sc3Mixer;

// Persist stable effect identifiers and 24-bit sRGB endpoints, never translated labels.
internal enum LightEffect
{
    Off, Audio, Breathe, Shift, Reflect, Solid, Gradient, Wave, Pulse, Comet, Reactive, Disco, Mist, Vortex, Spectrum, Fader
}

// Editing a selection only exposes parameters used by every selected effect.
internal readonly record struct LightControls(int Colors, bool Speed, bool Brightness)
{
    internal static LightControls For(LightEffect effect) => effect switch
    {
        LightEffect.Off => new(0, false, false),
        LightEffect.Wave or LightEffect.Spectrum => new(0, true, true),
        LightEffect.Solid => new(1, false, true),
        LightEffect.Breathe or LightEffect.Pulse => new(1, true, true),
        LightEffect.Audio or LightEffect.Fader => new(2, false, true),
        LightEffect.Shift or LightEffect.Reflect or LightEffect.Gradient or LightEffect.Comet or
            LightEffect.Reactive or LightEffect.Disco or LightEffect.Mist or LightEffect.Vortex => new(2, true, true),
        _ => throw new ArgumentOutOfRangeException(nameof(effect))
    };

    internal LightControls Common(LightControls other) =>
        new(Math.Min(Colors, other.Colors), Speed && other.Speed, Brightness && other.Brightness);
}

internal sealed record LightStyle(LightEffect Effect, int First, int Last, int Speed = 48, int Brightness = 85,
    int MuteColor = 0xffffff, int? Fader = null)
{
    internal bool Valid => Enum.IsDefined(Effect) && MuteColor is >= 0 and <= 0xffffff && First is >= 0 and <= 0xffffff &&
        Last is >= 0 and <= 0xffffff && Speed is >= 1 and <= 100 && Brightness is >= 0 and <= 100 &&
        Fader is null or (>= 0 and <= 3);
}

internal sealed record LightScene(LightStyle[] Keys, bool Enabled = true)
{
    internal const int All = 0xfff, Sides = 0xf0f, Bottom = 0xf0;
    internal static LightScene Wave => new(Enumerable.Repeat(new LightStyle(LightEffect.Wave, 0x955cff, 0x2fe6e2), 12).ToArray());

    internal void Validate()
    {
        if (Keys is not { Length: 12 } || Keys.Any(k => k == null || !k.Valid))
            throw new InvalidDataException(Tr("InvalidLighting"));
    }

    internal LightScene Change(int mask, Func<LightStyle, LightStyle> edit)
    {
        var keys = (LightStyle[])Keys.Clone();
        for (int i = 0; i < keys.Length; i++)
            if ((mask & (1 << i)) != 0) keys[i] = edit(keys[i]);
        return this with { Keys = keys };
    }
}

internal sealed record LightPreset(string Key, LightStyle Style)
{
    internal static readonly LightPreset[] All =
    [
        new("Lake", new(LightEffect.Gradient, 0x1758db, 0x3ffcd7, 26)),
        new("Water", new(LightEffect.Reflect, 0x063e9b, 0x3adbff, 32)),
        new("Whirlpool", new(LightEffect.Vortex, 0x5027d4, 0x23ffde, 65)),
        new("Hyperdrive", new(LightEffect.Comet, 0xe7fbff, 0x6439fa, 90)),
        new("Disco", new(LightEffect.Disco, 0xf92a7a, 0x07dce2, 66)),
        new("Mist", new(LightEffect.Mist, 0x6a58b5, 0xffc7ea, 20)),
        new("Sunset", new(LightEffect.Gradient, 0xff512a, 0xca35fc, 23)),
        new("Carnival", new(LightEffect.Reflect, 0xff2277, 0xfaff39, 68)),
        new("Ice", new(LightEffect.Mist, 0x277aff, 0xdaffff, 60)),
        new("Comet", new(LightEffect.Comet, 0xffc490, 0xc23412, 49)),
        new("RedPulse", new(LightEffect.Pulse, 0xff1937, 0x871344)),
        new("Orange", new(LightEffect.Solid, 0xff6100, 0xffbc2e)),
        new("Ghost", new(LightEffect.Comet, 0x32ffad, 0x29185d, 62)),
        new("Pride", new(LightEffect.Wave, 0xff2176, 0x356eff, 35)),
        new("Prism", new(LightEffect.Shift, 0x5b64ff, 0xf053ed, 36)),
        new("Glow", new(LightEffect.Breathe, 0x96ff12, 0x08b353, 35)),
        new("Wave", LightScene.Wave.Keys[0]),
        new("Rainbow", new(LightEffect.Spectrum, 0xff6224, 0x368cff, 52)),
        new("Countdown", new(LightEffect.Pulse, 0xff4c17, 0x65091e, 83)),
        new("Blend", new(LightEffect.Gradient, 0xd839ff, 0x33ffdf, 50))
    ];
}

internal static class Lighting
{
    // One clockwise path. Key order in the profile is the Pad enum.
    private static readonly int[] Ring = [10, 3, 9, 4, 8, 7, 6, 5, 11, 2, 1, 0];
    internal static readonly int[] StockColors = [0xff0000, 0xff0080, 0x8000ff, 0x0000ff, 0x00ff80, 0x00ff00, 0x80ff00];
    internal static string StockName(int step) => Tr("StockRgb" + step);
    internal static LightStyle Stock(int step) => step switch
    {
        1 => LightScene.Wave.Keys[0],
        2 => new(LightEffect.Spectrum, 0xe03c6b, 0x2f82ff, 25),
        3 => new(LightEffect.Breathe, 0x36d4ff, 0x36d4ff),
        4 => new(LightEffect.Comet, 0x8ddafd, 0x48329d),
        >= 5 and <= 11 => new(LightEffect.Solid, StockColors[step - 5], 0x000000, 48, 100),
        _ => new(LightEffect.Off, 0, 0)
    };

    private static readonly LightScene[,] StockFrames = new LightScene[12, 7];
    internal static LightScene StockPreview(int step, long now)
    {
        int index = step is 3 or 4 ? (int)(now / 3000 % 7) : 0;
        if (StockFrames[step, index] is { } existing) return existing;
        var style = Stock(step);
        if (step is 3 or 4)
        {
            style = style with { First = StockColors[index], Last = StockColors[(index + 1) % 7] };
        }
        return StockFrames[step, index] = new(Enumerable.Repeat(style, 12).ToArray());
    }

    internal static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    internal static Color Hue(double phase)
    {
        double h = Cycle(phase) * 6;
        byte Part(int offset) => (byte)Math.Round(255 * Math.Clamp(Math.Abs((h + offset) % 6 - 3) - 1, 0, 1));
        return Color.FromRgb(Part(0), Part(4), Part(2));
    }

    private static double Cycle(double t) => t - Math.Floor(t);
    private static double Ease(double t) => .5 - .5 * Math.Cos(Math.Tau * t);
    internal static Color Mix(Color a, Color b, double x)
    {
        byte Blend(int l, int r) => (byte)Math.Clamp(Math.Round(l + (r - l) * x), 0, 255);
        return Color.FromRgb(Blend(a.R, b.R), Blend(a.G, b.G), Blend(a.B, b.B));
    }

    internal static Color Sample(LightStyle s, int key, double seconds, double signal = 0, double sincePress = 100)
    {
        double t = seconds * (.04 + s.Speed * s.Speed * .00012), x = Ring[key] / 12d;
        Color a = Rgb(s.First), b = Rgb(s.Last);
        double level = s.Brightness / 100d;
        Color Fade(Color color, double scale = 1) => Mix(Colors.Black, color, level * scale);
        return s.Effect switch
        {
            LightEffect.Off => Colors.Black,
            LightEffect.Solid => Fade(a),
            LightEffect.Audio => Fade(Mix(a, b, signal), .04 + .96 * signal),
            LightEffect.Fader => Fade(Mix(a, b, signal)),
            LightEffect.Breathe => Fade(a, Ease(t)),
            LightEffect.Shift => Fade(Mix(a, b, Ease(t))),
            LightEffect.Reflect => Fade(Mix(a, b, Ease(t - Math.Abs(2 * x - 1)))),
            LightEffect.Gradient => Fade(Mix(a, b, Ease(t - x))),
            LightEffect.Wave => Fade(Hue(x - t)),
            LightEffect.Spectrum => Fade(Hue(t)),
            LightEffect.Pulse => Fade(a, .04 + .96 * Math.Pow(Ease(t), 5)),
            LightEffect.Comet => Fade(Mix(a, b, Cycle(t - x)), .05 + .95 * Math.Pow(1 - Cycle(t - x), 3)),
            LightEffect.Reactive => Fade(Mix(b, a, Math.Exp(-Math.Max(0, sincePress) * (1 + s.Speed / 10d)))),
            LightEffect.Disco => Fade(Mix(a, b, Cycle(Math.Sin(Math.Floor(t * 3) + key * 139.1) * 573.21))),
            LightEffect.Mist => Fade(Mix(a, b, .5 * (Ease(t + x) + Ease(t * .7 - x * 3)))),
            LightEffect.Vortex => Fade(Mix(a, b, Ease(2 * x - t)), .3 + .7 * Ease(t + x)),
            _ => Colors.Black
        };
    }

    // R,B,G triples in Pad order. Physical A/B/C/D select native samples
    // 1/4/2/3 respectively. The RGB key and B swap slots in the native wave.
    private static readonly int[] Offset = [27, 0, 24, 9, 21, 18, 15, 12, 30, 3, 6, 33];
    internal static byte[] Frame(Color[] colors)
    {
        static byte Limit(byte n) => (byte)((n * 20 + 127) / 255);
        byte[] frame = new byte[36];
        for (int i = 0; i < 12; i++)
        {
            var c = colors[i];
            int pos = Offset[i];
            frame[pos] = Limit(c.R);
            frame[pos + 1] = Limit(c.B);
            frame[pos + 2] = Limit(c.G);
        }
        return frame;
    }
}
