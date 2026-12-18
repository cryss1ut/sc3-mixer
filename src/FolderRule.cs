namespace Sc3Mixer;

// Only compare paths of audio sessions. Never walk a library or require a removable drive at load time.
internal static class FolderRule
{
    internal static string Normalize(string path)
    {
        if (TryPath(path) is not string full)
            throw new InvalidDataException(Tr("FullFolderPath"));
        return Path.TrimEndingDirectorySeparator(full);
    }

    internal static string? TryPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (!Path.IsPathFullyQualified(path)) return null;
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    internal static bool Contains(string folder, string file) =>
        file.Length > folder.Length && file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
        (Path.EndsInDirectorySeparator(folder) || file[folder.Length] == Path.DirectorySeparatorChar);

    internal static string Name(string folder) =>
        Path.GetFileName(folder) is { Length: > 0 } name ? name : folder;

    internal static int Owner(Channel[] channels, string path)
    {
        int owner = -1, longest = 0;
        string? file = null;
        for (int i = 0; i < channels.Length; i++)
        {
            if (channels[i].Master || channels[i].Folders is not { Length: > 0 } folders) continue;
            file ??= TryPath(path);
            if (file == null) return -1;
            foreach (string value in folders)
            {
                string folder = Normalize(value);
                if (folder.Length <= longest || !Contains(folder, file)) continue;
                longest = folder.Length;
                owner = i;
            }
        }
        return owner;
    }
}

internal sealed record SessionPath(string Exe, string Path);
