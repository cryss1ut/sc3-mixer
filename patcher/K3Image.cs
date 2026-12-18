using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Sc3FirmwarePatcher;

// Only a validated, complete result can reach Save. No device I/O, updater or external patch files.
internal sealed class K3Image
{
    internal const string OutputName = "SC3_V22_DECK_K3.MVA";
    internal const string OutputHash = "fe64f5da0176c5c73f45e8e7a13ae59b52111492423df9189b1013593d30b74d";
    internal const int ImageLength = 1_726_821;
    private const int PackageLength = 27_818_595;
    private const string PackageHash = "48d5e2f9427f48e6489d219ed7942a49eb5590bffbe0b19f739e700e6868fb4f";
    private const string StockHash = "01a282431c3d82ffd64aa7095f8e151893f459094e2c5ee08010dba430cffcdd";
    private const string EntryName = "updatepackage/HJ_SK_E08_20230421_V22_0x0209_189.MVA";
    private readonly byte[] result;

    private K3Image(byte[] result) => this.result = result;

    internal static K3Image Load(string path)
    {
        using var source = File.OpenRead(path);
        string extension = Path.GetExtension(path);
        byte[] image;
        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            // Match the exact package before parsing, and never extract the EXE or video.
            if (source.Length != PackageLength || Digest(source) != PackageHash)
                throw new PatchException(Notice.BadPackage);
            source.Position = 0;
            using var zip = new ZipArchive(source, ZipArchiveMode.Read);
            var entry = zip.GetEntry(EntryName);
            if (entry?.Length != ImageLength) throw new PatchException(Notice.BadPackage);
            using var data = entry.Open();
            image = ReadStock(data);
        }
        else if (extension.Equals(".mva", StringComparison.OrdinalIgnoreCase))
        {
            if (source.Length != ImageLength) throw new PatchException(Notice.BadImage);
            image = ReadStock(source);
        }
        else throw new PatchException(Notice.WrongType);

        ApplyDelta(image);
        if (Convert.ToHexStringLower(SHA256.HashData(image)) != OutputHash)
            throw new PatchException(Notice.Integrity);
        return new K3Image(image);
    }

    private static byte[] ReadStock(Stream stream)
    {
        byte[] image = new byte[ImageLength];
        stream.ReadExactly(image);
        if (stream.ReadByte() != -1) throw new PatchException(Notice.BadImage);
        string hash = Convert.ToHexStringLower(SHA256.HashData(image));
        if (hash == OutputHash) throw new PatchException(Notice.AlreadyK3);
        if (hash != StockHash) throw new PatchException(Notice.BadImage);
        return image;
    }

    // One decimal offset and a hex XOR mask per line. Gaps retain the user's original bytes.
    internal static void ApplyDelta(Span<byte> image)
    {
        using var data = typeof(K3Image).Assembly.GetManifestResourceStream("K3.delta")
            ?? throw new PatchException(Notice.Integrity);
        using var lines = new StreamReader(data);
        int end = 0;
        while (lines.ReadLine() is { } line)
        {
            var fields = line.Split(' ');
            if (fields.Length != 2 || !int.TryParse(fields[0], out int offset) || offset < end)
                throw new PatchException(Notice.Integrity);
            byte[] mask = Convert.FromHexString(fields[1]);
            if (mask.Length == 0 || offset > image.Length - mask.Length)
                throw new PatchException(Notice.Integrity);
            end = offset + mask.Length;
            for (int i = 0; i < mask.Length; i++) image[offset + i] ^= mask[i];
        }
    }

    internal string Save(string directory)
    {
        string output = Path.Combine(directory, OutputName);
        if (File.Exists(output) || Directory.Exists(output)) throw new PatchException(Notice.Conflict);
        string temp = Path.Combine(directory, $".sc3-{Guid.NewGuid():N}.tmp");
        bool owned = false;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                owned = true;
                file.Write(result);
                file.Flush(flushToDisk: true);
                file.Position = 0;
                if (Digest(file) != OutputHash) throw new PatchException(Notice.Integrity);
            }
            File.Move(temp, output, overwrite: false);
            owned = false;
            return output;
        }
        finally
        {
            if (owned) File.Delete(temp);
        }
    }

    private static string Digest(Stream source) => Convert.ToHexStringLower(SHA256.HashData(source));
}

internal sealed class PatchException(Notice reason) : Exception(reason.ToString())
{
    internal Notice Reason { get; } = reason;
}
