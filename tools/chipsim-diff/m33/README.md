# The Cortex-M33 differentials

chipsim's RP2350 (src/ChipSharp.Simulators/Rp2350 and its Cortex-M33 core in src/ChipSharp.Simulators/CortexM, ported
from rp2350js) checked against rp2350js itself, run under Node: the same inputs on both sides, and the state compared
after every step. These are the checks that proved the port in W6e (P3: the core, its FPU and coprocessors; P4 and P5:
the chip; [the contract](../../../docs/contributing/chipsim-rp2.md), "How each piece is proven"). Rerun them after any
change to the core, such as its move to src/ChipSharp.Simulators/CortexM/ to share it with the ARMv7-M boards. If every
run stays identical, the RP2350 still runs instruction for instruction as rp2350js runs it.

This is a dev tool, run by hand. Its C# runner is not in ChipSharp.slnx, and no test builds or runs it
(tools/test-map.json maps tools/chipsim-diff to no tests).

## What each differential checks

| Differential | Runs | Compared |
|---|---|---|
| `core` | Random Thumb-16 code in SRAM, with handler stubs and a vector table, from a random state: the registers, IPSR, CONTROL, stack pointers (8-aligned or not, and above 2^31, where rp2350js pads the frame), stack limits, IT state, FPSCR and the S registers. The PPB is set up through the core. Then a list of actions: steps, interrupt lines, PPB reads and writes over the bus (8, 16 and 32 bits) and through the core, run.mjs's moved PPB registers (in half of the cases), clock ticks, SysTick's frequency, wakes, resets, and executeInstructionsUpTo while the core sleeps. Modes: `random`, `it` (dense IT blocks), `exc` (dense exceptions), `ppb` (PPB traffic). A case stops at a Thumb-32 instruction, which `programs` covers. | After every step: r0 to r15, xPSR, PRIMASK, BASEPRI, FAULTMASK, CONTROL, MSP, PSP and their limits, the non-secure copies, FPSCR, cycles, the waiting, event and interrupt flags, the pending SVCall and fault, the mode, the current instruction's address, the secure state, and the clock's nanoseconds (as their bits). When they change: the S registers, each core's PPB state (NVIC, SCB, SysTick, MPU, SAU, the FPU's registers, the DCP and RCP state) and core 1's flags. Every bus access with its value, every log line, console.warn, breakpoint, BL, trace tag and exception message. The SRAM's hash at the end. |
| `units` | Timer32, Timer32PeriodicAlarm and the unimplemented peripheral (reads, writes, atomic writes), driven by random operations. | After each operation: the counter, the raw counter's bits, top, the mode, frequency, prescaler, the clock, the alarm and its firings, every log line. |
| `fpu-helpers` | fpu-helpers.ts: add, subtract, multiply, divide, the four fused multiply-add forms, square root, compare, checkInput and setFpscrNzcv; floatToBits, bitsToFloat and Math.fround. The operands are weighted to specials, subnormals, infinities, NaNs and rounding boundaries; the FPSCR is random, flush-to-zero included. The C# runner draws the same operands from the same seed. | Each result's 64 bits and the FPSCR. |
| `thumb32` | One Thumb-32 instruction per case, from a random state, in 17 groups: data processing, branches, MRS, MSR, barriers, LDM and STM, exclusives and table branches, LDRD and STRD, loads and stores, multiplies, the FPU (group 13), the coprocessors GPIOC, DCP and RCP (group 14), the rare ones (SG, TT, a 32-bit BFI or BFC, the RCP's count check: group 15), and any encoding. | Its return (the cycles), whether it threw, r0 to r15, the S registers, FPSCR, xPSR, CFSR, the pending fault, the secure state, both stack pointers, the masks, CONTROL and their non-secure copies, both cores' DCP and RCP state, BL taken, the hash and count of every write and of every warning, HFSR, FPCCR, FPCAR, the mode and the event flag. |
| `programs` | Random programs in RAM run through the core's executeInstruction: 7 instructions in 10 are Thumb-32, and setup.mjs's patched instructions come often, along with IT blocks, BX LR, POP into the PC, SVC and PUSH. Each starts from a random state with pending exceptions, NVIC priorities and lazy FP stacking on or off, so exceptions are taken and returned, with and without an FP frame. A PC that leaves the program is put back into it, the same way on both sides. | After every instruction, what `thumb32` compares, plus the cycles, the waiting flag, the current instruction's address, the breakpoints and trace tags (hashed), the pending SVCall, the NVIC's active and pending bits, and NMI, PendSV and SysTick pending. |
| `chip` | The recorded runs of tests/scenarios/rp2350 (98 runs from the tests, 17 from the docs). The chip runs from reset through Raspberry Pi's A2 boot ROM and the program, set up as run.mjs sets it up (its answered blocks, the PPB's moved registers, the pins' pulls, the temperature sensor; `--ms`, `--input`, `--send`, and `--adc` on the chip's own ADC), with both cores stepped as run.mjs steps them. Not attached: the I2C and SPI devices, the USB host, PSRAM and the pin devices. Their options are listed as "left out". | After every instruction of each core: r0 to r15, xPSR, the masks, CONTROL, MSP, PSP, FPSCR, the S registers, cycles, the waiting and event flags, the NVIC's pending, enabled and active bits, SysTick and PendSV pending, and every bus access with its value. Also the SIO's state (GPIO, the FIFOs, spinlocks, both cores' dividers and interpolators), and every log line, console.warn, pin and QSPI pin change, UART byte, baud rate, tick and wake. |
| `chip-programs` | Generated programs (js/chip-program.mjs), each core started at the image's own vector table without the boot ROM. They access the SIO's every register (word, halfword and byte), SRAM, the PSRAM window, the boot ROM, flash, the PPB and its non-secure alias, the blocks' atomic aliases and BOOTRAM. Seed 777 ends core 0's line on an invalid address (the chip's error). One run uses the chip's own step in place of run.mjs's loop. | As `chip`. |

### What "identical" covers

- `core`, `units`, `chip` and `chip-programs`: the two trace files are equal byte for byte, so every field listed above
  is equal at every step. A chip trace keeps every event in a running hash (FNV-1a) and writes a check line every
  10,000 snapshots, so a long run's file stays small.
- `fpu-helpers`, `thumb32` and `programs`: every word compared is equal. The C# runner does the comparing and counting,
  and scripts/diff.mjs checks the counts against what was asked, so a Node side that ran fewer cases fails rather than
  passes.
- "Identical" means the port behaves as rp2350js, quirks included (the contract's table lists those kept). It does not
  mean the port behaves as the silicon does.
- The core-level differentials run on fake chips: RAM, plus a word made from the address everywhere else. Only `chip`
  and `chip-programs` have the RP2350's memory map and blocks.
- `core --coverage` prints what the cases reached: instructions by class, exceptions taken and returned, faults, IT
  blocks, PPB accesses.

## Setting up

1. Install the .NET SDK on PATH and Node.js 22.
2. Get rp2350js: `cd tools/rp2350-sim && npm ci`. Its postinstall (setup.mjs) fetches rp2350js at the pinned commit by
   git and applies its six patches; npm installs esbuild and uf2. That is everything the tool needs: it keeps no copy of
   rp2350js and no node_modules of its own. You can also use another checkout's tools/rp2350-sim where `npm ci` has run,
   by passing `--rp2350-sim <that folder>` to the build script.
3. Build: `node tools/chipsim-diff/m33/scripts/build.mjs [--rp2350-sim <folder>]`. It checks that the folder's rp2350js
   is at the commit this repository's setup.mjs pins, with only setup.mjs's two files patched. Then it bundles
   js/entry.ts over that rp2350js with that folder's own esbuild into out/rp2350js-m33.mjs (git-ignored, never
   committed), and builds the C# runner (`dotnet build cs -c Release`, on src/ChipSharp.Simulators by relative path,
   with 0 warnings under the repository's Directory.Build.props). Rebuild after the core changes, or after `npm ci`.
4. For `chip` and `chip-programs`, the boot ROM: chipsim finds it as `chipsim rp2350` does, from the file
   `CHIPSHARP_RP2350_BOOTROM` names, or else from setup's `rp2350-bootrom` tool (`chipsharp setup -t rp2350-zero
   --with-emulators`). Its SHA-256 must be that of the copy rp2350js embeds, which is what the Node side runs. Never
   commit it.

## Running

`node tools/chipsim-diff/m33/scripts/diff.mjs <differential> [options]` prints a line for each run and a total, and
exits with 0 when every run is identical. Without a differential, it prints its options. `--jobs N` sets how many
programs run at once (3 by default; the two sides of a run go one after the other). `--keep` keeps every run's files in
out/runs/; a run that differs always keeps its files.

Small runs, with the times they took on a shared 4-core machine:

```
node tools/chipsim-diff/m33/scripts/diff.mjs core --count 200 --batches 10 --coverage   # 2,000 cases, 26 s
node tools/chipsim-diff/m33/scripts/diff.mjs core --mode exc --seed 200000 --batches 2   # also it, ppb; 6 s
node tools/chipsim-diff/m33/scripts/diff.mjs units --count 300                           # 1 s
node tools/chipsim-diff/m33/scripts/diff.mjs fpu-helpers --cases 100000 --seeds 1101     # 1 s
node tools/chipsim-diff/m33/scripts/diff.mjs thumb32 --cases 50000 --seeds 1201          # 5 s
node tools/chipsim-diff/m33/scripts/diff.mjs programs --programs 100 --seeds 1401        # 6 s
node tools/chipsim-diff/m33/scripts/diff.mjs chip 0003 0010 0020 0022 d001               # 12 s
node tools/chipsim-diff/m33/scripts/diff.mjs chip-programs                               # 15 s
```

`--full` runs a differential's full batch, the one W6e ran, with the time it took here, 3 at a time:

| Differential | `--full` | Time |
|---|---|---|
| `core` | 50 batches of 200 random cases from seed 100000, and 15 batches of 200 for each of it, exc and ppb from seed 200000: 19,000 cases, about 5 million steps | 3 min |
| `units` | 10 batches of 200 suites, seeds 1 to 10 | 3 s |
| `fpu-helpers` | 4 million cases for each of seeds 1101 to 1105 with `--max-opt=2`, and seed 1111 with `--jitless` | 32 s |
| `thumb32` | 250,000 cases for each of seeds 1201 to 1208; groups 13 (seeds 1211 to 1214), 14 (1221, 1222) and 15 (1231, 1232); 100,000 cases with `--jitless` (1241); then Node's default flags, classified (below): 1301 to 1304, 1311 to 1313 with the same 40 instructions over and over (so that V8 optimises them), and 1321, 1322 with 40 FPU instructions | 3.5 min |
| `programs` | 800 programs of up to 1,000 steps for each of seeds 1401 to 1406; then Node's default flags, classified: 1501 to 1503 | 1.5 min |
| `chip` | every recorded run with at most 2 million snapshots (the two cores' instructions together), then the runs that cap stopped again with 10 million | P5's first part: 13 min |
| `chip-programs` | seeds 12345, 777, 4242, 11, 22, 33, 44, 55 and 66 with 300,000 snapshots, and 4242 in the chip's own step with 400,000 | 51 s |

`node tools/chipsim-diff/m33/scripts/diff.mjs all` runs every full batch in turn, which takes an hour or more, most of
it `chip`'s.

### V8

The FPU's bits follow V8's unoptimised tiers (the interpreter, Sparkplug and Maglev), and the port gives those tiers'
bits. Run Node with `--max-opt=2` or `--jitless` for `fpu-helpers`, `thumb32` and `programs`; `--max-opt=2` is
diff.mjs's default for them (`--node "<flags>"` changes it, and `--node ""` gives Node's defaults). With Node's default
flags, TurboFan can inline rp2350js's floatToBits or bitsToFloat into fpuExecute, which shows two known differences
(the contract lists both, under "the differences that are left"):

- A move (VMOV, VLDR and VSTR, VLDM and VSTM, VPUSH and VPOP, VSEL, VCVT's bits) keeps a signalling NaN's bits, where
  every other tier sets its quiet bit.
- Hot fused multiply-add code returns the addend's NaN when the addend and the product are both NaN, where the other
  tiers return the product's.

`--classify` runs Node with its default flags and counts these apart. `thumb32 --classify` runs the same cases a second
time with `--max-opt=2`: a case that differs from the first run but matches the second is TurboFan's. `programs
--classify` classifies each program's first difference as one of the two, or as unexplained, and does not compare the
rest of that program. Only an unexplained difference fails. In the full batches, 2,369 of the 2.25 million Thumb-32
cases run with Node's default flags were TurboFan's, and 81 of the 2,400 programs had one as their first difference.
`core`, `units`, `chip` and `chip-programs` run Node with its default flags: they do not reach these cases.

## Reading a difference

A run that differs keeps its files in out/runs/<differential>/ and prints its first difference.

- `core` and `units`: diff.mjs prints the first line that differs, the case it is in (`CASE <seed>`; a units suite
  starts at `SUITE`), the two lines before it, and the first word of the line that differs. The trace's lines:
  - `S`: the state after a step: the cycles the step returned (`x` if it threw, `u` after executeInstructionsUpTo), r0
    to r15, then `x=` xPSR, `pm=` PRIMASK, `bp=` BASEPRI, `fm=` FAULTMASK, `ct=` CONTROL, `msp=`, `psp=`, `ml=` and
    `pl=` (the stack limits), `ns=` (the non-secure copies), `fp=` FPSCR, `cy=` cycles, `w=` waiting, `e=` event, `iu=`
    interrupts updated, `sv=` SVCall pending, `pf=` pending fault, `md=` mode, `br=` break rewind, `ci=` the current
    instruction's address, `sec=` secure, `t=` the clock's nanoseconds as bits.
  - `F`: the S registers' bits. `P0` and `P1`: each core's PPB. `C1`: core 1's flags.
  - `R8`, `R16`, `R32`, `W8`, `W16`, `W32`: a bus access, with its address and value. `U32` and `UW32`: an unaligned
    word access, which throws.
  - `L`: a log line. `CW`: console.warn. `X`: an exception's message. `T`: a trace tag. `B0` and `B1`: a breakpoint.
    `BL`: a BL taken. `VR`: a PPB read through the core. `M`: the SRAM's hash at the end.

  To look at one case alone, run `node js/core-gen.mjs <seed> 1 case.json <mode>`, then `node js/core.mjs case.json
  js.txt` and `dotnet cs/bin/Release/net10.0/m33diff.dll core case.json cs.txt` (from tools/chipsim-diff/m33).
- `fpu-helpers`: the C# runner prints up to 30 cases: the operation's number (in js/fpu-helpers.mjs's switch), the
  FPSCR, the operands' bits, and Node's and C#'s results.
- `thumb32`: up to 40 cases: the instruction's two halfwords, its address, and each field that differs by name, with
  Node's and C#'s words. Then the totals by the first halfword's top byte. Run the runner yourself with `-v` to see
  every case.
- `programs`: up to 30 programs' first difference: the address and the instruction, and up to 12 fields. After a
  difference, the C# side takes Node's PC, so one difference does not run on.
- `chip` and `chip-programs`: the first check line (`chk <snapshots> <events> <hash>`) or end line that differs bounds
  the first event that differs. diff.mjs then runs both sides again, writing in full the events from the last check that
  matched (`--from` and `--to`, by event number), and prints the first event that differs, the two before it, and its
  first word that differs. Event lines: `S0` and `S1` (a core's snapshot: its number, r0 to r15, `x=` xPSR, the masks,
  CONTROL, `msp=`, `psp=`, `fp=`, `s=` the S registers, `cyc=`, `w=`, `ev=`, `nv=` the NVIC, `b=` the bus accesses as
  `r4 <address> <value>` and so on), `sio`, `gpio`, `qspi`, `uart`, `baud`, `input`, `send`, `adc`, `tick`, `wake`,
  `log`, `console.warn`, `error`, `booted`, `breakpoint` and `end`.

The traces print numbers in hexadecimal: they are the bits the two sides compare.

## Running one side alone

From tools/chipsim-diff/m33, after the build:

| Node | C# |
|---|---|
| `node js/core-gen.mjs <seed> <count> <cases.json> [mode]`, then `node js/core.mjs <cases.json> <trace>` | `dotnet cs/bin/Release/net10.0/m33diff.dll core <cases.json> <trace>` |
| `node js/units.mjs gen <seed> <count> <ops.json>`, then `node js/units.mjs run <ops.json> <trace>` | `... m33diff.dll units <ops.json> <trace>` |
| `node --max-opt=2 js/fpu-helpers.mjs <cases> <seed> <results>` | `... m33diff.dll fpu-helpers <cases> <seed> <results>` |
| `node --max-opt=2 js/thumb32.mjs <cases> <seed> <file> [group]` (`PROGRAM=k` repeats k instructions) | `... m33diff.dll thumb32 <file> [<second run's file>] [-v]` |
| `node --max-opt=2 js/programs.mjs <programs> <steps> <seed> <file>` | `... m33diff.dll programs <file> [-c] [-v]` |
| `node js/chip.mjs <image.uf2> <trace> [options]` | `... m33diff.dll chip <image.uf2> <trace> [options]` |
| `node js/chip-program.mjs <out.uf2> <seed> [error] [launch]` | (the image, for `chip` with `--entry`) |

The chip's options, the same on both sides: `--entry` (start at the image's own vector table), `--mode inst|step`,
`--max <snapshots>`, `--ms <milliseconds>`, `--chk <snapshots between check lines>`, `--from <event>` and
`--to <event>` (write those events in full), `--input <pin>=high|low[@<ms>ms]`, `--send <port>=<text>[@<ms>ms]` and
`--adcset <input>=<reading>[@<ms>ms]`.

## Layout

- js/: the Node side. entry.ts is the bundle's entry: it exports what the scripts take from rp2350js. fake-chip.mjs
  is the fake chip that thumb32.mjs and programs.mjs share.
- cs/: the C# side, one runner (m33diff) with a command for each differential. FakeChipBase.cs gives the members of
  IRPChip that the fake chips leave out. HashChip.cs is fake-chip.mjs's chip.
- scripts/: build.mjs and diff.mjs.
- out/: the bundle and the runs' files (git-ignored).

The C# runner uses the port's public types (CortexM33Core, M33Registers, ExecuteThumb32, ExecuteFpu and FpuHelpers in
ChipSharp.Simulators.CortexM; RPPPB2350 and RP2350 in ChipSharp.Simulators.Rp2350; and the seams ICortexMChip, which
the RP2350's IM33Chip extends, and IRPChip), plus four members by reflection: CortexM33Core's Chip, to put the tracing
bus between the cores and the chip; RP2350SIO's two FIFOs; and FpuHelpers.JsFround. ChipDiff's TracingChip passes every
member of IM33Chip, ICortexMChip and IRPChip through to the chip. When the core moves or its seams change, change cs/
with it: its usings, these names, TracingChip, and FakeChipBase if IRPChip changes. The Node side and the cases stay as
they are.
