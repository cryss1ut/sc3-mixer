using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace Sc3Mixer;

internal static partial class Localization
{
    internal sealed record Option(string Code, string Name)
    {
        public override string ToString() => Name;
    }
    internal static readonly Option[] Languages =
    [
        new("ru", "Русский"), new("en", "English"), new("uk", "Українська"),
        new("ja", "日本語"), new("zh-Hans", "简体中文"), new("es", "Español")
    ];
    internal static string FilePath => UserFiles.PathFor("language.txt");
    internal const string Automatic = "auto";
    internal static string Preference { get; private set; } = Automatic;
    internal static string CurrentCode { get; private set; } = "ru";
    internal static Option[] Choices => [new(Automatic, Tr("FollowWindows")), .. Languages];

    internal static string LoadPreference(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                string code = File.ReadAllText(file).Trim();
                if (Languages.Any(l => l.Code == code)) return code;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Automatic;
    }

    // Resolve the Windows display language on each launch. Never persist its result
    // as a manual choice, even if it matches one of the user's existing profiles.
    internal static string ResolveLanguage(string preference, CultureInfo? culture = null)
    {
        if (Languages.Any(l => l.Code == preference)) return preference;
        string iso = (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
        return Languages.FirstOrDefault(l => l.Code.Split('-')[0] == iso)?.Code ?? "en";
    }

    internal static void SaveLanguage(string file, string code)
    {
        if (code != Automatic && !Languages.Any(l => l.Code == code)) throw new InvalidDataException(code);
        UserFiles.Write(file, code);
    }

    internal static void ApplyLanguage(string preference)
    {
        string code = ResolveLanguage(preference);
        var next = code == "ru" ? Russian : ReadCatalog(code);
        var resources = Application.Current.Resources;
        active = next;
        Preference = preference;
        CurrentCode = code;
        resources["InterfaceLanguage"] = XmlLanguage.GetLanguage(code);
        foreach (var key in Russian.Keys) resources["Text." + key] = Tr(key);
    }
}
