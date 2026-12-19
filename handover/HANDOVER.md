# Handover: ChipSharp and PdkSharp, from the laptop session (2026-12-19)

Written by the laptop's Claude session for the other account's session, so it can carry on. It replaces the desktop's
HANDOVER.md of 2026-12-11 (ChipSharp main 52b603a, sent as a zip). Everything below is on GitHub, pushed.

- ChipSharp (Apache-2.0, public): https://github.com/ahmedseada/ChipSharp, **main 0bc4e040**
- PdkSharp (GPL-3.0, public): https://github.com/ahmedseada/PdkSharp, **main 68f0744** (the Padauk programmer firmware,
  renamed from padauk-programmer and published on 2026-12-11; it expects ChipSharp at `..\ChipSharp`)
- This branch, `handover/laptop-2026-12-19`, is main 0bc4e040 plus this `handover/` folder. Work from main; don't merge
  this branch (the folder is notes for you, not part of ChipSharp).

Files here:
- `HANDOVER.md`: this file.
- `padauk-cores-handoff.md`: the research for the next Padauk cores (PDK13 with the tiny PMS150C, PDK15 with the
  PFS173): ON HOLD, read it only when the owner restarts that work.
- `padauk-cores-programs.md`: that research's scratch programs (the two proposed tiny examples among them), its stack
  meter and the reference image hashes.

## 1. Who coordinates

- 2026-12-11 the owner moved the work to the laptop: "you will merge to main and do all the work I've moved from the
  other pc", and "you have the permission". The laptop session merged and pushed main from then on.
- 2026-12-19 the owner asked for this handover "so the other account session can continue". So you take over again:
  you merge and push main, run the agents, and keep PdkSharp in step. The laptop session stops here.

## 2. How the owner wants the work done

You had these rules as memories before the move; they still hold.

Talking to the owner:
- Plain words, short sentences, lists. The owner is a .NET developer, not a deep systems person: exact copy-paste
  steps, every command checked before giving it.
- A question ("What about X?") gets an answer and a verdict, not a plan change. Act only on a clear yes.
- No unrequested side work: propose extras in one line and wait. Keep small requests small and fast.
- No plan documents: plans go in chat as a table. Pages and previews are plain local .html files, never published
  Artifacts.
- Don't make the owner a bottleneck for routine work ("don't wait on me"). A clear bug found in an area you were asked
  to work on gets fixed at once; say so in the report.
- Reports: what finished and what started, in a line or two; end with what the owner must restart.

Safety:
- Never flash a board or open a real serial port: only the owner does. A chip stays "not yet tried on a real board"
  until the owner runs it.
- Never run installers that edit PATH (SDCC's NSIS installer replaced the owner's user PATH on 2026-11-28). Portable
  archives only, SHA-256 checked against the published digest. `chipsharp setup` is the way to get SDCC and
  easypdkprog; run it in the owner's own terminal, as files it writes under %LOCALAPPDATA% from an app's shell can stay
  private to that app.
- Never commit secrets. Never ask for the NuGet key in chat: the owner types it at the hidden prompt of
  `tools\publish.ps1`.

ChipSharp's rules:
- Targets are data: JSON, arch -> chip -> board. C# semantics never change per target; a missing capability is a
  software lowering or a clear `chipsharp check` error.
- Hardware API names: no "Set" prefix, plain names (Pin, not Gpio), heap-free. ChipSharp.Hardware holds chip features
  only; part drivers go in ChipSharp.Components.
- The interpreter is frozen: no changes to Backend.Vm, Bytecode, Runtime.Vm, Live or BytecodeAbi, no ABI bump.
- House style: every fact in chip and board JSON cites its source; each C/.s file cites the sections it relies on;
  docs in plain words; CHANGELOG lines under "## 0.3.0 (unreleased)". The README status list, docs/index.md and
  docs/targets/index.md are edited by the coordinator at merge.

Tests and proofs:
- `tools\test.ps1 -Area <classes or groups>` only, never `-Full`. `tools/test-map.json` needs a rule for every new
  folder: TestMapTests scans the disk, so stale bin/obj-only folders left after a move break it; delete them.
- Programs that don't use a new feature must build to the same image. Prove it: build the examples and an empty Main
  with main's CLI and the branch's (`--no-cache`), compare SHA-256. For Padauk: all six -bare boards, the five
  examples/padauk-* and an empty Main (hashes in `padauk-cores-programs.md`).
- Example READMEs' size tables are held to real builds by tests: recompute after a merge, never pick a side.

Agents and git:
- Agents: model opus, effort xhigh. A preparer writes a handoff first for shared research; then implementers, about 3
  at once, each in its own git worktree and branch from origin/main, absolute paths in every file write (relative
  paths have written into the main checkout), `npm ci` in the worktree's own tools/*-sim (never a link to another
  checkout's).
- Agents commit only on their branch and never merge or push main. The coordinator merges, runs ONE combined targeted
  run over what the branches touched (skip it when the merged tree equals the tested tree), pushes main and the
  branches.
- Remove a worktree only after its branch merged with no conflicts and was pushed; check it for junctions first
  (deleting through a junction once emptied the main checkout's simulator installs).
- Commit messages: a descriptive subject in the repo's style, a body with what and why, ending with the
  Co-Authored-By line from your session's attribution rules. In Windows PowerShell 5.1 write the message to a file
  and use `git commit -F <file>`: multi-line `-m` and piped here-strings garble it.

## 3. What the laptop did (2026-12-11), all merged into ChipSharp main and pushed

The owner first corrected the old handover: "on hold" meant only the programmer firmware on other host boards (Uno,
Nano, Pico RP2040, RP2350, ESP32-S3, C5, C6), not new Padauk chips. Then they chose: extract a shared PDK14 layer
first, then ONE example folder per example, built for every chip.

| main | What |
|---|---|
| f4791db9 | `chipsharp setup` fix: 7-Zip's self-extracting download keeps its `.exe` name (7zr only finds the archive inside an .exe), so `chipsharp setup -t pfs154-bare` works; setup tests no longer break on quoted paths |
| 6e658e17 | The shared Padauk layer: `src/ChipSharp.Runtime.Padauk` (runtime "padauk"), registers from the chip's target JSON, start-up switches as data (`"padauk": {"factoryIhrcTrim": "0x7ed"}` on flash chips, `"rop"`), chipsim's `Pdk14Chip` + `Pdk14ChipModel` + `Models/<Chip>Model.cs`, the PFS154's limit at its 2016 usable words. PFS154 images byte-identical |
| 22be37ba | PFS172 and PFS122 (flash). easypdkprog 1.3 has no PFS122: it is written as "PFS172" (the owner's decision; check on a real chip later) |
| 969b589d | The OTP check in `chipsharp flash`: on an OTP chip (`memory.program.otp` in the chip file) it runs the program in chipsim for 1000 ms, then reads the chip: blank -> write, the same program -> skip, another program -> refuse |
| a1e5cf2c | PMS154C, PMS171B, PMS152 (OTP) |
| 3059df40, 8eb5ad9b | `examples/padauk-*`: blink, button, timer-blink, pwm-fade, traffic-light, one folder each for all chips; PadaukExampleTests builds every example on every board and holds each README's size table to the build |
| f5ad52ec, 0bc4e040 | Step 1 of the next round: six 8 MHz boards (`<chip>-bare-8mhz`, IHRC / 2, inheriting the -bare board); a console on every Padauk chip (Console.Write sent bit by bit on PA7, a 'U' first for easypdkprog's run mode; 115200 baud at 8 MHz, 57600 at 2 MHz; no Console.Read); chipsim `--console PA7`; `examples/padauk-hello`, ChipSharp's own hello-world. 36 old images byte-identical |

Sizes at 2 MHz (words / RAM in the PFS154's row; the other rows give words, with the same RAM; the stack reserve
is 48 B):

| Chip (board) | Program / RAM | blink | button | timer-blink | pwm-fade | traffic-light | hello (8 MHz) |
|---|---|---|---|---|---|---|---|
| PFS154 (`pfs154-bare`) | 2016 / 128 | 266 / 9 | 425 / 12 | 602 / 23 | 868 / 47 | 1422 / 72 | 421 / 21 |
| PFS172, PFS122 | 2016 / 128 | 268 | 427 | 604 | 870 | 1424 | 423 |
| PMS154C (OTP) | 2024 / 128 | 264 | 423 | 600 | 866 | 1420 | 419 |
| PMS171B (OTP) | 1512 / 96 | 266 | 425 | 602 | 868 | 24 B too much RAM | 421 |
| PMS152 (OTP) | 1254 / 80 | 266 | 425 | 602 | 13 B too much RAM | too big | 421 |

Everything runs in chipsim; nothing has run on a real chip.

The step 1 test run (targeted, on the branch): 1556 passed, 3 failed, 19 skipped. The failures are the laptop's known
flash-test quoting problem (section 7); the skips are explained (five PFS154 cases: four don't fit the chip, one is its
reset; Renode's missing peripherals; Espressif's RISC-V QEMU, not on the laptop).

## 4. PdkSharp (main 68f0744)

- 0663079: the README points at `examples\padauk-blink` (was pfs154-blink).
- 68f0744: the checklist's steps 4 and 5 use ChipSharp's `padauk-hello` instead of free-pdk's `helloworld_pfs154.ihx`
  (expect `* IHRC SYSCLK=8000000Hz @ 5.00V`, then `Connected @115200 baud` and `Hello World!` every half second).
  Step 5's low-voltage run is `-r 3.5` now: the PFS154 runs at 8 MHz only from 3.5 V (PFS154 datasheet V1.07, 4.1).
  Step 6 (the PMS150C, OTP) still uses free-pdk's `helloworld_pms150c.ihx` until ChipSharp has the PMS150C.
- Checked with ChipSharp 0bc4e040 on the laptop: firmware built (iram 49.1 KB), 174 tests passed,
  `tools\emulator-check.ps1` all OK (calibration at 2, 4 and 8 MHz; run mode at 57600 and 115200 baud).
- Unchanged from the old handover: nothing has run on a real board. Waiting on the owner: step 1 on the real classic
  ESP32 (`easypdkprog -p COMx -v probe` should show `Hardware:9.1 Firmware:0.6 Protocol:1.3`, then "Nothing found"),
  then the buy list's parts for steps 2-3. Safety gate: no chip in any socket until step 2's meter checks pass; OTP
  chips only after steps 3-4 passed on flash chips. Branch `step-7` (other host boards) stays parked.

## 5. On hold (the owner's decisions; don't start without them)

- **The next Padauk cores** (owner, 2026-12-11: "merge step 1 only and hold on the rest for now"). The research is
  done: `padauk-cores-handoff.md`, with the coordinator's decisions in its section 16. When the owner restarts it:
  1. C1a (the cores in the runtime, targets and flasher) and C1b (one chipsim CPU with a decode table per core), in
     parallel.
  2. C2 (PMS150C) and C3 (PFS173), in parallel.
  3. C4: two tiny examples (`padauk-soft-fade`, `padauk-tiny-lights`) and a test that measures each example's stack in
     chipsim.
  Its main facts: SDCC 4.6.0's `-mpdk15` builds our Padauk code unchanged; `-mpdk13` lacks `cneqsn` (31 places) and
  `swapc` (the console); SDCC's assemblers silently cut too-large addresses, so ChipSharp must check them. On the
  PMS150C (64 B) blink, button and timer-blink fit with a 36 B stack reserve; pwm-fade and the traffic light don't.
- **The programmer on other host boards** (Uno, Nano, Pico RP2040, RP2350, ESP32-S3, C5, C6): PdkSharp's branch
  `step-7`.
- From the old handover, still on hold: PulseCounter on the other chips, Uart.Close/DetectBaud on the other chips, the
  bigger heap in ESP flash builds.
- Publishing ChipSharp 0.3.0: offered; the owner runs `tools\publish.ps1 -Version 0.3.0`.

## 6. Open follow-ups (not started; propose, don't start)

- `chipsharp check` doesn't warn that the PMS171B's PB0 is open drain (no pull-high; chipsim models it).
- The PMS152's pwm-fade is 13 B over; a stack reserve measured per example could let it fit (research decision D8).
- The console: Console.Write from an `[Interrupt]` method while Main also writes can mix the two texts, and using PA7
  as a pin while writing to the console isn't refused (both only documented); long, float and hex output and
  ConsolePort's multi-byte Write/Read are too big for these chips; no Console.Read.
- On a 2 MHz Padauk chip, `Timing.EveryMicroseconds(100)` keeps the timer handler so busy that Main never runs (older
  than this work).
- To check on real chips once the owner has them: the PFS122 written as "PFS172"; easypdkprog's probe text for the
  PMS154C; the 8 MHz calibration margin on the ESP32; the IHRC calibrated at 5.0 V and run at 3.5 V; when the ESP32
  starts listening for the 'U' (padauk-hello waits 500 ms before its first line).

## 7. The laptop's state

- `D:\Projects\ChipSharp` on main 0bc4e040, clean; `D:\Projects\PdkSharp` on main 68f0744.
- Worktrees: `D:\Projects\ChipSharp-worktrees\padauk-s2b` (branch padauk/pms-otp, merged and pushed; kept because its
  merge had conflicts: it can go, after a junction check) and `D:\Projects\ChipSharp-main` (an old detached checkout
  at 1aba22e1). Every padauk/* branch is merged and pushed.
- Tools: SDCC 4.6.0, easypdkprog 1.3 and 7-Zip in `%LOCALAPPDATA%\ChipSharp\tools` (from `chipsharp setup -t
  pfs154-bare`); LLVM, Zig, probe-rs, Renode and the Espressif tools in `D:\Tools`; the global `chipsharp`
  0.3.0-dev.2612111930 from 0bc4e040; PdkSharp's `.tools` from the same commit.
- Known laptop-only failures: the flash and setup tests' command-line quoting (the space in the Windows user folder's
  path), and ChipSimulatorTests' CH32V003 case without `CHIPSHARP_CLANG`.

## 8. Buy list, the laptop's part

The owner combines it with the desktop's `D:\Projects\Embedded\buy-list.md` and drops duplicates (the PFS154 and
PMS150C are there already). Check stock and prices at LCSC before ordering.

| Qty | Part | LCSC | Why |
|---|---|---|---|
| 5 | PFS122-S16A (or PFS122-S14, C3646911) | C3646912 | The flash chip of the new five; all 14 I/O pins in the S16A |
| - | PFS172 | - | Discontinued; only if a shop still has it (the PFS122 replaces it) |
| 10 | PMS154C-S16 | C317591 | OTP, the PFS154's one-time twin (only after PdkSharp's steps 3-4 passed) |
| 10 | PMS171B-S16 (or -S14, C337968) | C337969 | OTP, 1.5K words, 96 B |
| 10 | PMS152-S16 (or -S08, C317588) | C317590 | OTP, 1.25K words, 80 B |
| 2 | SOP16 (150 mil) to DIP16 adapter | - | The S16 chips into PdkSharp's DIP-16 socket |
| 1 | SOP14 to DIP14 adapter | - | Only for S14 chips: pin 1 to socket pin 2 |
| 1 pack | Female-female jumper wires | - | The PFS122's pinout differs: six wires from its adapter to the socket |
| - | PFS173-S16 | C337972 | Next cores (on hold): only if a shop has it (discontinued) |
| optional | PMS150C-U06 + a SOT23-6 adapter | C168658 | Next cores (on hold): the 6-pin package |

Avoid the newer "B" and "G" variants (PFS122B, PMS152G): no free-pdk data on them yet. PFS122-S16A wiring to the
socket: chip pin 1 VDD to 5, 3 PA6 to 7, 4 PA5 to 8, 13 PA3 to 9, 14 PA4 to 10, 16 GND to 12 (and 2 PA7 to 6, 15 PA0
to 11 for run mode).

## 9. First steps for you

1. In your ChipSharp checkout: `git fetch`, check main is 0bc4e040 or later and `git status` is clean. The same for
   PdkSharp (main 68f0744). If your PdkSharp folder is still the old local padauk-programmer repo, point it at
   https://github.com/ahmedseada/PdkSharp first.
2. Reinstall the tools from that commit: `tools\install-tool.ps1` in ChipSharp, then `tools\setup-chipsharp.ps1` in
   PdkSharp. If SDCC or easypdkprog are missing, the owner runs `chipsharp setup -t pfs154-bare` in their terminal.
3. Save what's new here as your own memories: sections 1, 3-6, and the corrected meaning of "on hold".
4. Tell the owner you're ready, in one short message, and wait for their direction: most open items need their
   real-board results or their go.
