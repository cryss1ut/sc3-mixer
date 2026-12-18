# SC3 Mixer architecture

[Contributing](../CONTRIBUTING.md) · [Русский](architecture.ru.md)

SC3 Mixer runs in one Windows process. WPF renders the UI, an audio worker owns Core Audio objects and a separate poll reads HID reports. **Reading a fader position at startup must leave volume unchanged.**

## From a fader to an audio session

1. [MainWindow](../src/MainWindow.xaml.cs) connects the UI, current profile, USB polling and audio queue. [Faders](../src/Faders.cs) interprets incoming positions. Movement and button presses produce commands according to the profile.
2. [Mixer](../src/Mixer.cs) processes commands in order. [SessionMix](../src/SessionMix.cs) groups app sessions and tracks the last requested channel level. [AppRouting](../src/AppRouting.cs) checks explicit assignments, exclusions, the most specific folder and finally automatic game detection.
3. [AudioDevices](../src/Audio.cs) owns the sessions until the next poll. Master volume targets the current Windows playback device. If the device changes, the worker discards commands for the previous one.
4. The UI receives a snapshot of names and values without COM objects. A queued `Readback` separates prior macro commands from subsequent steps.

## Design boundaries

| Principle | Implementation |
| --- | --- |
| Single responsibility | [Profile](../src/Profile.cs) validates assignments, [Library](../src/Library.cs) manages profiles and [ProfileStore](../src/ProfileStore.cs) handles JSON and file replacement. |
| Open/closed | [IActionPlugin](actions.md) adds actions at build time. A new parameter type still requires an editor and validation. |
| Liskov substitution | Real and test audio adapters must distinguish mute, zero volume and a missing output. [SessionMixChecks](../tests/SessionMixChecks.cs) and [MasterMuteCheck](../tests/MasterMuteCheck.cs) cover these cases. |
| Interface segregation | [IAppSession and IMixerAudio](../src/AudioContracts.cs) separate volume operations from session discovery and lifetime. The master output has its own IOutputVolume contract. |
| Dependency inversion | Mixer receives an IMixerAudio factory. Actions use IActionHost. [WindowsActionHost](../src/WindowsActionHost.cs) implements OS commands and tests supply a fake. |

## Audio and USB regression checks

| Scenario | Expected behavior | Check |
| --- | --- | --- |
| The default output changes while a command is queued | The new output keeps its volume and mute state. | [MasterMuteCheck](../tests/MasterMuteCheck.cs) |
| K3 reports the first valid position of a fader | The position becomes a baseline. Only a later movement changes audio. | [TestK3Faders](../tests/Logic.cs) |
| Windows rejects a mute step in a macro | The following volume step does not run. | [CheckMacro](../tests/SessionMixChecks.cs) |
| A macro is cancelled during session enumeration | The pending command is discarded and never applied to a new session. | [CheckMacro](../tests/SessionMixChecks.cs) |
| A session disappears during a mute read | The mute button still controls the remaining sessions. | [SessionMixChecks](../tests/SessionMixChecks.cs) |

Core Audio writes to a group of sessions sequentially. If one fails, earlier changes remain in effect.

## Limits

[Offline checks](../CONTRIBUTING.md#build-and-test) use simulated sessions and reports. Real USB revisions, driver behavior during reconnection and window layout across display scales require additional testing.

MainWindow coordinates window lifetimes. Once a profile enters the queue, its arrays are treated as immutable. Before introducing background editing, add tests for the order of profile changes, macro cancellation and device reconnection.
