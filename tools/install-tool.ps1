# Packs the chipsharp command as a .NET tool and installs it for the current user, so `chipsharp` works in any folder.
# Run it again after changing ChipSharp: it packs the current code and replaces the installed tool.
# Usage:  powershell -ExecutionPolicy Bypass -File .\tools\install-tool.ps1
# Remove: dotnet tool uninstall --global ChipSharp
# (The released tool comes from nuget.org instead: dotnet tool install -g ChipSharp --prerelease.)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$packages = Join-Path $repo "artifacts\nupkg"

# a local pack's version, as tools\pack.ps1 makes it: Directory.Build.props' VersionPrefix, "-dev." and the time (UTC)
$props = [xml][IO.File]::ReadAllText((Join-Path $repo "Directory.Build.props"))
$prefix = @($props.Project.PropertyGroup | ForEach-Object { $_.VersionPrefix } | Where-Object { $_ })[0]
$version = "$prefix-dev.$((Get-Date).ToUniversalTime().ToString('yyMMddHHmm'))"

dotnet pack (Join-Path $repo "src\ChipSharp.Cli") -c Release -nologo "-p:Version=$version"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# take the installed one away first and install this exact version from the local folder (a release on nuget.org
# would otherwise be the newer one)
if (dotnet tool list --global | Select-String -Pattern "^chipsharp\s" -Quiet) {
    dotnet tool uninstall --global ChipSharp | Out-Null
}
dotnet tool install --global ChipSharp --version $version --add-source $packages --ignore-failed-sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "Installed chipsharp ${version}: try  chipsharp targets list"
Write-Host "(If the command isn't found, open a new terminal: the .NET tools folder joins the PATH there.)"
