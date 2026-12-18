using System.Runtime.InteropServices;

namespace Sc3Mixer;

// An opening level belongs to one session, never its active neighbours. A change made
// by another mixer is left alone until the next movement of the corresponding fader.
internal sealed class Levels
{
    private readonly int?[] targets = new int?[4];
    private readonly HashSet<string> sent = new();
    private readonly Dictionary<string, int> opening = new();

    public void Set(int channel, int value) => targets[channel] = value;
    public void Remember(int channel, int value, IEnumerable<IAppSession> sessions)
    {
        Set(channel, value);
        foreach (var session in sessions)
        {
            opening.Remove(session.Id);
            sent.Add(session.Id);
        }
    }
    public int? Get(int channel) => targets[channel];
    public void RemoveOld(HashSet<string> ids)
    {
        sent.IntersectWith(ids);
        foreach (var id in opening.Keys.Where(id => !ids.Contains(id)).ToArray()) opening.Remove(id);
    }
    internal void OnLaunch(string id, int value) => opening[id] = value;

    public void Apply(string id, int channel, Action<int> write)
    {
        if (sent.Contains(id)) return;
        if (!opening.TryGetValue(id, out int level))
        {
            if (targets[channel] is not int target) return;
            level = target;
        }
        write(level);
        opening.Remove(id);
        sent.Add(id);
    }

    public void Request(int channel, int value, IEnumerable<string> ids)
    {
        Set(channel, value);
        foreach (var id in ids)
        {
            opening.Remove(id);
            sent.Remove(id);
        }
    }
}

// Session requests live only for the current profile. Master volume has a
// separate lifetime tied to the default output and never enters this class.
internal sealed class SessionMix(Profile profile)
{
    private readonly Levels levels = new();
    private readonly Dictionary<string, bool> pendingMute = new();
    private readonly List<IAppSession>[] groups = [[], [], [], []];
    private Dictionary<string, int> owners = new();
    private string[] available = [], games = [];
    private int sessionCount;
    private bool enumerated;
    private SessionPath[] locations = [];

    internal int Master { get; } = Array.FindIndex(profile.Channels, c => c.Master);
    internal IReadOnlyList<IAppSession> Sessions(int channel) => groups[channel];

    internal void Refresh(IReadOnlyList<IAppSession> sessions, LaunchFaders? faders = null)
    {
        sessionCount = sessions.Count;
        foreach (var group in groups) group.Clear();
        var next = new Dictionary<string, int>();
        var automatic = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
        {
            int channel = profile.Match(session.Exe, session.Path, out bool autoGame);
            if (channel < 0) continue;
            groups[channel].Add(session);
            next[session.Id] = channel;
            if (autoGame) automatic.Add(session.Exe);
        }
        // An executable's path can become available after the first enumeration.
        // Never carry a pending command across a change of ownership.
        var retained = next.Where(pair => owners.TryGetValue(pair.Key, out int old) && old == pair.Value)
            .Select(pair => pair.Key).ToHashSet();
        levels.RemoveOld(retained);
        // The initial enumeration includes apps already playing when the mixer
        // starts or a profile changes. Never turn those up as a side effect.
        if (enumerated && faders != null)
        {
            long now = Environment.TickCount64;
            foreach (var (id, channel) in next)
                if (!owners.ContainsKey(id) && faders.Level(profile, channel, now) is int value)
                    levels.OnLaunch(id, value);
        }
        enumerated = true;
        foreach (var id in pendingMute.Keys.Where(id => !retained.Contains(id)).ToArray()) pendingMute.Remove(id);
        owners = next;
        available = sessions.Select(s => s.Exe).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
        games = automatic.ToArray();
        locations = sessions.Where(s => s.Path.Length > 0).Select(s => new SessionPath(s.Exe, s.Path)).Distinct().ToArray();
    }

    internal void SetLevel(int channel, int value) =>
        levels.Request(channel, Math.Clamp(value, 0, profile.Channels[channel].Limit), groups[channel].Select(s => s.Id));

    internal void Mute(int channel, bool? requested)
    {
        var group = groups[channel];
        var reachable = new List<string>();
        bool allMuted = true;
        foreach (var session in group)
        {
            try
            {
                if (!requested.HasValue)
                    allMuted &= pendingMute.TryGetValue(session.Id, out bool state) ? state : session.Muted;
                reachable.Add(session.Id);
            }
            catch (COMException) { } // Other sessions of the same application can still be controlled.
        }
        foreach (string id in reachable) pendingMute[id] = requested ?? !allMuted;
    }

    // Macro steps must succeed on the current sessions. Do not leave a deferred
    // write for an absent app, a failed operation or a cancelled step.
    internal void ApplyNow(AudioChange change, CancellationToken token)
    {
        int channel = change.Channel;
        var group = groups[channel];
        if (group.Count == 0) throw new InvalidOperationException(Tr("ChannelUnavailable", profile.Channels[channel].Caption));
        if (change.Level is int level)
        {
            level = Math.Clamp(level, 0, profile.Channels[channel].Limit);
            foreach (var session in group)
            {
                token.ThrowIfCancellationRequested();
                session.Level = level;
            }
            levels.Remember(channel, level, group);
        }
        else
        {
            bool mute = change.Mute ?? !group.All(s => s.Muted);
            foreach (var session in group)
            {
                token.ThrowIfCancellationRequested();
                session.Muted = mute;
            }
        }
    }

    internal Snapshot Read(Strip output, int errors)
    {
        var strips = new Strip[groups.Length];
        for (int i = 0; i < strips.Length; ++i)
            strips[i] = i == Master ? output : ReadChannel(i, ref errors);
        string info = errors == 0 ? Tr("SessionCount", sessionCount) : Tr("SessionErrors", errors);
        return new Snapshot(strips, available, info, games, output, locations);
    }

    private Strip ReadChannel(int index, ref int errors)
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var values = new HashSet<int>();
        int silent = 0, count = 0;
        foreach (var session in groups[index])
        {
            try
            {
                levels.Apply(session.Id, index, value => session.Level = value);
                if (pendingMute.Remove(session.Id, out bool state)) session.Muted = state;
                int level = session.Level;
                if (session.Muted) silent++;
                values.Add(level);
                active.Add(session.Exe);
                count++;
            }
            catch (COMException) { errors++; }
        }
        return new Strip(values.Count == 0 ? levels.Get(index) : values.Max(), active.ToArray(),
            values.Count > 1, count > 0 && silent == count, silent > 0 && silent < count);
    }
}
