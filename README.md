# SC3 Mixer

[**Download for Windows x64**](https://github.com/cryss1ut/sc3-mixer/releases) · [User guide](docs/guide.md) · [Device support](#device-support) · [Build and test](#build-and-test) · [License](LICENSE) · [Русский](README.ru.md)

SC3 Mixer gives you **four independent volume controls for Windows apps**. Turn down a game without changing the volume of voice chat, mute your browser or pause your music with a shortcut.

All four channels work on screen. Connect a **FIFINE AmpliGame SC3** over USB to use the **LINE IN** fader with stock firmware. [K3](docs/k3.md) adds control from all four physical faders and lets you keep the SC3’s own input and output levels fixed.

> SC3 Mixer is an independent, unofficial project. It is not affiliated with or endorsed by FIFINE.

![SC3 Mixer deck with a sample profile](docs/deck-en.png)

## Run on Windows x64

1. Download **SC3-Mixer-win-x64.zip** from **Assets** on the [Releases page](https://github.com/cryss1ut/sc3-mixer/releases). The **Source code** archives are for developers.
2. Install the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0) if needed.
3. Extract the archive to a permanent folder and run `Sc3Mixer.exe`. You can try the app without connecting any hardware.

The interface follows your Windows language and falls back to English. You can also choose English, Russian, Ukrainian, Japanese, Simplified Chinese or Spanish in **Settings**.

## Set up your first mix

1. In **Mixer**, click **Add app** under **Music**. Pick your player, such as Spotify, and click **Add** → **Save**.
2. Play a song and move the **Music** slider. Before playback starts, the slider may show the position of a connected fader.
3. Repeat for your browser and voice chat app. The **Games** channel automatically detects common game libraries. For other games, click **Configure** → **Choose folder** to include apps in that folder and its subfolders.

The screenshot shows a sample profile. Save separate profiles for gaming, streaming or calls. Your settings stay on your PC in `%LOCALAPPDATA%\Sc3Mixer`.

| To do this | In SC3 Mixer |
| --- | --- |
| Move a running app to another channel | Open **Apps** and choose its new channel. |
| Control the default playback device | In a channel's settings, set **What to control** to **Windows master volume**. |
| Pause music, mute a channel or run a macro | In **Deck**, right-click a CUSTOM button to assign an action. Left-click to run it. |

## Device support

| Device | Available controls |
| --- | --- |
| No SC3 | On-screen mixer, profiles and hotkeys |
| Stock SC3 | One physical fader (LINE IN) over USB |
| [SC3 with K3](docs/k3.md) | Four physical faders, programmable CUSTOM A–D and bottom-row buttons, white mute indicators, effects, lighting and [48V with confirmation](docs/power.png) |

**K3 is an experimental firmware extension based on V22.** For example, you can assign HEADPHONE to Spotify and keep your headphones plugged into the SC3. With the headphone output level fixed, moving that fader changes the music volume while your game and voice chat stay at the same level.

**Create the K3 file** · Download [SC3 Firmware Patcher for Windows x64](https://github.com/cryss1ut/sc3-mixer/releases/tag/v0.1.0-beta.1) under **Assets**. Drop the original `updatepackage.zip` into the patcher and click **Create K3 Firmware**. It [builds and verifies the file locally](docs/k3.md#create-the-k3-file) without Python, a compiler or USB access.

**K3 flashing utility** · We used [MV_AP82xx_BP10xx_PC_Tools 2.2.9 for Windows](docs/k3.md#k3-flashing-utility). Neither the patcher nor SC3 Mixer installs firmware. You can use the app with stock firmware.

K3 was tested on one SC3. Other hardware revisions may be incompatible, and flashing can cause data loss or device failure. The repository includes [K3 documentation and research scripts](docs/k3.md#offline-checks). Firmware images and vendor tools are excluded.

## Build and test

On Windows x64 with the .NET 10 SDK, run the app from the repository root.

```powershell
dotnet run --project src -c Release
```

Run `./scripts/check.cmd` to build the solution, test the logic and interface, and package `Sc3Mixer.exe` and `LICENSE` in `.build/publish`. The checks use simulated audio sessions and device reports. No SC3 or firmware files are required.

See [Contributing](CONTRIBUTING.md) for development, testing and translation instructions. The [architecture notes](docs/architecture.md) cover audio and USB behavior. The [UI review](docs/ui-review.md) covers the first launch and compact windows. Please remove private paths and device identifiers from bug reports.

## License

SC3 Mixer is source-available under the [SC3 Mixer License 1.1](LICENSE). Its permissions apply worldwide.

- Use, study and modify the software free of charge for noncommercial purposes.
- **Monetized streams and videos are allowed**, including ads, subscriptions, donations and sponsorships. On-air attribution is optional.
- Share source, builds and forks for free. Keep the original credits and include the `LICENSE` file.
- Selling the software or modified versions, charging for access or incorporating the code into paid products or services requires prior permission from the relevant copyright holders.

See [LICENSE](LICENSE) for the full terms.
