using System.Diagnostics;
using System.Security.Cryptography;
using Sc3Mixer;

// Standalone, local publishing tool. Never link the private key or this program into the mixer.
const string pin = "src/Updates/publisher.txt";
string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sc3MixerPublisher");
string secret = Path.Combine(home, "release.dpapi");
try
{
    if (!File.Exists("Sc3Mixer.slnx")) throw new IOException("Run from the root of SC3 Mixer.");
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    string PublicKey() => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    void Match()
    {
        if (PublicKey() != File.ReadAllText(pin).Trim()) throw new CryptographicException("Wrong publishing key.");
    }
    void Save()
    {
        Directory.CreateDirectory(home);
        byte[] raw = key.ExportPkcs8PrivateKey();
        try
        {
            var protectedKey = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
            using var file = new FileStream(secret, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(protectedKey);
            file.Flush(true);
        }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    if (args is ["init"])
    {
        if (File.Exists(pin) || File.Exists(secret)) throw new IOException("Key or pin already exists. Refusing to replace it.");
        Save();
        using var stream = new StreamWriter(new FileStream(pin, FileMode.CreateNew));
        stream.WriteLine(PublicKey());
        Console.WriteLine("Created the public pin and the current-user protected publishing key.");
        return 0;
    }
    if (args is ["restore", var source])
    {
        key.ImportFromEncryptedPem(File.ReadAllText(source), Password());
        Match();
        Save();
        Console.WriteLine("Restored and checked the publishing key.");
        return 0;
    }
    if (args is ["verify", var folder])
    {
        var info = Inspect(folder);
        var release = ReleaseInfo.Verify(File.ReadAllBytes(Path.Combine(folder, ReleaseInfo.Manifest)), File.ReadAllText(pin).Trim(), info.Version);
        if (release.Sha256 != info.Hash || release.Size != info.Size) throw new InvalidDataException("Installer mismatch.");
        Console.WriteLine($"Verified v{release.Version}, {release.Size} bytes.");
        return 0;
    }

    byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(secret), null, DataProtectionScope.CurrentUser);
    try { key.ImportPkcs8PrivateKey(bytes, out _); }
    finally { CryptographicOperations.ZeroMemory(bytes); }
    Match();
    if (args is ["backup", var destination])
    {
        var password = Password();
        if (password.Length < 14 || password != Password()) throw new ArgumentException("Use the same passphrase twice, at least 14 characters.");
        var pem = key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600000));
        using var file = new StreamWriter(new FileStream(destination, FileMode.CreateNew));
        file.Write(pem);
        Console.WriteLine("Encrypted backup written. Keep it offline.");
        return 0;
    }
    if (args is ["sign", var releaseDir])
    {
        var (version, hash, size) = Inspect(releaseDir);
        string Notes(string language) => File.ReadAllText($"releases/{version}.{language}.txt").Trim();
        var info = new ReleaseInfo(ReleaseInfo.ProductId, version.ToString(), size, hash, Notes("en"), Notes("ru"));
        var signed = ReleaseInfo.Sign(info, key);
        if (ReleaseInfo.Verify(signed, File.ReadAllText(pin).Trim(), version) != info) throw new CryptographicException();
        File.WriteAllBytes(Path.Combine(releaseDir, ReleaseInfo.Manifest), signed);
        Console.WriteLine($"Signed update for v{version}. SHA256 {hash}");
        return 0;
    }
    throw new ArgumentException("Expected init, sign <dir>, verify <dir>, backup <file> or restore <file>.");
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static (MixerVersion Version, string Hash, long Size) Inspect(string folder)
{
    string file = Path.Combine(folder, ReleaseInfo.Installer);
    using var input = File.OpenRead(file);
    var meta = FileVersionInfo.GetVersionInfo(file);
    if (meta.ProductName?.TrimEnd() != "SC3 Mixer" || !MixerVersion.TryParse(meta.ProductVersion?.TrimEnd(), out var version))
        throw new InvalidDataException("Unexpected installer identity or version.");
    return (version, Convert.ToHexString(SHA256.HashData(input)), input.Length);
}

static string Password()
{
    if (Console.IsInputRedirected) throw new InvalidOperationException("Use an interactive console.");
    Console.Write("Backup passphrase: ");
    var value = new System.Text.StringBuilder();
    while (true)
    {
        var input = Console.ReadKey(true);
        if (input.Key == ConsoleKey.Enter) break;
        if (input.Key == ConsoleKey.Backspace && value.Length > 0) value.Length--;
        else if (!char.IsControl(input.KeyChar)) value.Append(input.KeyChar);
    }
    Console.WriteLine();
    return value.ToString();
}
