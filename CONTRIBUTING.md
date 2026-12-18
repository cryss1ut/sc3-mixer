# Contributing to SC3 Mixer

[User guide](docs/guide.md) · [K7 notes](docs/k7.md) · [Русский](CONTRIBUTING.ru.md)

For a bug fix, include steps to reproduce the issue and a check that fails before the fix. Keep existing profile files readable, including the numeric values used for saved actions. For more detail, see the [architecture notes](docs/architecture.md) and [example of a new macro step](docs/actions.md).

## Build and test

Use Windows x64 and the .NET 10 SDK. Open PowerShell in the repository root and run

```powershell
./scripts/check.cmd
```

This is the same command GitHub Actions runs. It builds the solution, runs the offline logic and WPF checks, then publishes the mixer to `.build/publish` and [SC3 Firmware Patcher](docs/k7.md#create-the-k7-file) to `.build/patcher`. No SC3 or firmware is required. Preview images in `.build` use sample data.

To run individual checks or verify formatting after a build, use

```powershell
dotnet build Sc3Mixer.slnx -c Release --warnaserror
dotnet run --project tests -c Release --no-build -- --logic --preview
dotnet format whitespace Sc3Mixer.slnx --no-restore --verify-no-changes
```

Check new UI text at the minimum window size and in languages with longer labels. For device report changes, also run the [offline K7 checks](docs/k7.md#offline-checks).

## Verify the patcher

The [patcher](patcher/K7Image.cs) accepts only the verified original package or stock image. [K7.delta](patcher/K7.delta) contains 41 offsets and XOR masks covering 976 changed bytes. The output must match the pinned K7 SHA-256. Include both `LICENSE` and [THIRD-PARTY-NOTICES.txt](patcher/THIRD-PARTY-NOTICES.txt) with the executable.

- CI checks the mask, rejection of incorrect inputs and UI layout without firmware files.
- With your own original package, run `dotnet run --project tests -c Release -- --patcher-input "path/to/updatepackage.zip"` to test the selection and save logic. This check creates a temporary output under `.build` and removes it after verification.
- To compare the embedded delta with local reference images, run `python -B diagnostics/export_k7_delta.py`. The [exporter](diagnostics/export_k7_delta.py) lists the expected paths. Its optional `--create` flag writes only a missing delta.
- For automated local builds, use `Sc3FirmwarePatcher.exe --create <input> <existing-folder>`. Exit codes are 0 for success, 1 for invalid arguments, 2 for rejection, 3 for an existing destination and 4 for a file access failure.

## Add an app or a translation

- **App catalog** · Add an executable name and a display name to the relevant category in [AppCatalog.json](src/AppCatalog.json). Rebuild to embed the updated catalog. Keep user-specific paths out of the source.
- **Translations** · Copy [en.json](src/Languages/en.json) to a file named for the language code in [Languages](src/Languages). Register the code and the language's own name in [Localization.cs](src/Localization.cs). Translate values only. Keep placeholders such as `{0}`, `{1:X4}` and file filters such as `|*.exe` intact. The preview checks compare keys and placeholders and test switching languages.

## Optional diagnostics

These commands interact with real Windows audio devices or the SC3. Close the mixer and any updater before separate USB checks. Run only the check you need.

| Command from the repository root | Purpose |
| --- | --- |
| `dotnet run --project tests -c Release -- --device --audio` | Read the connected device and audio sessions. |
| `dotnet run --project tests -c Release -- --output-info` | Read the default output volume and mute state. |
| `dotnet run --project tests -c Release -- --watch` | Watch fader movement for up to two minutes without changing Windows volume. |
| `dotnet run --project tests -c Release -- --session` | Create a silent test session, change its volume and restore it. |
| `dotnet run --project diagnostics -c Release -- --usb-only` | Read the USB configuration without sending ACP requests. |

## Before submitting

Review `git status --short` and `git diff --cached --stat`. Use sample profiles for screenshots. Remove private paths, device identifiers, credentials, personal settings and diagnostic dumps. Keep binaries, firmware images and third-party utilities out of the repository.

Only contribute material you have the right to distribute worldwide under the [SC3 Mixer License 1.1](LICENSE). Contributors keep copyright in their work. Include the license and retain attribution when distributing a free fork or a packaged build.
