using System.Globalization;
using System.Text.Json;

namespace Sc3Mixer;

// Shared by the GUI and the standalone USB diagnostic tool.
internal static partial class Localization
{
    // Worker threads read audio and USB messages here. Only publish complete dictionaries.
    private static readonly Dictionary<string, string> Russian = ReadCatalog("ru");
    private static volatile Dictionary<string, string> active = Russian;
    internal static string Tr(string key) => active.GetValueOrDefault(key) ?? Russian.GetValueOrDefault(key) ?? key;
    internal static string Tr(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Tr(key), args);

    internal static Dictionary<string, string> ReadCatalog(string code)
    {
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream($"Sc3Mixer.Languages.{code}.json")
            ?? throw new InvalidDataException(code);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
