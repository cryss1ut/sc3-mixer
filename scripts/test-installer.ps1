# Called with a fresh ID from build-installer.ps1 -TestInstall.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{32}$')][string] $TestId)
$ErrorActionPreference = 'Stop'
$id = "SC3Mixer-Test-$TestId"
$work = Join-Path (Split-Path -Parent $PSScriptRoot) '.build\setup'
$folder = Join-Path $work $TestId
$setup = Join-Path $folder "$id.exe"
$target = Join-Path $folder 'test install'
$exe = Join-Path $target 'Sc3Mixer.exe'
$uninstall = Join-Path $target 'unins000.exe'
$key = "HKCU:\Software\$id"
$registration = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$($id)_is1"
$login = '"{0}" --tray' -f $exe
$runName = 'SC3 Mixer'
if (!(Test-Path -LiteralPath $setup) -or (Test-Path -LiteralPath $target) -or
    (Test-Path -LiteralPath $key) -or (Test-Path -LiteralPath $registration)) {
    throw 'The smoke test requires a freshly built, isolated installer.'
}
function Invoke-SetupCheck([string] $Step, [string] $Switches, [switch] $Remove, [switch] $Blocked) {
    $file = if ($Remove) { $uninstall } elseif ($Step -eq 'fresh') { Join-Path $folder 'Previous.exe' } else { $setup }
    $log = Join-Path $folder "$Step.log"
    $options = '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="{0}" {1}' -f $log, $Switches
    $p = Start-Process -FilePath $file -ArgumentList $options -WindowStyle Hidden -PassThru -Wait
    if (($p.ExitCode -ne 0) -ne $Blocked.IsPresent) { throw "$Step returned $($p.ExitCode). Check $log" }
    Write-Host "Checked $Step"
}
function Get-TestLogin {
    return (Get-Item -LiteralPath $key).GetValue($runName)
}
function Assert-TestFiles {
    foreach ($item in Get-ChildItem -LiteralPath "$work\payload" -File -Recurse) {
        $path = $item.FullName.Substring("$work\payload\".Length)
        if ((Get-FileHash $item.FullName).Hash -ne (Get-FileHash (Join-Path $target $path)).Hash) {
            throw "Incorrect installed file $path"
        }
    }
    if (!(Test-Path -LiteralPath $registration) -or !(Test-Path -LiteralPath $uninstall)) {
        throw 'Missing uninstall registration.'
    }
}
function Assert-TestRemoved {
    if ((Test-Path -LiteralPath $registration) -or (Test-Path -LiteralPath $exe) -or
        (Test-Path -LiteralPath "$folder\menu\SC3 Mixer.lnk") -or
        (Test-Path -LiteralPath "$folder\desktop\SC3 Mixer.lnk")) {
        throw 'Uninstall left files, shortcuts or registration behind.'
    }
}

New-Item -Path $key -ErrorAction Stop | Out-Null
try {
    $lock = [Threading.Mutex]::new($true, "Local\$id")
    try {
        Invoke-SetupCheck 'running' '/LANG=ru' -Blocked
        if (Test-Path -LiteralPath $exe) { throw 'Installed while the mixer was running.' }
    } finally { $lock.ReleaseMutex(); $lock.Dispose() }

    Invoke-SetupCheck 'fresh' '/LANG=en'
    if ((Get-ItemPropertyValue -LiteralPath $registration -Name DisplayVersion) -ne '0.0.1') { throw 'Missing old version.' }
    if ((Get-TestLogin) -or (Test-Path -LiteralPath "$folder\desktop\SC3 Mixer.lnk")) { throw 'Unexpected opt-in.' }
    if (!(Test-Path -LiteralPath "$folder\menu\SC3 Mixer.lnk")) { throw 'Missing Start shortcut.' }
    $profile = Join-Path $target 'profile.json'
    Set-Content -LiteralPath $profile -Encoding ASCII -Value 'preserve'
    Set-Content -LiteralPath "$target\LICENSE" -Encoding ASCII -Value 'old'
    Set-ItemProperty -LiteralPath $key -Name $runName -Value '"C:\Portable Mixer\Sc3Mixer.exe" --tray'
    Invoke-SetupCheck 'update' '/LANG=ru /SC3UPDATE=1 /MERGETASKS="desktop"'
    Assert-TestFiles
    $version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion.Split('+')[0]
    if ((Get-ItemPropertyValue -LiteralPath $registration -Name DisplayVersion) -ne $version) { throw 'Version did not update.' }
    if ((Get-Content -LiteralPath $profile) -ne 'preserve') { throw 'Update changed existing settings.' }
    if (!(Select-String -Quiet -LiteralPath "$folder\update.log" -Pattern 'SC3 Mixer relaunch requested')) { throw 'No restart.' }
    Write-Host "Upgraded test install from 0.0.1 to $version with relaunch flag."
    if ((Get-TestLogin) -ne $login) { throw "Portable login not migrated. Got $(Get-TestLogin)" }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($location in 'menu','desktop') {
        $link = $shell.CreateShortcut("$folder\$location\SC3 Mixer.lnk")
        if ($link.TargetPath -ne $exe) { throw "Incorrect shortcut in $location" }
    }
    Invoke-SetupCheck 'preserve' '/LANG=es'
    if ((Get-TestLogin) -ne $login -or !(Test-Path -LiteralPath "$folder\desktop\SC3 Mixer.lnk")) {
        throw 'Updating without changes reset the selected tasks.'
    }
    Invoke-SetupCheck 'disable' '/LANG=uk /MERGETASKS="!login,!desktop"'
    if (Get-TestLogin) { throw 'Startup still enabled.' }
    if (Test-Path -LiteralPath "$folder\desktop\SC3 Mixer.lnk") { throw 'Shortcut still present.' }
    Invoke-SetupCheck 'enable' '/LANG=ja /MERGETASKS="login"'
    if ((Get-TestLogin) -ne $login) { throw 'Opt-in failed.' }
    Invoke-SetupCheck 'remove' '' -Remove
    Assert-TestRemoved
    if ((Get-TestLogin) -or (Get-Content -LiteralPath $profile) -ne 'preserve') {
        throw 'Expected to preserve user data and remove our login entry.'
    }

    $foreign = '"C:\Example\Other.exe" --tray'
    Set-ItemProperty -LiteralPath $key -Name $runName -Value $foreign
    Invoke-SetupCheck 'unrelated' '/LANG=zh /MERGETASKS="login"'
    if ((Get-TestLogin) -ne $foreign) { throw 'Foreign command changed.' }
    $menu = $shell.CreateShortcut("$folder\menu\SC3 Mixer.lnk")
    $menu.TargetPath = $setup
    $menu.Save()
    Invoke-SetupCheck 'other' '/LANG=es'
    if ($shell.CreateShortcut("$folder\menu\SC3 Mixer.lnk").TargetPath -ne $setup) {
        throw 'Unrelated shortcut replaced.'
    }
    $portable = '"C:\Portable\Sc3Mixer.exe" --tray'
    Set-ItemProperty -LiteralPath $key -Name $runName -Value $portable
    Invoke-SetupCheck 'remove-other' '' -Remove
    if (!(Test-Path -LiteralPath "$folder\menu\SC3 Mixer.lnk")) { throw 'Unrelated shortcut deleted.' }
    Remove-Item -LiteralPath "$folder\menu\SC3 Mixer.lnk"
    Assert-TestRemoved
    if ((Get-TestLogin) -ne $portable) { throw 'Uninstall deleted a different login entry.' }
    Write-Host 'Installer integration checks passed.'
} finally {
    if (Test-Path -LiteralPath $uninstall) { Invoke-SetupCheck 'cleanup' '' -Remove }
    Remove-Item -LiteralPath $key -ErrorAction Stop
}
