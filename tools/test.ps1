# The tests' front door: builds ChipSharp (Release), picks the tests and runs them with dotnet test, showing the
# runner's lines as they come (PASS with its time, FAIL with the message, SKIP, HANG, the counts at the end).
#   powershell -ExecutionPolicy Bypass -File .\tools\test.ps1    the tests the changes need (-Changed, the default): the files
#                                          changed since this branch left main (committed or not) mapped to tests by
#                                          tools/test-map.json, and the smoke tests (under a minute)
#   ... -Base origin/main                  the changes since another branch or commit
#   ... -Area esp32c5,sdcc                 the tests whose group or name contains one of the texts (CHIPSHARP_FILTER's
#                                          "esp32c5|sdcc"; "il:" is the il group only); $env:CHIPSHARP_FILTER does the same
#   ... -Full                              every test: before merging into a main that has moved
#   ... --list                             the names of the tests it would run, one a line (nothing built or run)
#   ... --progress                         the progress line: a bar, the share done, tests a second, the time left, passed
#                                          and failed so far and the test running (in place on a terminal, a line a
#                                          minute when redirected)
#   ... --failures-only                    only the FAIL, HANG and SKIP lines and the summary (no PASS lines)
#   ... --failures-file test-output/fails.txt   the header, FAIL and HANG lines and the summary also go to the file, as
#                                          they happen (test-output/ is where runs write; git ignores it)
#   $env:CHIPSHARP_TIMEOUT = 300 ...       a test still running after this many seconds (default 900 here) is a HANG
#                                          line, and the run stops
#   ... -Explain                           how each changed file maps to tests, and the commands, without running them
#   ... -NoBuild                           runs the tests as last built
#   ... -Files a.cs,b.json                 as if these files had changed (with -Explain: to check the map)
#   ... -Configuration Debug               the tests of another configuration (Release by default)
# Every dotnet test honours the CHIPSHARP_ variables (tests/ChipSharp.Tests/Support/Runner/RunSettings.cs); test.ps1 only
# picks them and shows the lines. Exit code: the tests' (0 passed, 1 a test failed, 3 one hung) or the build's.
param(
    [switch]$Changed,
    [string]$Base = "main",
    [string[]]$Area,
    [string]$Filter,
    [switch]$Full,
    [switch]$List,
    [switch]$Progress,
    [switch]$FailuresOnly,
    [string]$FailuresFile,
    [switch]$Explain,
    [switch]$NoBuild,
    [string[]]$Files,
    [string]$Configuration = "Release",
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$tests = Join-Path $repo "tests\ChipSharp.Tests"
$defaultTimeout = 900

# the flags of the owner's other test runners (--list, --progress, ...) next to PowerShell's own (-List, -Progress, ...)
for ($i = 0; $i -lt $Rest.Count; $i++) {
    switch ($Rest[$i]) {
        "--list" { $List = $true }
        "--progress" { $Progress = $true }
        "--failures-only" { $FailuresOnly = $true }
        "--failures-file" { $i++; if ($i -ge $Rest.Count) { throw "--failures-file needs a file." }; $FailuresFile = $Rest[$i] }
        "--full" { $Full = $true }
        "--changed" { $Changed = $true }
        "--explain" { $Explain = $true }
        "--no-build" { $NoBuild = $true }
        default { throw "Unknown argument '$($Rest[$i])' (see the comment at the top of tools/test.ps1)." }
    }
}

function Split-Texts([string[]]$values) {
    @($values | ForEach-Object { $_ -split '[,|]' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

# texts once each, ignoring case, in their order
function Get-Unique([string[]]$values) {
    $seen = New-Object "Collections.Generic.HashSet[string]" ([StringComparer]::OrdinalIgnoreCase)
    @($values | Where-Object { $seen.Add($_) })
}

# --- the map: tools/test-map.json (whole-line // comments, which PowerShell 5.1's JSON reader does not take)
$mapText = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "test-map.json")) -replace '(?m)^\s*//.*$', ''
$map = $mapText | ConvertFrom-Json

# a path pattern as a regular expression: * within a name (the first one captured, {1}), ** any folders, ? one character
function ConvertTo-PathRegex([string]$glob) {
    $text = New-Object Text.StringBuilder '^'
    $captured = $false
    for ($i = 0; $i -lt $glob.Length; $i++) {
        $c = $glob[$i]
        if ($c -eq '*' -and $i + 1 -lt $glob.Length -and $glob[$i + 1] -eq '*') {
            $i++
            if ($i + 1 -lt $glob.Length -and $glob[$i + 1] -eq '/') { $i++; [void]$text.Append('(?:.*/)?') } else { [void]$text.Append('.*') }
        } elseif ($c -eq '*') {
            if ($captured) { [void]$text.Append('[^/]*') } else { [void]$text.Append('([^/]*)'); $captured = $true }
        } elseif ($c -eq '?') {
            [void]$text.Append('[^/]')
        } else {
            [void]$text.Append([regex]::Escape([string]$c))
        }
    }
    [void]$text.Append('$')
    New-Object regex ($text.ToString(), [Text.RegularExpressions.RegexOptions]::IgnoreCase)
}

$rules = @(foreach ($rule in $map.rules) {
    [pscustomobject]@{
        Patterns = @($rule.paths | ForEach-Object { ConvertTo-PathRegex $_ })
        Tests = @($rule.tests)
        Full = [bool]$rule.full
        Users = [bool]$rule.users
    }
})

# the test folders whose files name a type that a test file declares at its top level (the groups that use it)
function Get-Users([string]$path) {
    $file = Join-Path $repo $path
    if (-not (Test-Path $file)) { return @() }
    $types = @([regex]::Matches([IO.File]::ReadAllText($file),
            '(?m)^(?:(?:public|internal|file|sealed|static|abstract|partial|readonly|ref)\s+)*(?:class|record|struct|interface|enum)\s+([A-Za-z_]\w*)') |
        ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    if ($types.Count -eq 0) { return @() }
    $named = New-Object regex ('\b(?:' + (($types | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b')
    $own = [IO.Path]::GetFullPath($file)
    @(Get-ChildItem $tests -Recurse -Filter *.cs | Where-Object {
            $_.FullName -ne $own -and $_.FullName -notmatch '\\(bin|obj)\\' -and $_.Directory.FullName -ne $tests
        } | Where-Object { $named.IsMatch([IO.File]::ReadAllText($_.FullName)) } |
        ForEach-Object { $_.Directory.FullName.Substring($tests.Length + 1).Split('\')[0] } | Sort-Object -Unique |
        ForEach-Object { "$($_.ToLowerInvariant()):" })
}

# whether a rule matches the file
function Test-Rule([string]$path) {
    foreach ($rule in $rules) { foreach ($pattern in $rule.Patterns) { if ($pattern.IsMatch($path)) { return $true } } }
    $false
}

# what one file needs: the texts of the first rule that matches it, $null for every test
function Get-TestsFor([string]$path) {
    foreach ($rule in $rules) {
        foreach ($pattern in $rule.Patterns) {
            $match = $pattern.Match($path)
            if (-not $match.Success) { continue }
            if ($rule.Full) { return $null }
            $first = if ($match.Groups.Count -gt 1) { $match.Groups[1].Value } else { "" }
            # a group's text ("avr:") in lower case, as the tests' names write it
            $texts = @($rule.Tests | ForEach-Object { $t = $_.Replace("{1}", $first); if ($t.EndsWith(':')) { $t.ToLowerInvariant() } else { $t } })
            if ($rule.Users) { $texts += Get-Users $path }
            return , @(Get-Unique $texts)
        }
    }
    return $null
}

# --- which tests
$texts = $null          # $null: every test
$why = @()
if ($Full) {
    $why += "every test (-Full)"
} elseif ($Area -or $Filter) {
    $texts = Split-Texts (@($Area) + @($Filter))
    $why += "the tests named: $($texts -join ', ')"
} elseif ($env:CHIPSHARP_FILTER -and -not $Changed -and -not $Files) {
    $texts = Split-Texts @($env:CHIPSHARP_FILTER)
    $why += "CHIPSHARP_FILTER: $($texts -join ', ')"
} else {
    if ($Files) {
        $changedFiles = Split-Texts $Files
        $why += "the files given: $($changedFiles.Count)"
    } else {
        $mergeBase = git -C $repo merge-base $Base HEAD 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $mergeBase) { throw "No merge base of '$Base' and HEAD: name the base with -Base, or run -Full." }
        $changedFiles = @(
            git -C $repo -c core.safecrlf=false diff --name-only --no-renames $mergeBase HEAD
            git -C $repo -c core.safecrlf=false diff --name-only --no-renames HEAD
            git -C $repo ls-files --others --exclude-standard
        ) | Where-Object { $_ } | Sort-Object -Unique
        $why += "the files changed since $Base (merge base $($mergeBase.Substring(0, 7)), committed or not): $(@($changedFiles).Count)"
    }
    $texts = @($map.smoke)
    foreach ($path in $changedFiles) {
        $path = $path.Replace('\', '/')
        $needs = Get-TestsFor $path
        if ($null -eq $needs) {
            $why += "  $path  ->  every test$(if (-not (Test-Rule $path)) { ' (no rule matches)' })"
            $texts = $null
        } else {
            $why += "  $path  ->  $(if ($needs.Count) { $needs -join ', ' } else { 'no tests of its own' })"
            if ($null -ne $texts) { $texts += $needs }
        }
    }
    if ($null -ne $texts) {
        $texts = @(Get-Unique $texts)
        $why += "  and the smoke tests: $($map.smoke -join ', ')"
    }
}
$filterText = if ($null -eq $texts) { $null } else { $texts -join '|' }

$timeout = if ($env:CHIPSHARP_TIMEOUT) { $env:CHIPSHARP_TIMEOUT } else { "$defaultTimeout" }
$testArguments = @("test", $tests, "-c", $Configuration, "--no-build")
if ($List) { $testArguments += "--list-tests" }
$shown = if ($null -eq $filterText) { "" } else { "`$env:CHIPSHARP_FILTER = `"$filterText`"; " }

$why | ForEach-Object { Write-Host $_ }
if ($null -eq $filterText) { Write-Host "every test" } else { Write-Host "CHIPSHARP_FILTER=$filterText" }
if (-not $NoBuild -and -not $List) { Write-Host "> dotnet build `"$repo\ChipSharp.slnx`" -c $Configuration -nologo -v q -nodeReuse:false" }
Write-Host "> $shown`$env:CHIPSHARP_TIMEOUT = $timeout; dotnet $($testArguments -join ' ')"
if ($Explain) { exit 0 }

# --- build
if (-not $NoBuild -and -not $List) {
    dotnet build (Join-Path $repo "ChipSharp.slnx") -c $Configuration -nologo -v q -nodeReuse:false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# --- run: dotnet test with the settings, its lines through a named pipe (dotnet test keeps the tests' console to itself)
$output = Join-Path $repo "test-output"
New-Item -ItemType Directory -Force $output | Out-Null
$pipeName = "chipsharp-tests-" + [guid]::NewGuid().ToString("N")
# dotnet test's own output goes to a file of this run's (a program a test leaves running keeps no pipe of ours open),
# kept as test-output\dotnet-test.log at the end
$runLog = Join-Path ([IO.Path]::GetTempPath()) "chipsharp-dotnet-test-$([guid]::NewGuid().ToString('N')).log"
$dotnetLine = ($testArguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + $_.Replace('"', '\"') + '"' } else { $_ } }) -join ' '
$start = New-Object Diagnostics.ProcessStartInfo "cmd.exe"
$start.Arguments = "/d /s /c `"dotnet $dotnetLine > `"$runLog`" 2>&1`""
$start.UseShellExecute = $false
$start.WorkingDirectory = $repo
$variables = @{
    CHIPSHARP_FILTER = $filterText
    CHIPSHARP_TEST_PIPE = $pipeName
    CHIPSHARP_TIMEOUT = $timeout
    CHIPSHARP_TEST_PROGRESS = if ($Progress) { "1" } else { $null }
    CHIPSHARP_TEST_FAILURES_ONLY = if ($FailuresOnly) { "1" } else { $null }
    CHIPSHARP_TEST_FAILURES_FILE = if (-not $FailuresFile) { $null } elseif ([IO.Path]::IsPathRooted($FailuresFile)) { $FailuresFile } else {
        [IO.Path]::GetFullPath((Join-Path (Get-Location) $FailuresFile)) }
    CHIPSHARP_TEST_LIST = if ($List) { "1" } else { $null }
}
foreach ($name in $variables.Keys) {
    if ($null -eq $variables[$name]) { $start.EnvironmentVariables.Remove($name) } else { $start.EnvironmentVariables[$name] = $variables[$name] }
}

$interactive = -not [Console]::IsErrorRedirected
$width = 120
try { if ($interactive) { $width = [Math]::Max(40, [Console]::BufferWidth - 1) } } catch { }
$script:bar = ""
$script:lastBarLine = [DateTime]::MinValue
function Hide-Bar { if ($script:bar) { [Console]::Error.Write("`r" + (' ' * $width) + "`r") } }
function Show-Bar { if ($script:bar) { [Console]::Error.Write($script:bar) } }

$exitCode = $null
$count = 0
$process = [Diagnostics.Process]::Start($start)
while ($true) {
    $server = New-Object IO.Pipes.NamedPipeServerStream ($pipeName, [IO.Pipes.PipeDirection]::In, 1,
        [IO.Pipes.PipeTransmissionMode]::Byte, [IO.Pipes.PipeOptions]::Asynchronous)
    $connect = $server.WaitForConnectionAsync()
    while (-not $connect.Wait(500) -and -not $process.HasExited) { }
    if (-not $connect.IsCompleted) { $server.Dispose(); break }
    $reader = New-Object IO.StreamReader ($server, (New-Object Text.UTF8Encoding $false))
    while ($null -ne ($record = $reader.ReadLine())) {
        if ($record.Length -eq 0) { continue }
        $text = $record.Substring(1)
        switch ($record[0]) {
            'L' {
                if ($interactive) { Hide-Bar }
                [Console]::Out.WriteLine($text)
                if ($interactive) { Show-Bar }
                $count++
            }
            'P' {
                if ($interactive) {
                    Hide-Bar
                    $script:bar = "`r" + $(if ($text.Length -gt $width) { $text.Substring(0, $width) } else { $text })
                    Show-Bar
                } elseif ((Get-Date) - $script:lastBarLine -ge [TimeSpan]::FromMinutes(1)) {
                    [Console]::Error.WriteLine($text)
                    $script:lastBarLine = Get-Date
                }
            }
            'X' { $exitCode = [int]$text }
        }
    }
    $reader.Dispose()
    if ($process.HasExited) { break }
}
if ($interactive) { Hide-Bar }
$process.WaitForExit()
$dotnetText = ""
try {
    $file = New-Object IO.FileStream ($runLog, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try { $dotnetText = (New-Object IO.StreamReader ($file)).ReadToEnd() } finally { $file.Dispose() }
} catch { $dotnetText = "(dotnet test's output: $($_.Exception.Message))" }
$log = Join-Path $output "dotnet-test.log"
try { [IO.File]::WriteAllText($log, $dotnetText); Remove-Item $runLog -ErrorAction SilentlyContinue } catch { $log = $runLog }
function Show-DotnetTail { $dotnetText.TrimEnd() -split "`r?`n" | Select-Object -Last 30 | ForEach-Object { Write-Host "  $_" } }

if ($List) {
    Write-Host "$count tests"
    exit $process.ExitCode
}
if ($null -eq $exitCode) {
    # the tests did not get to their end (no tests found, the test process crashed, ...): dotnet test says why
    Write-Host "The tests did not report their end; dotnet test's output ($log):"
    Show-DotnetTail
    exit $(if ($process.ExitCode -ne 0) { $process.ExitCode } else { 1 })
}
if ($exitCode -eq 0 -and $process.ExitCode -ne 0) {
    Write-Host "dotnet test failed after the tests ($log):"
    Show-DotnetTail
    exit $process.ExitCode
}
exit $exitCode
