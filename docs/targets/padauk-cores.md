# Padauk cores: PDK13, PDK14 and PDK15

See also: [PFS154](pfs154.md), whose page describes the Padauk runtime, and [PFS154 and STM8S103 (through C and
SDCC)](pfs154-stm8s103.md), what the Padauk chips share: the C code generator, SDCC, floats, limits and flashing.

The chips on the PDK13 and PDK15 cores: the [PMS150C](pms150c.md) (`pms150c-bare`, PDK13, one-time programmable, 1K
words and 64 bytes of RAM), its successor the [PMS150G](pms150g.md) (`pms150g-bare`, PDK13, OTP, written by
ChipSharp's own client) and the [PFS173](pfs173.md) (`pfs173-bare`, PDK15, flash, 3K words and 256 bytes). The
runtime, the targets' architectures and the flasher know the three cores, and each chip is data on them. Nothing here
has been tried on a real board (December 2026).

## Two back ends

Each core builds with ChipSharp's own code generator, assembler and linker, or through C and SDCC: the flash chips
default to the first, the one-time programmable ones to the second. [Two back ends](pfs154.md#two-back-ends) has what
each takes on a chip of each core; [the contracts](../contributing/padauk-backend.md) say how the own one works.

## The three cores

Padauk's chips have one of a few cores, which differ in the width of their instruction words and so in how far an
instruction reaches. SDCC 4.6.0 builds for three of them (`sdcc -mpdk13`, `-mpdk14`, `-mpdk15`), and easypdkprog 1.3
writes chips of each:

| | PDK13 | PDK14 | PDK15 |
|---|---|---|---|
| Instruction word | 13 bits | 14 bits | 15 bits |
| Program memory `goto` and `call` reach | 1K words | 2K words | 4K words |
| RAM the byte instructions reach | 64 bytes | 128 bytes | 256 bytes |
| I/O registers (`mov.io`, `set0`, `set1`, `t0sn`, `t1sn`) | 32 (0x00-0x1f) | 64 (0x00-0x3f) | 128 (0x00-0x7f) |
| Instructions the runtime does without | `cneqsn`, `swapc` | - | - (`xor io, a`, below) |
| Chips | [PMS150C](pms150c.md), [PMS150G](pms150g.md) | PFS154, PFS172, PFS122, PMS154C, PMS171B, PMS152 | [PFS173](pfs173.md) |
| Architecture file | `targets/arch/pdk13.json` | `targets/arch/pdk14.json` | `targets/arch/pdk15.json` |

Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/PDK13, PDK14, PDK15) and SDCC 4.6.0's
manual (3.1). `pdk13.json` and `pdk15.json` inherit `pdk14.json` and say only what differs: SDCC's port and the core
(`"pdk"`: its number, its I/O registers, its words of program memory and its bytes of RAM). Everything else, the C code
generator, the stack growing up from the variables, the runtimes `pdk14` and `padauk`, is the same. A chip's file
inherits its core's: `pms150c` inherits `pdk13`, `pfs173` inherits `pdk15`.

## What the runtime does on each core

One set of runtime files builds for every core. For each build the runtime writes the core into `padauk_io.inc`
(`PDK_CORE`, the I/O space), and the assembly takes the form the core has:

- **No `cneqsn` on the PDK13.** Where the runtime compares and skips with `cneqsn`, the PDK13 has `ceqsn` and a jump
  past the instruction instead: the same result, one word more each time. The PDK14 and PDK15 keep `cneqsn`, so their
  images do not change.
- **No `swapc` on the PDK13.** The console puts each bit on its pin with `swapc`, one cycle. On the PDK13 two skips do
  it (`t0sn` on the carry, then `set0` or `set1`), 6 cycles whichever the bit is, so every bit still lasts the same
  number of cycles; the console's speed is worked out for those (a bit takes 17 cycles at least, not 12). 57600 baud at
  2 MHz and 115200 at 8 MHz are the same on every core.
- **`Registers.Read` and `Write` reach the whole I/O space** of the core: 32, 64 or 128 registers. An address past it
  reads 0 and is not written.
- **`Pin.Toggle` on the PDK15** reads, changes and writes the port with interrupts off, as `Pin.Write` does, instead of
  one `xor io, a`: free-pdk marks that instruction as not there on the PFS173, while the PFS173's datasheet lists it.
  Until a real PFS173 says which, the PDK15 takes the form every chip has (a few words more).

## What differs between chips is data

What a chip has is its target file's, and the runtime reads it there:

- **Port B.** A chip without port B (the PMS150C) has no `"B"` in its `"ports"`, and no port B registers or PB0
  interrupt in its file: the runtime leaves the port's code out (smaller pin functions; the pin event on PA0 alone). Pins
  8 and up are then no pins: `chipsharp check` refuses one a program gives as a constant ([Pins the chip does not
  have](#pins-the-chip-does-not-have)), and the runtime ignores one it is given while the program runs, as it ignores
  any number no pin has.
- **PWM pins.** Each PWM pin's timer and output are in `"padauk": { "pwmOutputs": ... }`, by pin number: for the
  PFS154, PA3 is TM2's output 2, PB2 and PB4 its outputs 1 and 3, PB5 to PB7 TM3's outputs 1 to 3; for the PMS150C,
  PA3 and PA4 are TM2's outputs 2 and 3. The pins there must be those of `"pinFunctions": { "pwm" }`, which `chipsharp
  check` holds a program's constant pins to.
- **The digital inputs of port A** (PADIER) are all on, unless the chip has bits to keep off: `"padauk": { "padier" }`
  (the PMS150C's bits 1 and 2).
- **The factory's IHRC trim and the code options** are where they were: `"padauk": { "factoryIhrcTrim", "rop" }` and
  the chip's ROP register.

## Pins the chip does not have

A pin a program gives as a constant must be one its chip has. `chipsharp check` (and so `chipsharp build`) holds it to
the target's `"ports"`, each port with the bits of it that are pins, numbered port * 8 + bit, wherever the target lists
no pins of its own for what the program does with it (`"pinFunctions"`: the PWM pins and the pin event's have their
lists and messages). On the PMS150C, which has PA0 and PA3-PA7 only:

```text
the target 'pms150c-bare' has no pin 8: 1 place in the top-level statements (IL_0001). Its chip has pins 0 (PA0) and 3
to 7 (PA3 to PA7).
```

The rule is the target files', not the Padauk chips' alone: every target whose file gives its ports so has it (every
Padauk chip, where pins 1 and 2 are no pins either, and the STM8S103, whose package has 16 of its ports' pins). A pin
known only when the program runs is the runtime's to check: on a Padauk chip a number no pin has changes nothing.

## Addresses too wide for the core

SDCC's assemblers and linker cut an address too wide for the core to the core's width, with no error and no warning:
on the PDK13, a write to I/O register 0x32 (the PFS154's TM3C) lands in 0x12 (PAPH), another register. So the runtime
holds every address it writes into a build to the core: each I/O register of the chip's file, the console's port
registers and the ROP register must be within the core's I/O space, the factory trim's word within the words its `call`
reaches, and the chip's program memory and RAM within the core's. A chip file's mistake is an error that says what the
assembler would have made of it:

```text
Target 'pms150c-bare': "ioRegisters.tm3c" is "0x32"; it must be an I/O address of the PDK13 core, from 0 to 0x1f:
SDCC's assembler would cut 0x32 to 0x12, another one, with no error.
```

## The flasher

easypdkprog writes a chip of each core the same way, and calibrates its clock with the same ten-word marker. Only the
instructions' codes differ, which `chipsharp flash` takes from the target's core: the marker's `and a, #k`, the trim
easypdkprog writes in its place, and a blank word (all of the word's bits set). The check before writing a one-time
programmable chip ([the chipsharp command](../tools/chipsharp-command.md), "One-time programmable chips") reads
the PMS150C's 13-bit words as it reads the PMS154C's 14-bit ones (`chipsharp flash -t pms150c-bare` runs the program in
`chipsim pms150c` first). The PFS173 is flash: it is written as the PFS154 is.
