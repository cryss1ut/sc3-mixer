# SC3 Mixer user guide

[Download](https://github.com/cryss1ut/sc3-mixer/releases) · [Device support](../README.md#device-support) · [K7 controls](k7.md) · [Русский](guide.ru.md)

SC3 Mixer controls Windows playback volume. You can group several apps on one channel, use all four channels with the mouse, or connect a FIFINE AmpliGame SC3. The settings below use the English interface.

## Your first mix

1. [Install the Windows app](../README.md#run-on-windows-x64) and open **Mixer**. Start playing something quietly in your music player.
2. Click **Add app** under **Music**. Find the player by name or choose it from **Audio sessions**. Click **Add**, then **Save**.
3. Move the Music slider. Click its speaker icon to mute the channel, then click again to restore it.
4. Set up **Browsers** and **Chat** the same way. **Games** already detects common game libraries. Click **Configure** to add another game folder.

![SC3 Mixer showing an example deck and channel assignments](deck-en.png)

The screenshot uses an example profile. Click the current profile name to create, copy or switch profiles. Changing profiles leaves current Windows volume levels alone until you adjust a control.

## Choose apps and folders

Open **Mixer** → **Configure** on a channel. An empty channel shows **Add app** or **Add** in a narrow window.

| If you know… | How to add the app |
| --- | --- |
| Its name | Search the catalog or select a category. The catalog includes apps you can install later. |
| It is playing audio | Choose **Audio sessions**. Start playback if the app is missing. |
| It is installed | **On this PC** includes active audio sessions and programs registered in Windows App Paths. Some installers do not register here. |
| Its executable | Select the file or enter one or more `.exe` names separated by commas. The rule matches the file name regardless of its location. |
| The folder where you keep your games | Click **Choose folder** and **Save**. Current and future apps in subfolders are included. |

Folder rules compare the path of a running app to your saved folders. They work even when automatic game detection is off. Removing a folder from a channel leaves its files intact. **From folders** shows matching apps that have an audio session. **Pin** applies a file name to every folder, which is useful when Windows hides a process path.

Open **Apps** to move an active app to another channel. **Auto** uses folders and common Steam, Xbox, GOG and Epic Games library paths. This can also match other software stored there. **Off** excludes an app. Explicit file names take priority over automatic matching.

**Why does Spotify move with my browser?** Windows usually reports the web player as part of the browser. Use the Spotify desktop app for an independent channel. The mixer groups sessions by executable name across active playback devices. It cannot separate tabs or create virtual audio devices.

## Volume and mute

If several apps on one channel have different volumes, **Mixer** shows the highest. Moving the slider sets them to the same level. The bars beside a slider show audio activity. The two meters at the top of **Deck** mirror the SC3 LEDs with K5, K6 or K7. On K6 and K7, click a segment to [change the layout](lighting.md#top-meters). On K7, use [Output signal](lighting.md#output-signal-on-k7) below the deck to select the built-in reading, the highest peak across all four channels or a single channel. The bars under each app show its own Windows signal.

**New app sessions follow the assigned physical fader.** SC3 Mixer checks for new sessions about once a second. If it has two recent matching positions, it applies the fader level once, capped by the channel limit. This can raise the volume. The app may start playing at its previous Windows level before detection. Without a reliable physical position the last requested software level applies if available. Mute, Windows master volume and jack levels are separate. A manual volume change after detection lasts until the next fader move or another explicit command.

**Windows master volume** controls the default playback device, including system sounds. Select **What to control** → **Windows master volume** in a channel's settings and save. Each profile can assign this to one channel. Moving it to another channel restores the previous channel's apps. When you switch devices, the mixer reads the new device's own volume.

To keep all four channels for apps, right-click a CUSTOM button in **Deck** and choose **Toggle Windows mute**. The first press mutes the default output and the next restores it. Any app that was already muted stays muted. This action leaves your microphone and other outputs alone.

## Connect a FIFINE SC3

Open **Settings** → **SC3 controls** and choose a mode. Save the choice for this profile.

| Mode | What happens |
| --- | --- |
| Auto (recommended) | Uses the available faders. With stock firmware only LINE IN sends a position. With no SC3, use the app. |
| All 4 faders | Enables physical control only when the device reports four positions. |
| LINE IN fader only | Uses the second fader for one channel. The other channels remain available on screen. |
| Ignore SC3 controls | Uses the mouse and keyboard shortcuts. The hardware continues to operate locally. |

With four positions available, click **Detect** in channel settings and move just one fader a few steps. Alternatively, choose it manually. To keep the volume of headphones connected to the mixer steady while moving HEADPHONE, see [Keep an SC3 input or output fixed](k7.md#keep-an-sc3-input-or-output-fixed).

### Why the sliders can differ

**Deck** shows physical fader positions. The mouse is locked for connected faders by default. **Mixer** always lets you change software volume. When an app has no audio session, **Waiting · SC3 fader** previews the position scaled to the channel limit. Once Windows reports a level, Mixer shows that level, including zero.

Startup, USB reconnection and switching profiles read the current positions without setting Windows volume. Your next physical movement can change the volume abruptly if the two positions differ. Set a comfortable listening level first. You can limit the volume each channel commands in its settings.

For a hardware check, use **Test USB**. The mixer pauses Windows actions during the test. The physical controls can still change SC3 inputs and outputs.

## Deck buttons

Left-click a button to run it. Right-click a CUSTOM button or a bottom-row button to change its assignment. Use the **Deck button** list to inspect a control without activating it. The on-screen buttons work with the mouse. Physical button assignments and mute indicators work with [K7](k7.md) and supported earlier extensions.

| Button | Default action in the Main profile |
| --- | --- |
| CUSTOM A / B | Previous / next track |
| CUSTOM C / D | Play or pause / mute or unmute the fourth channel |
| MIC MUTE / LINE IN MUTE | Mute or unmute Games / Browsers |
| MIC MONITOR / LINE OUT MUTE | Mute or unmute Music / Chat |

Media commands go to the active Windows player, which can be a browser. Assignments are saved per profile. **Reset** restores the selected button. A **Button shortcut** triggers it from the keyboard, even when the mixer is in the tray. Choose Ctrl + Alt with a letter, digit or F1–F12.

### Actions and macros

Choose **Action** to configure a button. Use the pencil to edit it again.

- **Send shortcut** sends a key combination to the active window. **Record shortcut** captures it. Press Esc to cancel. Choose different keys for triggering the button and sending the shortcut. Windows may block input to an elevated app.
- **Launch app** opens a selected executable without arguments. Saving an action does not launch it.
- **Switch audio output** alternates between two playback devices. If a third is active, the first is selected. Check both volumes before switching. The command stops if the requested device is unavailable.
- **Macro** runs up to 32 steps in order. For example, set Music to 20%, wait 250 ms, then send your recording shortcut. The channel limit still applies. Use **Stop macro** to cancel remaining steps. Completed actions stay in effect.

Check imported profiles for executable paths, shortcuts and macros before using them. On another computer, select the local apps and output devices again.

### Mute lights and effects

On K7 with built-in lighting, mute **Music** while a track plays in the default profile. The third bottom-row button should turn white. Unmute to restore its usual color. Pausing playback or setting the volume to zero does not activate the mute indicator.

Physical bottom-row buttons retain their original SC3 functions. A white MIC MONITOR button can also mean that monitoring is active. Clicking its on-screen counterpart only runs the assigned Windows action. Muting a voice chat app affects playback and leaves your microphone unchanged.

See [K7 buttons and effects](k7.md#buttons-and-effects) for ELECTRIC, CHANGE VOICE, RGB and 48V.

## Language, themes and startup

- In [**Settings → General**](settings-en.png), choose a language and click **Save**. Automatic selection follows Windows on each launch and falls back to English. Profile, channel and macro names remain as you entered them.
- Preview **Graphite**, **Midnight** or **Light**. Save to apply the theme to all profiles or cancel to restore the previous one.
- Turn off **Animate lights** at the bottom of **Deck** to freeze the on-screen button colors. This choice is also available under **Settings → General**. It applies to every profile. Mute indicators, all audio meters, the lighting editor and the physical SC3 continue working as usual.
- Under **Startup and closing**, **Start with Windows** launches the mixer in the tray at sign-in. If you move the executable, open it from its new folder and enable startup again.
- **Minimize to tray on close** keeps the mixer running when you close the main window. Double-click the tray icon to restore the window. To quit, right-click the icon and choose **Exit**. Both startup options are off by default.

Settings are stored in `%LOCALAPPDATA%\Sc3Mixer`. Use **Settings → Transfer → Export** to save a copy of all profiles and preferences. You can also import an older `profile.json` to restore profiles alone. Manage [app updates](updates.md) under **Settings → Updates**. Remove private paths and device identifiers before sharing diagnostic information.
