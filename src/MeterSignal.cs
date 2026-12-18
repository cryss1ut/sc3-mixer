namespace Sc3Mixer;

// Persist a channel index, independent of the application's name or fader assignment.
internal enum MeterSource : byte { Device, Highest, Channel1, Channel2, Channel3, Channel4 }

internal static class MeterSignal
{
    internal static int Bars(float peak) => peak > 0
        ? Math.Clamp(11 + (int)Math.Floor(4 * Math.Log10(peak)), 0, 11) : 0;

    // Scale the visible height after the logarithmic conversion. Applying the
    // percentage before the log would barely move the LEDs across most of the travel.
    internal static int AtLevel(int bars, int level) => (bars * Math.Clamp(level, 0, 100) + 50) / 100;

    internal static int Channel(Snapshot? snapshot, int[] peaks, int index) =>
        snapshot?.Strips[index] is { Muted: false, Available: true } ? Math.Clamp(peaks[index], 0, 11) : 0;

    // The device reserves 0 for native output, 1 for silence and 10 for full scale.
    // Session peaks already include their faders. The optional Windows scale is
    // applied once, using the pre-volume peak for a dedicated master channel.
    internal static byte Encode(MeterSource source, Snapshot? snapshot, int[] peaks, int fullScale = 0,
        int volume = 0, int outputPeak = 0)
    {
        if (source == MeterSource.Device || !Enum.IsDefined(source)) return 0;
        int bars = 0;
        for (int i = 0; i < 4; ++i)
        {
            if (source != MeterSource.Highest && i != source - MeterSource.Channel1) continue;
            int value = fullScale > 0 && snapshot?.Strips[i].OutputName != null
                ? Math.Clamp(outputPeak, 0, 11) : Channel(snapshot, peaks, i);
            bars = Math.Max(bars, value);
        }
        return (byte)(1 + Segments(bars, fullScale, volume));
    }

    internal static int Segments(int bars, int fullScale, int volume)
    {
        // Zero opts out for existing profiles. Cap the scale factor, so peaks above
        // the reference volume keep their dynamics. Round only once, on output.
        int range = fullScale == 0 ? 1 : Math.Clamp(fullScale, 1, 100);
        int factor = fullScale == 0 ? 1 : Math.Clamp(volume, 0, range);
        int divisor = 11 * range;
        return (bars * 9 * factor + divisor / 2) / divisor;
    }
}
