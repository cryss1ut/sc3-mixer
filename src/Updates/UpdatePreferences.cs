using System.Text.Json;

namespace Sc3Mixer;

internal sealed record UpdatePreferences(bool Automatic, bool IncludeBeta)
{
    internal const string Name = "updates.json";
    internal static readonly UpdatePreferences Defaults = new(true, false);
    internal static UpdatePreferences Load(string directory) =>
        Read(Path.Combine(directory, Name), Defaults);

    internal static void Save(string path, UpdatePreferences value) => UserFiles.Write(path, JsonSerializer.Serialize(value));

    internal static T Read<T>(string file, T fallback) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) ?? fallback : fallback;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return fallback; }
    }
}

// Temporary reminders belong to this PC only. Manual checks always bypass them.
internal sealed record UpdateReminder(string Version, DateTimeOffset? After)
{
    private static string FilePath => UserFiles.PathFor("update-reminder.json");
    internal static UpdateReminder Load() => UpdatePreferences.Read(FilePath, new UpdateReminder("", null));
    internal bool Show(string version, DateTimeOffset now) => Version != version || (After.HasValue && now >= After);
    internal void Save() => UserFiles.Write(FilePath, JsonSerializer.Serialize(this));
}
