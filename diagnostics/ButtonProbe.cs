using System.Diagnostics;

namespace Sc3Mixer;

internal static class ButtonProbe
{
    internal static void Run(bool scan)
    {
        if (Process.GetProcesses().Any(p => p.ProcessName.StartsWith("MV_AP82xx", StringComparison.OrdinalIgnoreCase)
            || p.ProcessName == "upgrade_flash"
            || (scan && p.ProcessName == "Sc3Mixer"))) throw new IOException("Close the mixer and updater.");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(scan ? 130 : 4));
        var clock = Stopwatch.StartNew();
        void Log(string s) => Console.WriteLine($"{clock.ElapsedMilliseconds,6}  {s}");
        var watch = Task.Run(() => Sc3Device.ListenAsync(Log, b => Log($"MI_03 {b:X2}"), cancel.Token));
        try
        {
            if (!scan) { watch.GetAwaiter().GetResult(); return; }
            using var dev = Sc3Device.Open();
            var last = new Dictionary<byte, string>();
            int seq = 0;
            while (!cancel.IsCancellationRequested)
            {
                foreach (byte ctrl in new byte[]{ Sc3Device.Four,0x07,0x04,0x01,0x09,0x0A,
                    0xA7,0xA8,0xA9,0xAA,0xAB,0xAC,0xAD,0xAE,0xAF,0xB0,0xB1,0xB2,0xB3,0xB4,0xB5,0xB6 })
                {
                    var data = ctrl == Sc3Device.Four ? dev.Query(ctrl) : dev.StatusOnly(ctrl);
                    if (data == null) continue;
                    var value = Convert.ToHexString(data);
                    if (last.GetValueOrDefault(ctrl) != value) Log($"{ctrl:X2} {value}");
                    last[ctrl] = value;
                }
                if (++seq % 50 == 0) Log($"cycles {seq}");
                Thread.Sleep(20);
            }
        }
        finally
        {
            cancel.Cancel();
            watch.GetAwaiter().GetResult();
        }
    }
}

internal sealed partial class Sc3Device
{
    internal byte[]? StatusOnly(byte ctrl)
    {
        if (ctrl is not (0x01 or 0x04 or 0x07 or 0x09 or 0x0A or >= 0xA7 and <= 0xB6))
            throw new ArgumentOutOfRangeException();
        output[4] = 0; output[5] = 0x16; output[6] = 0;
        return Exchange(ctrl);
    }
}
