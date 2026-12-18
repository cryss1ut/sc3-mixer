using Microsoft.Win32;

namespace Sc3Mixer;

// These are per Windows user. Audio profiles never carry login instructions.
internal readonly record struct LaunchOptions(bool? AutoStart, bool CloseToTray)
{
    internal const string TrayArgument = "--tray";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SC3 Mixer";
    private static string TrayFile => UserFiles.PathFor("tray.txt");

    internal static string? Command(string? exe)
    {
        if (exe == null || !Path.IsPathFullyQualified(exe) ||
            !Path.GetFileName(exe).Equals("Sc3Mixer.exe", StringComparison.OrdinalIgnoreCase)) return null;
        return $"\"{exe}\" {TrayArgument}";
    }

    internal static bool LoadCloseToTray(string file)
    {
        try { return File.Exists(file) && File.ReadAllText(file).Trim() == "1"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static void SaveCloseToTray(string file, bool value)
    {
        UserFiles.Write(file, value ? "1" : "0");
    }

    // Only replace an existing entry when it belongs to a previous location of this app.
    internal static bool? Registered(string? command, object? entry, bool anyCopy = false)
    {
        if (command == null) return null;
        if (entry == null) return false;
        if (entry is not string text) return null;
        if (text.Equals(command, StringComparison.OrdinalIgnoreCase)) return true;
        if (text.StartsWith('"') && text.EndsWith($"\\Sc3Mixer.exe\" {TrayArgument}", StringComparison.OrdinalIgnoreCase)
            && text.Count(c => c == '"') == 2) return anyCopy;
        return null;
    }

    private static object? Read(RegistryKey? key) =>
        key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

    internal static LaunchOptions Load(bool anyCopy = false)
    {
        bool close = LoadCloseToTray(TrayFile);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return new(Registered(Command(Environment.ProcessPath), Read(key), anyCopy), close);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(null, close);
        }
    }

    internal static void RestoreStartup(bool? expected, bool? enabled)
    {
        if (!expected.HasValue || !enabled.HasValue) return;
        string? command = Command(Environment.ProcessPath);
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        object? entry = Read(key);
        if (command == null || Registered(command, entry, anyCopy: true) != expected)
            throw new IOException(Tr("StartupChanged"));
        if (enabled.Value && Registered(command, entry) != true) key.SetValue(ValueName, command, RegistryValueKind.String);
        else if (!enabled.Value && expected.Value) key.DeleteValue(ValueName, false);
    }

    internal void SaveChanges(LaunchOptions before)
    {
        bool changeLogin = AutoStart != null && AutoStart != before.AutoStart;
        bool changeClose = CloseToTray != before.CloseToTray;
        if (!changeLogin)
        {
            if (changeClose) SaveCloseToTray(TrayFile, CloseToTray);
            return;
        }

        string? command = Command(Environment.ProcessPath);
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (command == null || before.AutoStart == null || Registered(command, Read(key)) != before.AutoStart)
            throw new IOException(Tr("StartupChanged"));

        if (changeClose) SaveCloseToTray(TrayFile, CloseToTray);
        try
        {
            if (AutoStart == true) key.SetValue(ValueName, command, RegistryValueKind.String);
            else key.DeleteValue(ValueName, false);
        }
        catch
        {
            if (changeClose) SaveCloseToTray(TrayFile, before.CloseToTray);
            throw;
        }
    }
}
