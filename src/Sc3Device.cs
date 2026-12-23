using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sc3Mixer;

// Protocol reference: https://github.com/dank0i/sc3/blob/master/docs/acp-protocol.md
// Stock and four-fader builds only receive read requests. Extended reports
// support indicator commands, optional panel controls and a volatile K3 jack mask.
internal sealed partial class Sc3Device : IDisposable
{
    internal const byte Four = 0xFC, LineIn = 0xB6, MicAdc = 0x07;
    private const int ReportSize = 257;
    private readonly SafeFileHandle handle;
    private readonly byte[] input = new byte[ReportSize], output = new byte[ReportSize];

    private Sc3Device(SafeFileHandle file) => handle = file;
    private TransferDeadline? deadline;
    internal void LimitTransfers() => deadline ??= new(() => CancelIoEx(handle, 0));
    public void Dispose()
    {
        deadline?.Dispose();
        handle.Dispose();
    }

    private static IEnumerable<string> Paths()
    {
        HidD_GetHidGuid(out var hid);
        const uint present = 0;
        if (CM_Get_Device_Interface_List_SizeW(out uint count, in hid, null, present) != 0)
            throw new IOException(Tr("HidListError"));
        var buffer = new char[count];
        if (CM_Get_Device_Interface_ListW(in hid, null, buffer, count, present) != 0)
            throw new IOException(Tr("UsbRetry"));
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public static Sc3Device Open()
    {
        foreach (var path in Paths())
        {
            if (!path.StartsWith(@"\\?\hid#vid_3142&pid_0c33&mi_04#", StringComparison.OrdinalIgnoreCase))
                continue;
            var file = CreateFileW(path, 0xC0000000, 3, 0, 3, 0, 0);
            if (file.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!HidD_GetPreparsedData(file, out var data)) throw new IOException(Tr("NoHidDescription"));
                try
                {
                    if (HidP_GetCaps(data, out var caps) != 0x110000 ||
                        caps.Page != 0xFF00 || caps.Usage != 0x55AA ||
                        caps.Input != ReportSize || caps.Output != ReportSize)
                        throw new IOException(Tr("UnknownHid", caps.Page, caps.Usage, caps.Input, caps.Output));
                    return new Sc3Device(file);
                }
                finally { HidD_FreePreparsedData(data); }
            }
            catch { file.Dispose(); throw; }
        }
        throw new IOException(Tr("ConnectUsb"));
    }

    public byte[]? Query(byte source)
    {
        if (source is not (Four or LineIn or MicAdc)) throw new ArgumentOutOfRangeException(nameof(source));
        Array.Clear(output, 4, output.Length - 4);
        output[5] = 0x16;
        return Exchange(source);
    }

    private byte[]? Exchange(byte source)
    {
        var guard = deadline;
        if (guard == null) return Transfer(source, 5);
        bool late;
        byte[]? body;
        guard.Begin();
        try { body = Transfer(source, 1); }
        finally { late = guard.End(); }
        if (late) throw new IOException(Tr("UsbRetry"));
        return body;
    }

    private byte[]? Transfer(byte source, int attempts)
    {
        output[1] = 0xA5;
        output[2] = 0x5A;
        output[3] = source;
        if (!HidD_SetOutputReport(handle, output, ReportSize))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        for (int i = 0; i < attempts; i++)
        {
            Thread.Sleep(10);
            if (deadline?.Expired == true) return null;
            Array.Clear(input);
            if (!HidD_GetInputReport(handle, input, ReportSize))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (Frame(input, source) is { } body) return body;
        }
        return null;
    }

    internal static byte[]? Frame(ReadOnlySpan<byte> report, byte source)
    {
        if (report.Length < 6 || report[0] != 0 || report[1] != 0xA5 || report[2] != 0x5A ||
            report[3] != source || report[4] + 6 > report.Length || report[5 + report[4]] != 0x16)
            return null;
        return report.Slice(5, report[4]).ToArray();
    }

    internal static int[]? Positions(byte source, byte[]? body)
    {
        if (source == Four && body is [255, <= 31, <= 31, <= 31, <= 31])
            return [body[1], body[2], body[3], body[4]];
        if (source == LineIn && body is [255, _, _, _, _, _, _])
        {
            int gain = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(5));
            if (gain <= 4092 && gain % 132 == 0) return [gain / 132];
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Caps { public ushort Usage, Page, Input, Output; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint size, in Guid guid, string? id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(in Guid guid, string? id, [Out] char[] buffer, uint size, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint data);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint data, out Caps caps);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetOutputReport(SafeFileHandle file, byte[] bytes, int length);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetInputReport(SafeFileHandle file, [Out] byte[] bytes, int length);
}

// Only the mixer polling thread owns this handle. Cancellation is best effort.
// The same thread waits for the actual return before reusing buffers or closing
// the handle. A delayed timer callback cannot cancel a later transaction.
internal sealed class TransferDeadline : IDisposable
{
    internal const int LimitMs = 125;
    private readonly object gate = new();
    private readonly Timer timer;
    private readonly Action cancel;
    private long due;
    private bool cancelled;

    internal TransferDeadline(Action cancel)
    {
        this.cancel = cancel;
        timer = new Timer(Check, null, Timeout.Infinite, Timeout.Infinite);
    }

    internal void Begin()
    {
        lock (gate)
        {
            if (due != 0) throw new InvalidOperationException("Overlapping SC3 transfer.");
            cancelled = false;
            due = Environment.TickCount64 + LimitMs;
            timer.Change(LimitMs, Timeout.Infinite);
        }
    }

    internal bool Expired => Environment.TickCount64 >= Volatile.Read(ref due);

    private void Check(object? unused)
    {
        lock (gate)
        {
            if (due == 0 || cancelled) return;
            long left = due - Environment.TickCount64;
            if (left > 0) timer.Change((int)left, Timeout.Infinite);
            else
            {
                cancelled = true;
                cancel();
            }
        }
    }

    internal bool End()
    {
        lock (gate)
        {
            bool late = cancelled || Expired;
            due = 0;
            timer.Change(Timeout.Infinite, Timeout.Infinite);
            return late;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            due = 0;
            timer.Dispose();
        }
    }
}
