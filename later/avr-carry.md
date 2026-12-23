# Tests to write: r/avr-carry

Word for word from the implementing agent's report.

## TESTS TO WRITE
- **Uno against .NET:** `src\third5.cs`, `src\carry2.cs`, `src\mix0.cs`, `mix5.cs`, `mix8.cs`, `src\shp191.cs`; `third5` on the ATtiny85 too.
- **`AvrCarries`, on text:** both forms; the carry kept across a far access (`in r0, 63` to `out 63, r0`); `rol; clr; rol` left alone; a pair split by a label left alone; mixed ways give no repair.
- **The build step:** `ir\tm.ll` with LLVM's passes off is compiled without tail merging and is right.
- **`AvrOperands`, on text:** `op\many.s` repaired; `op\far.s`, `op\skip.s` and `op\movw.s` refused, with the line and the method.
- **When the open faults are fixed:** `src\mix63.cs`, `src\mix310.cs`.
- **Existing tests:** by reading, none breaks.

## Since then (the merged code wins)

- "When the open faults are fixed": they are, by r/avr-last-two; mix63 and mix310 are right now.
- Paths: src\, ir\ and op\ mean programs/ here.
