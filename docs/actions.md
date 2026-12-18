# Add a macro step

[Contributing](../CONTRIBUTING.md) · [Русский](actions.ru.md)

SC3 Mixer discovers implementations of `IActionPlugin` in its own assembly. Add a source file to `src` and rebuild. The macro editor lists the new steps. A single-step macro can run an action on its own. The app does not load external DLLs from the profile directory.

## Example

Create `src/ChimePlugin.cs` with this content.

```csharp
namespace Sc3Mixer;

internal sealed class ChimePlugin : IActionPlugin
{
    public IEnumerable<StepDefinition> Steps =>
    [
        new("demo.chime", "Play a chime", StepEditor.None, (_, _, token) =>
        {
            token.ThrowIfCancellationRequested();
            System.Media.SystemSounds.Asterisk.Play();
            return Task.CompletedTask;
        })
    ];
}
```

Run `dotnet build Sc3Mixer.slnx -c Release`. In the rebuilt app, open **Deck** → **Action** → **Macro**, choose **Play a chime** and save. Press the assigned button to run it.

## Implementation notes

- Give each step a stable, unique ID such as `demo.chime`. Profiles store this as `Kind`. Before removing a plugin, replace its steps in saved macros so profile validation can still find every handler.
- [ActionCatalog.cs](../src/ActionCatalog.cs) defines the editors, validation and execution. Available inputs include a shortcut, an app, a pair of audio outputs, a delay, a channel and a level. Use `StepEditor.None` for a step without parameters.
- Plugin construction and step discovery must have no side effects. Loading a profile or choosing a step in the editor must never execute it. Use the supplied `IActionHost` and step parameters. App launch accepts an executable path without arguments.
- Return a task that completes when the work finishes. Keep long operations off the UI thread. Check cancellation before acting and pass the token into asynchronous calls. An exception stops the macro, so give the user a clear failure message.
- [ActionChecks.cs](../tests/ActionChecks.cs) tests ordering, cancellation and errors without sending keystrokes or switching devices. Run `dotnet run --project tests -c Release -- --logic --preview`. The optional `--action-outputs` flag checks real outputs and Windows interface availability without changing the selected device.
