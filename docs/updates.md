# SC3 Mixer updates

[App guide](guide.md) · [Windows setup](installer.md) · [Резервная копия ключа](updates.ru.md)

## Installing a release

Starting with 1.0.0, use **Settings → Updates**. By default the app checks for stable releases after startup and then every 24 hours while running. Turn off automatic checks to use **Check for updates** only. The optional beta channel includes stable releases. Save settings and lighting edits before installing an update.

The mixer checks the most recent 100 public releases of [cryss1ut/sc3-mixer](https://github.com/cryss1ut/sc3-mixer/releases) and sends the app version in its HTTP user agent. It skips drafts, inconsistent tags, releases without the required assets and versions at or below the installed version. Manual checks bypass a reminder or a skipped release. Failed automatic checks stay quiet. A manual check shows the error.

Review the English or Russian release notes, choose a reminder, skip this version or click **Update**. Pause playback before installation. The app verifies the release manifest against its embedded publisher key, checks the download's exact length and SHA-256, saves a copy of your settings in `%LOCALAPPDATA%\Sc3Mixer\Backups`, exits and asks Setup to install and reopen the app. A failed verification or backup stops installation. An update from a portable copy installs the Start menu version and leaves the portable directory intact. The updater handles the Windows application only. It never writes firmware.

## Publishing a release

Run the following steps from the project root on the Windows signing machine.

1. Choose a new version in `src/Sc3Mixer.csproj`. Use `X.Y.Z` for stable releases or `X.Y.Z-beta.N` for betas. The app never offers a replacement with an identical version number.
2. Write plain text release notes in `releases/<version>.en.txt` and `releases/<version>.ru.txt`, up to 3,500 characters per language.
3. Build, test and verify locally.

```powershell
.\scripts\check.cmd
.\scripts\build-installer.ps1 -TestInstall -SignUpdate
dotnet run --project publisher -c Release -- verify dist\installer
```

4. Create a GitHub release for the matching tag, for example `v1.0.0`. Mark only beta tags such as `v1.1.0-beta.1` as prereleases. Attach the following three files from the same build in `dist\installer` before publishing.

| File | Purpose |
| --- | --- |
| `SC3Mixer-Setup.exe` | Windows x64 installer |
| `SC3Mixer-Setup.exe.sha256` | Checksum for manual verification |
| `SC3Mixer-Update.json` | Signed product ID, version, byte count, SHA-256 and release notes |

The mixer uses an ECDSA P-256 signature with SHA-256 and the public key in `src/Updates/publisher.txt`. The app compares the installer against the hash inside the signed manifest. Windows Authenticode [uses a separate certificate](installer.md#sign-a-release-for-windows). Apply any Windows signature before generating the manifest. Replacing the installer afterward invalidates the signed hash.

The build script can perform both signatures in order. For an already finalized installer, use `dotnet run --project publisher -c Release -- sign dist\installer` and run the verification command above. Verification only needs the public key. CI artifacts are unsigned. The local scripts never upload files.

## Back up the publishing key

The private key is protected for the current Windows user with DPAPI in `%LOCALAPPDATA%\Sc3MixerPublisher\release.dpapi`. It is separate from application settings and is excluded from profile exports. Before reinstalling Windows or moving to a new PC, create an encrypted backup on a separate offline drive. Replace the sample path with a new filename in an existing folder outside the repository.

```powershell
dotnet run --project publisher -c Release -- backup "E:\SC3Mixer-publisher.pem"
```

Enter a unique passphrase of at least 14 characters twice in the local terminal. Keep it separate from the backup. Never share or upload the private key or the passphrase. To restore on a new Windows account, check out the project with the same trusted public key and run the following command.

```powershell
dotnet run --project publisher -c Release -- restore "E:\SC3Mixer-publisher.pem"
```

Restore checks the public key before writing and refuses to overwrite an existing key. Losing the key and its backup prevents signing updates accepted by existing installations. A new key would require a manual upgrade.

For a separate distribution, use your own repository ID in `ReleaseInfo`, remove the upstream public pin in your fork and run `init` in a separate publishing account without an existing key. Never initialize a replacement key for the original app.
