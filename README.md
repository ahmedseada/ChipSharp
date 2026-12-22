# Tests to write: lists, programs and harness

A carrier branch: never merge it into main. `LISTS.md` has the implementing agents' lists word for word. `programs/` has the
C# they name, `harness/` the scripts that made the proofs (with placeholders where they had paths of the PC they ran on;
they are to read, not to run as they are). In the lists, `src\`, `probe\` and scratch paths mean the files below.

## Corrections since the lists were written (the merged code wins)

- **The size limit of structs in memory MOVES.** r/memcpy-256 is running: 1 KB becomes 128 bytes on every chip but the AVR
  (32 bytes there, unchanged). So leave out for now, or write last: big-copy-memcpy's "1024 bytes goes by address, one of 1023
  does not", and any `.ll` text of a chip other than an AVR with a struct of 128 bytes to 1 KB. Runs against .NET stay right.
- **stack-check-first** is older than the struct work. No longer true: "Struct of 256 bytes or more by value: check first, then
  the `slots:` block" on an AVR, and `.frame` for a function that copies big structs (LlvmStackChecks' remarks say what holds).
  Arrays are as the list says. In its simulator runs, big structs by value may lose 4 to 20 bytes below the stack before the
  stop on the Pico and ESP32 (docs/language/memory.md): test arrays for "intact" there.
- **Structs/Large on the Uno**: 155 bytes of stack and 5.1 KB of flash since struct-copy-barrier. "Under 200 bytes" and "under
  6 KB" hold.
- **volatile-order**: its two changed classes, LlvmMemoryTests and PadaukCoreAssemblyTests, were run after the change: 96 passed.
  Every volatile access has a fence in the `.ll` now, struct copies from shared memory have two.
- **avr-old-workarounds**: leave out "When the open faults are fixed" (carry2, ldi and cpi on r0 to r15): r/avr-carry has them.
- **avr-r0-product**: "without the coalescer still loses a product" is repaired since 3c4f2f1c, no error (shp310).
- **spi-frames-api**: BusLibraryTests and the Spi line in Analysis/WholeProgram.cs are the old tests it breaks.
- **Packs B, C, D, E2**: main has no test that names their parts, but for ModbusMaster (UartPollingSimulatorTests,
  UartLineSimulatorTests). Rules in tools/test-map.json, LiveExamples.NativeOnly and the RP2350 twins may be there already.
  Modbus: the quiet counts from the end of the stop bit (at least 38.5 bits at 19200 baud).
  Tests of pack A exist (PackAPartsLogicTests, PackAPartsProgramTests), so its list is not here.
- The simulators' options in the lists are run.mjs's; most devices are in chipsim too, with the same names.

## programs/

| File | For | Right answer |
|---|---|---|
| avr-struct-*.cs | AVR struct fix: red6, args (8 parts), trap (parts P1 to P8), calls through addresses (TIR), Pro Micro, ATtiny85 | .NET's |
| avr-struct-remote-check.cs | the same, written by the reviewer: 4 of 7 lines wrong before | .NET's |
| r0-*.cs | avr-r0-product; r0-24-byte-struct.cs printed 1616315698 before | .NET's (1616315266) |
| avr-old-*.cs | late1 (47609712495669 for 19509 before), rec1 (59 lines), shp38, shp354, shp310 | .NET's |
| stack-check-valover.cs, structs-large-static-below.cs | stack checks; the second has a static below the stack, 700-byte structs | 41 and end; .NET's |
| stm8-canary2.cs | stm8-stack-copy | the sizes in the list |
| big-copy-remote-check.cs | big-copy-memcpy; needs 16 KB of stack, so ESP32-C3 and not the Pico | .NET's |
| struct-copy-every.cs, harness/every.mjs | struct-copy-barrier: every.mjs writes one program for each shape | 0 wrong rounds |
| volatile-11-11-11-11.cs, volatile-vorder.cs | volatile-order | 11 11 11 11 end; 0 wrong rounds |

args, trap, deep and vorder may take their size or shape from a constant or a symbol at the top: read them first.
