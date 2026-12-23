# padauk-hello

`Hello World!` on a Padauk chip's console, every half second, forever (`Console.WriteLine` and
`Timing.DelayMilliseconds(500)` in a loop). It is ChipSharp's own hello-world for the Easy PDK programmer (or the
owner's PdkSharp) and its run mode (`chipsharp start`, as easypdkprog's `start`), as free-pdk's `helloworld_pfs154` is,
at the same 8 MHz: each chip's board with `-8mhz`
(`pfs154-bare-8mhz`, ...). So writing it also checks the programmer's calibration at 8 MHz. The same C# runs on each
of ChipSharp's nine Padauk chips.

```
Connected @115200 baud
Hello World!
Hello World!
```

The chips have no UART. ChipSharp sends the console's text bit by bit on **PA7**, 8N1, at **115200 baud** at 8 MHz
(69 cycles a bit: 115942 baud, 0.6% fast) and 57600 at 2 MHz. PA7 is the Easy PDK programmer's line to its UART.
Before the first line the console sends a `U` (85, its bits 01010101) by itself: the programmer's run mode times it to find the speed, then
shows what comes after it. The program waits half a second before its first line, so that the programmer, which starts
listening a few milliseconds after it powers the chip, is listening when the `U` comes.

## Wiring

In the programmer (the Easy PDK programmer, or the owner's PdkSharp): the chip in its socket, nothing else. The
socket's pin 6 is PA7 of the PFS154's SOP16 and DIP16, which the PMS154C, PMS171B, PMS152 and PFS173 share: an SOP16
goes in through an SOP16-to-DIP16 adapter, an SOP8 through an SOP8-to-DIP8 clamshell with its pin 1 at the socket's
pin 5 (the PMS150C's and PMS150G's DIP8 goes straight in that way). The
PFS172 and the PFS122 need wires: their programming lines as their pages say, and PA7 (pin 2) to the socket's pin 6.

On its own: VDD and GND, and a USB-UART adapter's RX on PA7, its GND to GND, at the board's speed. At 8 MHz the chip
needs **VDD 3.5 V or more** on the PFS154, PMS154C, PMS152 and PFS173, 3.0 V on the PFS172, PFS122, PMS171B,
PMS150C and PMS150G (each datasheet's 4.1).

| Pin | To |
|---|---|
| PA7 (pin 7) | the programmer's UART RX (the socket's pin 6), or a USB-UART adapter's RX |
| VDD, GND | 5 V and GND (the program's clock is trimmed at 5.0 V when it is written) |

Pins are numbered port * 8 + bit: PA0-PA7 are 0-7, PB0-PB7 are 8-15. Where PA7 is (the chip's datasheet, section 2
or 3):

| Package | PA7 | VDD | GND |
|---|---|---|---|
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP16, DIP16 | 6 | 5 | 12 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP14 | 5 | 4 | 11 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: MSOP10 | 3 | 2 | 9 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP8; PMS150C, PMS150G: SOP8, DIP8 | 2 | 1 | 8 |
| PFS172, PFS122: SOP16 (S16A) | 2 | 1 | 16 |
| PFS172, PFS122: SOP14 | 2 | 1 | 14 |

No PA7, so no console: the SOT23-6 of every chip, the PMS171B's S08B, and the PFS172's and PFS122's 10-pin packages
and SOP8. The PMS152's SOT23-6 is not checked here yet.

## Build, flash, see the text

In this folder, after `dotnet build -c Release` of the repository, for the PFS154 (for another chip, its board from
the table below; `COM6` is the programmer's port):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukHello.dll -t pfs154-bare-8mhz
chipsharp flash bin\Release\net10.0\PadaukHello.dll -t pfs154-bare-8mhz
chipsharp start -t pfs154-bare-8mhz --port COM6
```

- `build` makes `chipsharp-output\pfs154-bare-8mhz\PadaukHello.hex` and says how much of the chip it takes (the table
  below).
- `flash` builds it, then writes it through the programmer with ChipSharp's own client of its protocol
  (`easypdk-client`, [docs/tools/easypdk-client.md](../../docs/tools/easypdk-client.md)), which also trims the chip's
  oscillator for 8 MHz: `calibrating the IHRC for a system clock of 8000000 Hz at 5.0 V`, then the calibration's
  result (`IHRC calibrated: ... Hz for 8000000 Hz at 5.0 V`). `--flasher easypdkprog` writes it with easypdkprog
  instead, the fallback (`chipsharp setup -t pfs154-bare-8mhz --with-fallback` installs it).
- `start` runs the chip in the programmer's socket, as easypdkprog's run mode does: `COM6: the PFS154 runs in the
  programmer's socket at VDD 5.0 V; its serial port follows`, then a `Hello World!` line every half second. Ctrl+C
  stops it and switches the supplies off. `--vdd 3.5` runs the chip at 3.5 V instead of 5.0 V; at 8 MHz no lower on
  the PFS154, PMS154C, PMS152 and PFS173.
- For another chip, its board names it: `chipsharp start -t pfs122-bare-8mhz --port COM6` for the PFS122, and so on.

The PMS154C, PMS171B, PMS152, PMS150C and PMS150G are one-time programmable: a write is for good, and each `flash`
needs a new, blank chip. `flash` checks first: the program must run in chipsim, then the chip is read, and only a blank
one is written (the PMS150G by ChipSharp's own client alone: easypdkprog cannot write it,
[PMS150G](../../docs/targets/pms150g.md)).

Without a chip, run it in ChipSharp's simulator (`src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). Its
name for each chip is the board's without `-bare`; `--console PA7` reads PA7 as the programmer would:

```
chipsim pfs154 chipsharp-output\pfs154-bare-8mhz\PadaukHello.hex --console PA7 --ms 1600
```

It prints the speed it measured from the `U`, `CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)`, then `CONSOLE: Hello
World!` at about 500, 1000 and 1500 ms.

## On each chip

Measured with `chipsharp build ... --no-cache` (December 2026). RAM is the program's variables: each board keeps 48
bytes more for the stack (the PMS150C and PMS150G 36). Each runs in chipsim; none has been tried on a real chip yet.

The PFS chips' rows are ChipSharp's own back end's, their default; the PMS chips' are SDCC's, theirs. `--backend sdcc`
or `--backend own` builds the other way ([Two back ends](../../docs/targets/pfs154.md#two-back-ends)); with the own back
end the stack is the build's bound, which the RAM the variables leave must hold, not the 48 or 36 bytes above.

| Chip | Board | Program memory | RAM | Packages | |
|---|---|---|---|---|---|
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare-8mhz` | 389 of 2016 words | 21 of 128 bytes | SOP8 and larger | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare-8mhz` | 391 of 2016 words | 21 of 128 bytes | SOP14 and SOP16 | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare-8mhz` | 391 of 2016 words | 21 of 128 bytes | SOP14 and SOP16 | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare-8mhz` | 419 of 2024 words | 21 of 128 bytes | SOP8 and larger | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare-8mhz` | 421 of 1512 words | 21 of 96 bytes | SOP8 and larger | runs in chipsim |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare-8mhz` | 421 of 1254 words | 21 of 80 bytes | SOP8 and larger | runs in chipsim |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare-8mhz` | 435 of 1008 words | 21 of 64 bytes | SOP8, DIP8 | runs in chipsim |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare-8mhz` | 435 of 1008 words | 21 of 64 bytes | SOP8, DIP8, SOT23-8 | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare-8mhz` | 391 of 3008 words | 21 of 256 bytes | SOP8 and larger | runs in chipsim |
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | 391 of 2016 words | 21 of 128 bytes | SOP8 and larger | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare` | 393 of 2016 words | 21 of 128 bytes | SOP14 and SOP16 | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare` | 393 of 2016 words | 21 of 128 bytes | SOP14 and SOP16 | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare` | 421 of 2024 words | 21 of 128 bytes | SOP8 and larger | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare` | 423 of 1512 words | 21 of 96 bytes | SOP8 and larger | runs in chipsim |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare` | 423 of 1254 words | 21 of 80 bytes | SOP8 and larger | runs in chipsim |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare` | 434 of 1008 words | 21 of 64 bytes | SOP8, DIP8 | runs in chipsim |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare` | 434 of 1008 words | 21 of 64 bytes | SOP8, DIP8, SOT23-8 | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare` | 393 of 3008 words | 21 of 256 bytes | SOP8 and larger | runs in chipsim |

At 2 MHz (the boards without `-8mhz`) the console sends at 57600 baud, and its wait takes 2 words more (1 word less
on the PMS150C, whose PDK13 console puts each bit on PA7 with two skips). Of the
PFS154's 421 words, the console takes about 225 (the bytes on PA7, the `U`, the text's UTF-8) and 12 of the 21 bytes of
RAM; the text `Hello World!` 20 words (a word a byte, with its length and type); the start-up and the delay the rest (a
program with the delay alone takes 170 words and 9 bytes). The sizes differ from chip to chip by a few words, as the
blink's do: the flash chips call the factory's trim of the oscillator, and five chips write their code options.
