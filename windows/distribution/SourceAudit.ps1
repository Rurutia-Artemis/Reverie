#requires -Version 5.1
<#
.SYNOPSIS
  Inspect tracked and pending Windows sources in the combined repository.
  Reports file/line and category, never the matched text. No uploads.
#>
[CmdletBinding()]
param([string[]]$ReviewTerms = @())
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$repo = Split-Path -Parent $root
function Get-ReleaseInventory {
    $paths = git -c "safe.directory=$($repo.Replace('\','/'))" -c core.quotepath=false -C $root @args
    if ($LASTEXITCODE -ne 0) { throw 'Git inventory failed.' }
    $paths | Where-Object { $_ } | Sort-Object -Unique
}
$files = @(Get-ReleaseInventory ls-files --cached --others --exclude-standard)
$history = @(Get-ReleaseInventory log --all --pretty=format: --relative --name-only -- .)
$blocked = '(?i)(^|/)(\.recovery|_shots|\.env|\.codex|\.agents|bin|obj|DualPreview|Preview|\.vs|\.ssh)([./]|$)|[.](ttf|otf|pdb|log|bak|local|zip|jsonl|sqlite\d*|db|dat|pfx|key|pem|dmp|mp4|wav|mp3|exe|dll)$|(^|/)(settings[^/]*|credentials|remote|cost-cache|[^/]*usage-index|pricing-catalog)[.]json$|(^|/)HANDOFF'
$checks = [ordered]@{
    'profile path' = '(?i)[A-Z]:(?:\\+|/)Users(?:\\+|/)|(?<![\w/])/home/[a-z0-9_-]+/'
    'private key or token' = '(?i)-----BEGIN [A-Z ]*PRIVATE KEY-----|(?:sk-|github_pat_|ghp_)[a-z0-9_-]{22,}|MUSIC_U=[a-z0-9_.%-]{18,}'
    'embedded secret' = '(?i)(?:password|passwd|api[_-]?key|secretAccessKey|webCookie|authorization|bearer|token)["''\s]*[:=]\s*["''](?!dummy-credential["''])[a-z0-9+/=._%-]{16,}'
    'email address' = '(?i)[a-z0-9_.+-]+@[a-z0-9_.-]+[.][a-z]{2,}'
}
$warnings = [ordered]@{
    'steam profile or example' = '(?<!\d)7656[0-9]{13}(?!\d)'
    'fixed display or example' = '(?i)DISPLAY[0-9]{2,}'
}
$terms = @($ReviewTerms | Where-Object { $_ } | ForEach-Object { [regex]::Escape($_) })
if ($terms.Count) { $warnings.Add('review term', ($terms -join '|')) }
$failures = 0
$images = 0
$manual = 0
foreach ($name in $files) {
    if ($name -match $blocked) { Write-Output "BLOCK sensitive filename $name"; $failures++; continue }
    $path = Join-Path $root $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    $info = Get-Item -LiteralPath $path -Force
    if ($info.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        Write-Output "BLOCK linked file $name"; $failures++; continue
    }
    if ($name -match '^tools/MiniPanel/') { $manual++; continue }
    if ($name -match '\.(png|jpe?g|ico|gif|webp|ps)$') { $images++; continue }
    if ($name -notmatch '\.(cs|csproj|xaml|html|md|py|ps1|txt|cmd|hlsl|manifest|gitignore|json|js|mjs|css|xml)$' -or $info.Length -gt 3000000) {
        Write-Output "REVIEW nonstandard file $name"; continue
    }
    $lineNumber = 0
    foreach ($line in [IO.File]::ReadLines($path)) {
        ++$lineNumber
        foreach ($rule in $checks.GetEnumerator()) {
            if ($line -match $rule.Value) {
                Write-Output ("BLOCK {0} {1}:{2}" -f $rule.Key,$name,$lineNumber)
                $failures++
            }
        }
        foreach ($rule in $warnings.GetEnumerator()) {
            if ($line -match $rule.Value) { Write-Output ("REVIEW {0} {1}:{2}" -f $rule.Key,$name,$lineNumber) }
        }
    }
}
$prior = @($history | Where-Object { $_ -match $blocked }).Count
Write-Output "Reviewed $($files.Count) candidate paths. $failures blockers. Inspect $images images/icons/shaders manually."
Write-Output "Exclude $manual unrelated MiniPanel files. History names only: $prior sensitive paths in $($history.Count) paths."
Write-Output 'No Git objects, ignored files or personal data directories belong in a public source export.'
if ($failures) { throw 'Resolve the reported blockers before exporting source.' }
