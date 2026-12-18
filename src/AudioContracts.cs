namespace Sc3Mixer;

// Objects are borrowed for one enumeration. Only the backend owns their lifetime.
internal interface IAppSession
{
    string Id { get; }
    string Exe { get; }
    string Path { get; }
    int Level { get; set; }
    bool Muted { get; set; }
    float Peak();
}

internal interface IMixerAudio : IDisposable
{
    IReadOnlyList<IAppSession> Sessions { get; }
    int Errors { get; }
    // Keep the same instance while the same endpoint is connected. A new
    // instance starts a new output generation even if the display names match.
    IOutputVolume? Output { get; }
    bool RefreshOutput(bool enabled);
    void Refresh();
}

internal sealed record Strip(int? Level, string[] Active, bool Mixed, bool Muted = false, bool SomeMuted = false, string? OutputName = null)
{
    internal bool Available => OutputName != null || Active.Length > 0;
}
internal sealed record Snapshot(Strip[] Strips, string[] Available, string Info, string[] AutoApps, Strip? Output = null,
    SessionPath[]? Locations = null, object? OutputToken = null);

// Exactly one operation per change. No level and no explicit mute means toggle.
internal readonly record struct AudioChange(int Channel, int? Level = null, bool? Mute = null);
