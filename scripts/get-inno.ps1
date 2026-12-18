# Fetch the signed portable compiler into this checkout, without machine-wide setup.
$ErrorActionPreference = 'Stop'
$root = Join-Path (Split-Path -Parent $PSScriptRoot) '.build\installer-tools'
$dest = Join-Path $root 'inno7'
if (Test-Path -LiteralPath $dest) { throw "Compiler directory already exists: $dest" }
New-Item -ItemType Directory -Force -Path $root | Out-Null
$installer = Join-Path $root 'innosetup-7.1.1-x64.exe'
$source = 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
$sha256 = '8A5A6711C3766A6E5FB74F280BA0E3551E719CE94538D901FDBD1F8F9920B3F0'
Invoke-WebRequest -UseBasicParsing -Uri $source -OutFile $installer
$signature = Get-AuthenticodeSignature -LiteralPath $installer
if ((Get-FileHash -LiteralPath $installer).Hash -ne $sha256 -or $signature.Status -ne 'Valid' -or
    $signature.SignerCertificate.Subject -notmatch '^CN=Pyrsys B\.V\.,') {
    throw 'Inno Setup hash or publisher mismatch.'
}
$options = '/PORTABLE=1 /CURRENTUSER /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOICONS /TASKS="" /DIR="{0}"' -f $dest
$process = Start-Process -FilePath $installer -ArgumentList $options -WindowStyle Hidden -PassThru -Wait
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$dest\ISCC.exe")) {
    throw 'Portable compiler installation failed.'
}
Write-Host "Compiler ready at $dest\ISCC.exe"
