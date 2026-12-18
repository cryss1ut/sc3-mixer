using System.Diagnostics;
using System.Windows;

namespace Sc3Mixer;

internal sealed class StagedUpdate(FileStream installer) : IDisposable
{
    internal static string Root => UserFiles.PathFor("Updates");
    private bool launched;

    internal ProcessStartInfo Command(string language) => new(installer.Name)
    {
        WorkingDirectory = Path.GetDirectoryName(installer.Name)!,
        UseShellExecute = true,
        Arguments = "/SP- /SILENT /NORESTART /SC3UPDATE=1 /LANG=" +
            (language switch { "ru" or "uk" or "es" or "ja" => language, "zh-Hans" => "zh", _ => "en" })
    };

    // Called after the UI and the app mutex have been released.
    internal void Launch()
    {
        try
        {
            using var process = Process.Start(Command(CurrentCode)) ?? throw new InvalidOperationException();
            launched = true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            MessageBox.Show(Tr("UpdateStartError"), "SC3 Mixer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal static void Clean(string file)
    {
        try
        {
            File.Delete(file);
            Directory.Delete(Path.GetDirectoryName(file)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void CleanOld(string root)
    {
        try
        {
            if (!Directory.Exists(root) || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var dir in new DirectoryInfo(root).EnumerateDirectories())
                if (Guid.TryParseExact(dir.Name, "N", out _) && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    dir.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                    Clean(Path.Combine(dir.FullName, ReleaseInfo.Installer));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        installer.Dispose();
        if (!launched) Clean(installer.Name);
    }
}
