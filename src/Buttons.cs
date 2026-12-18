using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Sc3Mixer;

internal enum Pad { A, B, C, D, Mic, LineIn, Monitor, LineOut, Electric, Voice, Lights, Power }
internal enum Operation
{
    None, PlayPause, Previous, Next, Stop, ToggleMute, Quieter, Louder, ToggleMasterMute,
    Shortcut, Launch, SwitchOutput, Macro
}

internal sealed record Binding(Operation Action, int Channel = 0, int Key = 0, bool Hardware = false,
    ActionStep[]? Steps = null, string? Title = null)
{
    internal static readonly int[] PhysicalOrder = [1, 3, 2, 0];
    internal static readonly string[] Names =
        ["CUSTOM A", "CUSTOM B", "CUSTOM C", "CUSTOM D", "MIC · MUTE", "LINE IN · MUTE",
         "MIC MONITOR", "LINE OUT · MUTE", "ELECTRIC", "CHANGE VOICE", "RGB", "48V"];
    internal static bool Assignable(Pad pad) => pad is >= Pad.A and <= Pad.LineOut;
    internal static readonly string[] ActionKeys =
        ["NoAction", "PlayPause", "PreviousTrack", "NextTrack", "Stop",
         "ToggleMute", "Quieter", "Louder", "MasterMute",
         "SendShortcut", "LaunchApp", "SwitchOutput", "Macro"];
    internal static string[] Actions => ActionKeys.Select(Tr).ToArray();
    internal static readonly int[] Keys = [0, ..Enumerable.Range(0x70,12),
        ..Enumerable.Range(0x30,10), ..Enumerable.Range(0x41,26)];
    internal static string Shortcut(int key) => key switch
    {
        0 => Tr("NoShortcut"),
        >= 0x70 => $"Ctrl + Alt + F{key - 0x6F}",
        _ => $"Ctrl + Alt + {(char)key}"
    };
    internal bool Custom => Action is Operation.Shortcut or Operation.Launch or Operation.SwitchOutput or Operation.Macro;
    internal string Summary(Profile profile)
    {
        if (Action != Operation.Macro) return Steps![0].Summary(profile);
        int count = Steps!.Length;
        return Tr("MacroSummary", Title, count);
    }
    internal bool UsesChannel => Action is Operation.ToggleMute or Operation.Quieter or Operation.Louder;
    internal bool IsMuted(Snapshot? snapshot) => Action switch
    {
        Operation.ToggleMasterMute => snapshot?.Output is { Available: true, Muted: true },
        Operation.ToggleMute => snapshot?.Strips[Channel] is { Available: true, Muted: true },
        _ => false
    };
    internal string Describe(Profile profile) => Custom ? Summary(profile) : Tr(ActionKeys[(int)Action]) +
        (UsesChannel ? $" · {profile.Channels[Channel].Caption}" : "");
    internal static Binding Default(Pad pad, Channel[] channels) => pad switch
    {
        Pad.A => new(Operation.Previous),
        Pad.B => new(Operation.Next),
        Pad.C => new(Operation.PlayPause),
        Pad.D => new(Operation.ToggleMute, 3),
        >= Pad.Mic and <= Pad.LineOut => new(Operation.ToggleMute,
            Array.FindIndex(channels, c => c.Slot == PhysicalOrder[pad - Pad.Mic]),
            Hardware: (pad is Pad.Mic or Pad.LineIn) && channels.Single(c => c.Slot == PhysicalOrder[pad - Pad.Mic]).Enabled),
        _ => new(Operation.None)
    };
}

internal sealed class Hotkeys(Window window, Action<Pad> trigger) : IDisposable
{
    private readonly Dictionary<int, Pad> active = [];
    private HwndSource? source;
    private nint handle;
    private int sequence;
    public readonly HashSet<Pad> Failed = [];

    public void Start(Profile profile)
    {
        handle = new WindowInteropHelper(window).Handle;
        source = HwndSource.FromHwnd(handle);
        source.AddHook(Receive);
        Update(profile);
    }

    private nint Receive(nint hwnd, int message, nint id, nint key, ref bool handled)
    {
        if (message == 0x0312 && active.TryGetValue((int)id, out Pad pad))
        {
            handled = true;
            trigger(pad);
        }
        return 0;
    }

    private void Clear()
    {
        foreach (int id in active.Keys) UnregisterHotKey(handle, id);
        active.Clear();
        Failed.Clear();
    }

    public void Update(Profile profile)
    {
        if (source == null) return;
        Clear();
        foreach (var pad in Enum.GetValues<Pad>())
        {
            if (!Binding.Assignable(pad)) continue;
            int key = profile.Get(pad).Key;
            if (key == 0) continue;
            int id = 0x1000 + sequence++ % 0x9000;
            if (RegisterHotKey(handle, id, 0x4003, (uint)key)) active.Add(id, pad); // NOREPEAT, Ctrl+Alt
            else Failed.Add(pad);
        }
    }

    public void Dispose()
    {
        Clear();
        source?.RemoveHook(Receive);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}

internal static class Media
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Keyboard { public ushort Key, Scan; public uint Flags, Time; public nuint Info; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse { public int X, Y; public uint Data, Flags, Time; public nuint Info; }
    [StructLayout(LayoutKind.Explicit)]
    private struct Payload { [FieldOffset(0)] public Keyboard Keyboard; [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public Payload Data; }

    internal static ushort Code(Operation action) => action switch
    {
        Operation.Next => 0xB0,
        Operation.Previous => 0xB1,
        Operation.Stop => 0xB2,
        Operation.PlayPause => 0xB3,
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
    public static bool Send(Operation action)
    {
        Input down = new() { Type = 1 };
        down.Data.Keyboard.Key = Code(action);
        down.Data.Keyboard.Flags = 1; // extended key
        Input up = down;
        up.Data.Keyboard.Flags |= 2;
        return SendInput(2, [down, up], Marshal.SizeOf<Input>()) == 2;
    }
    // Prevent Space / Enter sent from a deck button from pressing that focused button again.
    private const int ChordMarker = 0x5343334B;
    [DllImport("user32.dll")] private static extern nint GetMessageExtraInfo();
    internal static bool OwnChord => GetMessageExtraInfo() == ChordMarker;

    internal static void SendChord(KeyChord chord)
    {
        var events = chord.Events().Select(e =>
        {
            Input input = new() { Type = 1 };
            input.Data.Keyboard = new() { Key = (ushort)e.Key, Info = ChordMarker, Flags = (e.Up ? 2u : 0u) | (e.Extended ? 1u : 0u) };
            return input;
        }).ToArray();
        uint count = SendInput((uint)events.Length, events, Marshal.SizeOf<Input>());
        if (count == events.Length) return;
        if (count > 0)
        {
            // Release only keys that were pressed in the accepted prefix.
            int held = Math.Min((int)count, events.Length - (int)count);
            SendInput((uint)held, events[^held..], Marshal.SizeOf<Input>());
        }
        throw new InvalidOperationException(Tr("ShortcutRejected"));
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] events, int size);
}
