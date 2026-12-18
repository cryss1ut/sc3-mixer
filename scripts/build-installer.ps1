# Windows PowerShell 5.1+ or PowerShell 7. Build from the repository, never a user's dist folder.
[CmdletBinding()]
param(
    [string] $Compiler = $env:ISCC_PATH,
    [ValidatePattern('^[0-9a-fA-F]{40}$')] [string] $CertificateThumbprint,
    [string] $SignTool = 'signtool.exe',
    [switch] $TestInstall,
    [switch] $SignUpdate
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if (!$Compiler) {
        $Compiler = @(
            '.build\installer-tools\inno7\ISCC.exe'
            "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
            "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
            'ISCC.exe'
        ) | Where-Object { Get-Command $_ -CommandType Application -ErrorAction SilentlyContinue } | Select-Object -First 1
    }
    if (!$Compiler) { throw 'Inno Setup 7 required. Supply -Compiler with the full path of ISCC.exe.' }
    $iscc = (Get-Command $Compiler -CommandType Application -ErrorAction Stop).Source
    $signing = @()
    if ($CertificateThumbprint) {
        $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
        if (!$cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date)) {
            throw 'The requested code signing certificate is not usable.'
        }
        $tool = (Get-Command $SignTool -CommandType Application -ErrorAction Stop).Source
        $options = @('sign','/sha1',$CertificateThumbprint,'/fd','SHA256','/tr','http://timestamp.digicert.com','/td','SHA256')
        $command = '$q' + $tool.Replace('$','$$') + '$q ' + ($options -join ' ') + ' $f'
        $signing = @('--define=SignRelease', "--signtool=sc3=$command")
    } else {
        Write-Warning 'Unsigned build. Use -CertificateThumbprint for Authenticode signing.'
    }

    function Assert-ReleaseSignature([string] $File) {
        $signature = Get-AuthenticodeSignature -LiteralPath $File
        if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
            $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
            throw "Missing or unexpected signature or timestamp on $File"
        }
    }

    $work = (New-Item -ItemType Directory -Force -Path '.build\setup').FullName
    $payload = Join-Path $work 'payload'
    $notices = (New-Item -ItemType Directory -Path "$payload\notices" -Force).FullName
    # A cached GenerateSingleFileBundle can omit the native WPF files on .NET 10.
    # Always bundle afresh. A signed executable must not carry over to another build.
    $exe = Join-Path $payload 'Sc3Mixer.exe'
    if (Test-Path -LiteralPath $exe -PathType Leaf) { Remove-Item -LiteralPath $exe }
    dotnet publish src\Sc3Mixer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -o $payload
    if ($LASTEXITCODE) { throw 'Could not publish the self-contained version of SC3 Mixer.' }
    $version = (Get-Item -LiteralPath $exe).VersionInfo
    $productVersion = $version.ProductVersion.Split('+')[0]
    if ($productVersion -notmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$' -or $version.FileVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') {
        throw 'Unexpected application version.'
    }
    if ((Get-FileHash LICENSE).Hash -ne (Get-FileHash "$payload\LICENSE").Hash) { throw 'Missing project license.' }

    # Use the licenses for this exact runtime, even when several SDKs are installed.
    $assets = Get-Content src\obj\project.assets.json -Raw -Encoding UTF8 | ConvertFrom-Json
    $downloads = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies
    function Find-RuntimePack([string] $Name) {
        $item = $downloads | Where-Object name -eq $Name
        if ($item.version -notmatch '^\[([0-9.]+), \1\]$') { throw "Cannot resolve $Name from the restore." }
        $path = Join-Path $assets.project.restore.packagesPath ($Name.ToLowerInvariant() + '\' + $Matches[1])
        return (Resolve-Path -LiteralPath $path).Path
    }
    $core = Find-RuntimePack 'Microsoft.NETCore.App.Runtime.win-x64'
    $desktop = Find-RuntimePack 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
    Copy-Item -LiteralPath "$core\LICENSE.TXT" -Destination "$notices\dotnet.txt"
    Copy-Item -LiteralPath "$core\THIRD-PARTY-NOTICES.TXT" -Destination "$notices\third-party.txt"
    Copy-Item -LiteralPath "$desktop\LICENSE" -Destination "$notices\windows-desktop.txt"

    # Explicit file list. Never harvest personal profiles, firmware, or left-over files.
    $native = @('D3DCompiler_47_cor3.dll','PenImc_cor3.dll','PresentationNative_cor3.dll','vcruntime140_cor3.dll','wpfgfx_cor3.dll')
    $expected = $native + @('Sc3Mixer.exe','LICENSE','notices')
    if ((Compare-Object $expected (Get-ChildItem -LiteralPath $payload -Force -Name)) -or
        (Compare-Object @('dotnet.txt','third-party.txt','windows-desktop.txt') (Get-ChildItem -LiteralPath $notices -Force -Name))) {
        throw 'Unexpected payload. Check the runtime files and rebuild in a clean .build\setup directory.'
    }
    foreach ($dll in $native) {
        $signature = Get-AuthenticodeSignature -LiteralPath "$payload\$dll"
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') {
            throw "Unexpected runtime signature on $dll"
        }
    }
    if ($CertificateThumbprint) {
        & $tool @options $exe
        if ($LASTEXITCODE) { throw 'Mixer signing failed.' }
        Assert-ReleaseSignature $exe
    }

    $iss = Join-Path $root 'installer\SC3Mixer.iss'
    $build = @('--no-ide-signtools', '--quiet', "--define=Payload=$payload",
        "--define=AppVersion=$productVersion", "--define=FileVersion=$($version.FileVersion)")
    if ($TestInstall) {
        $testId = [guid]::NewGuid().ToString('N')
        $sandbox = (New-Item -ItemType Directory -Path "$work\$testId").FullName
        $previous = New-Item -ItemType Directory -Path "$sandbox\old"
        Copy-Item -LiteralPath "$payload\LICENSE","$payload\notices" -Destination $previous.FullName -Recurse
        # A tiny inert payload simulates a previous version. The test never opens the mixer.
        Set-Content -LiteralPath "$previous\Sc3Mixer.exe" -Encoding ASCII -Value 'old mixer'
        Copy-Item -LiteralPath "$payload\PenImc_cor3.dll" -Destination $previous.FullName
        & $iscc --no-ide-signtools --quiet "--define=Payload=$($previous.FullName)" --define=AppVersion=0.0.1 --define=FileVersion=0.0.1.0 "--define=TestId=$testId" "--output-dir=$sandbox" --output-filename=Previous $iss
        if ($LASTEXITCODE) { throw 'Upgrade fixture compilation failed.' }
        & $iscc @build "--define=TestId=$testId" "--output-dir=$sandbox" $iss
        if ($LASTEXITCODE) { throw 'Test installer compilation failed.' }
        & "$PSScriptRoot\test-installer.ps1" -TestId $testId
        Remove-Item -LiteralPath "$sandbox\SC3Mixer-Test-$testId.exe"
    }
    & $iscc @build @signing "--output-dir=$work" $iss
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    $name = 'SC3Mixer-Setup.exe'
    $file = Join-Path $work $name
    if ($CertificateThumbprint) { Assert-ReleaseSignature $file }
    $manifest = 'SC3Mixer-Update.json'
    if ($SignUpdate) {
        dotnet run --project publisher -c Release -- sign $work
        if ($LASTEXITCODE) { throw 'Update signing failed.' }
        dotnet run --project publisher -c Release --no-build -- verify $work
        if ($LASTEXITCODE) { throw 'Update verification failed.' }
    }
    $out = (New-Item -ItemType Directory -Force -Path 'dist\installer').FullName
    if (Test-Path -LiteralPath "$out\$manifest" -PathType Leaf) { Remove-Item -LiteralPath "$out\$manifest" }
    Copy-Item -LiteralPath $file -Destination $out -Force
    $hash = (Get-FileHash -LiteralPath "$out\$name" -Algorithm SHA256).Hash
    if ($hash -ne (Get-FileHash -LiteralPath $file).Hash) { throw 'Installer copy verification failed.' }
    Set-Content -LiteralPath "$out\$name.sha256" -Encoding ASCII -Value "$hash  $name"
    if ($SignUpdate) { Copy-Item -LiteralPath "$work\$manifest" -Destination $out }
    Write-Host "SC3 Mixer $productVersion  $out\$name  SHA256 $hash"
} finally {
    Pop-Location
}
