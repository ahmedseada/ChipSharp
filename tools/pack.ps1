# Packs ChipSharp's three NuGet packages into artifacts\nupkg and checks them: ChipSharp.Hardware, ChipSharp.Components
# and ChipSharp (the chipsharp tool). Each package's contents, its version, icon, readme, license and NOTICE, and the
# sizes are shown; a package that misses one fails the run.
#
#   powershell -ExecutionPolicy Bypass -File tools\pack.ps1                            a local pack: 0.1.0-dev.yyMMddHHmm
#   powershell -ExecutionPolicy Bypass -File tools\pack.ps1 -Version 0.1.0   a release's packages
#   ... -Output D:\feed                                                                 another folder (it is emptied first)
#
# The version: -Version, else Directory.Build.props' VersionPrefix with "-dev." and the time (UTC), so the newer of two
# local packs is the newer prerelease. tools\publish.ps1 runs this first; docs/contributing/releasing.md says the rest.
param(
    [string]$Version,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $Output) { $Output = Join-Path $repo 'artifacts\nupkg' }

# the packages, in the order they are pushed (a package before those that depend on it)
$packages = @(
    @{ Id = 'ChipSharp.Hardware'; Project = 'src\ChipSharp.Hardware\ChipSharp.Hardware.csproj'; Symbols = $true },
    @{ Id = 'ChipSharp.Components'; Project = 'src\ChipSharp.Components\ChipSharp.Components.csproj'; Symbols = $true },
    @{ Id = 'ChipSharp'; Project = 'src\ChipSharp.Cli\ChipSharp.Cli.csproj'; Symbols = $false }
)

# --- the version
if (-not $Version) {
    $props = [xml][IO.File]::ReadAllText((Join-Path $repo 'Directory.Build.props'))
    $prefix = @($props.Project.PropertyGroup | ForEach-Object { $_.VersionPrefix } | Where-Object { $_ })[0]
    if (-not $prefix) { throw 'Directory.Build.props has no VersionPrefix.' }
    $Version = "$prefix-dev.$((Get-Date).ToUniversalTime().ToString('yyMMddHHmm'))"
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z]+(\.[0-9A-Za-z-]+)*)?$') {
    throw "'$Version' is not a package version such as 0.1.0 or 0.2.0-preview.1 (no 'v', no '+...')."
}

# --- clean, then pack
if (Test-Path $Output) { Get-ChildItem $Output -File | Remove-Item -Force }
New-Item -ItemType Directory -Force $Output | Out-Null
Write-Host "Packing ChipSharp $Version into $Output"
foreach ($package in $packages) {
    Write-Host ""
    Write-Host "--- dotnet pack $($package.Project)"
    dotnet pack (Join-Path $repo $package.Project) -c Release -nologo -o $Output "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw "dotnet pack $($package.Project) failed ($LASTEXITCODE)." }
}

# --- check each package
Add-Type -AssemblyName System.IO.Compression.FileSystem
$problems = New-Object System.Collections.Generic.List[string]
$targetFiles = @(Get-ChildItem (Join-Path $repo 'targets') -Recurse -Filter *.json).Count

function Read-Entry($zip, [string]$name) {
    $entry = $zip.GetEntry($name)
    if (-not $entry) { return $null }
    $reader = New-Object IO.StreamReader($entry.Open())
    try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}

# one check of the package $id: "ok" or "FAIL" and what, a failure kept for the end
function Test-That([bool]$ok, [string]$what) {
    if ($ok) { Write-Host "  ok    $what" } else { Write-Host "  FAIL  $what"; $problems.Add("$id`: $what") }
}

$rows = @()
foreach ($package in $packages) {
    $id = $package.Id
    $file = Join-Path $Output "$id.$Version.nupkg"
    Write-Host ""
    Write-Host "=== $id $Version"
    if (-not (Test-Path $file)) { $problems.Add("$id`: $file was not made"); continue }
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $names = @($zip.Entries | ForEach-Object { $_.FullName })
        $nuspec = [xml](Read-Entry $zip "$id.nuspec")
        $meta = $nuspec.package.metadata
        Test-That ($meta.id -eq $id) "id $($meta.id)"
        Test-That ($meta.version -eq $Version) "version $($meta.version)"
        Test-That ($meta.license.'#text' -eq 'Apache-2.0' -and $meta.license.type -eq 'expression') "license $($meta.license.'#text')"
        Test-That ($meta.icon -eq 'icon.png' -and $names -contains 'icon.png') 'icon icon.png'
        Test-That ($meta.readme -eq 'README.md' -and $names -contains 'README.md') 'readme README.md'
        Test-That ($names -contains 'NOTICE') 'NOTICE'
        Test-That ($names -contains 'THIRD-PARTY-NOTICES.txt') 'THIRD-PARTY-NOTICES.txt'
        Test-That ($meta.authors -eq 'Ahmed Seada' -and $meta.copyright -eq 'Copyright 2026 Ahmed Seada') "authors and copyright"
        Test-That ($meta.repository.url -eq 'https://github.com/ahmedseada/ChipSharp' -and $meta.repository.commit) "repository and commit $($meta.repository.commit)"
        Test-That (-not [string]::IsNullOrWhiteSpace($meta.description)) 'description'

        # nuget.org shows the readme without the repository around it: every link and picture must be a whole URL
        $readme = Read-Entry $zip 'README.md'
        $relative = @([regex]::Matches($readme, '\]\((?!https?://|#|mailto:)([^)\s]+)') | ForEach-Object { $_.Groups[1].Value }) +
            @([regex]::Matches($readme, '(?:src|href)="(?!https?://|#)([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
        Test-That ($relative.Count -eq 0) "readme links are whole URLs$(if ($relative.Count) { ': not ' + ($relative -join ', ') })"
        # a release's readme shows its own version in the PackageReference it gives (a local pack's has the last release's)
        if ($Version -notmatch '-dev\.') {
            $shown = @([regex]::Matches($readme, 'Include="ChipSharp[.\w]*" Version="([^"]+)"') | ForEach-Object { $_.Groups[1].Value } |
                Where-Object { $_ -ne $Version })
            Test-That ($shown.Count -eq 0) "readme's PackageReference shows $Version$(if ($shown.Count) { ', not ' + ($shown -join ', ') })"
        }

        if ($id -eq 'ChipSharp') {
            $tool = 'tools/net10.0/any/'
            Test-That (@($meta.packageTypes.packageType | Where-Object { $_.name -eq 'DotnetTool' }).Count -eq 1) 'a .NET tool (DotnetTool)'
            Test-That ($names -contains "${tool}DotnetToolSettings.xml" -and $names -contains "${tool}chipsharp.dll") 'the command, chipsharp'
            $targets = @($names | Where-Object { $_ -like "${tool}targets/*.json" }).Count
            Test-That ($targets -eq $targetFiles) "the target files: $targets of the repository's $targetFiles"
            Test-That ($names -contains "${tool}setup/tools.json") 'the list of the tools chipsharp setup installs, setup/tools.json'
            foreach ($assembly in 'ChipSharp.Library.dll', 'ChipSharp.Hardware.dll', 'ChipSharp.Build.dll', 'System.IO.Ports.dll') {
                Test-That ($names -contains "$tool$assembly") $assembly
            }
        } else {
            Test-That ($names -contains "lib/net10.0/$id.dll" -and $names -contains "lib/net10.0/$id.xml") "lib/net10.0/$id.dll and its documentation"
            if ($id -eq 'ChipSharp.Components') {
                $dependency = @($meta.dependencies.group.dependency | Where-Object { $_.id -eq 'ChipSharp.Hardware' })
                Test-That ($dependency.Count -eq 1 -and $dependency[0].version -eq $Version) "depends on ChipSharp.Hardware $Version"
            }
        }

        $symbols = Join-Path $Output "$id.$Version.snupkg"
        if ($package.Symbols) { Test-That (Test-Path $symbols) "symbols $id.$Version.snupkg" }

        # the contents: every file, the target files and the serial port's native libraries counted rather than listed
        Write-Host "  contents:"
        $listed = $zip.Entries | Where-Object {
            $_.FullName -notmatch '^tools/net10\.0/any/(targets|runtimes)/' -and $_.FullName -notmatch '^(_rels/|package/|\[Content_Types\])'
        }
        foreach ($entry in $listed) { Write-Host ("    {0,10:N0}  {1}" -f $entry.Length, $entry.FullName) }
        foreach ($folder in 'targets', 'runtimes') {
            $inside = @($zip.Entries | Where-Object { $_.FullName -like "tools/net10.0/any/$folder/*" })
            if ($inside.Count) {
                $bytes = ($inside | Measure-Object -Property Length -Sum).Sum
                Write-Host ("    {0,10:N0}  tools/net10.0/any/$folder/ ({1} files)" -f $bytes, $inside.Count)
            }
        }
        $rows += [pscustomobject]@{
            Package = "$id.$Version.nupkg"
            Files = $zip.Entries.Count
            Size = '{0:N0} KB' -f [math]::Ceiling((Get-Item $file).Length / 1KB)
            Symbols = if (Test-Path $symbols) { '{0:N0} KB' -f [math]::Ceiling((Get-Item $symbols).Length / 1KB) } else { '-' }
        }
    } finally {
        $zip.Dispose()
    }
}

Write-Host ""
$rows | Format-Table -AutoSize | Out-Host
if ($problems.Count) {
    Write-Host "The packages are not right:"
    $problems | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host "ChipSharp $Version packed and checked: $Output"
