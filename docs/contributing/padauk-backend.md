# ChipSharp's own Padauk back end (W6f): the contracts

For contributors. Padauk programs can be built two ways:

- **`own`**: ChipSharp's own code generator, assembler and linker. No SDCC.
- **`sdcc`**: today's route: TIR → the C back end → SDCC → `.ihx`. It stays exactly as it is: the same images, byte for
  byte.

This page fixes what the pieces of `own` agree on, so that they can be written apart. The study behind the choice
(an LLVM target, an own generator, or something in between) is summed up at the end.

## Status (2026-12-23)

**Built and the flash chips' default.** The pieces below are in, written apart against this page and then merged:

- `ChipSharp.Isa.Padauk`;
- `ChipSharp.Toolchain.Padauk`, the assembler, the linker and `PdkStackBound`;
- `ChipSharp.Backend.Padauk`;
- the runtime's assembly files.

**How it is proven** (each class below is in `tests/ChipSharp.Tests/Padauk/`):

- **The assembler:** it gives sdaspdk's words for every runtime file on the three cores (`PdkAssemblerOracleTests`).
- **Every TIR operation,** at 8, 16, 32 and 64 bits, against .NET (`PadaukOperationTests`).
- **The six examples** behave as their SDCC builds do in chipsim (`PadaukCodeGeneratorTests`).
- **23 samples,** on the PFS154 and the PFS173, print exactly what .NET prints (`PadaukBackendParityTests`).
- **The stack's bound** is never passed by chipsim's worst case, and equals it where an interrupt came.
- **The PFS154's conformance cases** run with the own back end.
- **The SDCC route's images** are unchanged.

What each back end takes on a chip of each core is in [Two back ends](../targets/pfs154.md#two-back-ends).

## The pieces and their names

| Piece | Project | Name a target gives it | What it does |
|---|---|---|---|
| The instruction set | `src/ChipSharp.Isa.Padauk` (new) | none | The PDK13, PDK14 and PDK15 cores: their opcodes, encode and decode. Moved out of chipsim's `Simulators/Pdk14/PdkCore.cs`, which then uses it. |
| The code generator | `src/ChipSharp.Backend.Padauk` (new) | backend `"padauk"` | TIR → one assembly file, `<Program>.s`. |
| The assembler and linker | `src/ChipSharp.Toolchain.Padauk` (new) | toolchain `"padauk"` | Every `.s` file of a build (the program's and the runtime's) → one image → `<Program>.ihx`, and the size report. |
| The runtime | `src/ChipSharp.Runtime.Pdk14`, `src/ChipSharp.Runtime.Padauk` | runtimes `"pdk14"`, `"padauk"` | The same `.s` files on both routes. Under toolchain `"padauk"`, new `.s` files take the place of the C files, which only SDCC can compile. |

## Choosing the back end

- **Per build:** `chipsharp build` and `chipsharp check` take `--backend own` or `--backend sdcc`, on a Padauk target
  only. On any other target the option is refused.
- **Per chip or board:** `"padauk": { "backend": "own" }` or `"sdcc"`.
  - **The flash chips' files say `own`:** PFS122, PFS154, PFS172, PFS173, and their boards by inheritance.
  - **The OTP chips' files say `sdcc`:** PMS150C, PMS150G, PMS152, PMS154C, PMS171B. A part written once cannot be
    written again, so SDCC stays their default until the new back end has been tried on real flash chips. On them,
    `own` is opt-in, per build or per board.
- **What the switch does:** one step at the start of a build or a check (`src/ChipSharp.Build/PadaukBackends.cs`):
  - For `own`, it sets the target's `"backend"` and `"toolchain"` to `"padauk"`.
  - For `sdcc`, it changes nothing.
  - So the files keep `"backend": "c"` and `"toolchain": "sdcc"`, and the SDCC route sees exactly the target it sees
    today.
- **The OTP check** (`OtpRunCheck`: the image runs 1 s in chipsim before any OTP write) applies to both back ends.

## What `own` refuses, for now

`chipsharp check` refuses these under `own`, and each message names `--backend sdcc`, which builds them as today:

- **Recursion**: a function that may call itself, through others or not.
- **A function's address** (a delegate is refused already; a function pointer is not reachable from C# today).
- **`float`**: `double` is refused on Padauk already.
- **`Registers.Write` to the stack pointer** (its address, 2, as a constant): the build proves the stack's depth from
  the program's words, which a program that moves sp itself would leave behind.

Both recursion and floats come after the new back end has run on real chips. Without recursion, the stack holds
only return addresses and the interrupt's saved registers. Its exact depth is then known at build time, so the build
checks it, and the code carries no stack check. The SDCC route keeps its run-time check (`CStackChecks`) exactly as
it is.

### What the stack's bound assumes

`PdkStackBound` reads the linked words and follows every call, skip and jump. It refuses what it cannot follow: sp
written from an unknown value, sp's bits changed, a loop that grows the stack, a function that returns with the stack
moved. Each refusal names `--backend sdcc`. It assumes three things that hold today:

- **Interrupts do not nest.** The core masks them during an interrupt, but an `Interrupts.Restore` inside an
  `[Interrupt]` method would let another one come.
- **A program does not move its own stack pointer.** `chipsharp check` refuses `Registers.Write` to sp's address (2)
  under own, naming `--backend sdcc`; a computed address is not known at the check, and is the one way left.
- **A `pcadd` table's entries take no stack** when they are not goto or ret k words. The Registers tables' entries are
  each an I/O access and a ret; `PadaukBackendParityTests` checks that shape, so a change that would break this fails
  there.

## The assembly language

It is the language the runtime's `.s` files are written in today, a small part of the ASxxxx assemblers' (SDCC's
`sdaspdk13/14/15`). The generator writes it, and the assembler reads it. Everything the runtime's 4,598 lines use is
in it:

- **Labels:**
  - `name:` is local to its file; `name::` is global.
  - `12345$` is a numeric local label. It is known between two ordinary labels (ASxxxx's rule).
- **Directives:**
  - `.module name`, `.globl name`;
  - `.area NAME` or `.area NAME (CODE)`;
  - `.ds n` (n bytes of RAM in a RAM area);
  - `.include "file"`: a file of the build, by name;
  - `.if expr`, `.ifdef SYM`, `.ifgt expr`, `.else`, `.endif`;
  - `.even`, for the generator: aligns the location counter to an even address.
- **Assignments:** `SYM = expr`, as the generated `padauk_io.inc` has them (`PDK_CORE = 14`, the I/O addresses).
- **Expressions:**
  - numbers in decimal, or in hex as `0x..`;
  - symbols, `+ - * / & | ^ << >> ~`, and parentheses;
  - `<` for an expression's low byte and `>` for its high byte, as in `#<label`.
- **Instructions:**
  - free-pdk's and sdaspdk's mnemonics, `mov.io`, `t0sn.io` and the like included, with `#k` immediates and
    `m.bit` / `io, #bit` forms;
  - only what the target's core has: the PDK13 has no `cneqsn` and no `swapc`; the PDK15 has no `xor io, a`;
  - `ldtabl` and `ldtabh` only on the PDK15.
- **Comments:** from `;` to the end of the line.
- **Predefined:** `PDK_CORE` (13, 14 or 15) comes from the generated `padauk_io.inc`. The assembler predefines
  nothing.

## The linker's layout

**ROM** is counted in words. The image's last 16 words are the chip's own (its calibration, checksum and options), so
a target's `"memory"` already leaves them out.

| Where | Area(s) | What |
|---|---|---|
| Word 0 | `RESET` | The startup's first words (at most 16), then padding to word 0x10 |
| Word 0x10 | `INTHEAD`, every `INTSRC` in link order, `INTTAIL` | The interrupt's code, right at its vector. A program with no interrupt has a single `reti` there |
| Then | `GSINIT`, `GSFINAL` | The start-up's steps: the variables' starting values, then the jump to the entry |
| Then | `CODE`, `CONST` | Everything else |

**RAM** is counted in bytes.

| Where | Area | What |
|---|---|---|
| Byte 0 | `PREG` | `p`, 2 bytes: the pseudo-register the runtime uses as SDCC does. Even, inside every core's `idxm` and bit-operation reach |
| From byte 2 | `DATA` | Every linked module's `.ds`, in link order: the program's frames and fields, the runtime's variables and parameter cells |
| After it | the stack | From the first even address after DATA to the end of RAM, growing up. The linker defines `__cs_stack_start`, which the startup writes to `sp` |

**Linking:**

- **Program first:** the program's file comes first, then the runtime's.
- **Libraries:** a file marked `Library` (`GeneratedFile.Library`) is linked only when it defines a symbol that a
  linked file uses, as SDCC's libraries are, so that a program carries only the runtime it calls.
- **Errors:** an undefined symbol is an error, and so is a symbol defined twice.
- **The size report:** the same lines as `SdccMap`'s:
  `program N words of M words (x%), RAM r bytes of R bytes (stack s bytes ...)`. With `own`, `s` is the build's
  computed bound.

## The assembler and linker

What they do where this page leaves room, or where sdaspdk differs (`PdkAssembler`, `PdkLinker`, `PadaukToolchain`):

- **Words, not bytes:** a label in program memory is a word address. `goto`, `call`, `#<label` and `#>label` give
  the same words as sdaspdk and sdldpdk, which count bytes and halve them.
- **Register names:** `sp` (0x02) and `f` (0x00) are sdaspdk's names of two I/O registers, as in `mov.io a, sp`.
- **Bits:** `m, #n` and `io, #n`, as sdaspdk writes them, or `m.n` and `io.n`.
- **Refused where sdaspdk is silent:**
  - an operand too wide for the core (sdaspdk cuts `mov.io 0x45` to 0x05);
  - an I/O address another file defines;
  - `<` or `>` of a plain number (sdaspdk doubles it).
- **`.ifdef`** sees only what is defined above it.
- **Areas:** PREG and DATA are RAM, every other area is program memory. `.ds` goes in RAM, instructions in program
  memory. An area the layout does not have is an error.
- **`.even`:** in DATA, the next byte is even and the linker puts that file's DATA at an even address.
- **The image:** words 1-15 after a short RESET are left out of the `.ihx`, as SDCC's linker leaves them.
- **The map:** `<Program>.pdkmap`, beside the `.ihx`, holds the files linked, each area's place and the symbols.
  `PadaukMemoryUse.Read` reads the size report back from it.

## Calling the runtime

The runtime's functions keep SDCC's pdk calling convention, so not a line of the runtime changes. The rules below are
protocol facts, checked against the runtime's own `.s` files (`pdk14_arguments.s`, `padauk_pin.s`, `padauk_console_text.s`,
`padauk_console.s`, `pdk14_startup.c`) and against what SDCC 4.6.0 writes for today's builds (`sdcc -mpdk14
--opt-code-size -S` of the C code generator's file, and of a file of calls of every shape). The code generator `padauk`
calls the runtime this way (`PadaukFunctionWriter.Calls.cs`), and the tests run the six examples both ways in chipsim.

**Names.** A runtime function's C name with a leading `_`: `ChipSharp.Runtime.PinToggle` is
`_ChipSharp_Runtime_PinToggle`. The same for `_chipsharp_entry` (the program's entry) and the interrupt handlers'
exported names (`_chipsharp_isr_irq6`).

**Sizes.** Each parameter and result has the size of its C type, which follows its TIR type, as in the C code
generator's declarations:

- bool and `i8`: 1 byte (a bool is 0 or 1);
- `i16`: 2; `i32`: 4 (a C# char or bool the hardware contract takes as `chipsharp_i32` is 4); `i64`: 8;
- `nint`, `ptr` and `ref`: 2, SDCC's generic pointer. RAM is its low byte, the high byte 0. Program memory has bit 15
  set and the word address below it: a string literal is a table of `ret k`, one word a byte, and its pointer is
  `#<(label)` and `#>(label + 0x8000)`.
- No struct or array is passed or returned.

**Byte order.** Little-endian everywhere: the low byte first, in cells and on the stack.

**A function that is not reentrant** takes its arguments in RAM cells:

- Argument n (from 1) goes into `_<Name>_PARM_<n>`, all its bytes, the low byte first. The caller writes the
  extension bytes too: a pin of one byte is written as 4 (the pin, then three zeros).
- The cells of different functions may be the same bytes (`padauk_console_text.s` gives five functions one place), so
  the caller writes them right before the call.

**A reentrant function** (`HardwareContract.Find(name).Reentrant`) takes its arguments on the stack:

- The caller pushes the last argument first, so the first is nearest the return address.
- Each argument is pushed low byte first, two bytes a `push af`. `push af` writes A at `[sp]` and FLAG at `[sp + 1]`,
  then adds 2 to `sp`, so the caller writes the second byte over FLAG's, through `p` and `idxm`:

  ```
  mov a, #0x04        ; the pin's low byte
  push af
  mov.io a, sp
  add a, #0xff
  mov p, a            ; p: the FLAG byte just pushed
  mov a, #0x00
  idxm p, a           ; byte 1
  push af             ; byte 2 (A is still 0)
  inc p
  inc p
  idxm p, a           ; byte 3
  call _ChipSharp_Runtime_PinToggle
  ```

- An argument of odd size takes a whole `push af`. A bool's second byte is FLAG's, which the function does not read.
- At the function's start its return address is at `sp - 2` and `sp - 1`, and the first argument's last byte at `sp - 3`.
  (`PinToggle` passes `sp - 5` to `pfs154_pin_of`, one call deeper.)

**Results:**

- 1 byte comes back in A.
- 2 bytes: the low byte in A, the high byte in `p` (the RAM byte at 0, `p`'s first byte).
- More than 2 bytes (an int, a long) go through RAM the caller gives. After every argument, the caller pushes the
  buffer's RAM address with one `push af` (the address, then FLAG's byte), so it is nearest the return address. The
  function writes the result there, low byte first. This is so for reentrant functions and the others alike; for a
  function that is not reentrant it is all that is on the stack, at `sp - 4` when it starts.
- The caller takes a result out of A and `p` before anything else, as popping changes A.

**Who pops:** the caller, after the call, all it pushed (the arguments and a result's address): a `pop af` for 2 bytes,
up to 6 bytes, else `mov.io a, sp`, `add a, #-n`, `mov.io sp, a`. The stack bound (`PdkStackBound`) follows both.

**What a call changes:** A, the flags, both bytes of `p`, and any cell of the runtime. The generator keeps nothing in
them across a call.

**The program's entry.** The startup pushes room for a 4-byte result and its address, then calls `_chipsharp_entry`,
as SDCC's `pdk14_startup.c` does. A `void` Main is `_chipsharp_entry` itself and writes no result; nothing reads it (SDCC's
entry writes a 0 there). A Main that returns an int gets a few words that write its result through that address.

**The interrupt handlers.** The runtime's interrupt entry (`pdk14_interrupt.s`) saves A, FLAG and both bytes of `p`, then
each source's part (`INTSRC`) `call`s the handler of its event, `_chipsharp_isr_<irq>`, which takes nothing, returns
nothing and ends with `ret`. When both the handlers' code and Main's call the arithmetic helpers, a handler saves and
puts back the low bytes of `__cs_x`, `__cs_y` and `__cs_t` that its helpers touch.

**The arithmetic helpers' cells.** The program's file defines `__cs_x`, `__cs_y` and `__cs_t` itself, each as wide as the
widest helper it calls (a helper of W bits touches only their low W / 8 bytes), so that `padauk_cs_cells.s`'s 24 bytes
are never linked; a program that calls no helper has none.

## The program's code

- **Values and frames:**
  - Values live in RAM cells. Padauk's instructions take a RAM byte as an operand, so every byte works as a register.
  - Each value is as wide as TIR's narrowing (`TirNarrowing`, `TirRangeAnalysis`) makes it: a pin is one byte.
  - Frames are static: each function has fixed cells. Two functions that can never be running at the same time share
    cells, which the whole program's call graph decides. Code an interrupt runs has cells of its own.
- **Calls between the program's functions:** the caller writes the arguments into the callee's parameter cells.
  Results come back in `a`, or in the callee's result cells.
- **Constants in ROM:** tables of `ret k`; on the PDK15, `ldtabl` and `ldtabh`.
- **Initial values:** GSINIT code writes the fields' starting values. The startup first clears the variables, from 2 to
  `__cs_stack_start`, as SDCC's start-up does; the stack needs no clearing.

## The runtime's new files (toolchain `"padauk"` only)

- **The startup**, replacing `pdk14_startup.c` and `padauk_startup.c`:
  - the RESET area;
  - `sp` from `__cs_stack_start`;
  - clearing the variables (not the stack);
  - the IHRC trim and `CLKMD`, easypdkprog's calibration marker, `ROP`, T16 at 1 µs and `PADIER`, as
    `padauk_startup.c` does them;
  - interrupts on;
  - `call _chipsharp_entry`;
  - the halt.
- **The C default stubs**, replacing the `pdk14_*.c` defaults.
- **Arithmetic helpers** for 16, 32 and 64 bits: multiply, divide and remainder (signed and unsigned), and shifts by
  a variable count.

## The arithmetic helpers

What the chips have no instruction for, the code generator calls (toolchain `"padauk"` only; the SDCC route never
links them). They are tested in chipsim on the PDK13, PDK14 and PDK15 against .NET (`PadaukHelperTests`).

**The cells** (`padauk_cs_cells.s`): `__cs_x`, `__cs_y` and `__cs_t`, 8 bytes each, the lowest byte first. Any helper
brings them: 24 bytes of RAM.

**A call:**

- The caller writes the operands into the low W/8 bytes of `__cs_x` and `__cs_y`, for a shift the count into `a`, then
  `call`s the helper.
- The result is in the low W/8 bytes of `__cs_x`. Its bytes above them are left as they were.
- Every helper changes `a`, the flags, both bytes of `p` and `__cs_t`. `__cs_y` is kept, but by `__cs_mul8` (it shifts
  `y` out), `__cs_divsW` and `__cs_modsW` (they leave `y`'s magnitude there).
- Two results come free: after `__cs_mulW` (W of 16, 32, 64), `__cs_t` holds the unsigned product's high W bits; after
  `__cs_divuW`, the remainder.
- They are not reentrant. Code an interrupt runs may call one only if it saves and restores the three cells, or if the
  program's other code never calls one. (`pdk14_interrupt.s` already saves `p`.)

**The helpers**, for W in 8, 16, 32 and 64:

| Helper | Result | The caller makes sure |
|---|---|---|
| `__cs_mulW` | x * y, the low W bits (signed and unsigned alike) | |
| `__cs_divuW`, `__cs_moduW` | x / y, x % y, unsigned | y is not 0 |
| `__cs_divsW`, `__cs_modsW` | x / y, x % y, signed, as .NET: the quotient rounds toward zero, the remainder takes the dividend's sign | y is not 0, and not -1 when x is the smallest value |
| `__cs_shlW` | x << a | 0 <= a < W |
| `__cs_shruW` | x >> a, a 0 in at the top | 0 <= a < W |
| `__cs_shrsW` | x >> a, the sign in at the top | 0 <= a < W |

**The stack** each takes, its return address included: 2 bytes, but `__cs_moduW` 4 and `__cs_divsW` and `__cs_modsW` 8.
The build's stack bound adds these at each call.

**The files.** Each is a library file, so a program links only what it calls:

- `padauk_cs_mulW.s`, `padauk_cs_shlW.s`, `padauk_cs_shruW.s` and `padauk_cs_shrsW.s`: one helper each.
- `padauk_cs_divuW.s`: `__cs_divuW` and `__cs_moduW`.
- `padauk_cs_divsW.s`: `__cs_divsW` and `__cs_modsW`, which call the unsigned file.

**Their words and their cycles** (the most, from the call to the return; the same on the three cores):

| W | mul | divu + modu | divs + mods (and divu's) | shl, shru | shrs |
|---|---|---|---|---|---|
| 8 | 11 words, 63 cycles | 24 words, 133 | 28, 164 | 7, 50 | 9, 64 |
| 16 | 19, 247 | 33, 352 | 32, 389 | 8, 113 | 10, 143 |
| 32 | 29, 745 | 51, 1078 | 40, 1127 | 10, 287 | 12, 349 |
| 64 | 49, 2509 | 87, 3682 | 56, 3755 | 14, 827 | 16, 953 |

**How they work.** Every one uses only instructions all three cores have, in short loops, since size matters more than
speed:

- A product: shift and add, a bit of x at a time.
- A quotient: long division, a bit at a time. The remainder's ninth byte, for the bit that a remainder above half of
  2^W carries out, is `p+1`.
- A signed one: the magnitudes' quotient or remainder, negated after. The sign waits on the stack meanwhile.
- A shift: one bit a step.

`dzsn` changes the flags, so no loop keeps a carry across its count.

## The missing console routines (both routes)

`WriteLineInt64`, `WriteInt64`, `WriteLineUInt64`, `WriteUInt64` and `WriteFloat32` (the last for SDCC builds only,
since `own` refuses floats). Each goes in a new library file, so that a program that does not call it links exactly
what it links today.

## How it is proven

SDCC's images cannot be byte-identical to another code generator's, so **behaviour is the gate**:

- **Every program the Padauk tests run, on both back ends in chipsim:** the six examples, the runtime tests'
  programs, the conformance samples and peripheral cases on the PFS154, and the PMS150C and PFS173 runs. The console
  text and the pin and timing traces must match.
- **Every TIR operation** at 8, 16, 32 and 64 bits runs in chipsim against .NET's own result, with edge and random
  operands.
- **The assembler:** every runtime `.s` file, on each core, gives the same words as `sdaspdk`. SDCC is only an oracle
  here; without it the test is skipped.
- **The SDCC route and every other chip:** the image comparison shows their images unchanged.

## Why not LLVM (the study, 2026-12-23)

- **No LLVM or GCC backend for Padauk exists**, in any fork.
- **LLVM removed PIC16**, an 8-bit accumulator target, as "incomplete and unmaintained". Its developers said LLVM
  cannot stop promoting memory to registers "without shutting down large parts of itself".
- **llvm-mos (6502)** needed:
  - a fork, since Clang has no out-of-tree targets;
  - four core people;
  - imaginary registers in RAM.

  Its code size against cc65 is mixed. A one-target release is 115 MB (Linux) and 208 MB (Windows).
- **The middle way** (LLVM's optimizer, then an own Padauk back end) needs the 860 MB LLVM on every Padauk user's PC,
  and still the same back end.

ChipSharp's own generator needs no new tool, and it reads TIR's narrowing directly. Padauk's memory operands suit a
simple allocator.
