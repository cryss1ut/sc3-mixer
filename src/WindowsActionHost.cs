using System.Diagnostics;
using System.Windows.Input;

namespace Sc3Mixer;

internal sealed class WindowsActionHost(Mixer mixer, Func<Profile> currentProfile) : IActionHost
{
    async Task IActionHost.Shortcut(KeyChord chord, CancellationToken token)
    {
        // A Ctrl+Alt trigger must not become part of the outgoing combination.
        long until = Environment.TickCount64 + 2200;
        while (Keyboard.Modifiers != ModifierKeys.None || Keyboard.IsKeyDown(KeyInterop.KeyFromVirtualKey(chord.Key)))
        {
            if (Environment.TickCount64 >= until) throw new InvalidOperationException(Tr("ReleaseKeys"));
            await Task.Delay(20, token);
        }
        token.ThrowIfCancellationRequested();
        Media.SendChord(chord);
    }

    Task IActionHost.Launch(string path, CancellationToken token) => Task.Run(() =>
    {
        if (!File.Exists(path)) throw new FileNotFoundException(Tr("MissingApp"));
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = false
        });
        if (process == null) throw new InvalidOperationException(Tr("LaunchFailed"));
    }, token);

    async Task IActionHost.Switch(OutputChoice first, OutputChoice second, CancellationToken token)
    {
        await Task.Run(() => OutputSwitch.Toggle(first, second, token), token);
        await mixer.Readback(token);
    }

    async Task IActionHost.Audio(ActionStep step, CancellationToken token)
    {
        if (Enum.TryParse<Operation>(step.Kind, out var action) &&
            action is Operation.PlayPause or Operation.Stop or Operation.Previous or Operation.Next)
        {
            if (!Media.Send(action)) throw new InvalidOperationException(Tr("MediaRejected"));
            return;
        }
        int i = step.Channel;
        var current = await mixer.Readback(token);
        token.ThrowIfCancellationRequested();
        AudioChange change;
        if (step.Kind == nameof(Operation.ToggleMasterMute))
        {
            if (current.Output?.Available != true) throw new InvalidOperationException(Tr("NoWindowsOutputError"));
            change = new(Mixer.DefaultOutput);
        }
        else
        {
            if (current.Strips[i] is not { Available: true, Level: int level })
                throw new InvalidOperationException(Tr("ChannelUnavailable", currentProfile().Channels[i].Caption));
            change = step.Kind switch
            {
                "Level" => new(i, step.Value),
                "Mute" => new(i, Mute: true),
                "Unmute" => new(i, Mute: false),
                nameof(Operation.ToggleMute) => new(i),
                nameof(Operation.Louder) => new(i, level + 5),
                nameof(Operation.Quieter) => new(i, level - 5),
                _ => throw new InvalidOperationException(Tr("UnknownAudio"))
            };
        }
        await mixer.ApplyAsync(change, current, token);
    }
}
