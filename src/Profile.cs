using System.Text.Json.Serialization;

namespace Sc3Mixer;

// Existing profiles store 0 for the former default, 1 for LINE IN and 2 for screen.
internal enum SourceMode { Auto = 0, LineIn = 1, Screen = 2, Four = 3 }

internal static class InputSource
{
    internal static bool SupportsDeck(this SourceMode mode) => mode is SourceMode.Auto or SourceMode.Four;

    internal static SourceMode Resolve(this SourceMode mode, Link link) => link switch
    {
        Link.Patched when mode.SupportsDeck() => SourceMode.Four,
        Link.Stock or Link.Patched when mode is SourceMode.Auto or SourceMode.LineIn => SourceMode.LineIn,
        _ => SourceMode.Screen
    };

    internal static bool Uses(this SourceMode resolved, Channel c) =>
        c.Enabled && (resolved == SourceMode.Four || resolved == SourceMode.LineIn && c.Slot == 3);
}

internal sealed record Channel(string Title, string[] Apps, int Slot, bool Enabled = true,
    bool AutoGames = false, int Limit = 100, bool Master = false, string MasterTitle = "Система",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Folders = null)
{
    internal string Caption => Master ? MasterTitle : Title;
}

internal sealed record Profile(Channel[] Channels, SourceMode Mode = SourceMode.Auto, string[]? Excluded = null,
    Dictionary<Pad, Binding>? Buttons = null, bool LockDeck = true, int HoldMask = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LightScene? Lighting = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] MeterMode MeterLayout = MeterMode.Native,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] MeterSource MeterSource = MeterSource.Device,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int MeterFullScale = 0)
{
    public Binding Get(Pad pad) => Binding.Assignable(pad)
        ? Buttons?.GetValueOrDefault(pad) ?? Binding.Default(pad, Channels)
        : new(Operation.None);

    public Profile Assign(Pad pad, Binding binding)
    {
        if (!Binding.Assignable(pad)) throw new InvalidDataException(Tr("NativeFixed"));
        return (this with { Buttons = new Dictionary<Pad, Binding>(Buttons ?? []) { [pad] = binding } }).Validate();
    }

    public static Profile Default => new([
        new(Tr("Games"), [], 1, AutoGames: true, MasterTitle: Tr("System")),
        new(Tr("Browsers"), [], 3, MasterTitle: Tr("System")),
        new(Tr("Music"), [], 2, MasterTitle: Tr("System")),
        new(Tr("Chat"), [], 0, MasterTitle: Tr("System"))
    ]);

    public static string[] ParseApps(string value)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int start = 0;
        bool quoted = false;
        for (int i = 0; i <= value.Length; ++i)
        {
            if (i < value.Length)
            {
                if (value[i] == '"') quoted = !quoted;
                if (quoted || value[i] is not (',' or ';' or '\r' or '\n')) continue;
            }
            if (quoted) throw new InvalidDataException(Tr("InvalidApp", value[start..]));
            string part = value[start..i].Trim();
            start = i + 1;
            if (part.Length == 0) continue;
            var name = Path.GetFileName(part.Trim('"')).Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException(Tr("InvalidApp", part));
            result.Add(name + ".exe");
        }
        return result.ToArray();
    }

    private static bool ValidProcess(string? exe) =>
        !string.IsNullOrWhiteSpace(exe) && exe.Length > 4 && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && exe.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public Profile Validate()
    {
        Lighting?.Validate();
        if (!Enum.IsDefined(MeterLayout) || !Enum.IsDefined(MeterSource) || MeterFullScale is < 0 or > 100)
            throw new InvalidDataException(Tr("InvalidLighting"));
        var hotkeys = new HashSet<int>();
        if (Buttons != null)
            foreach (var (pad, binding) in Buttons)
            {
                // Legacy effect assignments are preserved in JSON but never activated.
                if (Enum.IsDefined(pad) && !Binding.Assignable(pad)) continue;
                if (!Enum.IsDefined(pad) || binding is null || !Enum.IsDefined(binding.Action)
                    || binding.Channel is < 0 or > 3 || !Binding.Keys.Contains(binding.Key)
                    || (binding.Hardware && pad is not (Pad.Mic or Pad.LineIn)))
                    throw new InvalidDataException(Tr("InvalidButtons"));
                if (binding.Key != 0 && !hotkeys.Add(binding.Key))
                    throw new InvalidDataException(Tr("DuplicateShortcut"));
            }
        if (Buttons != null)
            foreach (var (pad, binding) in Buttons)
                if (Binding.Assignable(pad)) ActionCatalog.Validate(binding, hotkeys);
        if (Channels is not { Length: 4 } || Channels.Any(c => c == null || c.Apps == null ||
            string.IsNullOrWhiteSpace(c.Title) || c.Title.Length > 20 ||
            string.IsNullOrWhiteSpace(c.MasterTitle) || c.MasterTitle.Length > 20 || c.Limit is < 1 or > 100)
            || !Channels.Select(c => c.Slot).Order().SequenceEqual([0, 1, 2, 3]) || !Enum.IsDefined(Mode))
            throw new InvalidDataException(Tr("InvalidChannels"));
        if (HoldMask is < 0 or > 15 || Channels.Count(c => c.Master) > 1)
            throw new InvalidDataException(Tr("InvalidMaster"));
        if (Excluded != null && Excluded.Any(name => !ValidProcess(name)))
            throw new InvalidDataException(Tr("InvalidExclusions"));
        if (Channels.Count(c => c.AutoGames) > 1)
            throw new InvalidDataException(Tr("GamesOnce"));
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Channels.SelectMany(c => c.Folders ?? []))
            if (!roots.Add(FolderRule.Normalize(folder)))
                throw new InvalidDataException(Tr("FolderOnce"));
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Channels)
            foreach (var exe in c.Apps)
            {
                if (!ValidProcess(exe))
                    throw new InvalidDataException(Tr("ProcessExe"));
                if (!owners.TryAdd(exe, c.Title))
                    throw new InvalidDataException(Tr("DuplicateExe", exe, owners[exe]));
            }
        return this;
    }

    public Profile Change(int index, Channel replacement)
    {
        var copy = Channels.Select(c => replacement.Master && c.Master ? c with { Master = false } : c).ToArray();
        int other = Array.FindIndex(copy, c => c.Slot == replacement.Slot);
        if (other < 0 || (uint)index >= copy.Length) throw new InvalidDataException(Tr("InvalidChannels"));
        copy[other] = copy[other] with { Slot = Channels[index].Slot };
        copy[index] = replacement;
        var excluded = replacement.Master ? Excluded : Excluded?.Except(replacement.Apps, StringComparer.OrdinalIgnoreCase).ToArray();
        return (this with { Channels = copy, Excluded = excluded }).Validate();
    }
}
