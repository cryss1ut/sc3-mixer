using Microsoft.Win32;

namespace Sc3Mixer;

// Only explicitly registered program locations are suggested. No disk scan or shell commands.
internal static class InstalledPrograms
{
    internal static string[] Paths()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var apps = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
                    if (apps == null) continue;
                    foreach (string exe in apps.GetSubKeyNames())
                    {
                        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || found.ContainsKey(exe)) continue;
                        using var entry = apps.OpenSubKey(exe);
                        if (entry?.GetValue(null) is not string value) continue;
                        string path = value.Trim().Trim('"');
                        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
                            !exe.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) continue;
                        found.TryAdd(exe, path);
                    }
                }
                catch (Exception ex) when (ex is IOException or System.Security.SecurityException or UnauthorizedAccessException) { }
            }
        return found.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase).Select(p => p.Value).ToArray();
    }
}
