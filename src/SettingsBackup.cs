using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sc3Mixer;

// Only portable preferences, never commands from the Run key or live audio state.
internal sealed record MixerSettings(Library Library, string Theme, string Language, bool CloseToTray, bool? AutoStart,
    UpdatePreferences? Updates = null, bool? AnimateDeck = null)
{
    // Accept old preview exports without applying their mixer-tick preference to the Deck.
    [JsonIgnore] public bool? AnimateMixer => null;

    internal Palette Palette => Appearance.Options.First(p => p.Id == Theme);

    internal MixerSettings Validate()
    {
        if (Library == null || !Appearance.Options.Any(p => p.Id == Theme) ||
            !Choices.Any(choice => choice.Code == Language))
            throw new InvalidDataException(Tr("BackupInvalid"));
        Library.Validate();
        return this;
    }
}

internal sealed record ImportPlan(MixerSettings Settings, bool ProfilesOnly);

internal static class SettingsBackup
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private const string Format = "SC3Mixer.Settings";
    private const int Version = 1;
    private sealed record Archive(string Format, int Version, MixerSettings Settings);

    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static ImportPlan Read(string path, MixerSettings current)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException(Tr("BackupTooBig"));
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        int start = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
        using var document = JsonDocument.Parse(bytes.AsMemory(start));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException(Tr("BackupInvalid"));
        if (!root.TryGetProperty("Format", out var format))
        {
            // Existing profile.json files have no envelope. They never affect global preferences.
            var library = root.Deserialize<Library>(Options) ?? throw new InvalidDataException(Tr("BackupInvalid"));
            return new(current with { Library = library.Validate() }, true);
        }
        if (format.ValueKind != JsonValueKind.String || format.GetString() != Format)
            throw new InvalidDataException(Tr("BackupInvalid"));
        if (!root.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int value) || value != Version)
            throw new InvalidDataException(Tr("BackupVersion"));
        var archive = root.Deserialize<Archive>(Options);
        if (archive?.Settings == null) throw new InvalidDataException(Tr("BackupInvalid"));
        return new(archive.Settings.Validate(), false);
    }

    internal static void Export(string path, MixerSettings settings, string settingsDirectory, bool overwrite = true)
    {
        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full)!;
        if (!full.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(directory, Path.TrimEndingDirectorySeparator(Path.GetFullPath(settingsDirectory)),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Tr("BackupDestination"));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Archive(Format, Version, settings.Validate()), Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException(Tr("BackupTooBig"));
        UserFiles.WriteBytes(full, bytes, overwrite);
    }

    internal static string SavePrevious(string directory, MixerSettings current)
    {
        string backups = Directory.CreateDirectory(Path.Combine(directory, "Backups")).FullName;
        string previous = Path.Combine(backups, $"SC3Mixer-before-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.sc3.json");
        Export(previous, current, directory, overwrite: false);
        return previous;
    }

    // Create a user-restorable backup first. Keep exact pre-import files in memory
    // as well, so a failed multi-file write can even restore absent preferences.
    internal static string Restore(string directory, MixerSettings current, ImportPlan plan, Action<bool?> changeLogin)
    {
        var next = plan.Settings.Validate();
        string previous = SavePrevious(directory, current);

        var changes = new List<(string Name, Action<string> Write)> { ("profile.json", next.Library.Save) };
        if (!plan.ProfilesOnly)
        {
            changes.Add(("theme.txt", path => Appearance.Save(path, next.Palette)));
            changes.Add(("language.txt", path => SaveLanguage(path, next.Language)));
            changes.Add(("tray.txt", path => LaunchOptions.SaveCloseToTray(path, next.CloseToTray)));
            if (next.AnimateDeck is bool animate)
                changes.Add((Appearance.AnimationFile, path => Appearance.SaveAnimation(path, animate)));
            if (next.Updates != null)
                changes.Add((UpdatePreferences.Name, path => UpdatePreferences.Save(path, next.Updates)));
        }
        var undo = new Stack<(string Path, byte[]? Original)>();
        try
        {
            foreach (var (name, write) in changes)
            {
                string path = Path.Combine(directory, name);
                byte[]? original = File.Exists(path) ? File.ReadAllBytes(path) : null;
                write(path);
                undo.Push((path, original));
            }
            // Last operation. Only the local application computes the startup command.
            if (!plan.ProfilesOnly) changeLogin(next.AutoStart);
        }
        catch
        {
            bool failed = false;
            foreach (var (path, original) in undo)
            {
                try
                {
                    if (original == null) File.Delete(path);
                    else UserFiles.WriteBytes(path, original);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed = true; }
            }
            if (failed) throw new IOException(Tr("BackupRollback", previous));
            throw;
        }
        return previous;
    }
}
