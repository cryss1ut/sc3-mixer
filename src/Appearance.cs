using System.Windows;
using System.Windows.Media;

namespace Sc3Mixer;

// Appearance belongs to Windows, independently of audio profiles and SC3 lighting.
internal sealed record Palette(string Id, string TitleKey, string Canvas, string Surface, string Raised,
    string Field, string Ink, string Hint, string Edge, string Outline, string Accent, string OnAccent,
    string Tint, string Online, string Warning, string Danger, string Overlay, string[] Channels)
{
    public string Title => Tr(TitleKey);
    internal static SolidColorBrush Paint(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    internal void Apply()
    {
        var resources = Application.Current.Resources;
        void Set(string key, string hex) => resources[key] = Paint(hex);
        Set(nameof(Canvas), Canvas);
        Set(nameof(Surface), Surface);
        Set(nameof(Raised), Raised);
        Set(nameof(Field), Field);
        Set(nameof(Ink), Ink);
        Set(nameof(Hint), Hint);
        Set(nameof(Edge), Edge);
        Set(nameof(Outline), Outline);
        Set(nameof(Accent), Accent);
        Set(nameof(OnAccent), OnAccent);
        Set(nameof(Tint), Tint);
        Set(nameof(Online), Online);
        Set(nameof(Warning), Warning);
        Set(nameof(Danger), Danger);
        Set(nameof(Overlay), Overlay);
        for (int i = 0; i < Channels.Length; ++i) Set("Channel" + i, Channels[i]);
        Appearance.Current = this;
    }
}

internal static class Appearance
{
    internal static readonly Palette[] Options =
    [
        new("graphite", "Graphite", "#111215","#1D1E23","#2A2B32","#17181D",
            "#F6F6FA","#A9ABB8","#34353E","#656775","#BDA5FF","#201438",
            "#352C49","#62E0B8","#FFC184","#FF999F","#14FFFFFF", Deck.Colors),
        new("night", "Midnight", "#0E1521","#192333","#26344A","#101A29",
            "#F3F7FF","#ACBBD1","#314158","#61748F","#61E3C0","#0D2C29",
            "#1E413F","#61E3C0","#FFC690","#FF9C9C","#14FFFFFF", Deck.Colors),
        new("pearl", "Light", "#F2F3F7","#FFFFFF","#E9EAF1","#FCFCFE",
            "#20212A","#585D70","#D9DBE5","#898CA0","#6442C3","#FFFFFF",
            "#EDE7FE","#10745B","#925100","#AD2447","#10000000",
            ["#9D2988","#B42156","#AC3D40","#99500C"])
    ];
    internal static Palette Current { get; set; } = Options[0];
    internal static string FilePath => UserFiles.PathFor("theme.txt");
    internal const string AnimationFile = "deck-animation.txt";
    internal static string AnimationPath => UserFiles.PathFor(AnimationFile);

    internal static bool LoadAnimation(string path)
    {
        try { return !File.Exists(path) || File.ReadAllText(path).Trim() != "0"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static void SaveAnimation(string path, bool enabled) => UserFiles.Write(path, enabled ? "1" : "0");

    internal static Palette Load(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                string key = File.ReadAllText(file).Trim();
                return Options.FirstOrDefault(p => p.Id == key) ?? Options[0];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Options[0];
    }

    internal static void Save(string file, Palette theme)
    {
        UserFiles.Write(file, theme.Id);
    }
}
