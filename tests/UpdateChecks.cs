using Sc3Mixer;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Window = System.Windows.Window;
using static Logic;

internal static class UpdateChecks
{
    private static MixerVersion Parse(string version) => MixerVersion.TryParse(version, out var result)
        ? result : throw new InvalidDataException();

    private static object Release(string tag, bool beta = false, bool draft = false, bool signed = true) => new
    {
        tag_name = "v" + tag,
        prerelease = beta,
        draft,
        assets = new[]
        {
            new { name = ReleaseInfo.Installer, state = "uploaded", browser_download_url = "https://example.invalid/ignore" },
            new { name = signed ? ReleaseInfo.Manifest : "SHA256SUMS.txt", state = "uploaded", browser_download_url = "" }
        }
    };

    private sealed class Stub(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request.RequestUri!));
        }
    }
    private sealed class Progress : IProgress<int>
    {
        public int Value { get; private set; }
        public void Report(int value) => Value = value;
    }

    private static async Task Reject(Func<Task> action, string reason)
    {
        try { await action(); throw new Exception("Accepted " + reason); }
        catch (Exception ex) when (GitHubUpdates.ExpectedError(ex)) { Verify(true, "update rejects " + reason); }
    }

    internal static async Task Run()
    {
        var current = Parse("1.0.0");
        var bad = """[{"draft":false,"tag_name":"v3.0.0","prerelease":false,"assets":[{"name":null},{"name":"SC3Mixer-Setup.exe","state":1}]}]""";
        Verify(GitHubUpdates.Select(Encoding.UTF8.GetBytes(bad), current, false) == null, "ignore malformed release asset metadata");
        var list = JsonSerializer.SerializeToUtf8Bytes(new[] {
            Release("9.0.0", draft: true), Release("3.0.0", signed: false), Release("2.0.0-beta.3", true),
            Release("2.0.0-beta.12", true), Release("2.0.0", true), Release("3.0.0-beta.1"),
            Release("1.10.0"), Release("1.9.9"), Release("0.1.0-beta.1", true)
        });
        Verify(GitHubUpdates.Select(list, current, false) == Parse("1.10.0") &&
            GitHubUpdates.Select(list, current, true) == Parse("2.0.0-beta.12"), "updates sort by numbers and skip drafts, wrong channels and missing assets");
        Verify(GitHubUpdates.Select(list, Parse("2.0.0"), true) == null &&
            Parse("1.1.0").CompareTo(Parse("1.1.0-beta.9")) > 0, "updates never downgrade a stable release");
        Verify(new[] { "1.02.3", "1.2", "../evil", "v4.0.0", "1.0.0-beta.1.exe", "1.0.0..", "1.0.0\n", "1.0.0-alpha" }
            .All(s => !MixerVersion.TryParse(s, out _)), "only canonical release tags form download paths");
        var now = DateTimeOffset.UtcNow;
        var skip = new UpdateReminder("1.1.0", null);
        var later = new UpdateReminder("1.1.0", now.AddDays(1));
        Verify(!skip.Show("1.1.0", now.AddYears(2)) && skip.Show("1.2.0", now) && !later.Show("1.1.0", now) &&
            later.Show("1.1.0", now.AddDays(1)), "skip and remind apply only to the selected version");
        string root = Path.Combine(Path.GetFullPath(".build"), "update-tests", Guid.NewGuid().ToString("N"));
        Verify(UpdatePreferences.Load(root) == new UpdatePreferences(true, false), "stable automatic updates by default");
        UpdatePreferences.Save(Path.Combine(root, UpdatePreferences.Name), new(false, true));
        Verify(UpdatePreferences.Load(root) == new UpdatePreferences(false, true), "manual beta channel preference persists");

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pin = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        byte[] binary = RandomNumberGenerator.GetBytes(98000);
        var target = new MixerVersion(GitHubUpdates.Installed.Major + 1, 0, 0);
        string version = target.ToString();
        var info = new ReleaseInfo(ReleaseInfo.ProductId, version, binary.Length, Convert.ToHexString(SHA256.HashData(binary)),
            "A release", "Обновление");
        byte[] manifest = ReleaseInfo.Sign(info, key);
        byte[] body = binary;
        string host = "release-assets.githubusercontent.com";
        int requests = 0;
        using var client = new HttpClient(new Stub(uri =>
        {
            requests++;
            HttpResponseMessage Reply(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
            if (uri.Host == "api.github.com" && uri.AbsolutePath == "/repos/cryss1ut/sc3-mixer/releases")
                return Reply(JsonSerializer.SerializeToUtf8Bytes(new[] { Release(version) }));
            if (uri.Host == "github.com" && uri.AbsolutePath == $"/{ReleaseInfo.Repository}/releases/download/v{version}/{ReleaseInfo.Manifest}")
                return Reply(manifest);
            if (uri.Host == "github.com" && uri.AbsolutePath == $"/{ReleaseInfo.Repository}/releases/download/v{version}/{ReleaseInfo.Installer}")
                return new(HttpStatusCode.Redirect) { Headers = { Location = new Uri($"https://{host}/setup") } };
            if (uri.Host == "release-assets.githubusercontent.com" && uri.AbsolutePath == "/setup") return Reply(body);
            throw new Exception("Unexpected network path");
        }));
        var service = new GitHubUpdates(client, pin);
        var found = await service.CheckAsync(false, default);
        Verify(found == info && requests == 2, "checking verifies bilingual notes and never downloads setup before confirmation");
        var progress = new Progress();
        using (var staged = await service.DownloadAsync(found!, root, progress, default))
        {
            var cmd = staged.Command("zh-Hans");
            Verify(requests == 4 && progress.Value == 100 && File.ReadAllBytes(cmd.FileName).SequenceEqual(binary) &&
                cmd.Arguments == "/SP- /SILENT /NORESTART /SC3UPDATE=1 /LANG=zh" && staged.Command("attacker").Arguments.EndsWith("/LANG=en"),
                "verified bytes stage from a GitHub asset with fixed update switches");
            try { File.WriteAllBytes(cmd.FileName, []); throw new Exception("Installer was not locked"); }
            catch (IOException) { Verify(true, "verified setup cannot be replaced before handoff"); }
        }
        await Reject(() => service.DownloadAsync(info, root, progress, new CancellationToken(true)), "canceled download");
        body = binary[..100];
        await Reject(() => service.DownloadAsync(info, root, progress, default), "short installer");
        body = binary.ToArray();
        body[^1] ^= 1;
        await Reject(() => service.DownloadAsync(info, root, progress, default), "same-size tampered installer");
        host = "example.invalid";
        await Reject(() => service.DownloadAsync(info, root, progress, default), "external redirect");
        manifest = ReleaseInfo.Sign(info with { Version = "0.1.0" }, key);
        await Reject(() => service.CheckAsync(false, default), "signed version substitution");
        manifest = ReleaseInfo.Sign(info with { Product = "firmware" }, key);
        await Reject(() => service.CheckAsync(false, default), "another signed product");
        manifest = ReleaseInfo.Sign(info, other);
        await Reject(() => service.CheckAsync(false, default), "foreign signing key");
        manifest = Encoding.UTF8.GetBytes("{}");
        await Reject(() => service.CheckAsync(false, default), "unsigned metadata");
        Verify(!Directory.EnumerateDirectories(root).Any(), "update errors and cancel remove staged data");
    }

    internal static void Preview(Action<Window, string> render)
    {
        var settings = new MixerSettings(Library.Default, "graphite", "auto", true, true, UpdatePreferences.Defaults);
        var release = new ReleaseInfo(ReleaseInfo.ProductId, "1.1.0", 53700000, new string('A', 64),
            "• Updated profiles\n• Improved channel meters", "• Улучшен выбор профилей.\n• Индикаторы громкости точнее реагируют на движение фейдеров.");
        var main = new MainWindow(settings.Library);
        main.ShowUpdate(release);
        Verify(main.UpdateNotice.Visibility == System.Windows.Visibility.Visible &&
            main.UpdateNotice.Content.ToString()!.Contains(release.Version), "non-modal update notification");
        render(main, "update-banner");
        render(new UpdateWindow(settings, false, false, release), "update-review");
        render(new UpdateWindow(settings, true, true, release), "update-unsaved");
    }
}
