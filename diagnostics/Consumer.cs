using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Sc3Mixer;

internal sealed partial class Sc3Device
{
    // Test only the consumer collection on this mixer. No system-wide keyboard listener.
    internal static async Task ListenAsync(Action<string> state, Action<byte> report, CancellationToken stop)
    {
        const string prefix = @"\\?\hid#vid_3142&pid_0c33&mi_03#";
        while (!stop.IsCancellationRequested)
        {
            try
            {
                string path = Paths().FirstOrDefault(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    ?? throw new IOException("SC3 MI_03 не найден");
                using var file = CreateFileW(path, 0x80000000, 3, 0, 3, 0x40000000, 0);
                if (file.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!HidD_GetPreparsedData(file, out var data)) throw new IOException("Нет описания MI_03");
                Caps caps;
                try
                {
                    if (HidP_GetCaps(data, out caps) != 0x110000 || caps.Page != 0x0C || caps.Usage != 1
                        || caps.Input != 2)
                        throw new IOException($"MI_03 {caps.Page:X}/{caps.Usage:X} · {caps.Input} Б");
                }
                finally { HidD_FreePreparsedData(data); }
                using var stream = new FileStream(file, FileAccess.Read, 2, true);
                var bytes = new byte[2];
                state("MI_03 · подключён");
                while (!stop.IsCancellationRequested)
                {
                    int n = await stream.ReadAsync(bytes.AsMemory(), stop).ConfigureAwait(false);
                    if (n != 2) throw new IOException("MI_03 недоступен");
                    report(bytes[1]);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
            {
                state(ex.Message);
                if (stop.WaitHandle.WaitOne(2300)) break;
            }
        }
    }
}
