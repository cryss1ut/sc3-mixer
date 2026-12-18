# Windows installer

[Back to SC3 Mixer](../README.md)

`SC3Mixer-Setup.exe` installs the Windows x64 app under `%LOCALAPPDATA%\Programs\SC3 Mixer` for the current user. Setup includes the .NET 10 desktop runtime, the project license and runtime notices. The setup language affects the wizard only. The mixer keeps its own language preference.

## Updates and removal

1. Exit SC3 Mixer from the system tray. Setup checks the same single-instance lock as the mixer. It never forces the mixer to close.
2. Run the new installer. The Start menu shortcut opens the installed copy. Desktop shortcut and launch at sign-in are optional. If a portable copy already starts at sign-in, leaving the startup option selected moves that entry to the installed copy. The portable files stay where they are.
3. To remove the installed copy, use **Settings → Apps → Installed apps → SC3 Mixer → Uninstall**. To return to the portable version, open it and re-enable startup in Settings if needed.

Both copies use `%LOCALAPPDATA%\Sc3Mixer`. Setup and removal leave these settings intact. The installer does not include firmware, a patcher or device update tools. Install a new build to update its bundled .NET runtime.

## Build and test

Use Windows x64, the .NET 10 SDK and [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads). From the repository root in PowerShell, run the following commands. Skip the first one if you already have the compiler.

```powershell
./scripts/get-inno.ps1
./scripts/check.cmd
./scripts/build-installer.ps1 -TestInstall
```

The first script verifies the pinned download's SHA-256 and publisher before extracting it in portable mode under `.build/installer-tools`. For a custom installation, pass `-Compiler 'C:\path\to\ISCC.exe'` or set `ISCC_PATH`. The app version comes from the published executable.

`-TestInstall` compiles a separate test installer with its own application ID, lock, shortcuts and temporary registry key. It performs a silent install, compares every payload file, checks upgrades and sign-in options, and exercises removal. It never starts the mixer. Logs are retained under `.build/setup`. The final installer uses the same payload with the normal Windows paths.

The outputs are `dist/installer/SC3Mixer-Setup.exe` and `dist/installer/SC3Mixer-Setup.exe.sha256`. Compare the first field of the checksum file against `Get-FileHash .\dist\installer\SC3Mixer-Setup.exe`. A checksum verifies file integrity. Only a trusted signature identifies the publisher.

GitHub Actions runs the installer checks for manual workflow runs and tags starting with `v`. It keeps **unsigned** build artifacts for review. The workflow has read-only repository access. Publishing a release is a separate step.

For the app's built-in updater, also [sign the release manifest](updates.md). The `-SignUpdate` switch uses the project's update key independently of Windows signing.

## Sign a release for Windows

Use a publicly trusted code signing certificate available in the current user's **Personal** certificate store with a usable private key. Install the [Windows SDK signing tools](https://learn.microsoft.com/windows/win32/seccrypto/signtool). Keep the key with the certificate provider. Never put private keys, PINs or passwords in the repository.

```powershell
Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Select-Object Subject, Thumbprint, NotAfter
./scripts/build-installer.ps1 -CertificateThumbprint '<40 hex digits>' -SignTool 'C:\path\to\signtool.exe'
Get-AuthenticodeSignature .\dist\installer\SC3Mixer-Setup.exe | Format-List Status, SignerCertificate, TimeStamperCertificate
```

Run the integration tests before signing. The script selects the certificate by thumbprint, signs the mixer, then asks Inno Setup to sign the uninstaller and installer. Signing uses SHA-256 and an RFC 3161 timestamp. A signing or verification error stops the build. Only distribute files from a successful run. Without `-CertificateThumbprint`, the build is unsigned and Windows may show **Unknown publisher**.
