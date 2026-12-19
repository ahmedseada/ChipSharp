> Copied 2026-12-19 into the handover branch from the laptop's scratch folder, unchanged but for the scratch paths.
> The work it plans is ON HOLD (the owner, 2026-12-11: "merge step 1 only and hold on the rest for now"). Since it
> was written, main moved from 8eb5ad9b to 0bc4e040 (the 8 MHz boards and the console, padauk/console-8mhz): every
> image in its section 9 is still the same (checked). Section 16 holds the coordinator's decisions.

# Padauk: the next cores, PDK13 (PMS150C, PMS15A: the tiny chips) and PDK15 (PFS173) - handoff

Prepared 2026-12-11 by the preparer, on ChipSharp main 8eb5ad9b. Research only: no repository was changed.

- Scratch folder: the laptop's temporary folder, `...\scratchpad\padauk-cores\` (NOT in this repository: the
  scratch C# programs, the stack meter and the reference hashes are copied into `padauk-cores-programs.md` beside
  this file; the rest, such as the PDK13 copies of the .s files in `overlays\`, an implementer redoes)
  - `builds\pfs154-bare\`, `builds\pms152-bare\`: the installed CLI's builds (`--no-cache --keep`) of the five examples
    and the scratch programs; `builds\build-log.txt`.
  - `builds\src\<program>\`: the WHOLE SDCC build folder of each program for pfs154-bare (every runtime file, the
    generated headers and includes, .lib, .map, .lk). Captured by building against `targets-tiny\` (a copy of the
    targets whose PFS154 has 50 B of RAM: the build fails after SDCC's link, and a failed build keeps its folder in
    %TEMP%\chipsharp; a successful one deletes it). Each .ihx there equals the real build's [BUILD].
  - `work\<port-tag>\<program>\`: those sources built again by hand (`scripts\rebuild.sh`) with `-mpdk13`, `-mpdk14`,
    `-mpdk15`; `overlays\pms150c\` and `overlays\pfs173\` (scratch-only padauk_io.inc, padauk_clock.h, start-up,
    PDK13 copies of the .s files); `work\asmtest\` (the assemblers' address truncation); `work\pwmtest\`.
  - `programs\`: scratch C# programs (Empty, ToggleOnly, SoftBlink, ButtonPoll, TinyLights, TinyLights2, TinyFade,
    FadeByte, FadeLoop, FadeShift, SoftFade, SoftFade2), each referencing the examples' built ChipSharp.Hardware.dll.
  - `tools\StackMeter\`: a 60-line C# tool that runs an image in the repo's built chipsim.dll (PDK14 models) with a
    hook on every instruction and reports the deepest stack (section 11.2).
  - `reference\hashes.tsv`: SHA-256 of the five examples and an empty Main on the six PDK14 boards (section 9).
  - `datasheets\pms150c.txt`, `pfs173.txt` (+ page images of the pin pages): Padauk's copyright, never commit them.
  - `easypdkprog-list.txt`: `easypdkprog list` (1.3) run here.
- Source keys like [PMS150C-DS 5.1] are listed in section 15. "§" = datasheet section. [BUILD] = measured here.
- Nothing here is "tried on a real board". Every chip stays "not yet tried on a real board" until the owner says so.

## 0. In short

- easypdkprog 1.3 writes PFS154, PFS172, PFS173, PMS150C, PMS15A, PMS152, PMS154B, PMS154C, PMS171B; the rest of its
  list is "(RO)" [EPP-1.3]. Not done yet, so the candidates: **PMS150C** (PDK13, 1K words OTP, 64 B, six pins, $0.05 at
  LCSC, in stock): first. **PFS173** (PDK15, 3K words flash, 256 B): discontinued at Padauk, 0 stock at LCSC.
  **PMS15A**: the PMS150C's die and easypdkprog entry; Padauk removed it from the datasheet in April 2026, no shop
  listing found: a board of the PMS150C at most. **PMS154B**: a name of the PMS154C's easypdkprog entry, the same
  registers the runtime uses: a board file only, 0 stock at LCSC.
- SDCC 4.6.0 builds ChipSharp's whole Padauk runtime and every example with `-mpdk15` UNCHANGED, and the word counts
  equal `-mpdk14`'s to the word [BUILD]. With `-mpdk13` the only failures are 31 `cneqsn` instructions in 13 runtime
  files (PDK13 has no cneqsn) [BUILD]; rewritten, everything builds, 0-2 % bigger. The program's C compiles the same
  size on PDK13 (traffic light +2.3 %). PDK16 has no compiler (SDCC has no pdk16 port) and no writer.
- Danger found: all three SDCC assemblers and the linker silently cut an address to the core's width (`mov.io 0x32, a`
  on PDK13 becomes `mov.io 0x12, a`, PAPH) [BUILD]. Every address must be checked against the core in C#.
- The cores differ in encodings and widths only (13/14/15-bit words, 5/6/7-bit I/O, 64/128/256 B RAM, 1K/2K/4K words);
  the semantics ChipSharp uses are the same. One parameterised simulator CPU (a decode table per core) is the design.
- The tiny profile: the PMS150C (1008 usable words, 64 B) runs blink, button and timer-blink, and two new small
  examples (a software fade, a tiny state machine), measured: variables + the deepest stack (chipsim, interrupts
  included) = 28 / 52 / 62 / 44 / 52 of 64 B. The hardware pwm-fade does not fit (45 + 29 = 74 B) nor the traffic
  light. It needs a smaller stack reserve than the 48 B of targets/arch/pdk14.json: 36 B on the 64-B chips (D5).
- Order: after padauk/console-8mhz merges: C1a (runtime per core) and C1b (chipsim per core) in parallel, then C2
  (PMS150C) and C3 (PFS173) in parallel, then C4 (tiny examples, stack test). Section 10.

## 1. Chip table

### 1.1 The chips easypdkprog 1.3 can write that ChipSharp lacks, and the read-only ones

| | PMS150C | PMS15A | PFS173 | PMS154B |
|---|---|---|---|---|
| Core | PDK13 [FPDK-ISA13 device list; INC pms150c.h "needs the PDK13 backend"] | PDK13 (same) | PDK15 [FPDK-ISA15; INC pfs173.h "-mpdk15"] | PDK14 [FPDK-ISA14] |
| Program memory | 1K words OTP [PMS150C-DS 1.2] | 0.5K words, "1 KW *" = "only enforced when using the official IDE" [FPDK-PMS15A]; easypdkprog 1024 words [EPP-1.3] | 3K words MTP (flash), 1000 writes [PFS173-DS 1.2] | 2K words OTP [EPP-1.3] |
| Usable from word 0 | 1008: 0x000-0x3EF; 0x3F0-0x3FF "System Using" [PMS150C-DS 5.1 Table 1] | not confirmed (datasheet withdrawn) | 3008: 0x000-0xBBF; 0xBC0-0xBFF system [PFS173-DS 5.1 Table 1; its text says "last 32", its table 64] | 2024 (as PMS154C: 0x000 and 0x7E8-0x7FF reserved) [EPP-1.3 exclude] |
| RAM | 64 B [PMS150C-DS 1.2] | 64 B [FPDK-chips] | 256 B [PFS173-DS 1.2] | 128 B [EPP-1.3] |
| I/O pins | 6: PA0, PA3-PA7 [PMS150C-DS §3] | 6 | 18 max: PA0, PA3-PA7, PB0-PB7, PC0-PC3 (PC only in S20/H20) [PFS173-DS 1.2, §3] | 14 (PA, PB) |
| Packages | U06 (SOT23-6), S08, D08 [PMS150C-DS 1.4] | not confirmed | U06, S08, M10, S14, S16, D16, S20, H20, QFN16 [PFS173-DS 1.4] | LCSC lists "SOP-14-4.4mm" [LCSC] |
| Timers, PWM | T16; TM2 with 8-bit PWM on PA3 or PA4 [PMS150C-DS 6.16] | same | T16, TM2, TM3 (outputs as the PFS154's), 3 x 11-bit PWMG [PFS173-DS 1.2, 6.30, 6.34] | T16, TM2, TM3, PWMG0 [INC pms154b.h] |
| Other | comparator; 79 instructions; IHRC 16 MHz; ILRC 59 kHz [PMS150C-DS 1.2, 1.3, 4.1] | same | 8-bit ADC 14 ch, comparator, VDD/2 LCD bias, EOSC; 88 instructions; ILRC 93 kHz at 5 V [PFS173-DS 1.2, 1.3, 4.1] | comparator |
| Interrupt sources | PA0 (bit 0), T16 (2), comparator (4), TM2 (6) [PMS150C-DS 6.4] | same | PA0/PB5 (0), PB0/PA4 (1), T16 (2), ADC (3), comparator (4), PWMG (5), TM2 (6), TM3 (7) [PFS173-DS 6.4] | as PMS154C |
| Factory IHRC trim | none [INC: no FACTORY_IHRCR_ADDR] | none | `ret k` at 0xBED [INC] | none |
| Bandgap trim, fuse | 0x3F6, 0x3FF [INC] | same | 0xBEE, 0xBFF [INC] | 0x7F6, 0x7FF [INC] |
| ROP (code options register) | none [INC] | none | 0x67 [INC] | none [INC] |
| easypdkprog name, type, id | PMS150C, OTP1_2, 0xA16 | PMS15A (a name of the PMS150C entry) | PFS173, FLASH_1, 0xEA2 | PMS154B (PMS154C is its name variant), OTP1_2, 0xE06 [EPP-1.3] |
| easypdkprog leaves alone | 0x3F6-0x3FF | same | 0xBE0-0xBEF | word 0, 0x7E8-0x7FF [EPP-1.3] |
| free-pdk status | Supported | Supported | "Supported (Legacy device)"; "The PFS173 was discontinued at Padauk", PFS123 "a potential replacement" [FPDK-chips, FPDK-PFS173] | not in free-pdk's table |
| Padauk status | listed; datasheet V1.13, 2026-04-24 | V1.13's revision history: "Remove PMS15A" [PMS150C-DS p.6] | not on Padauk's list (free-pdk: discontinued) | not on Padauk's current OTP list (PMS154C/G are) [PDK-LIST] |
| LCSC (2026-12-11) | S08 C129127, $0.0502 at 10, 5590 in stock; U06 C168658, $0.0536 at 10, 32980 in stock | no listing found | S16 C337972, S08 C337970: "stop_product", 0 in stock (was ~$0.09-0.13) | C129128, 0 in stock, $0.118 at 5 [LCSC] |
| Realistic next target | **yes, first** | as a board of the PMS150C, if wanted (D2) | **yes, if a shop has it** (D3) | as a board of the PMS154C, if wanted (D4) |

Read-only in easypdkprog 1.3, so not targets: MCU390, PMC131, PMC251, PMC271, PMS131, PMS132, PMS132B, PMS133, PMS134,
PMS271 ("(RO)" in `easypdkprog list`; their write data is commented out in fpdkicdata.c) [EPP-1.3].

easypdkprog's development branch (not released; ChipSharp installs 1.3) adds PMS150G/PMS15B (13-bit, writable), PFS123 and
PFS173B as names of the PFS173 entry, PFC151/154/161/232 [EPP-dev]. Future candidates once a release has them.

## 2. SDCC 4.6.0: -mpdk13 and -mpdk15

### 2.1 Facts from SDCC's own documents

- The manual (doc\sdccman.txt in the installed SDCC): "Padauk PDK14 and PDK15" are supported targets; "support for
  Padauk PDK13 ... is under development". `-mpdk13/-mpdk14/-mpdk15`: "Padauk processors with 13/14/15 bit wide
  program memory". For pdk13/14/15 "functions are not reentrant unless explicitly declared as such or --stack-auto is
  specified"; parameters and locals go in RAM at fixed addresses by default [SDCC-MAN 3.1, 3.6]. The install has
  libraries `lib\pdk13`, `lib\pdk14`, `lib\pdk15` and `lib\pdk15-stack-auto` (none for pdk13/14), assemblers
  sdaspdk13/14/15, one linker sdldpdk, and ucsim_pdk (which simulates PDK13, 14, 15 and 16 and knows chip names:
  PFS154, PFS173, PMS150C... ) [installed files].
- ChangeLog: 2023-01-25 "Fix use of cneqsn, which is not supported on pdk13"; 2023-06-12 "invalid asm for pdk13 on
  bitwise and in if condition" fixed; 2025-08-10 "Reduce pdk13 default heap size to 16B"; 2025-08-11 "Disable some
  tests for pdk13 where they won't work due to lack of target memory" [SDCC-CL].
- Known bugs that touch ChipSharp:
  - #3259 (open): the PDK assembler picked memory or I/O opcodes by how a symbol was defined; the fix is the `.io`
    mnemonics (mov.io, xor.io, ...), which ChipSharp's runtime already uses everywhere [SDCC-BUGS].
  - #4203 (closed-fixed 2026-10-22, after 4.6.0): the PDK14 peephole optimizer drops a volatile read through a cast
    pointer right after a store (`object = 42; return *(volatile char *)&object;`); reproduced on 4.2.0 and a 4.6.4
    snapshot, "PDK13 and PDK15 have not been checked". Risk for volatile fields; not seen in the examples.
  - #4212 (open): a regression test fails for pdk15 after 4.6.0 (not in 4.6.0).
  - knownbugs.html: #3112 "[pdk] Memory management / reusability", #3037 an internal error on `extern` in static inline.
- The linker knows each core's largest chip: for pdk13 it refuses more than 1024 words and 64 B of variables
  ("?ASlink-Warning-ROM value 1407 too large (1024W max)", "RAM value 72 too large (64B max)") and still writes the
  .map, so ChipSharp's overflow message path works unchanged [BUILD: traffic light, pdk13].

### 2.2 Measured: the same C and assembly with each port [BUILD]

Method: the full build folder of each program (captured from the installed CLI's pfs154-bare build) built again by hand
with the same steps as SdccToolchain (each .c with `sdcc -m<port> --opt-code-size -c`, each .s with `sdas<port>
-plosgffw`, the library in the same member order, `sdcc -m<port> --opt-code-size --out-fmt-ihx <main> <program>
padauk_startup padauk_interrupt -L . -l <lib>`). With -mpdk14 all 11 programs come out byte-identical to the CLI's, so
the hand build is faithful. Words = up to the highest word used (as the memory report counts).

| Program | pdk14 (PFS154) | pdk15, PFS154's map | pdk15, PFS173's map (trim 0xBED, ROP 0x67) | pdk13, PMS150C's map (see note) |
|---|---|---|---|---|
| empty Main | 112 w, 3 B | 112, 3 | 114, 3 | 108, 3 |
| padauk-blink | 266, 9 | 266, 9 | 268, 9 | 265, 9 |
| padauk-button | 425, 12 | 425, 12 | 427, 12 | 428, 12 |
| padauk-timer-blink | 602, 23 | 602, 23 | 604, 23 | 603, 23 |
| padauk-pwm-fade | 868, 47 | 868, 47 | 870, 47 | 821, 45 (no TM3) |
| padauk-traffic-light | 1422, 72 | 1422, 72 | 1424, 72 | linker refuses: 1407 w > 1024, 72 B > 64 |

Note on pdk13: built with `cneqsn a, #k` + X rewritten as `ceqsn a, #k` / `goto L` / X / `L:` (+1 word each) and with
dummy port-B addresses (the PMS150C has no port B), so the words are an UPPER bound: the port-B paths are still there.
PDK15 sizes equal the PFS172's (the same trim call and ROP write), and SDCC's pdk15 output uses exactly the mnemonics of
its pdk14 output (no ldtabl, nmov, swap m) [BUILD: mnemonic counts, ..\pdk1?-mnemonics.txt]. SDCC's pdk13 output
avoids cneqsn (uses `not` where pdk14 has cneqsn).

The program's own C, per port (CODE + GSINIT + CONST of the program's .rel, words) [BUILD]:

| Program | pdk14 | pdk13 |
|---|---|---|
| empty, blink, button, timer-blink, pwm-fade, ButtonPoll, SoftBlink, ToggleOnly, TinyFade | 15, 54, 90, 66, 177, 120, 54, 47, 181 | the same |
| TinyLights | 252 | 253 |
| traffic light | 646 | 661 (+2.3 %) |
| chipsharp_fmodf.c | 582 | 583 |

The runtime's assembly on pdk13 (words of each module, pdk14 -> pdk13): delay_microseconds 46 -> 48, delay_milliseconds
42 -> 43, pin_event 77 -> 79, pin_input 25 -> 26, pin_input_pull 41 -> 43, pin_low 27 -> 28, pin_output 17 -> 18,
pin_read 30 -> 31, pin_release 27 -> 28, pin_toggle 9 -> 10, pin_write 55 -> 56, timer 258 -> 261, pwm without TM3 458 ->
472 (14 cneqsn); every pdk14_*.s/.c file and the other padauk_*.s files: unchanged [BUILD].

### 2.3 Stack and reentrancy on the three ports

The same on all three: SDCC keeps a function's locals at fixed RAM addresses unless it is `__reentrant`; ChipSharp's C
backend marks the functions that may recurse or run in an interrupt and outside one (targets/arch/pdk14.json
"recursion": "reentrant"), and the runtime's contract functions take their parameters on the stack and copy them to
chipsharp_pdk14_arguments with interrupts off (pdk14_runtime.h). This compiled and assembled unchanged for pdk13 and
pdk15 [BUILD]. The stack grows up from the end of the variables (SSEG) to the end of RAM on all three.

## 3. Instruction sets

### 3.1 Widths [FPDK-ISA13, FPDK-ISA14, FPDK-ISA15]

| | PDK13 | PDK14 | PDK15 |
|---|---|---|---|
| Word | 13 bits | 14 bits | 15 bits |
| goto/call target | 10 bits (1K words) | 11 bits (2K) | 12 bits (4K) |
| I/O address | 5 bits (0x00-0x1F) | 6 bits (0x00-0x3F) | 7 bits (0x00-0x7F) |
| Byte ops on RAM | 6 bits (64 B) | 7 bits (128 B) | 8 bits (256 B) |
| Bit ops on RAM (t0sn, t1sn, set0, set1 m.n) | 4 bits (0x00-0x0F) | 6 bits (0x00-0x3F) | 7 bits (0x00-0x7F) |
| 16-bit ops (ldt16, stt16, idxm) | 5 bits, word-aligned (0x00-0x1E) | 7 bits, word-aligned | 8 bits, word-aligned |
| Not there | cneqsn (0x13.. undocumented), swapc, nadd, comp, nmov, ldtabl/h | (nadd, comp optional per chip) | - |
| Extra | - | - | ldtabl/ldtabh, nmov, swap m (on the PFS173 "undocumented but working") |
| Padauk name | SYM_84B | SYM_85A | SYM_86A/86B |

The PFS173 and xor.io: free-pdk's PDK15 table marks "XOR IO, A" as "-" (not supported) on the PFS173 and PFS123 [FPDK-ISA15],
but the PFS173 datasheet lists `xor IO, a` with the example `xor pa, a` [PFS173-DS 7.4]. The runtime's Pin.Toggle uses
`xor.io` (padauk_pin_toggle.s): open question Q1; the safe form is mov.io/xor/mov.io with interrupts off (+3 words).

### 3.2 The encodings ChipSharp's own C# knows (flasher, simulator) [FPDK-ISA*; checked with sdaspdk13/14/15 listings, BUILD]

| Instruction | PDK13 | PDK14 | PDK15 |
|---|---|---|---|
| nop | 0x0000 | 0x0000 | 0x0000 |
| ret | 0x003A | 0x007A | 0x007A |
| ret #k | 0x0100 \| k | 0x0200 \| k | 0x0200 \| k |
| mov io, a | 0x0080 \| io | 0x0180 \| io | 0x0100 \| io |
| mov a, io | 0x00A0 \| io | 0x01C0 \| io | 0x0180 \| io |
| xor io, a | 0x0060 \| io | 0x00C0 \| io | 0x0080 \| io |
| and a, #k (the calibration marker) | 0x1400 \| k | 0x2C00 \| k | 0x5400 \| k |
| mov a, #k | 0x1700 \| k | 0x2F00 \| k | 0x5700 \| k |
| ceqsn a, #k / cneqsn a, #k | 0x1200 \| k / - | 0x2A00 / 0x2B00 \| k | 0x5200 / 0x5300 \| k |
| goto k / call k | 0x1800 / 0x1C00 \| k | 0x3000 / 0x3800 \| k | 0x6000 / 0x7000 \| k |
| t0sn, t1sn, set0, set1 io.n | 0x0C00, 0x0D00, 0x0E00, 0x0F00 \| n<<5 \| io | 0x1800, 0x1A00, 0x1C00, 0x1E00 \| n<<6 \| io | 0x3000, 0x3400, 0x3800, 0x3C00 \| n<<7 \| io |
| swapc io.n | - | 0x0400 \| n<<6 \| io | 0x5C00 \| n<<7 \| io |
| ldt16 m (m even) | 0x00C1 \| m | 0x0301 \| m | 0x0601 \| m |
| idxm a, m / idxm m, a | 0x00E1 / 0x00E0 \| m | 0x0381 / 0x0380 \| m | 0x0701 / 0x0700 \| m |
| t1sn m.n | 0x0210 \| n<<5 \| m | 0x2200 \| n<<6 \| m | 0x4400 \| n<<7 \| m |
| A blank word (easypdkprog reads) | 0x1FFF | 0x3FFF | 0x7FFF |

Every other instruction (the ALU on A and memory, the shifts, push af/pop af, pcadd, engint/disgint, reset, stopsys,
stopexe, wdreset, ldspth/ldsptl, mul) has the same meaning on the three cores and another code: free-pdk's tables give
all of them. An implementer must take the full tables from free-pdk's pages and test every row against the installed
sdas listing (section 8.4), not from this summary.

### 3.3 The .ihx, the calibration marker, the trims

- SDCC's .ihx has word n at bytes 2n (low) and 2n + 1 (high), the unused top bits 0 (PDK13: high byte at most 0x1F;
  PDK15: at most 0x7F) [BUILD: pms150c and pfs173 images checked]. The memory report's "wordSize": 2 holds for all three.
- The IHRC marker is the same 10 `and a, #k` words on all cores ('R', 'C', 1, the frequency 4 bytes, the millivolts 2
  bytes, IHRCR's address 0x0b); easypdkprog finds it by the core's `and a, #` opcode (13-bit 0x1452/0x1443..., 14-bit
  0x2C52..., 15-bit 0x5452...) and has the same calibration loop for 13, 14 and 15 bits, using PA 0x10, PAC 0x11,
  PADIER 0x0d and PA3/PA4 on each [EPP-1.3 fpdkiccalib.c; EPP-EX pdkcommon.h]. Afterwards it rewrites the marker:
  nop words 0x0000, `mov a, #trim` (0x1700/0x2F00/0x5700 | trim), `mov io, a` (0x0080/0x0180/0x0100 | 0x0b). IHRCR is
  0x0b on the PMS150C and the PFS173 too [INC], and PA/PAC/PADIER are at 0x10/0x11/0x0d on both [PMS150C-DS 6.9-6.11;
  PFS173-DS 6.9, 6.12, 6.13]. So `PadaukRuntime.IhrcCalibrationMarker` (assembly text) works unchanged; the image of the
  PMS150C build has 0x1452 0x1443 0x1401 0x1480 0x1484 0x141E 0x1400 0x1488 0x1413 0x140B [BUILD].
- 16-bit cores (PDK16): easypdkprog knows no marker layout ("unknown" for 16 bits) [EPP-1.3].
- Factory trims: PMS150C none for the IHRC (bandgap at 0x3F6; a new chip reads 0x1FFF except its factory words at
  0x3F6-0x3FD [PDKSHARP Step 6]); PFS173 IHRC `ret k` at 0xBED, bandgap 0xBEE [INC]. The start-up's `call #0xbed` and
  `mov.io 0x0b, a` assembled as 0x7BED and 0x010B on PDK15 [BUILD].

### 3.4 Silent truncation (all three cores) [BUILD, work\asmtest]

- sdaspdk13: `mov.io 0x32, a` -> 0x0092 (= mov.io 0x12, PAPH); `mov.io a, 0x45` -> 0x00A5 (INTRQ); `set1.io 0x33, #2` ->
  io 0x13. No error, no warning.
- sdaspdk14: `mov.io a, 0x45` -> 0x01C5 (INTRQ); `t1sn.io 0x7f, #7` -> io 0x3F.
- sdldpdk for pdk13: a variable at 0x22 used by `t1sn` becomes address 0x2; by `ldt16` it turns the instruction into
  another (0x00E3, idxm); no message.
- SDCC's C only warns: "warning 182: absolute address for __sfr 'TM3C' probably out of range" (pdk13 with the
  PFS154's headers).
- Today's runtime uses memory bit ops and 16-bit ops only on `p` (address 0): safe on every core. SDCC's own C output
  in all 11 programs uses none on other variables [BUILD: grep of the .asm].
- So: PadaukRuntime must check every I/O address against the core (today `Address(..., 0x3f)`), and a test must hold
  each chip file's addresses to its arch's I/O space (section 8.7).

## 4. Register maps

### 4.1 PMS150C (PDK13) [PMS150C-DS §6 headings; INC pms150c.h for IHRCR, BGTR, ILRCR]

| Register | PMS150C | PFS154 | |
|---|---|---|---|
| FLAG, SP, CLKMD, INTEN, INTRQ, T16M | 0x00, 0x02, 0x03, 0x04, 0x05, 0x06 | same | same layouts (CLKMD values 0x34/0x14/0x3C/0x1C/0x7C, IHRC/64 type 1 100 = 0x9C) [PMS150C-DS 5.4.3 Table 2, 6.3] |
| TM2B | 0x09 (write only) | 0x09 | |
| EOSCR, IHRCR, INTEGS, PADIER | 0x0a, 0x0b, 0x0c, 0x0d | same | INTEGS: bits 1-0 PA0, bit 4 T16, bits 7-6 comparator, 3-2 reserved; PADIER bits 2-1 "keep 00" [6.8, 6.9] |
| PA, PAC, PAPH | 0x10, 0x11, 0x12 | same | |
| TM2S | 0x17 (write only) | 0x17 | |
| BGTR, GPCC, MISC, GPCS, ILRCR | 0x19, 0x1a, 0x1b, 0x1e, 0x1f | 0x1a, 0x18, 0x08, 0x19, 0x39 | MISC: bits 1-0 watchdog, 2 LVR off, 5 fast wake (as PFS154) [6.13] |
| TM2C, TM2CT | 0x1c, 0x1d | same | TM2C output 10 = PA3, 11 = PA4 (01 reserved); clock 0010 IHRC; pin clocks PA0, PA4 only [6.16] |
| PBDIER, MISC2, PB, PBC, PBPH, MISCLVR, PWMG*, TM3*, RFC*, ROP | none | | no port B, no TM3, no PWMG, no ROP |

### 4.2 PFS173 (PDK15) [PFS173-DS §6 headings; INC pfs173.h for MISC2, MISCLVR, RFC, ILRCR, BGTR, ROP]

| Register | PFS173 | PFS154 | PFS172 |
|---|---|---|---|
| FLAG ... PBDIER (0x00-0x0e), PA/PAC/PAPH | same as PFS154 | | |
| PCDIER | 0x0f | (MISC2 0x0f) | |
| PB, PBC, PBPH | **0x13, 0x14, 0x15** | 0x14, 0x15, 0x16 | 0x15, 0x16, 0x17 |
| PC, PCC, PCPH, PBPL, PCPL | 0x16, 0x17, 0x18, 0x19, 0x1a | - | - |
| ADCC, ADCM, ADCR, (ADCRL 0x23 undocumented 11-bit), ADCRGC | 0x20, 0x21, 0x22, 0x24 | - | ADCC 0x20, ADCM 0x21, ADCR 0x22 |
| MISC, MISC2, MISCLVR | 0x26, 0x27, 0x28 | 0x08, 0x0f, 0x1b | 0x26, 0x27, 0x28 |
| GPCC, GPCS | 0x2b, 0x2c | 0x18, 0x19 | 0x2b, 0x2c |
| RFCC, RFCCRH, RFCCRL | 0x2d-0x2f | 0x36-0x38 | - |
| TM2C, TM2CT, TM2S, TM2B | 0x30, 0x31, 0x32, 0x33 | 0x1c, 0x1d, 0x17, 0x09 | as PFS173 |
| TM3C, TM3CT, TM3S, TM3B | 0x34-0x37 | 0x32-0x35 | as PFS173 |
| PWMG0C, PWMGCLK, PWMG0DTH/L, PWMGCUBH/L, PWMG1C, PWMG1DTH/L, PWMG2C, PWMG2DTH/L | 0x40, 0x41, 0x42/0x43, 0x44/0x45, 0x46, 0x48/0x49, 0x4c, 0x4e/0x4f | 0x20-0x31 (another layout) | - |
| ILRCR, BGTR, ROP | **0x60, 0x63, 0x67** (above 0x3f: PDK15 only) | 0x39, 0x1a, - | 0x3b, 0x3c, 0x3d |

Layouts the runtime relies on are the PFS154's: INTEN/INTRQ bits (0 PA0 or PB5, 1 PB0 or PA4 by ROP, 2 T16, 6 TM2, 7 TM3),
INTEGS (1-0, 3-2, bit 4 T16), T16M, CLKMD (Table 3: 0x34, 0x14, 0x3C, 0x1C, 0x7C), TM2C/TM3C outputs (TM2: 01 PB2, 10
PA3, 11 PB4; TM3: 01 PB5, 10 PB6, 11 PB7) and clock 0010 "IHRC or IHRC*2 (by code option TMx_source)", TM2S/TM3S (bit 7
6- or 7-bit by code option), PA5 open drain [PFS173-DS 6.3-6.8, 6.30-6.37, §3, §8]. ROP bits (INC): 0 PB0/PA4, 1 PA0/PB5,
4 TMx 6/7-bit, 5 TMx 16/32 MHz, 6 PWM source, 7 PWM 16/32 MHz: the same as the PFS172's, so the start-up writes ROP = 0
as there (D4 of the last round).

### 4.3 What breaks if a PFS154 address leaks

- PMS150C (on top of the truncation in 3.4): the PFS154's TM3 0x32-0x35 become 0x12-0x15 (PAPH, then nothing); MISC
  0x08 is nothing there (the watchdog period would not be set); GPCC 0x18 nothing; PB 0x14-0x16 nothing; PBDIER 0x0e
  nothing. PA, TM2 (0x09, 0x17, 0x1c, 0x1d), INTEN/INTRQ/INTEGS/T16M are where the PFS154 has them.
- PFS173: the PFS154's PB (0x14) is its PBC, PBC (0x15) its PBPH, PBPH (0x16) its PC, TM2S (0x17) its PCC, TM2B (0x09)
  nothing, TM2C/TM2CT (0x1c/0x1d) nothing, TM3C-TM3B (0x32-0x35) its TM2S, TM2B, TM3C, TM3CT, MISC (0x08) nothing.
- So, as in the last round: no raw I/O address in the shared .s files but FLAG (0x00) and SP (and CLKMD/IHRCR in the
  start-up's C text, the same on all cores).

### 4.4 PMS154B against PMS154C [INC pms154b.h, pms154c.h]

The same addresses for everything the runtime uses (PA/PB 0x10-0x16, TM2 0x09/0x17/0x1c/0x1d, TM3 0x32-0x35, MISC 0x08,
INTEN/INTRQ bits, no ROP, no factory IHRC trim, bandgap 0x7F6, fuse 0x7FF). pms154b.h has PWMG0 only (0x20-0x25) and no
MISCLVR. easypdkprog writes both with one entry. A `pms154b-bare` board that inherits `pms154c` (chipsim pms154c,
`"easypdkprog": { "ic": "PMS154B" }`) is enough.

## 5. Program memory, trims, calibration, programmer data

| | PMS150C | PFS173 |
|---|---|---|
| Words | 1024 | 3072 |
| Reserved [DS 5.1 Table 1] | 0x3F0-0x3FF | 0xBC0-0xBFF |
| Word 0 | "FPP0 reset - goto instruction": the program's (unlike the PMS154C's "System Using") | "GOTO FPPA0 instruction" |
| Usable from word 0 (SDCC's nop at 0) | 1008 = "memory.program.size": "2016" bytes | 3008 = "6016" |
| Interrupt vector | 0x010 | 0x010 |
| Factory IHRC trim | none | 0xBED |
| Bandgap trim, fuse | 0x3F6, 0x3FF | 0xBEE, 0xBFF |
| easypdkprog leaves alone (exclude_code_*) | 0x3F6-0x3FF, word 0 written | 0xBE0-0xBEF |
| easypdkprog write voltages | VDD 5.8 V, VPP 10.5 V for the block write [EPP-1.3] | VDD 5.8, VPP 9.0 (write); erase VPP 9.0 [EPP-1.3] |
| Calibration | easypdkprog's 13-bit algorithm | its 15-bit algorithm |
| SDCC linker's limit | 1024 words, 64 B | (pdk15: larger than the chip) |

Notes: SDCC's crt0 puts `nop` at word 0, `-b HOME = 0x0022` on all three ports [BUILD .lk]. The 8 MHz board option
(padauk/console-8mhz) on the PMS150C: IHRC/2 needs VDD >= 3.0 V [PMS150C-DS 4.1 fSYS]; on the PFS173 [PFS173-DS 4.1]
read the table before setting a VDD note.

## 6. Packages and pins (PdkSharp's socket)

PdkSharp's target socket: a DIP-16 socket wired on pins 5-12 only: 5 VDD, 6 PA7, 7 PA6, 8 PA5 (VPP), 9 PA3, 10 PA4,
11 PA0, 12 GND [PDKSHARP "Socket"].

| Package | Pins 1..n | Into the socket |
|---|---|---|
| PMS150C-S08, -D08 | VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND [PMS150C-DS p.9 figure] | pin 1 at socket pin 5: all eight lines match (S08 in the SOP8 clamshell already on the desktop's list; D08 straight in) |
| PMS150C-U06 | PA4, GND, PA6, PA5, VDD, PA3 [same figure] | SOT23-6 adapter + 6 wires: 5 VDD -> 5, 3 PA6 -> 7, 4 PA5 -> 8, 6 PA3 -> 9, 1 PA4 -> 10, 2 GND -> 12. No PA0, no PA7 |
| PFS173-S16, -D16 | PB4, PB5, PB6, PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0, PB1, PB2, PB3 [PFS173-DS p.11] | the PFS154's layout: D16 straight in, S16 through an SOP16-to-DIP16 adapter |
| PFS173-S14 | PB5, PB6, PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0, PB1, PB2 | SOP14 adapter, pin 1 at socket pin 2 |
| PFS173-M10 | PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0 [p.10] | MSOP adapter; pins 2-9 = socket 5-12 |
| PFS173-S08 | VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND [p.10] | as the PMS150C-S08 |
| PFS173-U06 | PA4, GND, PA5, PA6, VDD, PA3 [p.10] (the PFS154's U06) | adapter + wires |
| PFS173-S20/H20 | PB4, PB5, PB6, PB7, PC2, VDD, PC3, PA7, PA6, PA5, PA3, PA4, PA0, PC0, GND, PC1, PB0, PB1, PB2, PB3 [p.11] | adapter + wires (port C only here) |

Programming lines on all of them: PA3 clock, PA6 data, PA5 VPP, VDD, GND; OTP data in PA4; calibration PA3 out, PA4 in
[PDKSHARP]. PMS150C TM2 PWM on PA3 (S08 pin 5) or PA4 (pin 6); its only interrupt pin is PA0 (pin 7).

## 7. Dependency map: what hard-codes PDK14 today (main 8eb5ad9b)

| Where | What | For PDK13 / PDK15 |
|---|---|---|
| targets/arch/pdk14.json | "sdcc.port": "pdk14", "link.stack": "48", comments | new arch files (8.1) |
| PadaukRuntime.cs | `Architecture = "pdk14"` and ChipName (the target just before "pdk14" in the chain); `Address(..., 0x3f)` for every I/O address; `FactoryIhrcTrim` bounded by 0x7ff (the PFS173's 0xbed throws); `IoRegistersUsed` requires pb, pbc, pbph and `InterruptBitsUsed` pb0 (the PMS150C has neither); `ClockModes` (true on both) | 8.2 |
| padauk_*.s (13 files) | 31 `cneqsn` [BUILD: the only pdk13 errors] | `.if PDK_CORE - 13` (8.2) |
| padauk_pin*.s, padauk_pin_event.s | port B paths (IO_PB*), PB0's event (INT_PB0) | `.ifdef IO_PB`, `.ifdef INT_PB0` |
| padauk_pin.s | the 16-entry mask table (PB0-PB7 masks) | PB entries `ret #0` without port B |
| padauk_pwm.s | the 16-entry pin table (PA3 TM2 out 2, PB2 out 1, PB4 out 3, PB5-7 TM3) | from data: the PMS150C has PA3 out 2 and PA4 out 3 |
| padauk_register_read.s/_write.s | 64-entry tables of `mov.io a, 0xNN` / `mov.io 0xNN, a` and `and a, #0xc0` (the I/O space 0x00-0x3f) | 32 entries on PDK13, 128 on PDK15 (truncation would make 0x20-0x3f alias 0x00-0x1f) |
| padauk_pin_toggle.s | `xor.io` | PDK15/PFS173: Q1 |
| padauk_startup.c | PBDIER writes; PADIER = 0xff | `#ifdef PBDIER_ADDRESS`; PADIER from data (PMS150C 0xF9) |
| src/ChipSharp.Runtime.Pdk14 | nothing chip- or core-specific [BUILD: unchanged on pdk13/pdk15] | keep, name stays "pdk14" (D1) |
| Simulators/Pdk14/Pdk14Cpu.cs | PDK14 decode; ROM 2^n <= 2048; 11-bit PC; I/O 6-bit; bit ops m 0-63 | a decode table per core (8.4) |
| Simulators/Pdk14/Pdk14Chip.cs | `AddressedWords = 2048`; word mask and blank 0x3FFF; `_io`/`_kinds` of 64; port B always (and `Register("pbdier")`); TM2 outputs `[null, PB2, PA3, PB4]` and TM3 `[null, PB5, PB6, PB7]` in code; trim words as `0x0200 \| k` | from the model (8.4) |
| Simulators/Simulation.cs | the chip map | add pms150c, pfs173 |
| Flasher.EasyPdkProg/OtpProgram.cs | `BlankWord = 0x3FFF`; marker 0x2C52/0x2C43 and `(w & 0x3F00) == 0x2C00`; trim `0x2F00`, `0x0180 \| register`, `& 0x3F` | per core (8.6) |
| Flasher.EasyPdkProg/EasyPdkProgFlasher.cs | `IhrcCalibrationMarker` helper, `AndA = 0x2c00` (used by tests) | per core |
| Cli/OtpRunCheck.cs | generic (the chain's first chip in Simulation.Chips) | needs the pms150c model |
| tests | PadaukBoards: chain contains "pdk14" (fine if the new archs inherit it); CSdccTests `Ports => ["pdk14", "stm8"]`; HardwareContractTests line 517 `sdcc.port == "pdk14"`; CCodeGeneratorTests 835 (chain: fine); EasyPdkProgOtpTests (0x3FFF, 0x2C..); Pdk14CpuTests, Pdk14ChipTests; ChipFiles.Generated, ChipHeaderTests InlineData (lists) | 8.7 |
| tools/test-map.json | line 186-188 names "targets/arch/pdk14.json"; chip/board globs pfs*/pms* (cover pms150c, pfs173) | add pdk13/pdk15 arch paths |
| examples/padauk-*/README.md | a row per board; package tables | rows for new boards (PadaukExampleTests requires them) |
| padauk/console-8mhz (not merged) | padauk_console*.s: `swapc.io` (not on PDK13), 7 cneqsn; `-8mhz` twin boards; `ConsoleOf` bounds pin to 0-15 and the chip's "ports" | see 8.5 |

## 8. Design

### 8.1 Names and data (D1)

- `targets/arch/pdk13.json` and `targets/arch/pdk15.json` **inherit pdk14** (the precedent: riscv32e inherits riscv32),
  saying only what differs: `"sdcc": { "port": "pdk13" }` (deep merge keeps "flags"), the core facts, comments. Then
  every PMS150C/PFS173 target's chain still contains "pdk14": PadaukBoards, CCodeGeneratorTests and the test-map rules
  take them unchanged, and the runtime stays "pdk14" + "padauk".
- Core facts, one object in each arch file (pdk14.json gets it too: data, no image change):
  ```
  "pdk": { "core": 14, "ioSpace": 64, "programWords": 2048, "ramBytes": 128 }   // pdk14.json (free-pdk PDK14 table)
  "pdk": { "core": 13, "ioSpace": 32, "programWords": 1024, "ramBytes": 64 }    // pdk13.json
  "pdk": { "core": 15, "ioSpace": 128, "programWords": 4096, "ramBytes": 256 }  // pdk15.json
  ```
  The runtime, the flasher and SimulatorTargetTests read these; the simulator's PdkCore must agree (a test).
- Chips: `chips/pms150c.json`, `chips/pfs173.json` (ChipSharp.Chips' input; generated `pms150c_*.h`, `pfs173_*.h`; the
  Runtime.Padauk csproj embeds `pfs*_*.h` and `pms*_*.h` by glob already). Targets: `targets/chip/pms150c.json`
  ("inherits": "pdk13", "otp": true, program "2016", RAM "64", "ports": { "A": ... pins [0, 3, 4, 5, 6, 7] } and no "B",
  pinNames of 8 entries, pinFunctions { "pwm": [3, 4], "pinEvent": [0] }, interruptSources { pa0 0, t16 2,
  comparator 4, tm2 6 }, capabilities pwm 1, timers 2, clock false (D6), "link": { "stack": "36" } (D5)),
  `targets/chip/pfs173.json` ("inherits": "pdk15", program "6016", RAM "256", factoryIhrcTrim "0xbed", rop "0x00" at
  "0x67", the PFS154's pins, pinFunctions as the PFS154's). Boards `pms150c-bare`, `pfs173-bare` (2 MHz, LED 4,
  easypdkprog ic "PMS150C" / "PFS173") and their `-8mhz` twins as the console branch makes them.
- chipsim names = chip names: `pms150c`, `pfs173`.

### 8.2 The runtime per core (C1a)

- `padauk_io.inc` gains `PDK_CORE = 13|14|15` (an equate: no word in the image). PadaukRuntime writes it from
  "pdk.core".
- Each `cneqsn a, #k` / X becomes
  ```
      .if PDK_CORE - 13
      cneqsn a, #k
      X
      .else
      ceqsn a, #k
      goto 1$          ; a fresh local label per site
      X
  1$:
      .endif
  ```
  sdas's `.if/.else/.endif` and `.ifdef` were checked on all three assemblers: on PDK14 the expansion is today's two
  instructions [BUILD, work\asmtest\m.s]. 31 sites (+7 in the console files once merged). Every site's X is a `ret` or a
  `goto` [CODE grep], so the rewrite is mechanical; check the local label numbers do not collide.
- Port B: `.ifdef IO_PB` around each pin function's PB branch, `.ifdef INT_PB0` around pin_event's PB0 parts; pin.s's
  PB masks `.ifdef IO_PB` real `.else` `ret #0` x 8 (the table keeps its 16 words). IoRegistersUsed: pb, pbc, pbph
  required only when the chip's "ports" has "B"; InterruptBitsUsed: pb0 only with port B.
- PWM pin table: written by PadaukRuntime into an include (e.g. `padauk_pwm_pins.inc`, 16 `ret #k` lines) from new chip
  data, k = (port B ? 8 : 0) | (TM3 ? 4 : 0) | TMxC output code; e.g. `"padauk": { "pwmOutputs": { "3": "tm2.2",
  "10": "tm2.1", "12": "tm2.3", "13": "tm3.1", "14": "tm3.2", "15": "tm3.3" } }`. For the PFS154 it must give today's
  16 words exactly (0x02 at pin 3, 0x09, 0x0b, 0x0d, 0x0e, 0x0f); the PMS150C's: 0x02 at 3, 0x03 at 4. Test:
  "pwmOutputs" keys == "pinFunctions.pwm".
- Register read/write tables: written by PadaukRuntime for "pdk.ioSpace" entries with the mask (0xE0, 0xC0, 0x80):
  today's text for 64.
- `IoRegister` bound: "pdk.ioSpace" - 1; `FactoryIhrcTrim` bound: the program memory (or "pdk.programWords") - 1.
- ChipName: the target before the first chain entry named pdk13, pdk14 or pdk15 (pms150c-bare -> pms150c -> pdk13 ->
  pdk14 gives pms150c).
- padauk_startup.c: `#ifdef PBDIER_ADDRESS` around both PBDIER writes; `PADIER = PADAUK_PADIER` from padauk_clock.h
  ("padauk.padier", default "0xff": the PFS154's text stays; the PMS150C "0xf9", its bits 2-1 "keep 00"
  [PMS150C-DS 6.9, 9.1.1]).
- pdk14_* files: no change (D1: the runtime keeps its name; renaming its global symbols can reorder SDCC's library pulls
  and change PFS154 images, the last round's lesson).
- The console (after its merge): PDK13 has no `swapc`: its bit loop needs a PDK13 form (`t1sn.io 0x00, #1` /
  `set0.io <port>, #<bit>` / `t0sn.io 0x00, #1` / `set1.io ...`, with the cycle count of the bit recomputed). The
  PMS150C has PA7 in S08/D08 (pin 2), not in U06.

### 8.3 Data per chip (nothing chip-specific in code)

| Difference | Expressed as |
|---|---|
| core (encodings, widths) | arch "pdk" -> PDK_CORE, bounds, flasher constants, chipsim core |
| no port B (PMS150C) | no "ports.B" -> no IO_PB* equates -> `.ifdef` paths out; pinNames without PB |
| PWM pins and their timer outputs | "padauk.pwmOutputs" + "pinFunctions.pwm" |
| pin event pins | "pinFunctions.pinEvent" [0] on the PMS150C; interruptSources without pb0 |
| PADIER value | "padauk.padier" |
| trim, ROP | as today ("padauk.factoryIhrcTrim", "ioRegisters.rop" + "padauk.rop") |
| stack reserve | chip "link.stack" (D5) |
| memory, OTP | "memory.program" (size, "otp": true), "memory.ram" |
| programmer | board "easypdkprog.ic" |

### 8.4 The simulator (C1b): one CPU, a decode table per core

- Why one: the cores share every semantic ChipSharp needs (A, FLAG Z/C/AC/OV, SP in I/O, the stack in RAM growing up,
  skip rules, cycle counts 1/2) [FPDK-ISA*]; SDCC's pdk15 output uses the pdk14 mnemonics only [BUILD]. What differs is
  the bit layout of each instruction, the widths (3.1) and which optional instructions exist.
- `PdkCore` (13, 14, 15): word mask, PC bits, I/O space, RAM address widths, and a decoder from a word to
  (operation, operand). Decode the ROM once at load (a table of decoded instructions), execute with today's
  Pdk14Cpu code. Optional instructions are flags of the core/model: PDK13 has no cneqsn/swapc; PDK15 ldtabl/ldtabh
  (12-bit code address from a word-aligned RAM pair), nmov, swap m; nadd/comp per chip (the PFS154 and PMS171B
  "-", the others "Y" [FPDK-ISA14]); mul never. An undefined code faults (ProgramFault), as today.
- Names: keep `Pdk14Cpu`, `Pdk14Chip`, `Pdk14ChipModel`, `Pdk14Models` (Simulators/Pdk14) and give the model a
  `Core`; or rename to `PdkCpu`/`PdkChip` in a commit of its own. Recommendation: keep the names (fewer edits in shared
  tests), document "the Padauk family's".
- `Pdk14ChipModel` gains: Core (default 14); `AddressedWords` from the core (1024/2048/4096); I/O arrays of the core's
  size; `PortBPins` 0 = no port B (then no "pbdier" register needed); `Tm2Outputs`/`Tm3Outputs` (pin per output code,
  today's lists as defaults; PMS150C `[null, null, PA3, PA4]`); timer pin clocks (PA0, PB0, PA4; the PMS150C without
  PB0); the factory-trim word encoded by the core (`ret #k`: 0x0100 | k on PDK13). The PFS154 model unchanged.
- Tests: every Pdk14CpuTests/Pdk14ChipTests/PFS154 case unchanged; a decode test per core driven by the installed
  assembler (an SdccFact): assemble one line per instruction form (with the extreme operands: io 0 and max, n 0-7, m
  even/odd, k 0x00/0xff, goto 0 and max) with sdaspdk13/14/15, read the .lst words, decode, compare the mnemonic and
  operands. Optional developer check, not CI: run an image in SDCC's ucsim_pdk (GPL, installed with SDCC; it knows
  PMS150C and PFS173) and in chipsim and compare pins (ucsim's PFS154 run of blink reached 1.7 s here; its PFS154 ROM
  has no factory trim at 0x7ED, so patch a `ret` there first) [BUILD].
- Models: `Pms150cModel` (core 13, RomWords 1024, usable 1008 per the target, RamBytes 64, TicksPerIlrc 271 for 59 kHz,
  ClkmdAtReset 0xF6 [PMS150C-DS 6.3], no trims, port A pins 0xF9 push-pull 0xDF (PA5 open drain [§3]), no port B, TM2
  only, interrupt bits pa0 0, t16 2, tm2 6, registers of 4.1) and `Pfs173Model` (core 15, RomWords 3072, RAM 256,
  TicksPerIlrc 172 for 93 kHz, trims 0xBED/0xBEE, the PFS154's pins, registers of 4.2, ROP 0x67 modeled at 0).

### 8.5 The tiny profile (64 B, 1K words)

- What it is: data on the 64-B chips (pms150c.json, and pms15a if added): "link.stack" 36 (D5), "capabilities":
  clock false (no DateTime/Stopwatch/TickCount64; the timer event still links the clock internally), pwm 1, timers 2,
  pullDown false, pulseIn false, heap false; "pinFunctions" pwm [3, 4], pinEvent [0]. No new runtime file.
- What costs what on the PMS150C (upper bounds, section 2.2): the fixed part (empty Main) 108 words, 3 B (SDCC's
  start-up 22, vector 1, 6 unused words at 0x0A-0x0F, main() 12, Main + chipsharp_entry 16, start-up 13 (no trim), chip
  init and halt ~12, interrupts_back 5, stops 7, interrupt handler 14). RAM: `p` 2, the interrupt flag 1; Pin
  functions take a C# int (4 bytes) on the stack, so each `Pin.X(constant)` call site costs 15 words and SDCC keeps
  4-byte temporaries ("sloc"): 18 B in TinyLights2 [BUILD .asm].
- What must drop or shrink: the 48-B stack reserve (the only reason timer-blink, the soft fade and the tiny lights are
  refused); nothing else for the examples. Optional later (C5, D9): 8-bit pin calls (the C backend calls
  `ChipSharp_Runtime_PinWrite8(uint8_t pin, uint8_t high)` etc. when the arguments are constants, on targets with a
  capability set only on the tiny chips, so PDK14 images stay): about 12 words a call site and most of the 4-byte
  temporaries (estimate, not measured); a `void` chipsharp_entry (about 18 words, 6 B of stack: changes every SDCC
  image, so only behind the same capability).
- `chipsharp check` there: refuses already, from the chip file: Pin.Watch on anything but PA0, PWM on anything but
  PA3/PA4 and two at once, Pull.Down, PulseIn, DateTime/Stopwatch (clock false), double (the C backend). Recommended
  new, generic: refuse a constant pin number the target's "ports" lacks (today pin 8 on a PMS150C builds and does
  nothing). Left to the build's overflow message: float (ChipSharp's IEEE routines are hundreds of words: fmodf alone
  582), 64-bit arithmetic, big tables.

### 8.6 The flasher and the OTP check

- OtpProgram: blank word, marker test (`0x1452/0x1443`, `(w & 0x1F00) == 0x1400` on PDK13; `0x5452/0x5443`,
  `(w & 0x7F00) == 0x5400` on PDK15), the rewritten words (`mov a, #trim` 0x1700/0x5700, `mov io, a` 0x0080/0x0100 |
  register, register mask 0x1F/0x7F) from the target's "pdk.core" (3.2). The PMS150C's word 0 is the program's, but
  skipping it in the comparison (today's `Math.Max(start, 1)`) is harmless.
- OtpRunCheck: unchanged; needs `pms150c` in Simulation.Chips (C2). PFS173 is flash: no OTP check.
- easypdkprog `-n`: PMS150C, PMS15A, PFS173, PMS154B (all in 1.3's list). Calibration: easypdkprog calibrates 13- and
  15-bit images with the same loop [EPP-1.3].

### 8.7 Tests made data-driven (so C2/C3 add data, not shared edits)

- PadaukBoards: no change (the chain contains pdk14). PadaukRuntimeTests' board theories then run on the new boards.
- A new theory over PadaukBoards: every "ioRegisters" address < the arch's "pdk.ioSpace", every trim word < the
  program memory (catches 3.4's silent truncation).
- A theory over PadaukBoards (SdccFact): PadaukRuntime's files for that board assemble with `sdas<port>` and contain no
  `cneqsn` on PDK13 (assemble each .s with the generated includes; today a PDK13 failure would only show when a program
  links that file).
- A grep test: every `cneqsn` in src/ChipSharp.Runtime.Padauk/*.s sits inside `.if PDK_CORE - 13`; every `IO_PB`
  inside `.ifdef IO_PB`.
- CSdccTests.Ports: add "pdk13", "pdk15". HardwareContractTests 517: `sdcc.port` starts with "pdk".
- SimulatorTargetTests (models vs target files): add the core (model.Core == arch "pdk.core").
- The stack test (C4): PadaukExampleTests, per example and board where it fits: run in chipsim with
  `SimulatedChip.Hooks` on every instruction address reading `Pdk14Chip.Cpu.Sp` (the StackMeter method, 11.2) and
  assert variables + (deepest Main SP with interrupts on + deepest interrupt) <= RAM. This, not the reserve, proves the
  examples on the 64-B chips.

## 9. Byte-identical proof plan

Every PDK14 board must build the same images: the six `*-bare` boards (and the `-8mhz` twins once the console merges).
Reference (main 8eb5ad9b, installed CLI, SDCC 4.6.0, `--no-cache`) [BUILD, reference\hashes.tsv]:

| Board | blink | button | timer-blink | pwm-fade | traffic-light | empty Main |
|---|---|---|---|---|---|---|
| pfs154-bare | 50db931f | c5cce91b | dc49a792 | f9711abb | c06f79eb | 2a83bcd0 |
| pfs172-bare | 4cb41431 | 3887e717 | e3465ec6 | 940074e5 | 2b109aa3 | 630bf6da |
| pfs122-bare | 4cb41431 | 3887e717 | e3465ec6 | 940074e5 | 2b109aa3 | 630bf6da |
| pms154c-bare | 3128147e | 6fdb3d0d | 4e1af90a | d2d0699c | 803edbba | 2bfe2cf3 |
| pms171b-bare | 476b8438 | 352bbab9 | 66ca7a46 | 2f1bb4e3 | does not fit (RAM) | 3cc4ba80 |
| pms152-bare | 476b8438 | 352bbab9 | 349a1271 | does not fit (13 B) | does not fit | 3cc4ba80 |

Full 64-digit hashes and the memory-report lines: `reference\hashes.tsv`. The empty Main is
`programs\Empty\bin\Release\net10.0\Empty.dll` (`class Program { static void Main() { } }`). Script:
`scripts\reference-hashes.ps1` (copy it, change the CLI path to the branch's Release build and the output folder).
After the console merge, take new references from merged main before starting (the console must not change these, but
check). What can move an image although "nothing changed": the ORDER of RuntimeSources (library member order), renamed
global symbols (SDCC's linker pulls library modules by its symbol hash table), a new .s file in the library list placed
before others. Equates, `.if`/`.ifdef` that keep the PDK14 text, comments, file names and module names do not reach the
.hex [last round's proof].

## 10. Split for implementers

Before anything: padauk/console-8mhz merges (it edits PadaukRuntime.cs, the csproj, the six chip and board files,
Pdk14Chip, PadaukExampleTests). Each agent: its own branch from origin/main after that, its own worktree, absolute paths,
`tools/test.ps1 -Area` only, push its branch.

### C1a: the cores in the Padauk runtime, targets and flasher (one agent)

Owns: `targets/arch/pdk14.json` (add "pdk" only), new `targets/arch/pdk13.json`, `pdk15.json`;
`src/ChipSharp.Runtime.Padauk/**` (PadaukRuntime.cs: ChipName, core bounds, optional port B, PDK_CORE, the PWM-pin and
register-table includes, PADIER; every padauk_*.s: the `.if`/`.ifdef` guards; padauk_startup.c); the console files' guards
(after its merge); `src/ChipSharp.Flasher.EasyPdkProg/OtpProgram.cs`, `EasyPdkProgFlasher.cs` (per core constants);
tests: PadaukRuntimeTests (+ the address-bound and assemble-per-core theories, the grep test), EasyPdkProgOtpTests (cases
for 13/15-bit images), CSdccTests.Ports, HardwareContractTests 517; `tools/test-map.json` (the pdk13/pdk15 arch paths);
CHANGELOG. Must not touch: Simulators, new chip files, examples.
Proof: section 9, all boards. Scratch chips for its own tests (a synthetic target that inherits pdk13 without port B)
live in the test, not in targets/.

### C1b: the cores in chipsim (one agent, in parallel with C1a)

Owns: `src/ChipSharp.Simulators/Pdk14/**` (PdkCore decode tables, Pdk14Cpu, Pdk14Chip, Pdk14ChipModel; the six models
only to add defaults), tests Simulators/Pdk14CpuTests, Pdk14ChipTests (+ the assembler-driven decode tests per core),
SimulatorTargetTests (the core check: needs C1a's "pdk.core", so add it at C2 or read the arch name), CHANGELOG.
Must not touch: Simulation.cs (C2/C3 add the entries), the runtime. Proof: every existing PDK14 chipsim test unchanged;
the five examples' chipsim runs in PadaukExampleTests unchanged.

### C2: the PMS150C (one agent, after C1a and C1b)

Creates: `chips/pms150c.json` (section 4.1, each fact cited), generated `pms150c_*.h`, `targets/chip/pms150c.json`,
`targets/board/pms150c-bare.json` and `-8mhz`, `Models/Pms150cModel.cs`; optional `pms15a-bare` (D2) and
`pms154b-bare` (D4); `docs/targets/pms150c.md`. Additive one-line edits: Simulation.cs (map entry, usage text),
ChipFiles.Generated, ChipHeaderTests InlineData, each examples/padauk-*/README.md (its row: does it fit, its package
rows: S08/D08 like the PFS154's SOP8 row, U06 like the SOT23-6 row), CHANGELOG. Tests: a PmsTiny runtime test (no PB
equates, no cneqsn in the PDK13 images, PADIER 0xf9, Pin 8 refused by check if C1a adds that check), the OTP check on
pms150c-bare. Expect: blink, button, timer-blink fit with "link.stack" 36; pwm-fade and traffic light "does not fit".

### C3: the PFS173 (one agent, in parallel with C2, if D3 = yes)

Creates: `chips/pfs173.json`, `pfs173_*.h`, `targets/chip/pfs173.json`, `targets/board/pfs173-bare.json` (+ `-8mhz`),
`Models/Pfs173Model.cs`, `docs/targets/pfs173.md`. Additive edits as C2 (its README rows: everything fits, sizes as the
PFS172's, section 2.2). Port C (S20/H20 only) stays out: "ports" A and B only, the 16-pin package's pins.
Q1 (xor.io) must be settled before it lands: until a real chip answers, take the safe Pin.Toggle on PDK15.

### C4: examples for the tiny chips and the stack test (one agent, after C2; C3 if it runs)

- Two new examples, ChipSharp's own, built and checked on every Padauk board (D7 for the names):
  `examples/padauk-soft-fade` (the SoftFade2 program: a fade by hand, Pin.Write + DelayMicroseconds, bytes only) and
  `examples/padauk-tiny-lights` (TinyLights2: a three-light state machine in one byte, the button polled). Their
  folders, csproj, Program.cs, README.md (sizes per board), ChipSharp.slnx lines, test-map rule (the
  `examples/padauk-*/**` glob covers them).
- PadaukExampleTests: the two names; the stack test of 8.7; the button README: "PA0: not in SOT23-6 packages".
- Docs: docs/targets/padauk.md (or the chip pages) gain the tiny chips; docs/targets/index.md rows and docs/index.md by
  the coordinator at merge.

### C5 (optional, later, D9): 8-bit pin calls on the tiny targets (C backend + runtime + contract), PDK14 unchanged.

### Shared files: additive only

`tools/test-map.json`, `src/ChipSharp.Simulators/Simulation.cs`, `tests/.../Chips/ChipFiles.cs`, `Chips/ChipHeaderTests.cs`,
the five example READMEs (C2 and C3 each add a row: expect one-line conflicts, the second merge resolves them),
`ChipSharp.slnx` (C4), CHANGELOG.md, `docs/targets/index.md` (coordinator). C1a and C1b touch disjoint folders.

## 11. Example pins and fit

### 11.1 Pins

| Use | PMS150C | PFS173 |
|---|---|---|
| LED | PA4 (4): S08/D08 pin 6, U06 pin 1 | PA4, as the PFS154 |
| Button (pin event) | PA0 (0): S08/D08 pin 7; none in U06 | PA0 (M10, S14, S16, S08) |
| PWM | PA3 (3), TM2 output 10: S08 pin 5, U06 pin 6 (also PA4, output 11) | PA3, as the PFS154 |
| Soft fade | PA3 (any pin) | PA3 |
| Tiny lights | PA3 red, PA6 green, PA7 yellow, PA0 button: S08/D08 only | same pins |
| Console TX (when merged) | PA7: S08/D08 pin 2 | PA7 |

### 11.2 Fit on the PMS150C (1008 words, 64 B) [BUILD]

Words: the pdk13 builds (upper bounds, 2.2). RAM: variables. Stack: measured with `tools\StackMeter` on the PFS154 model
(the same code paths; the cneqsn rewrite adds no stack): 3000 ms of chipsim time, PA0 driven low and high every 37 ms
for the button programs; "worst" = deepest Main SP with interrupts on + the deepest interrupt (an upper bound).
The same method confirmed the traffic light's 48 B (38 seen, 48 worst), the figure targets/arch/pdk14.json cites.

| Program | Words | Variables | Stack seen / worst | Total (worst) | With reserve 48 / 40 / 36 | Fits the PMS150C |
|---|---|---|---|---|---|---|
| empty Main | 108 | 3 | 9 / 9 | 12 | yes | yes |
| padauk-blink | 265 | 9 | 19 / 19 | 28 | 57 / 49 / 45 | **yes** |
| padauk-button | 428 | 12 | 28 / 40 | 52 | 60 / 52 / 48 | **yes** (S08/D08) |
| padauk-timer-blink | 603 | 23 | 31 / 39 | 62 | 71 refused / 63 / 59 | **yes**, 2 B spare |
| soft fade (SoftFade2, new) | 389 | 19 | 25 / 25 | 44 | 67 refused / 59 / 55 | **yes** |
| tiny lights (TinyLights2, new) | 613 | 27 | 25 / 25 | 52 | 75 / 67 refused / 63 | **yes** (S08/D08) |
| padauk-pwm-fade | 821 | 45 | 29 / 29 | 74 | refused | **no**: 10 B over even measured |
| padauk-traffic-light | 1445 | 72 | 38 / 48 | 120 | refused | **no**: SDCC's linker refuses (1407 > 1024 words, 72 > 64 B) |

Tried and dropped: a hardware fade with byte steps (FadeByte: 797 words, 45 B, the same RAM: SDCC's 4-byte temporaries
for the C# int arguments), an int-based software fade (SoftFade: 33 B), TinyFade (51 B), TinyLights with int loops (27 B,
like TinyLights2). The PFS154 numbers of the new ones: soft fade 388 words, 19 B; tiny lights 609 words, 27 B.
PMS15A, if it keeps the IDE's 0.5K limit (D2): blink, button and the soft fade fit (265-428 words); timer-blink and the
tiny lights do not (603, 613 words). PFS173: everything fits (sizes as the PFS172's; traffic light 1424 words, 72 B).
Side finding (D8): measured, the hardware pwm-fade needs 47 + 29 = 76 B, so it would fit the PMS152 (80 B) with a
measured reserve; today's 48 B refuses it.

## 12. Licences

| Source | Licence | What we take |
|---|---|---|
| Padauk datasheets (PMS150C V1.13, PFS173 V1.05) | (c) PADAUK Technology, all rights reserved | facts only (addresses, bits, pinouts, sizes), cited by section |
| free-pdk/pdk-includes | GPL-2.0-or-later with a linking exception for programs compiled with SDCC (device.h header) | facts only (addresses, trim/fuse words, ROP bits); never a header's text |
| free-pdk/easy-pdk-programmer-software (fpdkicdata.c, fpdkiccalib.c, Examples' pdkcommon.h) | GPL-3.0 | facts only (names, ids, sizes, exclusions, the marker's layout and opcodes as interoperability data) |
| free-pdk.github.io (instruction sets, chips, tutorial) | MIT (the site's repository, as the last handoff found) | the instruction tables as facts |
| SDCC 4.6.0 and ucsim | GPL | its behaviour (ports, limits, truncation); never linked or copied |
| PdkSharp | GPL-3.0 | the socket wiring and programming lines as facts |
| LCSC | product data | part numbers, stock, prices (they change) |

ChipSharp is Apache-2.0: none of the above is pasted into it. The decode tables of 8.4 are written from the published
instruction tables and checked against the assembler's output, not copied from ucsim or SDCC sources.

## 13. Buy list (new lines only; D:\Projects\buy-list.md and the desktop's list already have the PFS154, PMS150C,
PFS122, PMS154C, PMS171B, PMS152, the SOP8 clamshell, SOP16/SOP14 adapters and jumper wires)

```
### Next cores (preparer 2026-12-11, padauk-cores handoff)

| Qty | Part | LCSC | Why |
|---|---|---|---|
| 5 | PFS173-S16 (or -D16, or -S08 C337970) | C337972 | The PDK15 flash chip (3K words, 256 B). LCSC: "stop_product", 0 in stock: buy only if a shop still has it. The PFS154's pinout: the D16 goes straight into the DIP-16 socket. |
| (10) | PMS150C-U06 | C168658 | Optional: the SOT23-6 PMS150C ($0.054 at 10, in stock). Needs a SOT23-6 adapter and six wires; no PA0 or PA7, so no button or console. The S08 (C129127) is already listed. |
| (1) | SOT23-6 to DIP adapter | - | Only with the U06 chips. |
```
Not to buy: PMS15A (no listing found; Padauk removed it from the datasheet), PMS154B (0 in stock; the PMS154C is the
same for easypdkprog), and the read-only chips.

## 14. Decisions, risks, open questions

Decisions (recommendation first):
- D1 Arch files pdk13.json and pdk15.json inherit pdk14.json; the runtimes keep their names ("pdk14", "padauk") and
  global symbols; chipsim keeps Pdk14* class names with a Core. (Recommended: no PDK14 image risk, fewest shared edits.)
- D2 PMS15A: (a) no board (recommended: not sold, identical die); (b) `pms15a-bare` inheriting pms150c with ic
  "PMS15A" and the PMS150C's 1008 words (free-pdk: the 0.5K limit is the IDE's); (c) the same with ~500 words
  (the exact reserved area is not confirmed).
- D3 PFS173 now, though discontinued and out of stock at LCSC? (Recommended: yes for the code, in parallel with C2: it is
  data on the same layer and keeps PDK15 honest; buy only if a shop has it.)
- D4 `pms154b-bare` (a board of the PMS154C, ic "PMS154B"): only if the owner has or buys PMS154B chips.
- D5 Stack reserve on the 64-B chips: "link.stack" 36 (recommended; blink, button, timer-blink and both new examples pass
  the check and their measured worst cases fit), or 40 (the tiny lights refused), or keep 48 (only blink and button).
  The reserve is a heuristic for user programs; the examples are proven by the stack test (8.7).
- D6 `"clock": false` on the PMS150C (refuse DateTime/Stopwatch: their code and the date's tables are big for 1K words).
- D7 New example names: `padauk-soft-fade`, `padauk-tiny-lights` (or other names), built for every Padauk board.
- D8 Lower the PMS152's/PMS171B's stack reserve from measurements so the hardware fade fits the PMS152 (47 + 29 = 76 of
  80 B)? Changes only the memory report text and the README row, not images.
- D9 8-bit pin calls for the tiny targets (C5): later, after the PMS150C works.
- D10 easypdkprog stays 1.3 (PMS150G/PMS15B, PFS123 are only in its development branch).

Risks:
- Silent truncation (3.4): a wrong address in a chip file assembles into another register. Mitigated by the bound
  checks and the test in 8.7.
- PDK13 SDCC is "under development" (manual); SDCC bug #4203 (dropped volatile read, pdk13/15 unchecked).
- Q1 below (xor.io on the PFS173).
- The PMS150C's stack margin is thin (timer-blink 62 of 64 B): any growth in the timer or pin code must be re-measured.
- PFS173: no shop stock found; the datasheet used is V1.05 (2020), the last Padauk published.
- The PMS150C word sizes in 11.2 are upper bounds (port-B paths kept); C2 measures the real ones.
- The console's swapc (PDK13) and its cycle timing need their own check in chipsim.

Open questions:
- Q1 Does `xor io, a` work on the PFS173? free-pdk: "-" [FPDK-ISA15]; the datasheet lists it [PFS173-DS 7.4].
- Q2 The PMS15A's real limit and reserved words (datasheet withdrawn).
- Q3 The PFS173's reserved area: its 5.1 text says 32 words, its table 64 (0xBC0-0xBFF); the handoff takes the table.
- Q4 ROP's reset value on the PFS173 (as on the PFS172: undocumented; the start-up writes 0).

## 15. Sources

- [PMS150C-DS] PADAUK, PMS150C Family datasheet V1.13, 2026-04-24 (PDK-DS-PMS150C-EN-V113),
  https://www.padauk.com.cn/upload/doc/PMS150C%20datasheet_EN_V113_20260424.pdf. Used: p.6 revision history, 1.2-1.4,
  §3 and the p.9 pin figure, 4.1, 5.1 Table 1, 5.3, 5.4.3 Table 2, 6.1-6.19, 7.8-7.9, 8, 9.1.1.
- [PFS173-DS] PADAUK, PFS173 datasheet V1.05, 2020-06-19 (PDK-DS-PFS173-EN_V105),
  http://www.padauk.com.tw/upload/doc/PFS173%20datasheet_v105_EN_20200619.pdf (the link free-pdk gives, via the Web
  Archive). Used: 1.2-1.4, §3 pin figures p.10-11, 4.1, 5.1 Table 1, 5.3, 5.4.3 Table 3, 6.3-6.37, 7.4, 8.
- [PDK-LIST] padauk.com.tw OTP product list (product/index.aspx?kind=41, show.aspx?num=105&kind=41): PMS150C/G,
  PMS152/G, PMS154C/G, PMS171B listed; no PMS154B, no PMS15A.
- [FPDK-ISA13], [FPDK-ISA14], [FPDK-ISA15] https://free-pdk.github.io/instruction-sets/PDK13 (PDK14, PDK15): opcode
  tables, widths, the optional-instruction tables per device.
- [FPDK-chips] https://free-pdk.github.io/chips/ ; [FPDK-PMS15A] .../chips/PMS15A ; [FPDK-PFS173] .../chips/PFS173.
- [INC] free-pdk/pdk-includes, master: device.h (PMS150C/PMS15A -> pms150c.h; PFS173/PFS123 -> pfs173.h; licence
  header), device/pms150c.h, pfs173.h, pms154b.h, pms154c.h. https://github.com/free-pdk/pdk-includes
- [EPP-1.3] free-pdk/easy-pdk-programmer-software tag 1.3: fpdkicdata.c, fpdkiccalib.c; `easypdkprog list` (1.3, from
  %LOCALAPPDATA%\ChipSharp\tools\easypdkprog-1.3) run here: `easypdkprog-list.txt`. [EPP-dev] the same repository,
  branch development, fpdkicdata.c. [EPP-EX] Examples/src/easypdk/pdkcommon.h (the marker macros).
- [SDCC-MAN] SDCC 4.6.0 manual, doc\sdccman.txt in the installed SDCC (sections 3.1, 3.5.7, 3.6, the -m options);
  [SDCC-CL] doc\ChangeLog.txt; [SDCC-KB] doc\knownbugs.html; [SDCC-BUGS] https://sourceforge.net/p/sdcc/bugs/3259/,
  /3987/, /4203/, /4212/.
- [LCSC] https://wmsc.lcsc.com/ftps/wm/product/detail?productCode=<C...> read 2026-12-11 for C129127, C168658, C337972,
  C337970, C49173944 (PFS123B-S08A, 0 in stock), C129128, C2909819 (PMS150G-S08, 0 in stock); no PMS15A listing
  found by web search.
- [PDKSHARP] D:\Projects\PdkSharp\README.md at 0663079 (status, "One-time programmable ICs", Step 6, the socket, parts).
- [CONSOLE] D:\Projects\ChipSharp-worktrees\padauk-console (branch padauk/console-8mhz at 815c568c plus uncommitted
  files, read 2026-12-11): padauk_console*.s use `swapc.io` and 7 `cneqsn`; `-8mhz` twin boards.
- [CODE] ChipSharp main 8eb5ad9b, the files named in section 7.
- [BUILD] this preparer's builds, 2026-12-11: the installed global `chipsharp` tool
  (0.3.0-dev, commit 8eb5ad9), SDCC 4.6.0 #16555; the hand builds of section 2.2 (`scripts\rebuild.sh`,
  `scripts\measure.py`, `scripts\relsizes.py`); `tools\StackMeter` (against
  D:\Projects\ChipSharp\src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.dll, built 2026-12-11 17:45 after
  8eb5ad9b); `reference\hashes.tsv`.

## 16. Coordinator's decisions (2026-12-11, binding for C1a-C4)

The owner said to go on without waiting, so the coordinator took the recommendations:
- D1 yes: pdk13.json and pdk15.json inherit pdk14.json; runtime names and global symbols stay; chipsim keeps Pdk14*
  class names with a Core.
- D2 (a): no PMS15A board (not sold; identical die). D4: no PMS154B board for now.
- D3 yes: the PFS173 in code (C3 in parallel with C2); buy only if a shop has it.
- D5: "link.stack" 36 on the 64-B chips, the examples proven by the stack test (8.7).
- D6 yes: "clock": false on the PMS150C.
- D7: `examples/padauk-soft-fade` and `examples/padauk-tiny-lights`.
- D8: C4 may lower the PMS152's/PMS171B's reserve only where the stack test proves the examples' worst case fits; no
  image may change.
- D9: later (not in this round). D10: easypdkprog stays 1.3.
- Q1: the safe Pin.Toggle (no `xor io, a`) on PDK15 until a real PFS173 answers.
- Start: C1a and C1b once padauk/console-8mhz is merged into main.
