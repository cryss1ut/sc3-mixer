using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Sc3Mixer;

// V22 HJ_SK_E08_20230421. Hash of 54 trimmed ASCII labels in index order,
// joined with LF, no final LF. See reference.py. No stored vendor labels.
const string v22Names = "0BE2B797ADF17824EE7A74CFCB44542919676CDC551029623905CE0F1C2D46BF";
try
{
    if (args is ["--consumer"] or ["--buttons"])
    {
        ButtonProbe.Run(args[0] == "--buttons");
        return 0;
    }
    if (args.Length != 0 && args is not ["--usb-only"])
        throw new ArgumentException("Usage: Sc3Identity [--usb-only | --buttons | --consumer]");
    if (Process.GetProcesses().Any(p => p.ProcessName.StartsWith("MV_AP82xx", StringComparison.OrdinalIgnoreCase)
        || p.ProcessName is "upgrade_flash" or "Sc3Mixer"))
        throw new InvalidOperationException("Close the updater and SC3 Mixer before running the standalone check.");
    if (!Sc3Device.CheckConfiguration()) throw new InvalidDataException("USB configuration differs. Stopped before HID queries.");
    if (args is ["--usb-only"]) return 0;
    using var device = Sc3Device.Open();
    var version = Convert.ToHexString(device.ReadVersion());
    Console.WriteLine($"ACP version response = {version}");
    if (version != "31000101012105") throw new InvalidDataException("Unexpected version response. Stopped.");
    var system = Convert.ToHexString(device.ReadSystem());
    Console.WriteLine($"System response = {system} (author sample match = {system == "FF0000000001000700010000000100"})");
    var types = device.ReadEffects(0);
    if (types is not [0, 54, ..] || types.Length != 110)
        throw new InvalidDataException("Unexpected effect count or size. Stopped before reading labels.");
    var nodes = Enumerable.Range(0, 54).Select(i =>
        BinaryPrimitives.ReadUInt16LittleEndian(types.AsSpan(2 + 2 * i))).ToArray();
    Console.WriteLine($"Effect types = {string.Join(',', nodes)}");
    if (!nodes.Skip(38).All(t => t == 15)) throw new InvalidDataException("Unexpected gain layout. Stopped.");
    string[] names = new string[54];
    foreach (var reverse in new[] { false, true })
    {
        for (int j = 0; j < names.Length; j++)
        {
            int i = reverse ? 53 - j : j;
            var raw = device.ReadEffects(i + 1);
            var name = Encoding.ASCII.GetString(raw.Skip(1).Where(b => b is >= 32 and < 127).ToArray()).Trim();
            if (name.Length < 3 || name[0] is < '1' or > '4' || name[1] != ':')
                throw new InvalidDataException($"Missing or invalid name at index {i + 1}.");
            if (reverse && names[i] != name) throw new InvalidDataException($"Unstable label at index {i + 1}.");
            names[i] = name;
        }
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join("\n", names))));
        Console.WriteLine($"{(reverse ? "Reverse" : "Forward")}: {names.Length} labels, SHA256 = {digest}, V22 match = {digest == v22Names}");
        if (digest != v22Names) throw new InvalidDataException("Label mismatch. Stopped.");
        if (!device.ReadEffects(0).SequenceEqual(types)) throw new InvalidDataException("Effect types changed.");
    }
    var four = device.Query(Sc3Device.Four) ?? throw new IOException("Missing fader response.");
    var line = Sc3Device.Positions(Sc3Device.LineIn, device.Query(Sc3Device.LineIn)) ?? throw new IOException("Missing LINE IN response.");
    Console.WriteLine($"ACP 0xFC = {Convert.ToHexString(four)}");
    Console.WriteLine($"LINE IN = {line[0]}/31");
    if (Convert.ToHexString(device.ReadVersion()) != version) throw new InvalidDataException("Version response changed.");
    Console.WriteLine("Only the USB-visible effect layout was matched. Board, flash and installed binary remain unverified.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

namespace Sc3Mixer
{
    // Included only in the standalone checker. Control 0x80 queries the
    // effect directory (index 0 = type list, 1..54 = one-based label).
    internal sealed partial class Sc3Device
    {
        public byte[] ReadVersion() => ReadMetadata(0);
        public byte[] ReadSystem() => ReadMetadata(1);
        private byte[] ReadMetadata(byte source)
        {
            if (source > 1) throw new ArgumentOutOfRangeException(nameof(source));
            output[4] = 0;
            output[5] = 0x16;
            output[6] = 0;
            return Exchange(source) ?? throw new IOException("Missing response to metadata request.");
        }
        public byte[] ReadEffects(int index)
        {
            if (index is < 0 or > 54) throw new ArgumentOutOfRangeException(nameof(index));
            output[4] = 1;
            output[5] = (byte)index;
            output[6] = 0x16;
            for (int n = 0; n < 3; n++)
            {
                var response = Exchange(0x80);
                // A cached reply can have the right command but a stale index.
                if (response is { Length: >= 2 } && response[0] == index) return response;
            }
            throw new IOException($"No matching effect response at index {index}.");
        }
    }
}
