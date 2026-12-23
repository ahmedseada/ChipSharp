# ChipSharp: rules for every Claude session

These are the owner's standing orders. They apply to every session and agent that works in this repository, on any
machine. They override summaries, briefs and older notes.

## Tests
1. **Never run the full suite** (`tools\test.ps1 -Full`), on any machine, for any reason.
2. **Never run whole areas or groups** as a "check everything" pass (backends, espidf, pico and so on), and never
   `-Area` with a chip name: it matches nearly every test.
3. **Run only tests that are new, changed, or in a merge conflict you resolved**, and only those classes
   (`CHIPSHARP_FILTER` with their class names).
4. **A piece that has tested itself gets no rerun at merge.** If no test changed and nothing conflicted, run nothing,
   not even targeted tests: build, and push.
5. **A wave's test set** writes the missing tests for the merged pieces and runs only those, plus the specific old tests
   it changes. It works on one fixed snapshot of main and never merges main again while it runs.
6. **Anything broader** runs only when the owner asks for it, after its cost has been stated.

## Image comparisons (byte-identical proofs)
- Each piece compares images once, at its end, sized to what its change can reach: an additive API needs about ten
  images (one or two per chip family), a code generator change one broad run, docs or check messages none.
- No repeat spot checks, and none at the merge.

## Always
- Only the coordinating session merges into and pushes `main`. Others push their own branches.
- The interpreter is frozen: Backend.Vm, Bytecode, Runtime.Vm, Live and BytecodeAbi stay as they are. New APIs are
  native-only.
- No hex in user-facing code: public APIs, examples and doc snippets use names.
- Targets are JSON with every fact's source cited. Every target and tool is covered by `chipsharp setup -t <target>`:
  portable archives pinned by SHA-256, never an installer that edits PATH.
- Never flash a board, never open a real serial or USB port, never commit secrets or real network credentials.
- MIT, BSD or Apache code may be ported with its copyright, licence and a THIRD-PARTY-NOTICES entry. GPL code: protocol
  facts only. An unclear licence: ask.

## Timing and profiling: dotnet-trace
- Measure the time of .NET work with Microsoft's dotnet-trace, not by guessing or stopwatch prints. Install it once if it
  is missing (`dotnet tool install --global dotnet-trace`; the owner allows fetching and installing it).
- Trace the product command itself: `dotnet-trace collect --format Speedscope -o <scratch>/<name>.nettrace -- dotnet
  <path>/chipsharp.dll build ...` (or chipsim, or a tool runner). For a slow test, trace the command it runs, or attach
  to the test host by name (`dotnet-trace collect -n testhost ...`) while it runs.
- Report timings from the trace: the wall time and `dotnet-trace report <file> topN -n 15` (inclusive and exclusive).
  Name the waits on outside programs (clang, Zig, SDCC, ESP-IDF's tools, QEMU, Renode), which a .NET trace shows only
  as waiting. A change made for speed gives a trace before and after.
- Traces stay in your scratch folder; never commit them (`*.nettrace`, `*.speedscope.json`, `*.chromium.json` are
  ignored). Tracing never widens the test rules above.
