# The AVR bootloaders' scenarios

Each run is a real flash through a board's real bootloader, in chipsim: ChipSharp's own flasher (`chipsharp flash`,
avr-serial) wrote a ChipSharp program over chipsim's serial port on TCP into Optiboot (the Uno), ATmegaBOOT (the older
Nano) or Caterina (the Pro Micro), read it back, and the bootloader started it. What came on the TCP port was recorded
(`--serial-record`), and a scenario plays it back (`--serial-replay`) through the same code with no socket, so it prints
what the live run printed, cycle for cycle (docs/contributing/chipsim-avr.md, phase 3). Recorded on Linux on 2026-12-22,
ChipSharp at commit 66ea6d0 (chipsim and the CLI built from it).

- `scenarios.jsonl`: one run a line: its `id`, the `board` (the flasher's target), the `chip`, the `bootloader` (a key
  of `bootloaders.json`), the `image` already in the flash, if any (a file of `../avr/programs`), the program the session
  `flashed` (one too), `what` happens, the `args` chipsim got after the chip (with `{bootloader}`, `{image}`,
  `{input:session}`, `{usart0}`, `{usb-file}` and `{flash-file}` in place of the files), the `inputs`, the `expected`
  files, the SHA-256 of the flash at the end (`flash_sha256`, what `--flash-file` wrote) and the `exit` code.
- `inputs/<id>.session.txt`: the recorded session: a line for each connection, piece of data and close, at the CPU
  cycle the chip took it.
- `expected/<id>.txt`: what chipsim printed, with the same placeholders in place of those files' paths;
  `<id>.usart0.bin` or `<id>.usb-file.bin` the bytes the chip sent on the port (the bootloader's answers, then the
  program's text).
- `recording/<id>.flasher.txt`: what `chipsharp flash` printed in the live run, and `<id>.terminal.txt` what a
  terminal that opened the port after it received. Not compared: the live run's record.
- `bootloaders.json`: each bootloader by its SHA-256, its source and its licence; `bootloaders/` the one kept here.

## The bootloaders

| Key | Bootloader | Licence | Where it is |
|---|---|---|---|
| `optiboot` | Optiboot 4.4, `optiboot_atmega328.hex` | GPL-2.0-or-later | not here: Arduino's AVR core 1.8.8 |
| `atmegaboot` | ATmegaBOOT_168, `ATmegaBOOT_168_atmega328.hex` | GPL-2.0-or-later | not here: Arduino's AVR core 1.8.8 |
| `caterina-promicro16` | Caterina, SparkFun's Pro Micro 5 V build, `Caterina-promicro16.hex` | LUFA's | `bootloaders/`, with its licence and SparkFun's notice; THIRD-PARTY-NOTICES.txt |

The two GPL bootloaders are not in the repository. A runner (none is in the repository yet: the tests' move from
tools/avr-sim to chipsim brings one) finds each by its SHA-256, in this order: in a folder it is
given (the folder of Arduino's AVR core, in its own layout, or a folder with the file alone), then in setup's tools
folder, where `chipsharp setup` puts Arduino's AVR core 1.8.8 as the tool `arduino-avr-core` (with the AVR boards'
`--with-emulators` once the tests move from tools/avr-sim to chipsim: targets/arch/avr.json)
(`https://downloads.arduino.cc/cores/staging/avr-1.8.8.tar.bz2`, the archive `bootloaders.json` pins by SHA-256, as
Arduino's package index gives it): `bootloaders/optiboot/optiboot_atmega328.hex` and
`bootloaders/atmega/ATmegaBOOT_168_atmega328.hex` under its top folder. A scenario whose bootloader is not found, or has
another SHA-256, is skipped with the bootloader's `missing` text, which names the file, its SHA-256 and how to get it.

## The runs

| Id | Board | What |
|---|---|---|
| 0001 | `uno` | Optiboot alone; the flasher's connection resets the chip, as opening an Uno's port does; 40 pages written and read back; Optiboot starts the program through its watchdog; a terminal opens the port (the Uno resets again) and types a line, which the program echoes |
| 0002 | `nano-old-bootloader` | ATmegaBOOT alone; the same flash at 57600 baud; ATmegaBOOT jumps to the program once nothing more comes; a terminal types a line |
| 0003 | `promicro` | Caterina alone, which stays in itself with no program; 42 pages over the USB serial port; after its `E` Caterina starts the program, which comes up on USB as its own port; a terminal reads its ticks |
| 0004 | `promicro` | a program already running; the connection touches the port at 1200 baud (`--serial-touch`), the program resets into Caterina, and the flasher writes another program over it |

The two Pro Micro runs end with exit code 3: Caterina stalls the host's SET_CONTROL_LINE_STATE, and chipsim's USB host
counts that as an error, as it prints it (src/ChipSharp.Simulators/Avr/Usb32u4.cs, its fix 3).

## Recording a run again

```
chipsim atmega328p --boot optiboot_atmega328.hex --ms 10000 --serial-tcp 5751 --serial-record session.txt --usart0 usart0.bin --flash-file flash.bin
chipsharp flash <program.hex> -t uno --port socket://127.0.0.1:5751
```

chipsim keeps simulated time to the PC's while it serves the port, so the flasher's timeouts are the board's. Start it,
then the flasher; the session file and the run's output are then one scenario (the output with the placeholders put in).
