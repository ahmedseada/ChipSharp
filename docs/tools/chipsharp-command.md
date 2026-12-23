# The chipsharp command

| Command | What it does |
|---|---|
| `chipsharp build <program.dll> [-t <target>] [-o <folder>] [--keep] [--verify-heap] [--no-cache] [--quiet-notes] [--quiet-warnings] [--emit bytecode] [--engine native\|interpreter] [--backend own\|sdcc] [--live-loader]` | Compiles the program for a target (default `host`) into `chipsharp-output\<target>\` (or `-o`): prints the file (`.exe`, `.uf2`) and what it takes of the chip. On a board that builds a program that uses Wifi as an ESP-IDF app (`esp32s3-devkitc`, `esp32s3-n16r8`) it also says which build it made and the CPU's clock: `esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)`, or `the freestanding build, as the program uses no ESP-IDF feature (the CPU at 40 MHz)`; see [A program that uses Wi-Fi](../targets/esp-idf.md). `--keep` also writes the TIR (`.tir`) and LLVM IR (`.ll`) there, and for a chip the `.elf`. `--emit bytecode` writes the program as ChipSharp bytecode for the target instead, `<program>.csbc` (with `--keep` its disassembly too), see [Bytecode](../contributing/how-it-works.md#bytecode). `--engine interpreter` (or a target's `"engine"`) builds the firmware the VM runs: the chip's runtime, the VM with the handlers of the program's opcodes only and the bytecode in flash; the report gives the VM's and the bytecode's bytes apart (`VM 2.1 KB, bytecode 126 bytes`). `--live-loader` with it: a firmware for live upload (`chipsharp run`): the chip's live loader and a VM for any program (every opcode, the runtime's functions by the stable lists' indexes); see [Interpreter mode](interpreter-mode.md). `--backend own` or `--backend sdcc`, on a Padauk target only: ChipSharp's own code generator, assembler and linker, or C and SDCC; by default the board's `"padauk.backend"` (own on the flash chips, sdcc on the one-time programmable ones), see [Two back ends](../targets/pfs154.md#two-back-ends) |
| `chipsharp flash <program.dll \| image> -t <board> [--port <port>] [--programmer usbasp] [--flasher <name>]` | Puts the program onto a board with its target's flasher: a `.dll` is built first (as `build` does, with its options), an image (`.hex`, `.uf2`) is flashed as it is. The Uno: ChipSharp's own STK500 client to its bootloader ([avr-serial](avr-serial.md); avrdude with `--flasher avrdude`), through its USB port (`--port COM5`, or the one serial port that looks like an Arduino's); the Nano: the same, at its bootloader's speed (`-t nano` 115200 baud, `-t nano-old-bootloader` 57600); the Pro Micro: the same client's AVR109 to Caterina, after the 1200-baud touch; a chip with no bootloader (`attiny85`, `atmega328p-bare`, `atmega328p-bare-16mhz`): through ISP, an Uno running ArduinoISP on `--port COM5` (the same STK500 client), or a USBASP with `--programmer usbasp` (no port: ChipSharp's own USBASP client, at the ISP clock avrdude's `-B 10` gives, slow enough for a new chip at 1 MHz; `--flasher avrdude --programmer usbasp` runs `avrdude -c usbasp -B 10`), never a fuse; the Pico: a copy to its `RPI-RP2` drive (or `--port E:\`); the Padauk chips (`pfs154-bare`, `pfs172-bare`, `pfs122-bare`, `pfs173-bare`, `pms150c-bare`, `pms154c-bare`, `pms171b-bare`, `pms152-bare`, `pms150g-bare`): ChipSharp's own client of the Easy PDK protocol ([easypdk-client](easypdk-client.md); easypdkprog with `--flasher easypdkprog`), in a PdkSharp programmer or any Easy PDK-compatible one (`--port COM7`, or the one port with ST's USB ids, else the USB serial port that answers its version request): a flash chip erased first, a one-time programmable one only after the checks below; the STM8S103: ChipSharp's own ST-LINK client over SWIM, `stlink-swim`, through an ST-LINK (`--port` its serial number; `--flasher stm8flash` runs stm8flash); the CH32V003: ChipSharp's own WCH-LinkE client, `wch-link`, through a WCH-LinkE (`--port` its serial number; `--flasher wlink` runs wlink, `--port` its index or serial number); the ESP32-C5, the ESP32 and the ESP32-S3: ChipSharp's own client of the chip's ROM loader ([esp-rom](esp-rom.md); esptool with `--flasher esptool`), the ROM-direct `Name.rom.bin` at the chip's boot offset (`0x2000`, `0x1000`, `0x0`), through the board's USB port (or a TCP serial port, `--port socket://host:port`: Espressif's QEMU) (`--port COM6`, or the one with the chip's own USB Serial/JTAG or a USB-to-UART bridge's USB ids); a program that uses Wifi on the ESP32-S3 (an ESP-IDF app, `Name.bin`): its three files in one write, ESP-IDF's bootloader at `0x0`, the partition table at `0x8000`, the app at `0x10000`. `--flasher <name>` uses another registered flasher in place of the target's, the outside tool one of ChipSharp's own flashers replaced, such as `--flasher wlink` for the CH32V003 (whose target names `wch-link`); a name that is none lists those there are |
| `chipsharp fuses -t <board> [--read] [--yes] [--port <port>] [--programmer usbasp]` | Writes the fuses its board file states, by name, to an AVR chip flashed through ISP (`atmega328p-bare`, `atmega328p-bare-16mhz`, `attiny85`), through ChipSharp's own clients: ArduinoISP on `--port COM5`, or a USBASP with `--programmer usbasp`. It reads the chip's fuses, says what changes and asks first (`--yes`: without asking, for a script), writes only the bytes that change and reads them back. `--read` says what the chip's fuses are, by name, the bytes beside them. Never a board reached through a bootloader; never SPIEN off, RSTDISBL on or DWEN on. See [chipsharp fuses](#chipsharp-fuses) |
| `chipsharp start -t <padauk board> [--port <port>] [--vdd <volts>]` | Runs the Padauk chip in the programmer's socket, as easypdkprog's `start` does: at 5.0 V, or `--vdd` within the chip's datasheet's operating voltage (its target's `"programming.run"`: the PFS154's 2.0 to 5.5 V; a PMS150G's 6.5 V is for its write alone), its serial port shown (the programmer finds its speed from the chip's first `U`) and what is typed sent to it, until Ctrl+C, which switches the supplies off. Another board runs its program after `chipsharp flash`: open its port in a serial terminal. See [easypdk-client](easypdk-client.md) |
| `chipsharp run <program.dll \| program.csbc> -t <board> [--port <port>] [--live] [--always]` | Uploads the program's bytecode (a `.dll` is built to it first, as `build --emit bytecode` builds it) to a board with the interpreter firmware for live upload on it (`flash --engine interpreter --live-loader`), runs it and shows its console until Ctrl+C; `--live` uploads it again each time its file changes, `--always` even when the board runs it already. See [Interpreter mode](interpreter-mode.md) |
| `chipsharp check <program.dll> [-t <target>] [--engine native\|interpreter] [--backend own\|sdcc] [--emit bytecode] [--details] [--quiet-notes] [--quiet-warnings] [--quiet-hints]` | Whether ChipSharp compiles the program (for that target, and that engine: by default the one `build` uses for the target; `--emit bytecode` checks it for the bytecode, as `--engine interpreter`; either needs `-t`), and the methods it uses; if not, each feature it does not compile yet, where, and what to write instead. `--details`: every place on a line of its own, and every library method it can call. Hints name the numbers a program could write as names (Hints, below) |
| `chipsharp tir <program.dll> [--method Type.Method] [-t <target>] [--engine native\|interpreter]` | The program in TIR, after the whole-program pass, for that target and engine as `check` takes them (a `catch` is translated for the native code only) |
| `chipsharp il <program.dll> [--method Type.Method]` | The IL of each method, ildasm style |
| `chipsharp disasm <program.csbc>` / `chipsharp run <program.csbc>` | A bytecode image as text: its tables, then each method's instructions; and an image for the PC run in the reference VM |
| `chipsharp targets list` / `chipsharp targets show <name>` | The targets, and one target with everything it inherits merged in |
| `chipsharp setup -t <board> \| --all [--check] [--with-emulators] [--with-wifi] [--with-fallback] [--tools-dir <folder>] [--manifest <file>]` | From 0.2.0. Installs the tools the board needs to build and flash (its target file's `"tools"`: LLVM, Zig, esptool, ...), each one ChipSharp does not find already, into `%LOCALAPPDATA%\ChipSharp\tools` (or `CHIPSHARP_TOOLS`, or `--tools-dir`), where `build` and `flash` look last: downloaded over https, its SHA-256 checked before it is unpacked, an installer unpacked by 7-Zip and never run; no PATH change, no administrator. It names the drivers the board needs, which it does not install. `--check` only says where each tool is, or that it is missing (exit code 1), and what the missing ones would download; `--all` sets up every board; `--with-emulators` adds Arduino's AVR core (the AVR bootloaders chipsim's scenarios run), Raspberry Pi's RP2350 boot ROM (which chipsim boots the RP2350 boards' programs through), Espressif's QEMU and Renode; `--with-wifi` adds what a program that uses Wifi builds with (ESP-IDF v6.1.1, its GCC, CMake, Ninja and a Python, about 0.8 GB); `--with-fallback` adds the outside tool the board's own flasher replaced (avrdude on the AVR boards, esptool on the ESP boards, ...), which `flash --flasher <tool>` runs; `--manifest` takes another list than the `setup\tools.json` next to `chipsharp.exe`. See [Setting up the tools](setup.md) |
| `chipsharp --version` | The version of the installed `chipsharp` (its package's, e.g. `0.1.0`, or `0.2.0-dev.<time>` for a local pack) and the commit it was built from: `chipsharp 0.1.0 (commit 945006a)` |

| Environment variable | Meaning |
|---|---|
| `CHIPSHARP_LLVM_BIN` | The folder with clang, ld.lld and llvm-dlltool (default: `C:\Program Files\LLVM\bin`, then the PATH) |
| `CHIPSHARP_CLANG` | clang itself |
| `CHIPSHARP_TARGETS` | Another folder of target files (or `--targets <folder>`) |
| `CHIPSHARP_CACHE` | Where the build cache lives (default: `%LOCALAPPDATA%\ChipSharp\cache`) |
| `CHIPSHARP_NARROWING` | `on` or `off`: [narrowing](../contributing/how-it-works.md#narrowing) for every target, whatever its file says (to compare a program's results with and without it) |
| `CHIPSHARP_ZIG` | Zig (`zig.exe` or its folder), for the Uno and the Nano (default: `D:\Tools\zig\zig.exe`, then the PATH) |
| `CHIPSHARP_AVRDUDE` | avrdude (`avrdude.exe` or its folder), for `flash --flasher avrdude` on the AVR boards, whose own flasher, avr-serial, needs none (default: the PATH, then the Arduino IDE's copy) |
| `CHIPSHARP_SDCC` | SDCC (`sdcc.exe` or its folder), for the Padauk and STM8 chips (default: `C:\Program Files\SDCC\bin`, then the PATH) |
| `CHIPSHARP_EASYPDKPROG` | easypdkprog (`easypdkprog.exe` or its folder), for `flash -t pfs154-bare` (default: the PATH, then `D:\Tools\easypdkprog` and the usual install folders) |
| `CHIPSHARP_STM8FLASH` | stm8flash (`stm8flash.exe` or its folder), for `flash -t stm8s103-board` (default: the PATH, then `D:\Tools\stm8flash`, then sduino's copy) |
| `CHIPSHARP_WLINK` | wlink (`wlink.exe` or its folder), for flashing a CH32V003 board (default: the PATH, then `D:\Tools\wlink`, then Cargo's bin) |
| `CHIPSHARP_MINICHLINK` | minichlink (`minichlink.exe` or its folder), for a board file that names it (default: the PATH, then `D:\Tools\minichlink`) |
| `CHIPSHARP_ESPTOOL` | esptool (the program or its folder), for flashing the ESP32-C5, the ESP32 and the ESP32-S3 (default: the PATH, then `D:\Tools\esptool\Scripts`, then `py -m esptool`) |
| `CHIPSHARP_ESP_CLANG` | Espressif's clang (or its `bin` folder), for the ESP32 and the ESP32-S3, whose Xtensa the installed LLVM lacks (default: `D:\Tools\esp-clang\esp-clang\bin`) |
| `CHIPSHARP_PROBE_RS` | probe-rs (`probe-rs.exe` or its folder), for flashing the STM32 boards (default: the PATH, then `D:\Tools\probe-rs`) |
| `CHIPSHARP_MICRONUCLEUS` | micronucleus (`micronucleus.exe` or its folder), for `flash -t digispark` (default: the PATH, then `D:\Tools\micronucleus`) |
| `CHIPSHARP_ESP_IDF` | ESP-IDF's folder, for a program that uses Wifi on the ESP32-S3 (default: `D:\Tools\esp-idf\esp-idf-v6.1.1`, then the tools folder); it must be v6.1.1 |
| `CHIPSHARP_ESP_ZIGBEE` | The folder of Espressif's Zigbee stack (esp-zigbee-lib), for a program that uses Zigbee on the ESP32-C6 (default: the tools folder) |
| `CHIPSHARP_ESP_IDF_TOOLS` | An ESP-IDF tools folder (IDF_TOOLS_PATH's layout) with its GCC, CMake, Ninja and Python (default: the `tools` folder beside ESP-IDF's, then the tools folder) |
| `CHIPSHARP_ESP_IDF_BUILDS` | Where the ESP-IDF projects of such programs are kept, one folder of about 120 MB per configuration (default: `%LOCALAPPDATA%\ChipSharp\idf`) |
| `CHIPSHARP_TOOLS` | The tools folder `chipsharp setup` installs into, where the finders of the tools above (all but minichlink) look last, after their defaults (default: `%LOCALAPPDATA%\ChipSharp\tools`); see [Setting up the tools](setup.md#how-chipsharp-finds-a-tool) |

**One-time programmable chips.** Some Padauk chips are one-time programmable (OTP), such as the PMS154C, the
PMS171B, the PMS152 and the PMS150C. A write burns the program in for good: the chip cannot be erased, and it cannot be written
again. Their target file says so: `"memory": { "program": { ..., "otp": true } }`. Before `flash` writes such a chip,
it checks three things, in this order:

1. The program fits the chip's program memory. A `.dll` is built for the board first, and the build checks this. A
   `.hex` given as it is is checked here.
2. The program runs in ChipSharp's simulator of the chip (chipsim) for one second of the chip's time, or to its end.
   It must not go wrong on the way: no fatal error (the runtime's stop), no watchdog reset, no word the image does not
   fill, nothing the simulator refuses.
3. easypdkprog reads the chip in the programmer's socket (`easypdkprog -n <IC> -p <port> read <file>`), and ChipSharp
   compares it with the program, word by word:
   - The chip is blank: `flash` writes it, as it writes a flash chip.
   - The chip already holds this program, its clock calibrated: nothing is written, and the flash succeeds.
   - The chip holds anything else (another program, or this one with a calibration that failed): `flash` stops with
     an error that says what it found. Put a new, blank chip in the socket.

If a check fails, nothing is written. The compare leaves out word 0, which is the chip's own on Padauk's OTP chips,
and the words after the program memory (the factory's values and the fuse). The calibration's ten words are compared
as easypdkprog leaves them after a calibration, with any trim. The read needs a programmer that reads OTP chips: the
Easy PDK programmer does, and so does PdkSharp from its step 6. A flash chip such as the PFS154 is written as before,
with no simulator run and no read.

**Notes.** `build` and `check` write a note on standard error (`note: ...`) where a program uses one of .NET's
culture-sensitive text methods (`CompareTo`, `string.Compare(a, b)`, `StartsWith(string)`, `ToUpper()`, `Parse`,
floats as text, ...), whose result in .NET depends on the PC's language settings while ChipSharp's does not (see
Known differences); each note says what to write to get the same result everywhere. `--quiet-notes` leaves them out.

**Warnings.** With a target (`-t`), `build` and `check` write a warning on standard error (`warning: ...`, after the
notes) where a program gives `ChipSharp.Hardware` a constant pin the board allows with a caveat, its file's
`"pinWarnings"`: an ESP32's strapping pins, the ESP32-CAM's microSD slot's lines, a SuperMini's BOOT button. One line a
pin, with its places (`check --details`: one line a place) and what to mind. A pin used as the board means it (its LED
driven, its BOOT button read) gets none. A warning does not fail the build.
`--quiet-warnings` leaves them out; a board file of your own that inherits the board drops one pin's for good
(`"pinWarnings": { "2": null }`). See [A board's pins](../targets/index.md#a-boards-pins-labels-uses-and-warnings).

They also write a warning for an array of a constant size (or a `stackalloc`) on the stack that is bigger than the stack
the target reserves, one line a size with its places. `--quiet-warnings` leaves these out too. See
[Memory](../language/memory.md), Arrays on the stack.

**Hints.** `check` writes a hint on standard error (`hint: ...`, after the notes and the warnings) where a program
passes a number, or a UUID as text, that ChipSharp has a name for: an I2C part's address (`0x27 is LcdAddress.Pcf8574`),
a colour (`255, 165, 0 is Color.Orange`), a Bluetooth company or UUID (`"180F" is BleService.Battery`). One line a value,
with its places (`--details`: one line a place) and the name to pass in its place. A hint is no problem, `build` does
not write hints, and nothing it makes changes. `--quiet-hints` leaves them out. See
[Names, not numbers](../hardware/names.md#hints-chipsharp-check-names-the-numbers).

**Build cache.** `build` compiles each source file (the runtime's C, the program's `.ll`) once for a given clang, its
flags and its text, and keeps the object in `%LOCALAPPDATA%\ChipSharp\cache` (or `CHIPSHARP_CACHE`): the runtime is
compiled once, and later builds only link it (a Pico blink: about 1.5 s before, 0.5 s with a warm cache). Parallel
builds share it safely, and it trims itself past 512 MB. `--no-cache` compiles everything; deleting the folder is
always safe.

## chipsharp fuses

An AVR chip's fuses choose its clock (the internal RC oscillator or a crystal), whether it divides the clock by 8 from
reset (CKDIV8), its brown-out level, and whether ISP and the reset pin work at all. `chipsharp flash` never writes them;
`chipsharp fuses` writes those a board file states, once, through the same ISP programmers flash uses:

```
chipsharp fuses -t atmega328p-bare-16mhz --programmer usbasp
chipsharp fuses -t attiny85 --port COM5 --read
```

- **The values** are named fields in the target files, never bytes: the chip's `"fuseFields"` (each field's byte, bits,
  factory value and values by name, with the datasheet's tables cited: `targets/chip/atmega328p.json`,
  `targets/chip/attiny85.json`) and the board's `"fuses"`, which names the fields it changes; the others keep their
  factory values. `atmega328p-bare` has the factory's (the internal RC, CKDIV8 on: the runtime sets the prescaler),
  `atmega328p-bare-16mhz` the crystal with CKDIV8 off, `attiny85` CKDIV8 off. See the fuse tables in
  [ATmega328P on its own](../targets/atmega328p.md#the-fuses) and [ATtiny85](../targets/attiny85.md#the-fuses).
- **Writing.** It reaches the chip (its signature checked), reads its three fuse bytes, and says what changes by name
  (`CKDIV8 on -> off`, `clock: internal RC 8 MHz -> crystal 8 to 16 MHz (low power oscillator)`), with the bytes beside
  them and what the change means for reaching the chip again (a crystal's fuses: the chip then answers ISP only with the
  crystal in place). It asks `Write them? [y/N]`; `--yes` writes without asking, and without a terminal to answer and
  without `--yes` it refuses before opening anything. It writes only the bytes that change, waits t_WD_FUSE (4.5 ms)
  after each, reads all three back and compares them, and says by name any field that did not take. A chip that has the
  board's fuses already is left as it is.
- **`--read`** writes nothing: one line by name (`clock: internal RC 8 MHz, CKDIV8 on, BOD off, ..., SPIEN on,
  RSTDISBL off, DWEN off`), one with the bytes beside it, and whether they are what the board file wants.
- **Programmers.** ChipSharp's own clients only: ArduinoISP (an Uno running the ArduinoISP sketch, STK500 version 1;
  `--port`, which ChipSharp never guesses) or a USBASP (`--programmer usbasp`, no port; `--port` picks one of several by
  its USB path). `--flasher avrdude` and other programmers are refused: `chipsharp setup` installs nothing for it.
- **Refusals, each with why, before any programmer is opened:** a board reached through a bootloader (the Uno, the Nano,
  the Pro Micro's Caterina, the Digispark's micronucleus), which can neither read nor write fuses and starts only with
  the fuses it came with; a chip whose fuses ChipSharp does not know; a board file with no `"fuses"` (to write); a board
  file that names a field or value the chip does not have.
- **Never SPIEN off, RSTDISBL on or DWEN on**, whatever a board file asks: SPIEN is ISP itself, and RSTDISBL and DWEN
  take the reset pin, and with it ISP; only a high-voltage programmer brings such a chip back. The chips' `"fuseFields"`
  mark the three `"keep"`, with why, and a layout without them is refused. No option takes raw bytes.

Not yet tried on a real chip: only against a model of the USBASP and of ArduinoISP (`tests/ChipSharp.Tests/Flash/AvrFuseTests.cs`).
