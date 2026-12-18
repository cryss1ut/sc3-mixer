using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Sc3Mixer;

internal sealed partial class Sc3Device
{
    // Read the configuration of the single connected SC3 via its parent hub.
    // No interface reset, driver change, endpoint selection or USB writes.
    public static bool CheckConfiguration()
    {
        var hubGuid = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        void Check(long rc)
        {
            if (rc != 0) throw new IOException($"Configuration Manager returned 0x{rc:X}.");
        }
        // https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_device_id_listw
        const uint presentUsb = 0x100 | 0x01; // PRESENT | ENUMERATOR
        Check(CM_Get_Device_ID_List_SizeW(out uint sizeChars, "USB", presentUsb));
        var devices = new char[sizeChars];
        Check(CM_Get_Device_ID_ListW("USB", devices, sizeChars, presentUsb));
        var matchesSc3 = new string(devices).Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s.StartsWith(@"USB\VID_3142&PID_0C33\", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matchesSc3.Length != 1)
            throw new IOException("Connect exactly one SC3 for the USB check.");
        Check(CM_Locate_DevNodeW(out uint node, matchesSc3[0], 0));
        Check(CM_Get_Parent(out uint parent, node, 0));
        var parentName = new StringBuilder(256);
        Check(CM_Get_Device_IDW(parent, parentName, 256, 0));
        uint len = 4;
        Check(CM_Get_DevNode_Registry_PropertyW(node, 0x1D, out var type, out uint port, ref len, 0));
        if (type != 4 || len != 4 || port is 0 or > 255) throw new IOException("Unknown USB port.");
        Check(CM_Get_Device_Interface_List_SizeW(out uint count, in hubGuid, parentName.ToString(), 0));
        var paths = new char[count];
        Check(CM_Get_Device_Interface_ListW(in hubGuid, parentName.ToString(), paths, count, 0));
        var entries = new string(paths).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length != 1) throw new IOException("USB hub not uniquely identified.");
        using var hub = CreateFileW(entries[0], 0, 3, 0, 3, 0, 0);
        if (hub.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());

        byte[] Config(ushort length)
        {
            // USB_DESCRIPTOR_REQUEST for GET_DESCRIPTOR(CONFIGURATION, 0).
            var request = new byte[12 + length];
            BinaryPrimitives.WriteUInt32LittleEndian(request, port);
            request[4] = 0x80;
            request[5] = 6;
            request[7] = 2;
            BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(10), length);
            var data = new byte[request.Length];
            if (!DeviceIoControl(hub, 0x220410, request, request.Length, data, data.Length, out int used, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (used != data.Length || data[12] != 9 || data[13] != 2) throw new IOException("Incomplete USB configuration.");
            return data[12..];
        }
        var header = Config(9);
        var size = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2));
        if (size is < 9 or > 4096) throw new IOException("Unexpected configuration size.");
        var bytes = Config(size);
        if (!bytes.AsSpan(0, 9).SequenceEqual(header)) throw new IOException("USB configuration changed.");
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        Console.WriteLine($"USB config = {size} bytes, {bytes[4]} interfaces, SHA256 = {digest}");
        // V22 contains two five-interface configurations. Match the entire
        // descriptor, including its length. See reference.py for both offsets.
        var matches = (size, digest) is
            (250, "23228C7402EB7964B0CADBFBCA0194E4C21AD4102482AF4163451F7E5C8C8C26") or
            (273, "4E87866D49394F6FFA09AB0E0724009BBE0DEE68C7F373E4812BE454239828F1");
        Console.WriteLine($"USB config V22 match = {matches}");
        return matches;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_IDW(uint node, StringBuilder id, uint size, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_DevNode_Registry_PropertyW(uint node, uint code, out uint type, out uint value, ref uint size, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inSize, [Out] byte[] output, int outSize, out int used, nint overlapped);
}
