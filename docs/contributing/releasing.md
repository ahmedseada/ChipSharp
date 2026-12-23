# Releasing

ChipSharp is published on nuget.org as three packages, with one version for all three:

| Package | Project | What it is |
|---|---|---|
| [`ChipSharp`](https://www.nuget.org/packages/ChipSharp) | `src/ChipSharp.Cli` | The `chipsharp` command, a .NET tool. It carries everything `chipsharp build` needs of its own: the target files (`targets/`), the chips' runtimes (their C, embedded in the runtime assemblies), the library substitutes (`ChipSharp.Library`) and `ChipSharp.Hardware`. No checkout of the repository is needed |
| [`ChipSharp.Hardware`](https://www.nuget.org/packages/ChipSharp.Hardware) | `src/ChipSharp.Hardware` | What a program references for the pins, timers and buses |
| [`ChipSharp.Components`](https://www.nuget.org/packages/ChipSharp.Components) | `src/ChipSharp.Components` | The parts' drivers; it depends on `ChipSharp.Hardware` of the same version |

Everything else (the other projects, the examples, the tests) is not packable: `Directory.Build.props` says so, and
also holds what the three packages share: the version, the authors and copyright, the Apache-2.0 license, the
project's URLs, the tags, the icon (`docs/assets/chipsharp-icon-128.png`), the release notes' link to
`CHANGELOG.md`, Source Link, symbols (`.snupkg`, for the two libraries; the tool keeps its `.pdb` files inside), and
`NOTICE` and `THIRD-PARTY-NOTICES.txt`, which go into every package. Each package's page on nuget.org is the
`README.md` next to its project. The examples and tests keep referencing the libraries as projects.

There are two ways to publish: from a PC with an API key (`tools\publish.ps1`), or through GitHub (the Release
workflow, with nuget.org's Trusted Publishing). Both pack with `tools\pack.ps1`.

## The version

- **`VersionPrefix` in `Directory.Build.props`** (`0.1.0`) is the next release's numbers: the one line a new version
  changes.
- **A build** of the repository is `0.1.0-dev`. **A local pack** (`tools\pack.ps1` without `-Version`,
  `tools\install-tool.ps1`) is `0.1.0-dev.<yyMMddHHmm>`, the time in UTC, so the newer pack is always the newer
  prerelease. The time is put in by the scripts rather than in every build: a version that changed every minute would
  rebuild every project each time.
- **A release** gives its version: `tools\pack.ps1 -Version 0.1.0`, `tools\publish.ps1 -Version ...`, or the
  Release workflow's input; its tag is `v0.1.0`. The packages' version never has a `+...` part.
- **`chipsharp --version`** prints it, with the commit the tool was built from: `chipsharp 0.1.0 (commit
  945006a)`. The commit comes from the assembly's informational version, which Source Link fills in.
- **Prereleases.** A version with a suffix (`0.2.0-preview.1`) is a prerelease, which `dotnet tool install` and
  `dotnet add package` take only with `--prerelease`. ChipSharp's releases so far are plain versions: under 1.0 the
  version itself says it is early, and the README says which boards have run on real hardware.
- **After a release**, raise `VersionPrefix` to the next one (`0.1.1`, or `0.2.0`), so later local packs sort above it.

## Before a release

1. **`CHANGELOG.md`**: a section `## <version> (<date>)`, a short summary, then the changes as bullets. The GitHub
   release takes its notes from it (`tools\github-release.ps1`).
2. **The package READMEs** (`src/ChipSharp.Cli/README.md`, `src/ChipSharp.Hardware/README.md`,
   `src/ChipSharp.Components/README.md`): every link a whole URL (nuget.org shows the README without the repository
   around it, so a relative link leads nowhere), the `PackageReference` lines showing the new version, and each sample
   still built by `chipsharp` for the board it names. `tools\pack.ps1` checks the links and, for a release, the
   version.
3. **The tests**: every piece in the release has run its own new and changed tests ([Tests](tests.md)), and the
   real-board tries pass. The full suite (`tools\test.ps1 -Full`) runs on the commit to release only if the owner asks
   for it, after its cost has been stated (the repository's CLAUDE.md). The Release workflow runs none (below).
4. **The tag**: the commit on `main`, tagged `v<version>` and pushed (`git tag v0.1.0`,
   `git push origin v0.1.0`).

## Pack: `tools\pack.ps1`

```powershell
powershell -ExecutionPolicy Bypass -File tools\pack.ps1                            # 0.1.0-dev.<time>
powershell -ExecutionPolicy Bypass -File tools\pack.ps1 -Version 0.1.0   # a release's packages
```

It empties `artifacts\nupkg` (or `-Output <folder>`), runs `dotnet pack -c Release` for `ChipSharp.Hardware`,
`ChipSharp.Components` and the tool, then opens each package and checks it: the id and version, the Apache-2.0
license, the icon, the readme (and that its links are whole URLs), `NOTICE` and `THIRD-PARTY-NOTICES.txt`, the authors,
the repository and commit; for the tool, that it is a .NET tool with every target file of the repository and the
assemblies `chipsharp build` loads; for the libraries, their `.dll`, its XML documentation and the `.snupkg`; for
`ChipSharp.Components`, its dependency on `ChipSharp.Hardware` of the same version. It lists each package's files and
ends with their sizes. A failed check fails the run.

To try the packages before publishing them, install the tool from the folder and build a new project against it:

```powershell
dotnet tool install ChipSharp --tool-path D:\try\tools --version 0.1.0 --add-source artifacts\nupkg
dotnet add package ChipSharp.Hardware --version 0.1.0 --source <the repository>\artifacts\nupkg
```

Set `NUGET_PACKAGES` to a folder of its own while doing so: NuGet keeps every package it restores in its cache by id
and version, and a local `0.1.0` kept there would be used later in place of the one on nuget.org.

## From a PC, with an API key: `tools\publish.ps1`

Once: on nuget.org, your name > **API Keys** > **Create**, with the scope **Push new packages and package versions**
(the first release creates the three ids) and the glob pattern `ChipSharp*`. A key lasts 30 days at most (nuget.org's
limit since August 2026): make one when releasing, not before. Never write it into a file, a script or a command line.

```powershell
powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -Version 0.1.0 -WhatIf   # see what it would do
powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -Version 0.1.0           # publish
```

- It runs `tools\pack.ps1 -Version ...` first (`-SkipPack` pushes what `artifacts\nupkg` holds), refuses a local
  `-dev.` version, and shows the packages it will push, their files and sizes.
- **The key**: `$env:NUGET_API_KEY` when set, else a hidden prompt (`Read-Host -AsSecureString`). It is kept in memory
  only, handed to `dotnet nuget push` (as its `--api-key` argument, for the push's duration) and forgotten; it is
  never shown, logged or stored. `-WhatIf` (or `-DryRun`) shows the push commands with the key masked and pushes
  nothing.
- **The pushes**: `dotnet nuget push` to `https://api.nuget.org/v3/index.json` with `--skip-duplicate`,
  `ChipSharp.Hardware` first, then `ChipSharp.Components`, then the tool; each library's `.snupkg` goes with its
  `.nupkg`. The first failure stops the rest; run it again once fixed, and the packages already there are passed over.
- At the end it prints the packages' pages on nuget.org. nuget.org validates and indexes a new package in a few
  minutes before `dotnet tool install` finds it.

Then make the GitHub release, with the version's CHANGELOG section as its notes and the packages attached (the GitHub
CLI, `gh auth login` once):

```powershell
powershell -ExecutionPolicy Bypass -File tools\github-release.ps1 -Version 0.1.0 -Packages artifacts\nupkg
```

## Through GitHub: the Release workflow

`.github/workflows/release.yml` runs by hand only: **Actions > Release > Run workflow**, with the version (no `v`).
On a Windows runner it checks out the tag `v<version>`, builds everything with warnings as errors, packs and checks
the three packages with `tools\pack.ps1 -Version <version>`, logs in to nuget.org through Trusted Publishing, pushes
the packages in the same order with `--skip-duplicate`, and makes the GitHub release with `tools\github-release.ps1`'s
notes and the packages attached. Pushing a tag alone publishes nothing.

Once, for it to publish:

- On nuget.org, your name > **Trusted Publishing** > a policy: repository owner `ahmedseada`, repository `ChipSharp`,
  workflow file `release.yml` (the file name only), no environment.
- On GitHub, the repository secret `NUGET_USER`: your nuget.org user name (the profile's name, not the e-mail address).

No API key is stored anywhere: the login step trades GitHub's token for a nuget.org key that lasts an hour.

**A brand-new package id.** nuget.org's
[Trusted Publishing page](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) says a policy applies to
the packages of its owner, and that its scopes decide whether it may publish new packages or only new versions of
existing ones, with a glob pattern for the ids: so a policy allowed to push new packages, with the glob `ChipSharp*`,
can create the three ids. This has not been tried here. The first release is pushed from a PC with a key anyway
(`tools\publish.ps1`), which creates the ids; later releases can go through the workflow.

**No tests in the workflow.** Every test that compiles a program needs LLVM (clang and ld.lld), and most also need
Zig, Node.js and its simulators, Espressif's LLVM and QEMU, Renode or SDCC, which a GitHub runner does not have; a
filtered run of the few that need none would prove little. The workflow's build compiles every project, example and
test with warnings as errors; the tests are each piece's own, and the full suite runs on the release's commit only if
the owner asks for it.

## Reserving the id prefix (optional)

nuget.org can reserve the prefix `ChipSharp.` for its owner: packages under it then show a verified check mark, and
nobody else can publish a new id that starts with it. Ask by e-mail to account@nuget.org, with the owner's nuget.org
name and the prefix ([ID prefix reservation](https://learn.microsoft.com/nuget/nuget-org/id-prefix-reservation)).
nuget.org asks that the prefix name its owner clearly and not be a common word; the packages' license expression
and embedded icon already follow its practices.
