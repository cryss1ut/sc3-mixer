using Microsoft.Win32;
using System.Security;
using System.Text.Json;

namespace Sc3Mixer;

internal sealed record AppEntry(string Exe, string Label, string GroupKey)
{
    public string Name => Label switch
    {
        "Yandex Browser" => Tr("YandexBrowser"),
        "Yandex Music" => Tr("YandexMusic"),
        _ => Label
    };
    public string RemoveLabel => Tr("RemoveItem", Name);
    internal string Group => Tr(GroupKey);
    internal bool Matches(string query) => Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Label.Contains(query, StringComparison.OrdinalIgnoreCase) || Exe.Contains(query, StringComparison.OrdinalIgnoreCase);
}

// Catalog names are suggestions, never evidence that an app is installed or running.
internal static class AppCatalog
{
    internal static string Games => Tr("Games");
    internal static string Other => Tr("Other");
    private static readonly Dictionary<string, AppEntry> Entries = Load();
    internal static string[] Groups => Entries.Values.Select(a => a.Group).Distinct().ToArray();
    internal static IEnumerable<string> Names => Entries.Keys;

    private static Dictionary<string, AppEntry> Load()
    {
        using var stream = typeof(AppCatalog).Assembly.GetManifestResourceStream("Sc3Mixer.AppCatalog.json")
            ?? throw new InvalidDataException(Tr("CatalogMissing"));
        var catalog = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!;
        var entries = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, apps) in catalog)
            foreach (var (exe, name) in apps)
                entries.Add(exe, new(exe, name, group));
        return entries;
    }

    internal static string Name(string exe) => Entries.TryGetValue(exe, out var item)
        ? item.Name : Path.GetFileNameWithoutExtension(exe);

    internal static AppEntry Get(string exe, bool game = false) => Entries.TryGetValue(exe, out var item)
        ? item : new(exe, Name(exe), game ? "Games" : "Other");

    // Enumerate only registered executable names. No registry values, shortcuts,
    // paths or system-wide process snapshots are needed for the picker.
    internal static HashSet<string> Registered()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var apps = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
                    if (apps == null) continue;
                    foreach (var name in apps.GetSubKeyNames())
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Length > 4
                            && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) result.Add(name);
                }
                catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException) { }
            }
        return result;
    }
}

// Staged changes are kept apart from the saved profile until the user presses Save.
internal sealed class AppSelection
{
    internal static string All => Tr("AllCategories");
    internal static string Sessions => Tr("Sessions");
    internal static string SystemApps => Tr("Installed");
    internal static string InFolders => Tr("FromFolders");
    private static readonly StringComparer Key = StringComparer.OrdinalIgnoreCase;
    private readonly Profile profile;
    private readonly int channel;
    private readonly HashSet<string> registered;
    private readonly HashSet<string> playing = new(Key), games = new(Key);
    private readonly List<string> selected;
    private readonly List<string> folders;
    private SessionPath[] paths = [];
    private readonly HashSet<string> fromFolders = new(Key);
    private readonly Dictionary<string, int> folderOwners = new(Key);
    internal IReadOnlyList<string> Folders => folders;
    internal IReadOnlyList<string> Selected => selected;
    internal string[] Filters => [All, Sessions, SystemApps, InFolders, .. AppCatalog.Groups, AppCatalog.Other];

    internal AppSelection(Profile source, int index, IEnumerable<string> installed)
    {
        profile = source;
        channel = index;
        registered = new(installed, Key);
        selected = [.. source.Channels[index].Apps];
        folders = source.Channels[index].Folders?.Select(FolderRule.Normalize).ToList() ?? [];
    }

    internal bool Refresh(string[] available, string[] automatic, SessionPath[]? locations = null)
    {
        locations ??= [];
        if (playing.SetEquals(available) && games.SetEquals(automatic) && paths.SequenceEqual(locations)) return false;
        paths = locations;
        RefreshFolderApps();
        playing.Clear();
        playing.UnionWith(available);
        games.Clear();
        games.UnionWith(automatic);
        return true;
    }

    private void RefreshFolderApps()
    {
        fromFolders.Clear();
        folderOwners.Clear();
        if (folders.Count == 0) return;
        var staged = profile.Channels.Select((c, i) => i == channel
            ? c with { Master = false, Folders = folders.ToArray() }
            : c with { Folders = c.Folders?.Where(f => !HasFolder(f)).ToArray() }).ToArray();
        foreach (var entry in paths)
        {
            if (FolderRule.TryPath(entry.Path) is not string path || !folders.Any(f => FolderRule.Contains(f, path))) continue;
            fromFolders.Add(entry.Exe);
            int owner = FolderRule.Owner(staged, path);
            if (folderOwners.TryGetValue(entry.Exe, out int previous) && previous != owner) owner = -1;
            folderOwners[entry.Exe] = owner;
        }
    }

    internal bool InFolder(string exe) => fromFolders.Contains(exe);
    internal string? FolderStatus(string exe)
    {
        if (!folderOwners.TryGetValue(exe, out int owner)) return null;
        return owner < 0 ? Tr("MixedFolders") : owner == channel ? Tr("ByFolder") : Tr("Subfolder", profile.Channels[owner].Title);
    }
    internal bool HasFolder(string path) => folders.Contains(FolderRule.Normalize(path), Key);
    internal string? OtherFolderChannel(string path)
    {
        string normalized = FolderRule.Normalize(path);
        int owner = Array.FindIndex(profile.Channels, c => c.Folders?.Any(f => Key.Equals(FolderRule.Normalize(f), normalized)) == true);
        return owner >= 0 && owner != channel ? profile.Channels[owner].Title : null;
    }

    internal void AddFolder(string path)
    {
        if (!HasFolder(path)) folders.Add(FolderRule.Normalize(path));
        RefreshFolderApps();
    }

    internal void RemoveFolder(string path)
    {
        folders.RemoveAll(f => Key.Equals(f, path));
        RefreshFolderApps();
    }

    internal string SuggestedGroup()
    {
        var c = profile.Channels[channel];
        if (c.AutoGames) return AppCatalog.Games;
        var groups = selected.Select(n => AppCatalog.Get(n).Group).Distinct().ToArray();
        if (groups.Length == 1 && groups[0] != AppCatalog.Other) return groups[0];
        if (groups.Length > 0) return All;
        return AppCatalog.Groups.FirstOrDefault(g => Key.Equals(g, c.Title)) ?? All;
    }

    internal bool Has(string exe) => selected.Contains(exe, Key);
    internal bool Active(string exe) => playing.Contains(exe);
    internal bool Registered(string exe) => registered.Contains(exe);
    internal bool Excluded(string exe) => profile.Excluded?.Contains(exe, Key) == true;
    internal string? OtherChannel(string exe)
    {
        // Parked assignments on the master channel still require an explicit transfer.
        int owner = Array.FindIndex(profile.Channels, c => c.Apps.Contains(exe, Key));
        return owner >= 0 && owner != channel ? profile.Channels[owner].Title : null;
    }

    internal AppEntry[] Find(string filter, string query)
    {
        var names = playing.Concat(registered).Concat(profile.Channels.SelectMany(c => c.Apps))
            .Concat(profile.Excluded ?? []).Concat(selected).Concat(AppCatalog.Names);
        return names.Distinct(Key).Select(n => AppCatalog.Get(n, games.Contains(n)))
            .Where(a => a.Matches(query) && (filter switch
            {
                _ when filter == All => true,
                _ when filter == Sessions => Active(a.Exe),
                _ when filter == InFolders => InFolder(a.Exe),
                _ when filter == SystemApps => Registered(a.Exe) || Active(a.Exe),
                _ => a.Group == filter
            }))
            .OrderByDescending(a => Active(a.Exe))
            .ThenByDescending(a => Registered(a.Exe))
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal bool CanAddTogether(string exe) => !Has(exe) && OtherChannel(exe) == null && !Excluded(exe);

    internal void Add(IEnumerable<string> names)
    {
        foreach (string exe in names)
            if (!Has(exe)) selected.Add(exe);
    }

    internal void Remove(string exe) => selected.RemoveAll(n => Key.Equals(n, exe));

    internal Profile Commit(Channel replacement)
    {
        var channels = profile.Channels.Select((c, i) => i == channel ? c : c with
        {
            Apps = c.Apps.Where(n => !Has(n)).ToArray(),
            Folders = c.Folders?.Where(f => !HasFolder(f)).ToArray()
        }).ToArray();
        return (profile with { Channels = channels }).Change(channel, replacement with
        {
            Apps = selected.ToArray(),
            Folders = folders.Count == 0 ? null : folders.ToArray()
        });
    }
}
