# Publishes ChipSharp's three packages to nuget.org with your API key, from this PC: ChipSharp.Hardware first, then
# ChipSharp.Components (which depends on it), then ChipSharp, the chipsharp tool. It packs them first (tools\pack.ps1),
# shows what it will push, asks for the key, pushes each package with its symbols, stops at the first failure and
# prints the packages' pages.
#
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -Version 0.4.0-preview.1           pack, then push
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -Version 0.4.0-preview.1 -WhatIf   pack, show the pushes
#                                                                                     with the key masked, push nothing
#   ... -SkipPack                 push what artifacts\nupkg holds (tools\pack.ps1 -Version ... made it); -Version may
#                                 then be left out, the packages' own is taken
#   ... -DryRun                   the same as -WhatIf
#
# The key: $env:NUGET_API_KEY when it is set, else a hidden prompt (Read-Host -AsSecureString). It is never shown,
# logged or kept: it is read into memory, given to dotnet nuget push for the pushes, and forgotten. Make one on
# nuget.org (your name > API Keys) with the scope "Push new packages and package versions" and the glob pattern
# ChipSharp*. A version that ends in -dev.<time> (a local pack) is refused: nuget.org keeps every version for ever.
# The release, step by step: docs/contributing/releasing.md.
param(
    [string]$Version,
    [switch]$SkipPack,
    [Alias('DryRun')][switch]$WhatIf,
    [string]$Source = 'https://api.nuget.org/v3/index.json'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$packages = Join-Path $repo 'artifacts\nupkg'
$order = @('ChipSharp.Hardware', 'ChipSharp.Components', 'ChipSharp')     # a package before those that depend on it

# --- the packages: packed now, or found
if (-not $SkipPack) {
    if (-not $Version) { throw 'Give the version to publish: -Version 0.4.0-preview.1 (or -SkipPack to push what is packed).' }
    if ($Version -match '-dev\.') { throw "$Version is a local pack's version; publish a release's, e.g. 0.4.0-preview.1." }
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'pack.ps1') -Version $Version
    if ($LASTEXITCODE -ne 0) { throw "tools\pack.ps1 failed ($LASTEXITCODE): nothing was pushed." }
}
if (-not $Version) {
    $found = @(Get-ChildItem $packages -Filter 'ChipSharp.Hardware.*.nupkg' -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Name.Substring('ChipSharp.Hardware.'.Length, $_.Name.Length - 'ChipSharp.Hardware.'.Length - '.nupkg'.Length) })
    if ($found.Count -ne 1) { throw "artifacts\nupkg holds $($found.Count) versions of ChipSharp.Hardware: give -Version." }
    $Version = $found[0]
}
if ($Version -match '-dev\.') { throw "$Version is a local pack's version; pack a release's with tools\pack.ps1 -Version ... first." }

$pushes = foreach ($id in $order) {
    $nupkg = Join-Path $packages "$id.$Version.nupkg"
    if (-not (Test-Path $nupkg)) { throw "$nupkg is missing: run tools\pack.ps1 -Version $Version first." }
    $snupkg = Join-Path $packages "$id.$Version.snupkg"
    [pscustomobject]@{ Id = $id; Package = Get-Item $nupkg; Symbols = if (Test-Path $snupkg) { Get-Item $snupkg } else { $null } }
}

Write-Host ""
Write-Host "Publishing ChipSharp $Version to $Source, in this order:"
foreach ($push in $pushes) {
    Write-Host ("  {0,-22} {1}  {2:N0} KB" -f $push.Id, $push.Package.Name, [math]::Ceiling($push.Package.Length / 1KB))
    if ($push.Symbols) {
        Write-Host ("  {0,-22} {1}  {2:N0} KB (symbols, pushed with it)" -f '', $push.Symbols.Name, [math]::Ceiling($push.Symbols.Length / 1KB))
    }
}

# dotnet nuget push takes the .snupkg next to a .nupkg along to nuget.org's symbol server
function Get-PushArguments([string]$package, [string]$key) {
    @('nuget', 'push', $package, '--api-key', $key, '--source', $Source, '--skip-duplicate')
}

if ($WhatIf) {
    $from = if ($env:NUGET_API_KEY) { 'from $env:NUGET_API_KEY' } else { 'from a hidden prompt' }
    Write-Host ""
    Write-Host "What if: the key would be read $from; these would run, each only after the one before succeeded:"
    foreach ($push in $pushes) {
        $quoted = Get-PushArguments $push.Package.FullName '********' | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
        Write-Host ('  dotnet ' + ($quoted -join ' '))
    }
    Write-Host ""
    Write-Host "Nothing was pushed (-WhatIf)."
    return
}

# --- the key, in memory only
$key = $env:NUGET_API_KEY
if (-not $key) {
    Write-Host ""
    $secure = Read-Host -AsSecureString "nuget.org API key (hidden; Enter alone stops)"
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { $key = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer); $secure.Dispose() }
}
if (-not $key) { Write-Host 'No key: nothing was pushed.'; exit 1 }

# --- the pushes, in order; the first failure stops the rest
$pushed = @()
try {
    foreach ($push in $pushes) {
        Write-Host ""
        Write-Host "--- dotnet nuget push $($push.Package.Name)"
        $arguments = Get-PushArguments $push.Package.FullName $key
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) {
            $done = if ($pushed.Count) { "pushed already: $($pushed -join ', ')" } else { 'nothing was pushed' }
            throw "dotnet nuget push $($push.Package.Name) failed ($LASTEXITCODE); $done. Fix it and run again: --skip-duplicate passes over what is there."
        }
        $pushed += $push.Id
    }
} finally {
    $key = $null
    $arguments = $null
}

Write-Host ""
Write-Host "Published ChipSharp $Version. nuget.org validates and indexes each package, which takes a few minutes:"
foreach ($id in $order) { Write-Host "  https://www.nuget.org/packages/$id/$Version" }
Write-Host ""
Write-Host "Then: dotnet tool install -g ChipSharp --prerelease   (or --version $Version)"
