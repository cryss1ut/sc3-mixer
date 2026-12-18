using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using Sc3FirmwarePatcher;

internal static class PatcherChecks
{
    internal static void Run()
    {
        Logic.Verify(K7Image.OutputName == "SC3_V22_DECK_K7.MVA" &&
            K7Image.OutputHash == "0647745750ba4eff496cee3cf8c2b4a35af5bdf2240e5790d2d613e68338842f",
            "patcher targets the tested K7 image");
        byte[] mask = new byte[K7Image.ImageLength];
        K7Image.ApplyDelta(mask);
        Logic.Verify(mask.Count(b => b != 0) == 976, "K7 delta contains only the expected number of changed bytes");
        Logic.Verify(Convert.ToHexString(SHA256.HashData(mask)) ==
            "27B86EEAE40365F9DF2116ADF68C36435C559F71CD4AF86BE2399F40792EBF32",
            "K7 byte positions and masks match the verified pair");
        K7Image.ApplyDelta(mask);
        Logic.Verify(mask.All(b => b == 0), "K7 delta round-trip on synthetic data");

        var folder = Directory.CreateDirectory(Path.Combine(".build", "patch-test-" + Guid.NewGuid().ToString("N")));
        string archive = Path.Combine(folder.FullName, "updatepackage.zip");
        string stock = Path.Combine(folder.FullName, "test.mva");
        try
        {
            File.WriteAllBytes(archive, [0x50, 0x4b, 0x3, 0x4]);
            Reject(archive, Notice.BadPackage, "reject truncated ZIP");
            using (var stream = File.OpenWrite(archive)) stream.SetLength(27_818_595);
            Reject(archive, Notice.BadPackage, "reject wrong ZIP with expected length");
            File.WriteAllBytes(stock, [1]);
            Reject(stock, Notice.BadImage, "reject short MVA");
            File.WriteAllBytes(stock, mask);
            Reject(stock, Notice.BadImage, "reject wrong MVA with expected length");
            using var input = File.OpenRead(stock);
            Logic.Verify(SHA256.HashData(input).SequenceEqual(SHA256.HashData(mask))
                && folder.GetFiles().Length == 2, "rejected inputs unchanged, no output created");
        }
        finally
        {
            File.Delete(archive);
            File.Delete(stock);
            folder.Delete();
        }
    }

    // Explicit, local-only check. Never require vendor files in CI.
    internal static void TestInput(string path)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var window = new PatcherWindow("en");
                    await window.SelectFile(path);
                    Logic.Verify(window.Primary.IsEnabled && window.Detail.Text.Contains("SHA-256"),
                        "K7 file picker enables creation only after verification");
                    await window.SelectFile(null);
                    Logic.Verify(!window.Primary.IsEnabled, "bad selection discards previous valid image");
                    await window.SelectFile(path);
                    var folder = Directory.CreateDirectory(Path.Combine(".build", "k7-test-" + Guid.NewGuid().ToString("N")));
                    string output = Path.Combine(folder.FullName, K7Image.OutputName);
                    try
                    {
                        window.SaveTo(folder.FullName);
                        Logic.Verify(window.Headline.Text == K7Image.OutputName && window.ActionText.Text == "Copy file path"
                            && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(output))) == K7Image.OutputHash,
                            "K7 UI saves exact reference output and offers its path");
                        Reject(output, Notice.AlreadyK7, "reject a second patch on K7");
                        await window.SelectFile(path);
                        window.SaveTo(folder.FullName);
                        Logic.Verify(window.Note.Text.Contains("already exists") && folder.GetFiles().Length == 1,
                            "K7 UI refuses to overwrite an existing image");
                    }
                    finally
                    {
                        File.Delete(output);
                        folder.Delete();
                        window.Close();
                    }
                }
                catch (Exception error) { failure = error; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }

    private static void Reject(string path, Notice expected, string scenario)
    {
        try { K7Image.Load(path); }
        catch (PatchException error) when (error.Reason == expected)
        {
            Logic.Verify(true, "patcher " + scenario);
            return;
        }
        throw new InvalidOperationException(scenario);
    }

    internal static void Preview(Action<Window, string> render)
    {
        foreach (var language in new[] { "en", "ru", "uk", "es", "ja", "zh" })
        {
            var window = new PatcherWindow(language);
            render(window, "patcher-" + language);
            Logic.Verify(!window.Primary.IsEnabled && window.ActionText.ActualWidth > 0 &&
                window.Headline.ActualWidth >= window.Headline.DesiredSize.Width &&
                window.Primary.TranslatePoint(new Point(0, window.Primary.ActualHeight), window.Primary.Parent as UIElement).Y
                <= window.Height - 50 - 22,
                "patcher fits, creation disabled on startup " + language);
            window.SelectFile(null).GetAwaiter().GetResult();
            Logic.Verify(!window.Primary.IsEnabled && window.Detail.Text.Contains(".MVA"),
                "patcher rejects multi-file selection " + language);
            window.Close();
        }
    }
}
