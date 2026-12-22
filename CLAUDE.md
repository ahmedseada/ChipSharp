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
