using System.IO;
using System.Windows;
using System.Windows.Input;
using Sc3Mixer;
using static Logic;

internal static class ActionChecks
{
    private static readonly OutputChoice first = new("device-one", "Наушники (FIFINE SC3)");
    private static readonly OutputChoice second = new("device-two", "Динамики (Realtek Audio)");
    private static readonly KeyChord chord = new(0x78, ModifierKeys.Control | ModifierKeys.Shift);
    private static readonly ActionStep send = new("Shortcut", Chord: chord);
    private static readonly ActionStep launch = new("Launch", App: Path.GetFullPath(Path.Combine(".build", "Demo Player.exe")));
    private static readonly ActionStep change = new("SwitchOutput", First: first, Second: second);
    private static readonly Binding macro = new(Operation.Macro, 0, 0x71, Steps:
        [new("Level", Channel: 2, Value: 20), new("Delay", Value: 250), send, new("Mute", Channel: 1)], Title: "Начать запись");

    internal static void Preview(Library library, Reading reading, Snapshot snapshot, Action<Window, string> render)
    {
        var p = library.Current;
        var dialog = new ActionWindow(p, Pad.A, macro);
        dialog.Select(2);
        dialog.Move(-1);
        Verify(dialog.Collect().Steps![1] == send && macro.Steps![2] == send, "editing macro order leaves original profile untouched");
        dialog.Move(1);
        render(dialog, "macro");
        var single = new ActionWindow(p, Pad.B, new(Operation.Shortcut, Steps: [send]));
        Verify(single.Collect().Steps!.Single() == send, "keyboard editor preserves output chord");
        render(single, "shortcut");
        var output = new ActionWindow(p, Pad.C, new(Operation.SwitchOutput, Steps: [change]), () => [first, second]);
        Verify(output.Collect().Steps!.Single() == change, "device picker preserves two stable endpoint IDs");
        render(output, "output-switch");
        var empty = new ActionWindow(p, Pad.C, new(Operation.SwitchOutput), () => []);
        try { empty.Collect(); throw new Exception("incomplete pair accepted"); }
        catch (InvalidDataException) { }
        empty.Change(change);
        Verify(empty.Collect().Steps!.Single() == change, "temporarily unplugged devices stay configured");
        var app = new ActionWindow(p, Pad.C, new(Operation.Launch), programs: () => [@"C:\Demo\Player.exe"]);
        render(app, "launcher");
        var test = new ActionWindow(p, Pad.A, new(Operation.Macro));
        test.Change(send);
        test.AddStep();
        Verify(test.Collect().Steps is [_, { Kind: "Delay", Value: 500 }], "new macro step staged without execution");
        var main = new MainWindow(library.Update(p.Assign(Pad.A, macro)));
        main.ShowReading(reading);
        main.ShowSnapshot(snapshot);
        main.SelectPad(Pad.A);
        Verify(main.EditAction.Visibility == Visibility.Visible && main.TargetChoice.Visibility == Visibility.Collapsed &&
            main.ActionSummary.Text.Contains("Начать запись") && main.KeyChoice.SelectedIndex == 2,
            "custom action shows edit button and separate activation hotkey");
        render(main, "macro-deck");
        main.SelectPad(Pad.C);
        Verify(main.EditAction.Visibility == Visibility.Collapsed && main.ActionChoice.SelectedIndex == (int)Operation.PlayPause,
            "media controls unchanged after custom selection");
    }

    private sealed class FakeHost : IActionHost
    {
        internal readonly List<string> Calls = [];
        public Task Shortcut(KeyChord keys, CancellationToken token) { Calls.Add(keys.ToString()); return Task.CompletedTask; }
        public Task Launch(string path, CancellationToken token) { Calls.Add(path); return Task.CompletedTask; }
        public Task Switch(OutputChoice a, OutputChoice b, CancellationToken token)
        { Calls.Add(a.Id + "-" + b.Id); return Task.CompletedTask; }
        public Task Audio(ActionStep step, CancellationToken token)
        {
            if (step.Kind == "Mute") throw new InvalidOperationException("channel unavailable");
            Calls.Add(step.Kind); return Task.CompletedTask;
        }
    }

    internal static void Run()
    {
        Verify(chord.Events().Select(e => e.Up ? -e.Key : e.Key).SequenceEqual([17, 16, 0x78, -0x78, -16, -17]) &&
            chord.ToString() == "Ctrl + Shift + F9", "outgoing keys release in reverse order");
        Verify(new KeyChord(37, ModifierKeys.Windows).Events().All(e => e.Extended) &&
            KeyChord.Keys.All(k => !string.IsNullOrEmpty(KeyChord.Name(k))), "extended arrows and keyboard labels");
        var p = Sample.Assign(Pad.A, macro).Assign(Pad.B, new(Operation.SwitchOutput, Steps: [change]))
            .Assign(Pad.C, new(Operation.Shortcut, Steps: [send])).Assign(Pad.D, new(Operation.Launch, Steps: [launch]));
        string path = Path.GetFullPath(".build/check-actions.json");
        Library.Default.Update(p).Save(path);
        var saved = ProfileStore.Load(path).Current;
        Verify(saved.Get(Pad.A).Steps!.SequenceEqual(macro.Steps!) && saved.Get(Pad.B).Steps!.Single() == change &&
            saved.Get(Pad.C).Steps!.Single() == send && saved.Get(Pad.D).Steps!.Single() == launch,
            "macro, device IDs, shortcut and application round-trip");
        void Reject(Binding b)
        {
            try { p.Assign(Pad.C, b); throw new Exception("invalid action allowed"); }
            catch (InvalidDataException) { }
        }
        Reject(new(Operation.Macro, Steps: [], Title: "Empty"));
        Reject(new(Operation.Macro, Steps: Enumerable.Repeat(send, 33).ToArray(), Title: "Long"));
        Reject(new(Operation.Macro, Steps: [new("Macro")], Title: "Nested"));
        Reject(new(Operation.Macro, Steps: [new("Delay", Value: -1)], Title: "Bad delay"));
        Reject(new(Operation.Macro, Steps: [new("Level", Value: 101)], Title: "Bad level"));
        Reject(new(Operation.Shortcut, Steps: [new("Shortcut", Chord: new(0x71, ModifierKeys.Alt | ModifierKeys.Control))]));
        Reject(new(Operation.Launch, Steps: [new("Launch", App: "demo.exe --arg")]));
        Reject(new(Operation.Launch, Steps: [send]));
        Reject(new(Operation.SwitchOutput, Steps: [change with { Second = first }]));
        Verify(true, "invalid bindings, recursion via activation hotkeys, shell strings and nested macros rejected");
        Verify(OutputSwitch.Next(first, second, first.Id, [first, second]) == second &&
            OutputSwitch.Next(first, second, second.Id, [first, second]) == first &&
            OutputSwitch.Next(first, second, "third", [first, second]) == first, "paired playback switching in either direction");
        try { OutputSwitch.Next(first, second, first.Id, [first]); throw new Exception("missing output accepted"); }
        catch (InvalidOperationException) { }
        var host = new FakeHost();
        ActionCatalog.Run([send, launch, new("Delay", Value: 1), change, new("Next")], host, _ => { }, CancellationToken.None)
            .GetAwaiter().GetResult();
        Verify(host.Calls.SequenceEqual([chord.ToString(), launch.App!, "device-one-device-two", "Next"]),
            "one press dispatches each step in order without real input, launches or device writes");
        using var cancel = new CancellationTokenSource();
        host.Calls.Clear();
        try
        {
            ActionCatalog.Run([send, new("Delay", Value: 500), launch], host, i => { if (i == 1) cancel.Cancel(); }, cancel.Token)
                .GetAwaiter().GetResult();
            throw new Exception("cancellation ignored");
        }
        catch (OperationCanceledException) { }
        Verify(host.Calls.Count == 1, "cancelled delay does not run later steps");
        host.Calls.Clear();
        try { ActionCatalog.Run([new("Mute"), launch], host, _ => { }, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { }
        Verify(host.Calls.Count == 0, "a failed step stops subsequent actions");
    }
}
