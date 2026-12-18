# SC3 Mixer interface review

[User guide](guide.md) · [Русский](ui-review.ru.md)

The review used source code and 20 test screenshots. New screenshots were added for an empty profile and an empty app list. This review did not include user sessions or screen reader testing. The linked screenshots use the Russian interface.

## First launch and small windows

| Observation | Change |
| --- | --- |
| The first screen focused on CUSTOM C before the user had chosen any apps. | Without a saved profile, [Mixer](first-run.png) opens with **Add app** under each empty channel. |
| Controls and USB status fell outside small windows. | The [Deck panel](narrow.png) scrolls and [Mixer](first-run-compact.png) shortens the slider tracks. |
| A slider at zero covered the fader name. | The track ends above the label. A lock marks faders that cannot be dragged with the mouse. |
| An empty routing table offered no guidance. | [Apps](routes-empty.png) prompts the user to start playback. New sessions appear without resetting assignments. |
| A percentage before playback looked like a Windows volume reading. | The [waiting state](mix-waiting.png) dims the percentage and identifies the SC3 fader as the source. |
| Assistive technology exposed identical labels for different channels. | Accessible names include the channel or app. Keyboard focus is visible in the routing table. |

[FirstRunChecks.cs](../tests/FirstRunChecks.cs) covers geometry, accessible names and routing refreshes.

## Deck and channel controls

- On the [deck](mixer.png), left-click runs an action. Right-click edits a binding or disables ELECTRIC or CHANGE VOICE. The side panel lets users inspect a button without triggering it.
- Device events show the name of the button that fired, even if another button is selected. [Test USB](monitor.png) shows input states.
- [Apps](routes.png) opens from the top bar. Each channel card shows its fader name and a pencil. Clicking anywhere on the card opens the editor.
- Channel colors match across Deck and [Mixer](mix.png). The [theme preview](settings.png) can be cancelled. The chosen theme applies across profiles and dialogs, while the illustrated deck keeps its own colors.
