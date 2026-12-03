<#
.SYNOPSIS
  Builds the Dynotch installer (spec §56): artifacts\Dynotch-Setup-<version>-<arch>.exe

.DESCRIPTION
  1. Publishes the app self-contained (no .NET or Windows App SDK runtime needed on the target PC), with the browser
     bridge as Native AOT.
  2. Zips it.
  3. Publishes Dynotch.Setup as Native AOT and appends the zip with a trailer ([zip][length][DYNPAYLD]).
  4. Optionally signs it (Authenticode) with a certificate from the current user's store.

.EXAMPLE
  powershell -File tools\build-installer.ps1
  powershell -File tools\build-installer.ps1 -Arch arm64
  powershell -File tools\build-installer.ps1 -CertificateThumbprint 0123ABCD...
#>
param(
    [ValidateSet('x64', 'arm64')] [string] $Arch = 'x64',
    [string] $Configuration = 'Release',
    [string] $CertificateThumbprint,
    [string] $TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$rid = "win-$Arch"
$platform = if ($Arch -eq 'arm64') { 'ARM64' } else { 'x64' }
$artifacts = Join-Path $root 'artifacts'
$work = Join-Path $artifacts "obj\$rid"
$publish = Join-Path $work 'app'
$setupOut = Join-Path $work 'setup'
$zip = Join-Path $work 'app.zip'

[xml] $props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
$output = Join-Path $artifacts "Dynotch-Setup-$version-$Arch.exe"

function Step($text) { Write-Host "==> $text" -ForegroundColor Cyan }
function Run([string[]] $arguments) {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($arguments[0]) failed ($LASTEXITCODE)" }
}

# Native AOT locates the MSVC linker through vswhere.exe, which the Visual Studio installer does not put on PATH.
$vsInstaller = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
if ((Test-Path "$vsInstaller\vswhere.exe") -and -not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
    $env:PATH = "$vsInstaller;$env:PATH"
}

Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work, $artifacts | Out-Null

Step "Publishing Dynotch $version ($rid, self-contained)"
Run @('publish', (Join-Path $root 'src\Dynotch.App\Dynotch.App.csproj'), '-c', $Configuration, "-p:Platform=$platform",
      '-r', $rid, '--self-contained', '-o', $publish, '-nologo', '-v', 'q')
Get-ChildItem $publish -Recurse -Filter *.pdb | Remove-Item
foreach ($required in 'Dynotch.exe', 'Dynotch.BrowserHost.exe', 'Extension\chromium\manifest.json') {
    if (-not (Test-Path (Join-Path $publish $required))) { throw "Missing from the publish output: $required" }
}

Step 'Compressing'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($publish, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

Step 'Publishing the setup (Native AOT)'
Run @('publish', (Join-Path $root 'src\Dynotch.Setup\Dynotch.Setup.csproj'), '-c', $Configuration, "-p:Platform=$platform",
      '-r', $rid, '-o', $setupOut, '-nologo', '-v', 'q')

Step "Writing $output"
Copy-Item (Join-Path $setupOut 'Dynotch.Setup.exe') $output -Force
$stream = [IO.File]::Open($output, [IO.FileMode]::Append, [IO.FileAccess]::Write)
try {
    $in = [IO.File]::OpenRead($zip)
    try { $in.CopyTo($stream) } finally { $in.Dispose() }
    $stream.Write([BitConverter]::GetBytes([long](Get-Item $zip).Length), 0, 8)
    $stream.Write([Text.Encoding]::ASCII.GetBytes('DYNPAYLD'), 0, 8)
} finally { $stream.Dispose() }

if ($CertificateThumbprint) {
    Step 'Signing'
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'signtool.exe was not found (Windows SDK).' }
    & $signtool.FullName sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $output
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
}

$file = Get-Item $output
$hash = (Get-FileHash $output -Algorithm SHA256).Hash
Write-Host ("Done: {0} ({1:N1} MB)`nSHA256 {2}" -f $file.FullName, ($file.Length / 1MB), $hash) -ForegroundColor Green
