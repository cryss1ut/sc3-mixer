using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sc3Mixer;

internal sealed class GitHubUpdates(HttpClient client, string publicKey)
{
    internal static readonly MixerVersion Installed = InstalledVersion();
    private const string Api = "https://api.github.com/repos/" + ReleaseInfo.Repository + "/releases?per_page=100";
    private const string Downloads = "https://github.com/" + ReleaseInfo.Repository + "/releases/download/v";
    internal static readonly GitHubUpdates Default = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan }, ReadPin());

    private static MixerVersion InstalledVersion()
    {
        var stamp = typeof(GitHubUpdates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!;
        if (!MixerVersion.TryParse(stamp.InformationalVersion.Split('+')[0], out var version))
            throw new InvalidDataException("Invalid build version");
        return version;
    }

    private static string ReadPin()
    {
        using var reader = new StreamReader(typeof(GitHubUpdates).Assembly.GetManifestResourceStream("Sc3Mixer.Publisher")!);
        return reader.ReadToEnd().Trim();
    }

    private static bool AssetHost(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com";

    private async Task<HttpResponseMessage> GetAsync(string url, bool asset, CancellationToken token)
    {
        // Never follow links from release text, signed payloads or browser_download_url.
        var uri = new Uri(url);
        for (int hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("SC3Mixer/" + Installed);
            if (!asset) request.Headers.Accept.ParseAdd("application/vnd.github+json");
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (asset && hop < 3 && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
                    response.Headers.Location is { } location && AssetHost(location))
                {
                    uri = location;
                    continue;
                }
                throw new HttpRequestException("GitHub request failed", null, response.StatusCode);
            }
        }
    }

    private async Task<byte[]> MetadataAsync(string url, bool asset, CancellationToken token)
    {
        using var response = await GetAsync(url, asset, token).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(asset ? ReleaseInfo.MaxManifest : 4 * 1024 * 1024, token).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    internal static MixerVersion? Select(byte[] list, MixerVersion current, bool includeBeta)
    {
        using var doc = JsonDocument.Parse(list);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        MixerVersion? best = null;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("draft", out var draft) ||
                draft.ValueKind != JsonValueKind.False || !item.TryGetProperty("tag_name", out var tag) ||
                tag.ValueKind != JsonValueKind.String || tag.GetString() is not { Length: > 1 } name || name[0] != 'v' ||
                !MixerVersion.TryParse(name[1..], out var version) || version.CompareTo(best ?? current) <= 0 ||
                !item.TryGetProperty("prerelease", out var beta) ||
                beta.ValueKind != (version.Beta.HasValue ? JsonValueKind.True : JsonValueKind.False) ||
                (!includeBeta && version.Beta.HasValue) ||
                !item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;

            bool Contains(string file) => assets.EnumerateArray().Any(a => a.ValueKind == JsonValueKind.Object &&
                a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.ValueEquals(file) &&
                a.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String && s.ValueEquals("uploaded"));
            if (Contains(ReleaseInfo.Manifest) && Contains(ReleaseInfo.Installer)) best = version;
        }
        return best;
    }

    internal async Task<ReleaseInfo?> CheckAsync(bool beta, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var list = await MetadataAsync(Api, false, timeout.Token).ConfigureAwait(false);
        if (Select(list, Installed, beta) is not { } version) return null;
        var bytes = await MetadataAsync($"{Downloads}{version}/{ReleaseInfo.Manifest}", true, timeout.Token).ConfigureAwait(false);
        return ReleaseInfo.Verify(bytes, publicKey, version);
    }

    internal async Task<StagedUpdate> DownloadAsync(ReleaseInfo info, string root, IProgress<int> progress, CancellationToken token)
    {
        // The only caller accepts the signed result of CheckAsync after confirmation.
        if (!MixerVersion.TryParse(info.Version, out var version) || version.CompareTo(Installed) <= 0)
            throw new InvalidDataException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await GetAsync($"{Downloads}{version}/{ReleaseInfo.Installer}", true, timeout.Token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != info.Size) throw new InvalidDataException();
        string dir = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
        string file = Path.Combine(dir, ReleaseInfo.Installer);
        FileStream? held = null;
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                int last = -1;
                while (true)
                {
                    int count = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    if (output.Position + count > info.Size) throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                    int percent = (int)(100L * output.Position / info.Size);
                    if (last != percent) progress.Report(last = percent);
                }
            }
            // Keep the verified bytes read-locked until Windows has opened the installer.
            held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            byte[] digest = await SHA256.HashDataAsync(held, timeout.Token).ConfigureAwait(false);
            if (held.Length != info.Size || !Convert.ToHexString(digest).Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            return new(held);
        }
        catch
        {
            held?.Dispose();
            StagedUpdate.Clean(file);
            throw;
        }
    }

    internal static bool ExpectedError(Exception ex) => ex is HttpRequestException or JsonException or IOException or
        InvalidDataException or UnauthorizedAccessException or OperationCanceledException or CryptographicException or FormatException;
}
