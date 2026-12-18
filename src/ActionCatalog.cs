using System.Windows.Input;

namespace Sc3Mixer;

// Persist named steps, independently of their order in the editor and old numeric button IDs.
internal sealed record KeyChord(int Key, ModifierKeys Modifiers)
{
    internal static readonly int[] Keys = Enumerable.Range(8, 247).Where(v =>
        v is 8 or 9 or 13 or 19 or 20 or 27 or 32 or >= 33 and <= 40 or 44 or 45 or 46
            or >= 48 and <= 57 or >= 65 and <= 90 or 93 or >= 96 and <= 135 or 144 or 145
            or >= 166 and <= 183 or >= 186 and <= 192 or >= 219 and <= 223 or 226).ToArray();
    internal static readonly (ModifierKeys Flag, string Name, int Vk)[] Mods =
        [(ModifierKeys.Control,"Ctrl",17), (ModifierKeys.Alt,"Alt",18),
         (ModifierKeys.Shift,"Shift",16), (ModifierKeys.Windows,"Win",91)];

    internal static string Name(int vk) => vk switch
    {
        >= 48 and <= 57 => ((char)vk).ToString(),
        13 => "Enter",
        27 => "Esc",
        33 => "Page Up",
        34 => "Page Down",
        44 => "Print Screen",
        186 => ";",
        187 => "=",
        188 => ",",
        189 => "-",
        190 => ".",
        191 => "/",
        192 => "\u0060",
        219 => "[",
        220 => "\\",
        221 => "]",
        222 => "'",
        _ => KeyInterop.KeyFromVirtualKey(vk).ToString()
    };
    public override string ToString() => string.Join(" + ",
        Mods.Where(m => Modifiers.HasFlag(m.Flag)).Select(m => m.Name).Append(Name(Key)));

    internal void Validate()
    {
        if (!Keys.Contains(Key) || ((int)Modifiers & ~15) != 0)
            throw new InvalidDataException(Tr("ChooseSendKey"));
    }

    internal IEnumerable<(int Key, bool Up, bool Extended)> Events()
    {
        Validate();
        var keys = Mods.Where(m => Modifiers.HasFlag(m.Flag)).Select(m => m.Vk).Append(Key).ToArray();
        foreach (bool up in new[] { false, true })
            foreach (int vk in up ? keys.Reverse() : keys)
                yield return (vk, up, vk is >= 33 and <= 40 or 44 or 45 or 46 or 91 or 93 or 111 or 144 or >= 166 and <= 183);
    }
}

internal sealed record ActionStep(string Kind, KeyChord? Chord = null, string? App = null,
    OutputChoice? First = null, OutputChoice? Second = null, int Channel = 0, int Value = 0)
{
    internal StepDefinition Definition => ActionCatalog.Find(Kind);
    internal string Summary(Profile profile) => Definition.Editor switch
    {
        StepEditor.Chord => Chord?.ToString() ?? Tr("ChooseKeys"),
        StepEditor.App => App == null ? Tr("ChooseApp") : Path.GetFileName(App),
        StepEditor.Outputs => $"{First?.Name ?? Tr("OutputOne")} ↔ {Second?.Name ?? Tr("OutputTwo")}",
        StepEditor.Delay => Tr("Milliseconds", Value),
        StepEditor.Channel => profile.Channels[Channel].Caption,
        StepEditor.Level => $"{profile.Channels[Channel].Caption}   ·   {Value}%",
        _ => Definition.Name
    };

    internal void Validate(ISet<int> triggers)
    {
        if (Channel is < 0 or > 3) throw new InvalidDataException(Tr("ChooseChannel"));
        switch (Definition.Editor)
        {
            case StepEditor.Chord:
                if (Chord == null) throw new InvalidDataException(Tr("ChooseChord"));
                Chord.Validate();
                if (Chord.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && triggers.Contains(Chord.Key))
                    throw new InvalidDataException(Tr("ChordConflict"));
                break;
            case StepEditor.App:
                if (string.IsNullOrWhiteSpace(App) || !Path.IsPathFullyQualified(App) ||
                    !Path.GetExtension(App).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                    App.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    throw new InvalidDataException(Tr("ChooseExecutable"));
                break;
            case StepEditor.Outputs:
                if (First == null || Second == null || !First.Valid || !Second.Valid || First.Id == Second.Id)
                    throw new InvalidDataException(Tr("DifferentOutputs"));
                break;
            case StepEditor.Delay when Value is < 1 or > 60000:
                throw new InvalidDataException(Tr("DelayRange"));
            case StepEditor.Level when Value is < 0 or > 100:
                throw new InvalidDataException(Tr("VolumeRange"));
        }
    }
}

internal enum StepEditor { None, Chord, App, Outputs, Channel, Level, Delay }
internal sealed record StepDefinition(string Id, string NameKey, StepEditor Editor,
    Func<IActionHost, ActionStep, CancellationToken, Task> Run)
{
    internal string Name => Tr(NameKey);
}

// Contributors can provide additional steps by compiling an implementation into the project.
// No assemblies or executable commands are loaded from profile files.
internal interface IActionPlugin
{
    IEnumerable<StepDefinition> Steps { get; }
}

internal interface IActionHost
{
    Task Shortcut(KeyChord chord, CancellationToken token);
    Task Launch(string path, CancellationToken token);
    Task Switch(OutputChoice first, OutputChoice second, CancellationToken token);
    Task Audio(ActionStep step, CancellationToken token);
}

internal static class ActionCatalog
{
    internal const int MaxSteps = 32;
    internal static readonly StepDefinition[] All = Build();
    private static StepDefinition[] Build()
    {
        var entries = new List<StepDefinition>
        {
            new("Shortcut","SendShortcut", StepEditor.Chord, (h,s,t) => h.Shortcut(s.Chord!,t)),
            new("Launch","LaunchApp", StepEditor.App, (h,s,t) => h.Launch(s.App!,t)),
            new("SwitchOutput","SwitchOutput", StepEditor.Outputs, (h,s,t) => h.Switch(s.First!,s.Second!,t)),
            new("Delay","Delay", StepEditor.Delay, (_,s,t) => Task.Delay(s.Value,t)),
            new("Level","SetVolume", StepEditor.Level, (h,s,t) => h.Audio(s,t)),
            new("Mute","MuteChannel", StepEditor.Channel, (h,s,t) => h.Audio(s,t)),
            new("Unmute","UnmuteChannel", StepEditor.Channel, (h,s,t) => h.Audio(s,t))
        };
        foreach (Operation action in Enum.GetValues<Operation>().Where(a => a is >= Operation.PlayPause and <= Operation.ToggleMasterMute))
            entries.Add(new(action.ToString(), Binding.ActionKeys[(int)action], new Binding(action).UsesChannel ? StepEditor.Channel : StepEditor.None,
                (h, s, t) => h.Audio(s, t)));
        foreach (var type in typeof(ActionCatalog).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(IActionPlugin).IsAssignableFrom(t)))
            foreach (var step in ((IActionPlugin)Activator.CreateInstance(type, true)!).Steps)
                if (!string.IsNullOrWhiteSpace(step.Id) && entries.All(e => e.Id != step.Id)) entries.Add(step);
        return entries.ToArray();
    }

    internal static StepDefinition Find(string id) => All.FirstOrDefault(e => e.Id == id)
        ?? throw new InvalidDataException(Tr("UnknownStep"));

    internal static void Validate(Binding binding, ISet<int> triggers)
    {
        if (!binding.Custom) return;
        if (binding.Steps is not { Length: >= 1 and <= MaxSteps } steps)
            throw new InvalidDataException(Tr("StepRange"));
        if (binding.Action != Operation.Macro && (steps.Length != 1 || steps[0]?.Kind != binding.Action.ToString()))
            throw new InvalidDataException(Tr("InvalidParameters"));
        if (binding.Action == Operation.Macro && (string.IsNullOrWhiteSpace(binding.Title) || binding.Title.Length > 40))
            throw new InvalidDataException(Tr("MacroNameLimit"));
        foreach (var step in steps)
        {
            if (step == null) throw new InvalidDataException(Tr("EmptyStep"));
            step.Validate(triggers);
        }
    }

    internal static async Task Run(ActionStep[] steps, IActionHost host, Action<int> progress, CancellationToken token)
    {
        for (int i = 0; i < steps.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            progress(i);
            var step = steps[i];
            await step.Definition.Run(host, step, token);
        }
    }
}
