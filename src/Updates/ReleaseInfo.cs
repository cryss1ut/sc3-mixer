using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sc3Mixer;

// Supported channel tags are vX.Y.Z and vX.Y.Z-beta.N. No arbitrary tag becomes a URL.
internal readonly record struct MixerVersion(int Major, int Minor, int Patch, int? Beta = null)
    : IComparable<MixerVersion>
{
    public override string ToString() => FormattableString.Invariant($"{Major}.{Minor}.{Patch}") +
        (Beta == null ? "" : "-beta." + Beta.Value.ToString(CultureInfo.InvariantCulture));

    public int CompareTo(MixerVersion other) =>
        (Major, Minor, Patch, Beta == null, Beta).CompareTo((other.Major, other.Minor, other.Patch, other.Beta == null, other.Beta));

    internal static bool TryParse(string? value, out MixerVersion result)
    {
        result = default;
        if (value is not { Length: > 0 and <= 48 }) return false;
        var match = Regex.Match(value, @"\A([0-9]{1,9})\.([0-9]{1,9})\.([0-9]{1,9})(?:-beta\.([0-9]{1,9}))?\z");
        if (!match.Success) return false;
        int Read(int n) => int.Parse(match.Groups[n].Value, CultureInfo.InvariantCulture);
        result = new(Read(1), Read(2), Read(3), match.Groups[4].Success ? Read(4) : null);
        return result.ToString() == value;
    }
}

internal sealed record ReleaseInfo(string Product, string Version, long Size, string Sha256, string English, string Russian)
{
    internal const string Repository = "cryss1ut/sc3-mixer";
    internal const string ProductId = Repository + "/win-x64/setup/1";
    internal const string Installer = "SC3Mixer-Setup.exe";
    internal const string Manifest = "SC3Mixer-Update.json";
    internal const int MaxManifest = 65536;
    private sealed record Envelope(byte[] Payload, byte[] Signature);

    internal static byte[] Sign(ReleaseInfo data, ECDsa key)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        return JsonSerializer.SerializeToUtf8Bytes(new Envelope(bytes, key.SignData(bytes, HashAlgorithmName.SHA256)));
    }

    internal static ReleaseInfo Verify(byte[] manifest, string publicKey, MixerVersion expected)
    {
        if (manifest.Length > MaxManifest) throw new InvalidDataException();
        var envelope = JsonSerializer.Deserialize<Envelope>(manifest);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        if (envelope is not { Payload: not null, Signature.Length: 64 } ||
            !key.VerifyData(envelope.Payload, envelope.Signature, HashAlgorithmName.SHA256))
            throw new InvalidDataException();
        var data = JsonSerializer.Deserialize<ReleaseInfo>(envelope.Payload);
        if (data == null || data.Product != ProductId || data.Version != expected.ToString() ||
            data.Size is <= 0 or > 268435456 || data.Sha256 is not { Length: 64 } || !data.Sha256.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(data.English) || string.IsNullOrWhiteSpace(data.Russian) ||
            data.English.Length > 3500 || data.Russian.Length > 3500)
            throw new InvalidDataException();
        return data;
    }
}
