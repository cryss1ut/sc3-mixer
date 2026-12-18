# SC3 Mixer

[**Download for Windows x64**](https://github.com/cryss1ut/sc3-mixer/releases/latest) · [User guide](docs/guide.md) · [Device support](#device-support) · [Build and test](#build-and-test) · [License](LICENSE) · [Русский](README.ru.md)

SC3 Mixer gives you **four independent volume controls for Windows apps**. Turn down a game without changing the volume of voice chat, mute your browser or pause your music with a shortcut.

All four channels work on screen. Connect a **FIFINE AmpliGame SC3** over USB to use the **LINE IN** fader with stock firmware. [K3](docs/k3.md) adds control from all four physical faders and lets you keep the SC3’s own input and output levels fixed.

> SC3 Mixer is an independent, unofficial project. It is not affiliated with or endorsed by FIFINE.

![SC3 Mixer deck with a sample profile](docs/deck-en.png)

## Run on Windows x64

Choose a download under **Assets** on the [Releases page](https://github.com/cryss1ut/sc3-mixer/releases). The **Source code** archives are for developers.

- [**SC3Mixer-Setup.exe**](https://github.com/cryss1ut/sc3-mixer/releases/latest/download/SC3Mixer-Setup.exe) includes .NET. Run it as your usual Windows user. Choose whether to add a desktop shortcut and start the mixer in the tray at sign-in. Open **SC3 Mixer** from Start.
- [**SC3-Mixer-win-x64.zip**](https://github.com/cryss1ut/sc3-mixer/releases/latest/download/SC3-Mixer-win-x64.zip) runs from a folder. Install the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0) if needed. Extract the archive to a permanent folder and open `Sc3Mixer.exe`.

To update or switch from ZIP, right-click the mixer in the tray, choose **Exit**, then run the new installer. Both versions use the same local profiles. Uninstalling through Windows Settings keeps your profiles. Setup never flashes the SC3. You can try the app without connecting any hardware.

The interface follows your Windows language and falls back to English. You can also choose English, Russian, Ukrainian, Japanese, Simplified Chinese or Spanish in **Settings**.

## App updates

Starting with 1.0.0, **Settings → Updates** checks the public [GitHub Releases](https://github.com/cryss1ut/sc3-mixer/releases) feed at startup and once a day. Stable releases are selected by default. You can include beta versions, disable automatic checks or check manually. GitHub receives the network request and app version. Profiles and audio stay on your PC.

Review the English or Russian release notes, skip a version, ask for a reminder tomorrow or choose **Update**. The mixer verifies the signed release information and installer, creates a settings backup, exits and reopens after successful installation. Keep playback paused during installation because the mixer temporarily stops controlling the SC3. Firmware stays unchanged.

Older versions require a manual upgrade. Running an update from a ZIP copy installs the Start menu version and leaves the portable folder in place. The [update signature](docs/updates.md) is separate from Windows publisher verification.

## Back up or move settings

1. Save any edits, including lighting. In **Settings → Transfer**, choose **Export**. Keep the resulting `.sc3.json` on a separate drive before reinstalling Windows.
2. On the destination PC, choose **Import** and review the profiles and startup option. Confirm to replace all profiles and apply the new settings immediately. The app keeps the previous settings in `%LOCALAPPDATA%\Sc3Mixer\Backups`. Use **Open settings folder** to find them and import a previous file to undo the change.
3. Check game folders, program paths and audio output assignments on the new PC. The file contains your assignments and macros, so keep it private and only restore trusted files.

A full backup includes the selected profile, all other profiles, channel and button mappings, effects for lighting and meters, theme, language, Deck animation preference, tray preference, update preferences and the startup choice when available. It excludes live volume levels, hardware state and firmware. Importing an older `profile.json` restores profiles only.

## Set up your first mix

1. In **Mixer**, click **Add app** under **Music**. Pick your player, such as Spotify, and click **Add** → **Save**.
2. Play a song and move the **Music** slider. Before playback starts, the slider may show the position of a connected fader.
3. Repeat for your browser and voice chat app. The **Games** channel automatically detects common game libraries. For other games, click **Configure** → **Choose folder** to include apps in that folder and its subfolders.

Turn off **Animate lights** at the bottom of **Deck** to freeze the on-screen button colors. This preference applies to all profiles. Mute indicators, audio meters and the lights on the SC3 stay active.

The screenshot shows a sample profile. Save separate profiles for gaming, streaming or calls. Your settings stay on your PC in `%LOCALAPPDATA%\Sc3Mixer`.

| To do this | In SC3 Mixer |
| --- | --- |
| Move a running app to another channel | Open **Apps** and choose its new channel. |
| Control the default playback device | In a channel's settings, set **What to control** to **Windows master volume**. |
| Pause music, mute a channel or run a macro | In **Deck**, right-click a CUSTOM button to assign an action. Left-click to run it. |

Open **Lighting** to [preview and save button colors](docs/lighting.md). K3 previews custom zones on screen. K4.1 adds control of the physical button colors. K5 reads the top meters. K6 also lets each profile mirror, swap or turn off the meters. K7 lets the output meter follow the [highest channel peak or a single channel](docs/lighting.md#output-signal-on-k7). The built-in SC3 signal remains available. K5 was tested offline. K6 and K7 have had limited testing on one SC3.

## Device support

| Device | Available controls |
| --- | --- |
| No SC3 | On-screen mixer, profiles and hotkeys |
| Stock SC3 | One physical fader (LINE IN) over USB |
| [SC3 with K3](docs/k3.md) | Four physical faders, programmable CUSTOM A–D and bottom-row buttons, white mute indicators, effects, lighting and [48V with confirmation](docs/power.png) |
| [SC3 with K4.1 through K7](docs/lighting.md) | Additional lighting and meter controls depend on the firmware. The included research scripts are experimental. The Windows patcher builds K3 only. |

**K3 is an experimental firmware extension based on V22.** For example, you can assign HEADPHONE to Spotify and keep your headphones plugged into the SC3. With the headphone output level fixed, moving that fader changes the music volume while your game and voice chat stay at the same level.

**Create the K3 file** · Download [SC3 Firmware Patcher for Windows x64](https://github.com/cryss1ut/sc3-mixer/releases/tag/v1.0.0) under **Assets**. Drop the original `updatepackage.zip` into the patcher and click **Create K3 Firmware**. It [builds and verifies the file locally](docs/k3.md#create-the-k3-file) without Python, a compiler or USB access.

**K3 flashing utility** · We used [MV_AP82xx_BP10xx_PC_Tools 2.2.9 for Windows](docs/k3.md#k3-flashing-utility). Neither the patcher nor SC3 Mixer installs firmware. You can use the app with stock firmware.

K3 was tested on one SC3. Other hardware revisions may be incompatible, and flashing can cause data loss or device failure. The repository includes [K3 documentation and research scripts](docs/k3.md#offline-checks). Firmware images and vendor tools are excluded.

## Build and test

On Windows x64 with the .NET 10 SDK, run the app from the repository root.

```powershell
dotnet run --project src -c Release
```

Run `./scripts/check.cmd` to build the solution, test the logic and interface, and package `Sc3Mixer.exe` and `LICENSE` in `.build/publish`. The checks use simulated audio sessions and device reports. No SC3 or firmware files are required.

[Build, test and sign the Windows installer](docs/installer.md) with Inno Setup 7.

See [Contributing](CONTRIBUTING.md) for development, testing and translation instructions. The [architecture notes](docs/architecture.md) cover audio and USB behavior. The [UI review](docs/ui-review.md) covers the first launch and compact windows. Please remove private paths and device identifiers from bug reports.

## License

SC3 Mixer is source-available under the [SC3 Mixer License 1.1](LICENSE). Its permissions apply worldwide.

- Use, study and modify the software free of charge for noncommercial purposes.
- **Monetized streams and videos are allowed**, including ads, subscriptions, donations and sponsorships. On-air attribution is optional.
- Share source, builds and forks for free. Keep the original credits and include the `LICENSE` file.
- Selling the software or modified versions, charging for access or incorporating the code into paid products or services requires prior permission from the relevant copyright holders.

See [LICENSE](LICENSE) for the full terms.
