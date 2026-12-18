namespace Sc3Mixer;

// Shared by the audio worker and the routing editor. Columns 0..3 are channels.
internal static class AppRouting
{
    internal const int Automatic = 4;
    internal const int Excluded = 5;

    internal static int Column(Profile profile, string exe)
    {
        int direct = Array.FindIndex(profile.Channels, c => !c.Master && c.Apps.Contains(exe, StringComparer.OrdinalIgnoreCase));
        if (direct >= 0) return direct;
        return profile.Excluded?.Contains(exe, StringComparer.OrdinalIgnoreCase) == true ? Excluded : Automatic;
    }

    internal static int Match(this Profile profile, string exe, string path) => profile.Match(exe, path, out _);

    internal static int Match(this Profile profile, string exe, string path, out bool autoGame)
    {
        autoGame = false;
        int column = Column(profile, exe);
        if (column != Automatic) return column == Excluded ? -1 : column;
        int folder = FolderRule.Owner(profile.Channels, path);
        if (folder >= 0) return folder;
        // Built-in game detection has the lowest priority.
        if (path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\XboxGames\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\GOG Games\", StringComparison.OrdinalIgnoreCase)
            || (path.Contains(@"\Epic Games\", StringComparison.OrdinalIgnoreCase)
                && !path.Contains(@"\Epic Games\Launcher\", StringComparison.OrdinalIgnoreCase)))
        {
            int channel = Array.FindIndex(profile.Channels, c => !c.Master && c.AutoGames);
            autoGame = channel >= 0;
            return channel;
        }
        return -1;
    }

    // A master channel keeps its application assignments parked until explicitly moved.
    internal static Profile Reassign(Profile source, Dictionary<string, int> assignments)
    {
        var byName = new Dictionary<string, int>(assignments, StringComparer.OrdinalIgnoreCase);
        string[] At(int column) => byName.Where(pair => pair.Value == column).Select(pair => pair.Key).ToArray();
        return (source with
        {
            Channels = source.Channels.Select((c, i) => c with
            {
                Apps = c.Master
                    ? c.Apps.Where(n => byName.GetValueOrDefault(n, Automatic) == Automatic).ToArray()
                    : At(i)
            }).ToArray(),
            Excluded = At(Excluded)
        }).Validate();
    }
}
