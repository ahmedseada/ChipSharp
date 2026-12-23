# Tests to write: r/avr-last-two

Word for word from the implementing agent's report.

## TESTS TO WRITE
Programs are in `...\scratchpad\al\src\`, expected output in `...\al\ex\<name>\want.txt`.
1. Uno runs against .NET: `range.cs` (2 2 1 2 1 2 2 1), `late.cs` (-1 -1 -1 -1 0 0 0 0), `checked.cs`, `mix63.cs`, `mix310.cs`.
2. `AvrComparisons.Suspects`:
   - 0 in all bytes, or 0x80 on top with a sign, is a suspect.
   - Another constant byte, or no branch by order after it, is not.
   - A label in the middle still is.
3. `AvrComparisons.Faulty` and `Rewrite` on `ir/w.ll` (every operation, width and edge constant): the faulty names before, none after. This table is also the one to run at an LLVM upgrade, as the code reads LLVM's instruction names.
4. `AvrRotates.Suspects` and `Repair`:
   - An undefined `adc` becomes `rol`.
   - A real `x + (x & 0xFFFF)` stays.
   - A listing in another order gives null.
5. The same build twice with an empty build cache gives the same image. This guards against Zig's silent second print.
6. `"lostProducts": "ignore"` still prints the wrong numbers for `range`.
7. The three messages, word for word (`ClangToolchain.cs`).

I found no small C# program for the doubled half: six tries were right on the baseline. Use mix63, or a function from `bl-irgen.mjs`.

## Since then (the merged code wins)

- `ir/w.ll` is programs/comparisons-w.ll. The want.txt files are beside the programs where there were any.
- An ordinary case worth its own row: `(byte)(v > uint.MaxValue ? 1 : 2)` with a long gave 1 for 5.
