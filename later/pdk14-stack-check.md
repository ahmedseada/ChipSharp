# Tests to write: r/pdk14-stack-check

Word for word from the implementing agent's report.

## Tests
- **`Stm8StackCopyTests`: 28 passed, none skipped**, on the final code. The skipped test became two:
  - three recursions that fit, including four calls with a 20-byte struct;
  - five that are too deep, including your `Deep(2)` and `Deep(4)`. Each stops once, with six static bytes intact.
- One new test covers the C text of the check on the PFS154 and PFS173.
- **Not run:** I changed one expected line in `CCodeGeneratorTests` (the PDK14's check). I compared it with the generated C, but you allowed only one class.
- By reading, no other test should break. `samples/Fibonacci` and `StaticFields/Counters` still overflow on the PFS154, so its skip list holds.

## Since then (the merged code wins)

- All of this is in main. CCodeGeneratorTests was run by the reviewer afterwards: 38 passed. Nothing is left to write but, if wanted,
  the 164 recursions with static fields on the PFS154 and PFS173 as a longer run: 0 static bytes lost.
