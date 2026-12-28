#requires -Version 5.1
<#
.SYNOPSIS
  Create an offline per-user package from a prebuilt, framework-dependent x64 release.
  The development output folder is never enumerated or zipped as a whole.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReleaseDir,
    [string]$Version,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$project = Split-Path -Parent $PSScriptRoot
$source = (Resolve-Path -LiteralPath $ReleaseDir).Path
# Windows owns its version. A command-line value only asserts what we expect
# to package. Never let a new filename turn a preview binary into a stable one.
$csproj = Join-Path $project 'ReverieWin\ReverieWin.csproj'
$versions = @(([xml](Get-Content -Raw -LiteralPath $csproj)).SelectNodes('/Project/PropertyGroup/Version'))
if ($versions.Count -ne 1) { throw 'Expected one Windows project Version.' }
$declared = $versions[0].InnerText
if ($declared.Length -gt 49 -or $declared -cnotmatch '\A(?:0|[1-9][0-9]{0,8})(?:\.(?:0|[1-9][0-9]{0,8})){2}(?:-[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?\z') {
    throw 'Use a Windows X.Y.Z release version or a prerelease such as X.Y.Z-preview.N.'
}
if ($PSBoundParameters.ContainsKey('Version') -and $Version -cne $declared) {
    throw "Package version differs from Windows project version $declared."
}
$Version = $declared
$productVersion = $null
foreach ($binary in 'ReverieWin.dll','ReverieWin.exe') {
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $source $binary))
    if (!$info.ProductVersion -or $info.ProductVersion.Split('+')[0] -cne $Version) {
        throw "Rebuild $binary for Windows $Version before packaging."
    }
    if ($productVersion -and $productVersion -cne $info.ProductVersion) {
        throw 'ReverieWin.exe and ReverieWin.dll have different build metadata.'
    }
    $productVersion = $info.ProductVersion
}
# Keep .NET Framework rehearsal paths below MAX_PATH in nested checkouts.
$build = Join-Path $project ('_shots\release-test\' + [IO.Path]::GetRandomFileName())
$destination = Join-Path $project '_shots\packages'
$null = New-Item -ItemType Directory -Path $build
$utf8 = New-Object System.Text.UTF8Encoding($false)
$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compression = Join-Path $env:windir 'Microsoft.NET\assembly\GAC_MSIL\System.IO.Compression\v4.0_4.0.0.0__b77a5c561934e089\System.IO.Compression.dll'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$files = [ordered]@{}
foreach ($file in (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Files.txt'))) {
    if ($file -cnotmatch '^([A-Za-z0-9_-]+[.])+(exe|dll|json)$|^Resources/Reverie[.]ico$') { throw "Invalid payload name: $file" }
    $files.Add($file, (Join-Path $source $file))
}
$files.Add('Welcome.txt', (Join-Path $PSScriptRoot 'Welcome.txt'))
$files.Add('Reverie-LICENSE.txt', (Join-Path (Split-Path -Parent $project) 'LICENSE'))
$files.Add('Reverie-MIT.txt', (Join-Path $project 'docs\attribution\Reverie-MIT.txt'))
$files.Add('NAudio-MIT.txt', (Join-Path $PSScriptRoot 'NAudio-MIT.txt'))
$files.Add('Rounded-Mplus-OFL.txt', (Join-Path (Split-Path -Parent $project) 'app\Resources\Fonts\M+Rounded1c-LICENSE.txt'))
$files.Add('CloudMusicPlayer-MIT.txt', (Join-Path $PSScriptRoot 'CloudMusicPlayer-MIT.txt'))

$deps = Get-Content -Raw -LiteralPath $files['ReverieWin.deps.json'] | ConvertFrom-Json
if ("ReverieWin/$Version" -cnotin $deps.libraries.PSObject.Properties.Name) {
    throw 'Windows application version differs from the dependency manifest.'
}
$runtime = Get-Content -Raw -LiteralPath $files['ReverieWin.runtimeconfig.json'] | ConvertFrom-Json
if ($deps.runtimeTarget.name -cne '.NETCoreApp,Version=v9.0/win-x64' -or
    'Microsoft.WindowsDesktop.App' -notin $runtime.runtimeOptions.frameworks.name -or
    'NAudio/2.2.1' -notin $deps.libraries.PSObject.Properties.Name) {
    throw 'Review the runtime and third-party notices before packaging these dependencies.'
}
$required = foreach ($library in $deps.targets.($deps.runtimeTarget.name).PSObject.Properties.Value) {
    if ($library.PSObject.Properties['runtime']) {
        foreach ($path in $library.runtime.PSObject.Properties.Name) { Split-Path -Leaf $path }
    }
}
if (Compare-Object @($required) @($files.Keys | Where-Object { $_ -like '*.dll' })) {
    throw 'Build dependencies and the explicit distribution allowlist differ. Review Files.txt.'
}

# The default CodeView record may contain the full local build path even without a .pdb in the package.
$forbidden = '(?i)[A-Z]:[\\/]Users[\\/]|[\\/]home[\\/][a-z0-9_-]+[\\/]|-----BEGIN [A-Z ]*PRIVATE KEY-----|(?:sk-|github_pat_|ghp_)[a-z0-9_-]{22,}'
$manifest = @('Reverie.Windows.1', $Version)
$payload = Join-Path $build 'release.zip'
$archive = [IO.Compression.ZipFile]::Open($payload,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in $files.GetEnumerator()) {
        $path = $item.Value
        if ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing a link in place of $($item.Key)"
        }
        if ($item.Key -like 'ReverieWin.*' -or $item.Key -like '*.txt') {
            $bytes = [IO.File]::ReadAllBytes($path)
            $ascii = [Text.Encoding]::ASCII.GetString($bytes)
            if ($ascii -match $forbidden -or [Text.Encoding]::Unicode.GetString($bytes) -match $forbidden -or
                [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) -match $forbidden) {
                throw "Profile path or credential-like data in $($item.Key). Rebuild with -p:DebugType=None -p:DebugSymbols=false and check source."
            }
            if ($item.Key -eq 'ReverieWin.dll' -and $ascii.Contains('CheckMusicRest')) {
                throw 'Refusing a calibration build. Use a normal Release build.'
            }
        }
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $path, $item.Key)
        $manifest += (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash + ' ' + $item.Key
    }
} finally { $archive.Dispose() }
$index = Join-Path $build 'manifest.txt'
[IO.File]::WriteAllLines($index, [string[]]$manifest, $utf8)
$setup = Join-Path $build "Reverie-$Version-win-x64.exe"
$compilerArgs = @('/nologo','/platform:x64','/optimize+','/debug-','/warnaserror','/codepage:65001',
    "/reference:$compression",'/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:Microsoft.CSharp.dll',
    "/resource:$payload,Payload","/resource:$index,Manifest","/win32icon:$($files['Resources/Reverie.ico'])",
    "/win32manifest:$(Join-Path $project 'ReverieWin\app.manifest')")
$setupCode = Join-Path $PSScriptRoot 'Setup.cs'
if ($Test) {
    $check = Join-Path $build 'Rehearse.exe'
    & $csc @compilerArgs '/target:exe' '/define:REHEARSAL' "/out:$check" $setupCode (Join-Path $PSScriptRoot 'Rehearse.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Rehearsal compilation failed.' }
    & $check
    if ($LASTEXITCODE -ne 0) { throw 'Isolated package rehearsal failed.' }
}
& $csc @compilerArgs '/target:winexe' "/out:$setup" $setupCode
if ($LASTEXITCODE -ne 0) { throw 'Setup compilation failed.' }
if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($setup)) -match $forbidden) {
    throw 'Unexpected path or secret detected in installer.'
}
$null = New-Item -ItemType Directory -Path $destination -Force
$filename = Split-Path -Leaf $setup
$result = Join-Path $destination $filename
$sha = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
if (Test-Path -LiteralPath $result) { throw "Installer for $Version already exists. Use a unique package version." }
[IO.File]::Copy($setup,$result,$false)
[IO.File]::WriteAllText($result + '.sha256', "$sha  $filename", $utf8)
Write-Output "Package $result"
Write-Output "SHA256 $sha"
Write-Output "Payload $($files.Count) files. Embedded Rounded M+ 1c. No loose fonts, PDB, personal data directories or development tools."
