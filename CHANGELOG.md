# Changelog

## 0.3.0 (unreleased)

Since 0.2.0, ChipSharp builds for more chips and boards, drives their radios and networks, writes every board with
flashers of its own, and runs more chips in its own simulator. **No change since 0.2.0 has been tried on a real board
yet:** each entry below says where it ran, in simulators and emulators.

**Build your programs again.** A program built with 0.1.0 or 0.2.0 can do the wrong thing without a message, in two
ways that 0.3.0 fixes ([the compiler](#build-your-programs-again-the-compiler)):

- **The volatile fault, on every chip and the PC.** What a program writes before it sets a `volatile` field, or reads
  after it has read one, could be moved or dropped around it, so an interrupt handler that saw the flag read old data.
  Build again every program that shares an array, an object's field or anything else that is not `volatile` with an
  interrupt handler beside a `volatile` flag.
- **Wrong numbers on the AVR boards** (the Uno, the Nano, the Pro Micro, the ATtiny85 and the others): some sums of
  `int`, `uint`, `long` and `ulong`, some comparisons with constants, and numbers put together of an upper part and a
  lower one that is shifted left came out wrong.

0.3.0 also fixes two more faults of LLVM 22's AVR code that give wrong bytes without a message: a multiplication in a
method with some 64 bytes of variables on the stack, and a struct of 65 bytes or more passed by value.

**What's new, in short**

- **Chips and boards:** eight more Padauk chips, the PFS172, PFS122 and PFS173 and the one-time programmable PMS150C,
  PMS150G, PMS154C, PMS171B and PMS152, with boards at 8 MHz and a console; the ATmega328P on its own
  (`atmega328p-bare`, `atmega328p-bare-16mhz`); the ESP32-CAM, the ESP32-S3 N16R8 and the ESP32-C5 Mini; the WT32-ETH01
  and the Olimex ESP32-POE; the NUCLEO-H743ZI2 and the WeAct H743 with a LAN8720; the Pimoroni Pico Plus 2; a bare
  RP2040 board (`rp2040-w25q128`); the CH32V003 core board; and the Blue Pill, the Black Pill, the WeAct H743 and the
  nRF52840 SuperMini with their console on their own USB port. Bigger heaps, a PSRAM in the heap where the board has
  one, and code in the flash on the ESP chips.
- **ChipSharp's own Padauk back end:** a code generator, an assembler and a linker without SDCC, the default for the
  Padauk flash chips: programs 8 to 13% smaller, with less RAM.
- **Networks and radios:** Wi-Fi and `Net` sockets on the ESP32, ESP32-S3, C3, C5 and C6 through ESP-IDF v6.1.1, and
  `Net` on the PC; the Wi-Fi access point and ESP-NOW on the ESP32 and the S3; Ethernet on the ESP32's and the
  STM32H743's own MACs; Thread on the ESP32-C6 and the nRF52840; Zigbee on the ESP32-C6; Bluetooth LE (`Ble`,
  `BleSerial`) on the nRF52840, the ESP32, S3, C3, C5 and C6; stand-ins on the PC for Bluetooth LE, the access point,
  ESP-NOW, Thread and Zigbee; HTTP, MQTT and SNTP clients over any network, and the W5500 and ESP-AT modems as
  networks for any board.
- **Flashers of ChipSharp's own for every board:** `avr-serial`, `esp-rom`, `easypdk-client`, `stlink`, `cmsis-dap`,
  `stlink-swim`, `wch-link`, `micronucleus-usb` and `usbasp`, so `chipsharp flash` needs no avrdude, esptool,
  easypdkprog, probe-rs, stm8flash, wlink or micronucleus; each stays, as `--flasher <tool>` and `chipsharp setup
  --with-fallback`. And `chipsharp fuses`: an AVR chip's fuses by name, through the same ISP programmers.
- **chipsim**, ChipSharp's own simulator, runs the AVR chips with their real bootloaders, the RP2040 and the RP2350 in
  .NET, with no Node.js, printing what the Node simulators print, byte for byte; and the Padauk PDK13 and PDK15 cores.
- **Hardware:** CAN; I2S audio; the chip as an I2C or SPI device; USB keyboards, mice, gamepads, MIDI and drives beside
  the console; `Storage`, data that stays without power; `Dac`, `PulseCounter`, `ConsolePort`, `ExternalFlash` and
  `Memory`; the UART's frame formats, breaks and RS485; SPI frames of 1 to 16 bits; `Bitstream` (WS2812 LEDs) on the
  AVRs and the ESP32 family.
- **Components:** sensors (seventeen more I2C parts and eleven more sensors among them), displays (TFTs, OLEDs, e-paper,
  LED boards and matrices), memories (SPI SRAM, PSRAM, FRAM and EEPROM; exFAT; SD cards on the SD bus), radios (LoRa,
  Bluetooth and 433 MHz modules), DMX512, LIN, Modbus RTU, CAN over SPI and the ESP32-CAM's camera.
- **Names, not numbers:** parts take their addresses and colours by name, buffers live on the stack without
  `stackalloc`, a few bytes are passed as they are (`params`), and `chipsharp check` hints at a number it has a name
  for.
- **Linux:** `chipsharp setup`, `build` and `flash` run on Linux x86-64.
- **Wave 7's examples:** PWM, ADC, SPI and storage examples for the AVR, ESP32, RP2040, RP2350, STM8S103, CH32V003 and
  ARM boards, with their READMEs.

### Build your programs again: the compiler

- Fixed: what a program writes before it sets a `volatile` field is in memory by then, and what it reads after it has read one
  is read after it. LLVM kept only the `volatile` accesses in order, and could move or drop the others around them:
  `data[0] = 11; ready = true; ... data[0] = 22;` never wrote the 11, so a handler that saw `ready` read what was there
  before, without a message. Every release has this (0.1.0 and 0.2.0), on every chip and the PC; on the STM8 and the Padauk
  chips SDCC did it only to what a program reaches through a `ref`. Build a program again if it shares an array, an object's field or anything else that is not `volatile` with an
  interrupt handler beside a `volatile` flag (docs/language/interrupts.md).
- Fixed: a struct copied from an array, a static field, an object or a `ref` stays as it was copied when an interrupt handler
  then writes the original. For the big structs that are copied in memory (32 bytes or more on the AVR boards, 1 KB or more on
  the others), LLVM could drop the copy and read the original later: `var p = Box[0]; full = false; Handle(p);` could give
  `Handle` the next packet, or half of each, without a message. No release has this: only programs built from the repository
  between 22 December 2026 (commit b06b544f on the AVR boards, d342712e on the others) and this change, which should be built
  again if a handler writes such a struct (docs/language/interrupts.md).
- Fixed: on the AVR boards (the Uno, the Nano, the Pro Micro, the ATtiny85 and the others) a sum of `int`, `uint`, `long` or
  `ulong` could come out wrong, without a message, in every version so far. Two forms are hit. Only one byte of a sum's upper
  part is kept, and the other number is small, a `ushort` say: `high[i] = (byte)((total + more) >> 16)` was 2 too low
  whenever the lower half carried. And a number is added whose lower 16 bits are a constant while its upper ones are not:
  `x + ((high << 16) | 1488)` was 65536 too high or too low, always. LLVM 22 adds a constant by subtracting its negative there
  and takes the borrow for the carry. `chipsharp build` now finds that in the assembly and puts it right, for 2 to 8 bytes of
  flash where it is; every other program is the same. Programs built before should be built again (docs/targets/uno.md).
- Fixed: on the AVR boards a number, mostly a `long` or `ulong`, compared with some constants gave the wrong answer, without
  a message, in every version so far, where the comparison chooses a `byte`, a `bool` or another number of 8 or 16 bits: those whose lower 32
  bits are all ones or all zeros, `(byte)(v > uint.MaxValue ? 1 : 2)` was 1 for 5, and those near the largest number,
  `v > long.MaxValue - 5`. LLVM 22 compares the halves and turns "more than the largest" into "at least the smallest".
  `chipsharp build` finds such a comparison in what LLVM makes of the program and has it compiled in another form; every other
  program is the same. A comparison that LLVM keeps as a branch was right. Smaller numbers were wrong only in
  `x < y ? -1 : x > y ? 1 : 0` with the largest number as y, where LLVM finds that out late, as for the first of a loop's
  values. Programs built before should be built again (docs/targets/uno.md).
- Fixed: on the AVR boards an `int`, a `uint`, a `long` or a `ulong` put together of an upper part and a lower one that is
  shifted left could lose the bit that goes from one into the other, without a message, in every version so far:
  `x - ((high << 16) + (a & 0xFFFF) * 2)`. LLVM 22 takes the upper half of `a` for undefined there and adds two registers that
  have nothing to do with it. `chipsharp build` finds such an addition in what LLVM prints of its code and writes the
  instruction it was to be, of the same size; every other program is the same. Programs built before should be built again
  (docs/targets/uno.md).
- Fixed: on the Uno, the Nano and the Pro Micro a multiplication could give a wrong number, without a message, in a method
  with some 64 bytes of variables or structs on the stack: LLVM 22 keeps the product in r0, which it also uses to read
  variables far in the frame. `chipsharp build` now looks for that in the assembly of every file it compiles for an AVR and
  puts it right, for 4 or 8 bytes of flash where it is; every other program is the same. Programs built before should be
  built again (docs/targets/uno.md).
- Fixed: on the AVR boards LLVM 22 can write an instruction with a constant for a register it does not take, in a method with
  many variables, and then names another register without a word (1 of 487 generated programs, where it did no harm).
  `chipsharp build` looks for those too, and for loads and stores out of reach, puts them right for 6 bytes, and stops with a
  message that names the method where it cannot (docs/targets/uno.md).
- Fixed: on the AVR boards a struct of 65 bytes or more passed by value could arrive with wrong bytes, without a message
  (a `Bytes128`, a `Gps`; a call with more than 63 bytes of arguments in all, that is). The cause is in LLVM 22's AVR code.
  A struct of 32 bytes or more now goes by its address, as a copy of the caller's, which also takes much less flash (10.2 to
  2.1 KB in a program that passes and returns one of 96 bytes, 13.0 to 4.7 KB in one of 321), and many arguments go in one
  block of memory. No example, sample or library method passes one (docs/targets/uno.md).
- Fixed: a program that prints the date has the code of the format it prints, no longer of every format, on the AVR boards:
  `Console.WriteLine(DateTime.Now)` takes 6.0 KB on the Uno, it was 15.9 KB. A method with a big array, which checks the
  stack first, did not get the constants it was called with. A `DateOnly`, a `TimeOnly` and the formats `d`, `g`, `t` and
  `T` take 5 to 12 KB less in a program that prints only those, on every chip.
- An array too big for the stack stops the program with `Stack overflow.` before anything below the stack is written: a
  method with 256 bytes of arrays or more asks for their room before it has them, in a small function of its own. Until
  now the check came when the stack pointer was below the stack already, and the calls of a method the array was inlined
  into, or the zeros of an array in a `try` block's method, had overwritten static fields or the heap (on the CH32V003 a
  static array whole, with no message). Programs without such an array do not change.
- The Uno, the Nano, the Pro Micro and the ATtiny85 boards check the stack too (`"stackCheck"`, new for the AVR): a
  recursion with no end, or an array or copies of a struct too big for the stack, says `Stack overflow.` and stops, where the
  program went on with its static fields overwritten. It costs 60 to 430 bytes of flash in a program with a method that can
  call itself, or has 64 bytes of arrays or of copied structs or more, and nothing in the others.
- On the STM8S103 an array or a struct on the stack takes its room once, and one too big for the stack stops the program
  with `Stack overflow.`, the static fields as they were. The C for SDCC made the zeros of a `new byte[400]`, a
  `stackalloc` or a struct's `default` in a second copy on the stack, which the stack check did not count: beside 200
  bytes of static fields, an array of 360 bytes or more wrote over them and the program ran on, and one of 500 ended it
  with no message. The zeros are now made in place: the largest array there is 624 bytes, not 350, and the program with
  the 400-byte array takes 1 KB less flash. The check counts a struct copied, returned or passed by value too, and comes
  before the method has its locals, from 128 bytes of them (it was 256). On a Padauk a method that can call itself makes
  its zeros in place as well, so a recursion with a struct goes deeper in the same RAM.
- On the Padauk chips a recursion too deep for the RAM stops the program, with the static fields as they were. The check
  of a method that can call itself guessed how much stack SDCC's code takes, often too little, so on the PFS154 the stack
  could run past the end of the RAM. The PFS173's 256 bytes are all that its 8-bit stack pointer reaches: there the
  pointer went round to 0, the calls wrote over the static fields or their own return addresses, and a program could start
  again and again and never stop. The check now reads the stack pointer itself, and most recursions go deeper than before
  in the same RAM.
- A program that copies, passes or returns structs of 128 bytes or more by value builds fast and small, on every chip and the
  PC: such a struct is copied with `memcpy` and passed by its address, as a copy of the caller's, where LLVM had a value for each
  of its bytes. One that passes and returns a struct of 4 KB took clang 65 to 77 s and 330 to 590 KB of code on the Pico, the
  ESP32 and the ESP32-C3; now it takes 0.1 s and about 1 KB. One that passes a line of text of 128 bytes around takes 4.3 KB of
  flash on the Pico, not 34. The copies take less stack in most programs, often half of it, so programs that stopped with
  `Stack overflow.` run, and one that made Espressif's clang fail builds. Some run longer, up to 1.4 times with 128 bytes and 2.5
  times with 512, and a struct of nearly all zeros takes more flash and stack: docs/language/memory.md has the numbers, what
  helps (`in` and `ref`), and what the stack check does not catch in such a program.
- Copies of memory are faster on the Pico and the ESP32 family (ESP32, S3, C3, C5 and C6): arrays, spans, strings and big
  structs. The Pico copied byte by byte: 4 bytes take 23 cycles now, not 35, 64 bytes 84, not 350, and 256 bytes 240, not 1358.
  The others copied one word at a time, and only between addresses that are multiples of 4; from 16 bytes on they go four words
  at a time, also where both addresses are off by as much: 256 bytes take 245 cycles on the ESP32, not 522, and 226 on the
  ESP32-C3, not 458. Clearing memory gains as much. A program that copies or clears memory takes up to 0.4 KB more
  for it (0.2 on the Pico). ESP-IDF apps have Espressif's own functions, as before.
- A program with a big array on the stack builds fast: the zero of an array or a struct of 1 KB or more is written as
  LLVM's `llvm.memset`, where a store of the whole value took clang longer the bigger it was (a `new byte[16_384]` in a
  method: 26 s on the ESP32 and 27 s for the ATmega328P, now 0.1 s; 2 s on the Pico and the ESP32-C3). The machine
  code calls memset for it, as it did, and has the same size, except where a local that a `try` block writes gets such a
  zero from an interface method that no class implements: a call in place of a store for each byte, 4 to 10 KB less. A
  program without such an array or struct gets the same `.ll` as before.
- Stack buffers without `stackalloc` (new): a collection expression into a span keeps its elements on the stack
  (`Span<byte> data = [1, 2, count];`; one of constants, `ReadOnlySpan<byte> table = [1, 2, 3];`, is a table in flash,
  also in a local now), a C# 13 `params ReadOnlySpan<T>` or `params Span<T>` parameter takes its arguments the same way,
  and a struct marked `[InlineArray(N)]` is N elements in a row, as .NET lays it out: no heap, on every chip, with both
  native code generators (llvm and c, SDCC's chips too). Roslyn's helpers for them are compiler intrinsics. `chipsharp
  build` ends the memory line of a program that has one with what its buffers take at most ("stack buffers up to 70
  bytes (70 bytes in Program.Main)"). The interpreter (`host-vm`, `--engine interpreter`) keeps the C# it had: `chipsharp
  check` refuses them there. Every program without one builds as before, byte for byte. Checked against .NET's output on
  the PC and in the simulators of the AVR, ARMv6-M, ARMv7-M (Renode), ARMv8-M, RISC-V, Xtensa and STM8 chips
  (docs/language/what-compiles.md, "Stack buffers").
- Pictures drawn as text cost nothing: a call of `Picture.Row` (ChipSharp.Components) on a string literal becomes the
  byte it returns while the program builds, so the string is not in the image and a picture is the same program, byte
  for byte, as one written with the numbers by hand (checked on the Uno, the Pico, the STM8S103 and the PC; the
  interpreter gets the constant too). A row that is not a literal runs `Picture.Row`'s C# (docs/hardware/names.md,
  "Pictures drawn as text").
- `BitConverter.IsLittleEndian` is a constant of the target: programs that read numbers with `BinaryPrimitives` beside a big
  array are smaller (`Fat`: up to 1.9 KB), and it takes no RAM.
- So are `Storage.EraseSize`, `Storage.WriteSize` and `Stopwatch.Frequency`, from the target's file (`"storage"`, and
  `"clockFrequency"`, new): the storage examples are up to 1.6 KB smaller (the Uno's: 14.8 KB before, 13.2 now), the part
  `EspAt` 0.3 to 0.8 KB, and a program that divides by `Stopwatch.Frequency` 0.2 to 0.7 KB on most chips. The
  interpreter's programs and the PC's still ask the runtime.

### The chipsharp command

#### Flashing, with ChipSharp's own clients

- `chipsharp flash` writes every shipped board with a flasher of ChipSharp's own, over its own USB layer where the
  programmer is a USB device, and `--flasher <name>` (new) takes another registered flasher in place of the target's (a
  name that is none lists those there are): `stlink` (the STM32 boards through an ST-LINK; `--flasher probe-rs`),
  `cmsis-dap` (the STM32 boards through a CMSIS-DAP v2 probe, such as the Pi Debug Probe, a WCH-LinkE or a DAPLink, by
  `--flasher cmsis-dap`), `stlink-swim` (`stm8s103-board`; `--flasher stm8flash`), `wch-link` (the CH32V003; `--flasher
  wlink`), `micronucleus-usb` (the Digispark; `--flasher micronucleus`) and `usbasp` (`--programmer usbasp`; `--flasher
  avrdude`). `chipsharp setup --with-fallback` (new) installs the outside tools the board's own flasher replaced (its
  target file's `"tools"` `"fallback"`), which `--flasher <tool>` runs, and `chipsharp setup --check` lists the drivers
  the board needs with what Windows says of each. On Windows a USB programmer needs its driver once: WinUSB with Zadig,
  or its maker's (ST's for the ST-LINK, WCH's for the WCH-LinkE). Not yet tried with a real programmer
  (docs/tools/chipsharp-command.md, docs/tools/setup.md).
- `chipsharp flash` writes the AVR boards with ChipSharp's own clients, the flasher `avr-serial` (no avrdude): STK500
  version 1 to the Uno's and the Nano's bootloaders (Optiboot, ATmegaBOOT) and to an Uno running ArduinoISP (the
  ATtiny85, the ATmega328P on its own), AVR109 to the Pro Micro's Caterina after the 1200-baud touch; every page read
  back. avrdude stays, as the flasher `avrdude` (`--flasher avrdude`); a USBASP is written by ChipSharp's own `usbasp`
  (`--programmer usbasp`). Tried with each bootloader's real firmware in avr8js, then in chipsim with avr-serial over TCP,
  and with a model of ArduinoISP; not yet on a board (docs/tools/avr-serial.md).
- `chipsharp flash --programmer usbasp` (new): a chip with no bootloader (`attiny85`, `atmega328p-bare`,
  `atmega328p-bare-16mhz`) is written through a USBASP in place of the target's own ISP programmer, the Uno running
  ArduinoISP, by ChipSharp's own USBASP client (the flasher `usbasp`), with no port and no fuse, at the ISP clock
  avrdude's `-B 10` gives (93.75 kHz), slow enough for a new chip at 1 MHz; `--flasher avrdude --programmer usbasp` runs
  `avrdude -c usbasp -B 10`. On Windows the USBASP needs WinUSB once (Zadig; libusb-win32 only for `--flasher avrdude`
  with the Arduino IDE's older avrdude). A failed flash says whether the USBASP was not found or the chip did not
  answer, with the wiring of the USBASP's 10-pin header to the chip's pins, which a target now gives as data (`"isp"`);
  a failed flash through the Uno gives the chip's own pins too (it gave the ATtiny85's for every chip). Boards with a
  bootloader refuse `--programmer`, and flash as before. Not yet tried with a real USBASP (docs/targets/attiny85.md,
  "The USBASP", and "Putting the Digispark bootloader on a bare ATtiny85").
- `chipsharp fuses -t <board> [--read] [--yes] [--port <port>] [--programmer usbasp]` writes the fuses a board file
  states, by name, to an AVR chip flashed through ISP (`atmega328p-bare`, `atmega328p-bare-16mhz`, `attiny85`), through
  ChipSharp's own ArduinoISP and USBASP clients: it says what changes and asks first (`--yes` for scripts), writes only
  the bytes that change and reads them back; `--read` says what the chip's fuses are, by name. The chips' fuse fields
  (`"fuseFields"`) and the boards' choices (`"fuses"`) are in their target files with the datasheets' tables cited. It
  refuses a board reached through a bootloader and never writes SPIEN off, RSTDISBL on or DWEN on. The avrdude fuse lines
  in the ATmega328P and ATtiny85 docs and examples give way to it.
- `chipsharp flash` writes the Espressif boards with ChipSharp's own client of the chip's ROM loader, the flasher
  `esp-rom` (no esptool, no Python): the same images and offsets as esptool's write-flash, compressed where the ROM
  inflates, each region's MD5 checked; `--port socket://host:port` writes through a TCP serial port (Espressif's QEMU in
  download mode). esptool stays, as the flasher `esptool`. Tried in QEMU on the ESP32, ESP32-C3, ESP32-C5 and ESP32-C6;
  not yet on a board, nor on the ESP32-S3 or the ESP8266 (docs/tools/esp-rom.md).
- `chipsharp flash` writes every Padauk board with ChipSharp's own client of the Easy PDK programmer's protocol 1.3, the
  flasher `easypdk-client` (no easypdkprog): the flash chips (PFS154, PFS172, PFS122, PFS173) erased first, the one-time
  programmable ones (PMS150C, PMS154C, PMS171B, PMS152, PMS150G) read first and written once, each calibrated and read
  back; each chip's facts in its target's "programming" (algorithm, id, bits, words left alone, voltages, write block,
  scrambling), from free-pdk's table. It talks to the programmer (the owner's PdkSharp, or any Easy PDK-compatible one,
  not only Free-PDK's) on its serial port, the frames easypdkprog 1.3 sends: it probes the socket (the target's chip
  must answer), reads the chip whole and compares it with the program (blank: written; this program: left alone;
  anything else: refused), blank-checks it, writes the words scrambled as the chip keeps them, verifies them, runs the
  calibration ('C') with easypdkprog's calibration loop and writes the trim, then reads the chip back and compares it
  again; any failure switches the programmer's supplies off ('Q') before it is reported. The PMS150G's write asks VDD
  6.5 V (PdkSharp lets this chip alone go up to 6.6 V). Without `--port` it takes the one serial port with ST's USB ids
  (0483:5740); when none has them, it asks each USB serial port that could be one (an ESP32's own USB, a CP210x, CH340,
  CH9102 or FTDI bridge, a Raspberry Pi board, a ChipSharp board's USB console) for its version, as easypdkprog does, at
  115200 baud with DTR and RTS set once and never toggled, and takes the one that answers. Several that answer, or none,
  is an error that says what each port answered; `--port` always wins. `chipsharp start -t <padauk board>` runs the chip
  in the programmer's socket with its serial port shown (easypdkprog's start), within the chip's datasheet's VDD.
  easypdkprog stays, as the flasher `easypdkprog`, under `--with-fallback`. Tried with PdkSharp's firmware in chipsim
  (end to end with its ESP32 firmware and a simulated PMS150G); not yet on a real programmer
  (docs/tools/easypdk-client.md, docs/targets/pms150g.md).
- `chipsharp flash` checks a one-time programmable (OTP) chip before it writes it, because each write burns the chip for
  good. The program must fit the chip and run in ChipSharp's simulator of it for one second without going wrong. Then
  the flasher reads the chip: a blank chip is written; a chip that already holds this program, its clock calibrated, is
  left as it is, and the flash succeeds; any other chip is refused. When a check fails, nothing is written. A target
  marks its chip OTP with `"memory": { "program": { "otp": true } }`. Flash chips such as the PFS154 are flashed as
  before. Not yet tried on a real chip (docs/tools/chipsharp-command.md, "One-time programmable chips").

#### Building and checking

- `chipsharp check -t` and `chipsharp build` warn of an array of a constant size, or a `stackalloc`, that goes on the stack
  and is bigger than the stack the target reserves (`"link.stack"`, in an ESP-IDF app `"espIdf.stack"`), alone or with the
  others of its method: `an array of 32 KB (byte[32768]) on the stack, more than the 16 KB of stack the target 'esp32-cam'
  reserves`, with its places and what to do. On a chip without a heap, whose stack has all the RAM the static fields leave,
  only when the array and the reserve do not both fit in that. A warning does not fail the build and changes no image;
  `--quiet-warnings` leaves it out (docs/language/memory.md, Arrays on the stack).
- `chipsharp build` says when a compiler it ran (SDCC, clang, Zig, esp-clang) is not the version `chipsharp setup`
  pins: one note with the program, its version, how it was found and what makes setup's copy be used. The search order
  is unchanged.
- `chipsharp check` writes hints (`hint: ...`, new) where a program passes a number that ChipSharp has a name for: an
  I2C part's address (`0x27 is LcdAddress.Pcf8574`), a colour given as red, green and blue (`255, 165, 0 is
  Color.Orange`), a Bluetooth UUID as text (`"180F" is BleService.Battery`) or manufacturer data that starts with a
  company's identifier (`0xFFFF ... is BleCompany.Testing`), each with the name to pass in its place. A hint is no
  problem; `build` does not write them and nothing it makes changes. `--quiet-hints` leaves them out
  (docs/hardware/names.md).
- `chipsharp check` holds the pin a program gives `new Ws2812Pin(...)` (ChipSharp.Components) as a constant to the
  board's `"pinFunctions"."bitstream"`, as it holds `Bitstream.Open`'s, and warns of it by the board's
  `"pinWarnings"`. A WS2812 chain on an ESP board's USB pin (the C6 SuperMini's GPIO 12 and 13, its only way to flash)
  or on an ESP32's input-only GPIO 34-39 is refused before the program runs; before, the part kept the pin in a field,
  out of the check's sight, and the C6's runtime took GPIO 12. The C6 SuperMini's file names its USB pins
  (`"pinUses"`), so the refusal says why. Every program is built as before, byte for byte.
- `chipsharp check -t d1-mini` no longer says that the ESP8266 has no Wi-Fi: it has a radio, which ChipSharp does not
  drive. For `Wifi` and `Net` it says so, and what to use: an ESP32-S3 or ESP32 board, or an ESP-AT modem (`EspAt`) on
  UART0, which is the console's too (docs/targets/esp8266.md, The ESP8266 limits).
- `chipsharp check` refuses a constant pin the target's chip does not have, from the target file's `"ports"` (each
  port with the bits of it that are pins, numbered port * 8 + bit), wherever the target lists no pins of its own for
  what the program does with the pin (`"pinFunctions"`): `the target 'pms150c-bare' has no pin 8. Its chip has pins 0
  (PA0) and 3 to 7 (PA3 to PA7).` Every Padauk chip (pins 1, 2 and 16 and up; 8 and up on the PMS150C, which has no
  port B) and the STM8S103 (the 16 pins of its package) have it; before, such a pin built and the runtime ignored it.
  A pin known only when the program runs is the runtime's to check, as before; a target whose file gives no `"ports"`
  checks as before. Every example checks and builds as before, byte for byte (docs/targets/padauk-cores.md, "Pins the
  chip does not have").
- `chipsharp build --engine interpreter` of a program that uses `SpiPeripheral` or `CameraBus` no longer stops with "A
  signature holds at most 9 parameters": `chipsharp check` and `build` refuse `I2cTarget`, `SpiPeripheral` and
  `CameraBus` in a build for the interpreter, which keeps the hardware functions it had, saying they are the native
  code's only (as they say for `Ble` and the USB classes).
- `chipsharp check -t <board> --engine interpreter` checks the program for the interpreter, as `build` does; it left the
  engine out and passed what the build then refused: `Ble` and `BleSerial` on the nRF52840 SuperMini, `ConsolePort`,
  the USB classes, stack buffers and a `catch`. The command an error ends with (`For every place, run: ...`) names the
  engine too, when it is not the target's own (docs/tools/chipsharp-command.md).
- `chipsharp tir -t <target> --engine interpreter` and `chipsharp check -t <target> --emit bytecode` look at the program
  for that build, as `build` does; they left the option out (`check --engine` was fixed before): `tir` translated a
  `catch` for the native code, `check` passed what the bytecode's build then refused. Without `-t` either option is an
  error that asks for the target, as it means nothing there; `check -t host-bytecode` checks for the interpreter, as its
  build does. A `catch` refused for the interpreter (`host-vm`, `--engine interpreter`) ends with a command that names
  the target and the engine (`For every place, run: chipsharp check Catch.dll -t pico --engine interpreter --details`),
  where it left both out and that command found the program compiles (docs/tools/chipsharp-command.md).
- `chipsharp check` and `build` no longer note "a date or time written as text" where a program writes an `IpAddress`
  (`Console.WriteLine(Wifi.Address)`, `$"{address}"`, `ToString`, `TryFormat`): its dotted form is the same with every
  culture in .NET, so it has no note. Dates and times keep theirs.

#### chipsharp setup, and Linux

- **Linux.** `chipsharp setup`, `build` and `flash` run on Linux x86-64: setup/tools.json has a `linux-x64` download
  for every tool with an official portable Linux build (all but 7zr, which Linux does not need: its `xz` and `bzip2`
  undo the tar.xz and tar.bz2 downloads), at the same versions as on Windows; `setup` explains the dialout group and
  udev rules where Windows names drivers; `-t host` and `-t host-c` build a static Linux program (the new runtime
  `linux-x64`, a target file's `"linux"` part) that prints what .NET prints on Linux. docs/tools/setup.md, On Linux.
- `chipsharp setup -t <board> --with-wifi` (new): what such a program builds with, about 0.8 GB, only when asked: ESP-IDF
  v6.1.1 (its release zip), Espressif's GCC 15.2, CMake 4.0.3 and Ninja 1.12.1 (the downloads and SHA-256s ESP-IDF's
  own tools list publishes), and a portable Python 3.12 (python-build-standalone's, by its published SHA-256) into which
  pip installs the 12 wheels `setup/esp-idf-python.txt` pins, each by its SHA-256. ESP-IDF's `install.ps1` and
  `export.ps1` are never run and no PATH changes. Without the flag, `--check` adds one line saying what it would add.
  An ESP-IDF v6.1.1 already on the PC (`CHIPSHARP_ESP_IDF`, or `D:\Tools\esp-idf` with its tools beside it) is used
  as it is (docs/tools/setup.md).
- `chipsharp setup --check` finds a source tree that its variable names (`CHIPSHARP_LWIP`, and OpenThread's three): it looked
  for the tree's file directly in that folder and said it was missing, although the build used it.
- `chipsharp setup --check` with `--with-wifi` no longer offers `--with-fallback` for a tool the Wi-Fi list installs
  already (esptool).
- Two `chipsharp setup` runs at once no longer break each other. Both could download the same tool into the same folder
  (the `7zr` that a Pico's LLVM and an ESP32-S3's esp-clang both need), and one of them ended with an unhandled
  IOException, its other tools not installed. Now one run installs a tool while the other says `another chipsharp setup is
  installing it; waiting for it to finish` and then finds it installed. A run that is killed holds up nobody, and an old
  copy it was replacing no longer counts as installed. A tools folder that cannot be written is an error that says so,
  in place of an unhandled exception (docs/tools/setup.md).
- `chipsharp setup` stopped with Ctrl+C ends with one line, `stopped: chipsharp setup -t uno was stopped (Ctrl+C); the
  tools it installed stay, and what was half done is deleted: run it again to finish.`, and the exit code 130, where it
  ended in an unhandled OperationCanceledException. A pip installing ESP-IDF's Python packages is stopped too: it went
  on, and the Python it ran from could not be deleted (docs/tools/setup.md).

### Networks and radios (ChipSharp.Hardware)

#### Wi-Fi on the ESP32 family, through ESP-IDF

- A program that uses Wifi on the ESP32-S3 boards (`esp32s3-devkitc`, `esp32s3-n16r8`) is built as an ESP-IDF app (wave
  1 of Wi-Fi): `chipsharp build` sees the calls to `ChipSharp.Hardware.Wifi` and switches by itself; every other program
  is the freestanding build, byte for byte as before. The build says which, with the CPU's clock (`esp32s3-devkitc: an
  ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)`), and reports ESP-IDF's sizes (the app against its
  partition, the code and constants in flash, the internal RAM). esp-clang compiles the program as before; ChipSharp
  writes an ESP-IDF project around the objects (the runtime's glue, `sdkconfig.defaults` with ESP-IDF's log at warnings,
  a failure that halts, no certificate bundle; a partition table with the app in the rest of the flash) and runs CMake
  and Ninja itself. Each configuration's project is kept (`%LOCALAPPDATA%\ChipSharp\idf`, about 120 MB): a first build
  takes a minute or so, a second program 3 s. The images are `Name.bin` (the app, `0x10000`), `Name.bootloader.bin`
  (`0x0`), `Name.partitions.bin` (`0x8000`) and `Name.merged.bin` (for QEMU and Wokwi); `chipsharp flash` writes the
  three in one write. Measured: 770.3 KB with the chip's radio, 320.0 KB with QEMU's Ethernet, which the tests boot in
  QEMU (`Wifi.Connect` gets 10.0.2.15 from its DHCP) (docs/targets/esp-idf.md).
- The ESP-IDF build's runtime, `espidf-xtensa` (src/ChipSharp.Runtime.EspIdf, Wi-Fi wave 1): what a program that uses
  `Wifi` on the ESP32-S3 has besides Wi-Fi, on top of ESP-IDF v6.1.1. `Main` runs in a FreeRTOS task of its own on core
  1 (priority 5, a static 16 KB stack: the chip file's `"espIdf"` block), the heap is a static 64 KB block, the stack
  checks and .NET's `Stack overflow.` work as in the freestanding build; the console is UART0 both ways (ESP-IDF's console,
  one `\r\n` a line), delays, the clock and `Stopwatch` run on `esp_timer` (FreeRTOS at 1 kHz, a delay never shorter than
  asked), the timer event on core 1's CCOMPARE0 and the pin event on the GPIO interrupt routed to core 1, both held off by
  `Interrupts.Off`, their handlers on the program's own stack (recursion and floats allowed); pins, open drain,
  `Pin.PulseIn`, `Registers`, try/catch (`chipsharp_catch.c` writes WINDOWSTART with PS.EXCM set in an ESP-IDF build, as
  ESP-IDF's own longjmp does), and a failure that stops the program without a panic or a reboot. Its sdkconfig lines:
  FreeRTOS's tick at 1 kHz, core 1's idle task and interrupts left unwatched, floats in handlers, stdout's `\n` as it is.
  Proven in Espressif's QEMU (esp32s3, the app behind ESP-IDF's bootloader): the console both ways, delays, the clock, both
  events, a 6 s busy loop, five failures, every catch program, thousands of catches under a 100 µs timer, the collector, ten
  samples. Programs that do not use Wi-Fi build to the same bytes as before. Not yet tried on a real board
  (docs/targets/esp32-esp32s3.md, "A program that uses Wi-Fi").
- `Wifi` on the ESP32-S3 boards (Wi-Fi wave 1, piece C): a program that uses it is built with ESP-IDF (the chip file's
  `"espIdf"` block), whose Wi-Fi glue (`src/ChipSharp.Runtime.EspIdf/espidf_wifi.c`) joins as a station with WPA2 or
  WPA3 (an open network with `""`), tries a failed join again while `Connect` waits, stops trying when its time runs
  out, keeps the name and password in RAM (`CONFIG_ESP_WIFI_NVS_ENABLED=n`), keeps the last reason code unprinted, and
  makes `Disconnect` wait until the network is left. Proven without a board in Espressif's QEMU over its OpenCores
  Ethernet MAC (a test board's `"network": "openeth"`): 10.0.2.15 from QEMU's DHCP, `Disconnect`, `Connect` twice, a
  timeout, no network card; the radio's own join comes with the owner's board. `chipsharp check` lets `Wifi` through on
  the S3 and refuses ADC2's pins while Wi-Fi is on (wave 2's pieces add the peripherals and the other ESP32 chips).
  `Wifi.Connect` and `Disconnect` wait, and an interrupt handler that calls them is now refused too. In
  `ChipSharp.Components`, `IWifi` (new) is `Wifi`'s four members as an interface, with `WifiRadio`, the chip's own
  radio, and `EspAtCore<TPort>`, the ESP-AT modem on any serial port: code over a `TWifi : struct, IWifi` runs over
  either, with no heap and no boxing (docs/hardware/wifi.md, docs/components/radio-parts.md).
- A program that uses `Wifi` on the ESP32-S3 prints what .NET prints (Wi-Fi wave 2, piece F): every program of the
  conformance corpus (the 38 samples and the language and library corpora, 159 programs) and the console cases, built as
  ESP-IDF apps and run in Espressif's QEMU, as the freestanding S3 runs them, ESP-IDF's libgcc and newlib in place of
  compiler-rt and with its 64 KB heap. One needs more than such a build's stack: the program's task has 16 KB
  (`"espIdf"."stack"`), where a freestanding program that makes no object has all the RAM its variables leave, so a
  40 KB array on the stack (Arrays/BigArrays) stops with "Stack overflow.".
- New example `esp32s3-wifi`, the first Wi-Fi example (an ESP-IDF app, run in QEMU): the S3 joins a network and
  prints the address, how long `Connect` took and the status every 10 s; its README is the first real join's checklist.
- `Uart` (UART0 to UART2 and the uart event), `I2c` and `Spi` in a program that uses `Wifi` on the ESP32-S3 boards
  (Wi-Fi wave 2, piece E1): its ESP-IDF build has them as the freestanding build does, with the same pins (UART0 shared
  with the console, the rest through the GPIO matrix), speeds, `chipsharp check` rules and failure messages. The
  freestanding build's register code on ESP-IDF's LL headers (`src/ChipSharp.Runtime.EspIdf/espidf_uart.c`,
  `espidf_i2c.c`, `espidf_spi.c`), not ESP-IDF's drivers, whose transfers wait for semaphores that a program's
  `[Interrupt]` method may not wait for; the clocks under ESP-IDF's lock, the interrupts on the program's core 1; SPI's
  wait for its controller now has a time limit there. The three files and their two HAL components (`esp_hal_i2c`,
  `esp_hal_gpspi`: the new `IEspIdfRuntime.Components`) are in every Wi-Fi program of the board, so a program with them
  and one without share one configured ESP-IDF build. Proven in QEMU: UART1 and UART2 both ways with the uart event on
  core 1, UART0 shared with the console, I2C's and SPI's pins, an I2C transfer that is false and never hangs, and 16
  mistakes in the freestanding build's words. The three take 9.4 KB of a Wi-Fi program (787,728 bytes against 778,064 on
  the radio); a switch between programs with and without them links again in 6-7 s, where a REQUIRES that followed the
  program would configure CMake again, 34-56 s. Real devices and speeds come with the owner's board. `chipsharp setup`
  needs nothing new; every program without `Wifi` is built as before, byte for byte (docs/targets/esp-idf.md).
- A program that uses `Wifi` on the classic ESP32's boards (`esp32-devkitc`, `esp32-cam`) is built as an ESP-IDF app,
  as on the S3 (Wi-Fi wave 2, piece D1): `targets/chip/esp32.json` has its own `"espIdf"` block (ESP-IDF's target
  `esp32`, the bootloader at `0x1000` where the ESP32's ROM looks, the CPU at 160 MHz, the program's task on the APP
  CPU, the 64 KB heap, ADC2's pins), and `chipsharp setup -t esp32-devkitc --with-wifi` installs the S3's five tools
  (the one Xtensa GCC archive has `xtensa-esp32-elf-gcc`). The same `espidf-xtensa` runtime serves both chips: what
  differs comes from the target and from ESP-IDF's own headers for the chip, no address is written for one chip. On the
  ESP32: FreeRTOS's tick moves to core timer 1 (`CONFIG_FREERTOS_CORETIMER_1`), so that core 1's timer 0 is the timer
  event's as on the S3, and TIMG0 stays ESP-IDF's (`esp_timer`, the task watchdog); the pin event takes the APP CPU's
  interrupt and status and uses level interrupts (ESP32 errata GPIO-3.14), as the freestanding runtime does; the RTC
  pads' pulls are set in RTCIO (errata GPIO-3.6); GPIO 34-39 are never driven; UART0's receive FIFO is read with
  interrupts off (errata CPU-3.21, UART-3.17). `chipsharp flash` writes the three files with the bootloader at
  `0x1000`. Proven in Espressif's QEMU (the esp32 machine, the app behind ESP-IDF's bootloader, both boards): a join over
  QEMU's Ethernet with DHCP's 10.0.2.15, the console both ways, delays and the clock, the timer event on the APP CPU held
  off by `Interrupts.Off`, the pin event routed to the APP CPU alone, the timer event and `esp_timer` counting the same
  second while Wi-Fi joins, five failures with no panic or reboot, the collector; and the conformance corpus, 158 of 159
  programs printing what .NET prints (`Arrays/BigArrays`' 40 KB frame outgrows the 16 KB task stack, as on the S3), the
  console cases and every catch program. Programs that do not use Wi-Fi build to the same bytes as before. Not yet tried on a real board (docs/targets/esp32.md, "A program that uses Wi-Fi").
- `Pwm`, `Adc` (with `Adc.Volts` and the S3's `Adc.Temperature`) and the ESP32's `Dac` in a program that uses `Wifi` on
  the ESP32-S3 and ESP32 boards (Wi-Fi wave 2, piece E2a): their ESP-IDF build has them as the freestanding build does,
  with the same pins, frequencies, steps, `chipsharp check` rules and failure messages; when the program fails its PWM
  outputs go low and its DAC outputs off, as without Wifi. ADC2 is the Wi-Fi radio's while Wi-Fi is on, so such a
  program reads ADC1 alone: `chipsharp check` refuses a constant pin of ADC2 (the rule the "espIdf" blocks' "adc2"
  lists, live now on both chips) and the runtime stops at any other, saying so. The freestanding drivers' code on
  ESP-IDF's LL headers (`src/ChipSharp.Runtime.EspIdf/espidf_pwm.c`, `espidf_adc.c`, `espidf_dac.c`, `espidf_analog.h`),
  not ESP-IDF's drivers; what the Wi-Fi PHY shares on core 0 through ESP-IDF's own sharing (the SAR ADC's and the S3's
  temperature sensor's power counts, `rtc_spinlock`, the locked analog I2C writes, `PERIPH_RCC_ATOMIC`). The ESP32's
  LEDC counts ESP-IDF's 80 MHz APB: the same frequencies, one bit finer. The files and their HAL components
  (`esp_hal_ledc`, `esp_hal_ana_conv`) are in every Wi-Fi program of the board, as E1's are, so programs with and
  without them share one configured ESP-IDF build. Proven in QEMU: on the esp32 machine the PWM duties on QEMU's LEDs in
  both LEDC groups, the outputs going off at a failure, the ADC2 refusal; on the esp32s3 machine, which has no LEDC or
  SENS, the LEDC's and the GPIO matrix's registers, readings that end within their time limits, the ADC2 refusal;
  `chipsharp check` for both chips' boards. Sizes: PWM 4,112 bytes of a Wi-Fi app on the S3 and 6,848 on the ESP32, the
  ADC's Input and Read 2,416 and 4,160, the temperature sensor 2,576 (with a double printed), the DAC 4,048, every app
  within the wave's 850 KB. Real signals, readings and voltages come with the owner's boards. `chipsharp setup` needs
  nothing new; every program without `Wifi` is built as before, byte for byte (docs/targets/esp-idf.md, "PWM, the ADC
  and the DAC in a Wi-Fi program").
- `PulseCounter`, `Bitstream` and `Ws2812Pin` in a program that uses `Wifi` on the ESP32-S3 and ESP32 boards, and `Uart`
  (with the uart event, `Uart.Close` and `Uart.DetectBaud`), `I2c` and `Spi` on the ESP32's too (Wi-Fi wave 2, piece
  E2b): their ESP-IDF build has them as the freestanding build does, with its pins, behaviour and messages
  (`src/ChipSharp.Runtime.EspIdf/espidf_pulse_counter.c`, `espidf_bitstream.c`, and the ESP32's parts of
  `espidf_uart.c`, `espidf_i2c.c`, `espidf_spi.c`, on ESP-IDF's register headers; the clocks under ESP-IDF's lock;
  `esp_hal_pcnt` and `esp_hal_rmt` in every Wi-Fi program's REQUIRES). What differs: `Measure` is timed on `esp_timer`
  (to the microsecond); `Gate`'s looks and the RMT's refills run from IRAM; every RMT wait has a time limit (QEMU has no
  RMT); the ESP32's buses count ESP-IDF's 80 MHz APB, so its slowest I2C and SPI clocks there are 2442 and 153 Hz (a
  constant below them is a new `chipsharp check` problem in a Wifi program, from the block's `"i2c"` and `"spi"`), and a
  UART below 77 baud counts REF_TICK. Proven in Espressif's QEMU: UART1 and UART2 both ways with the uart event,
  `Close`, `DetectBaud`'s timeout, UART0 shared and given back, the TMP105 over I2C, SPI on its IO MUX pins and the
  matrix, the PCNT's and RMT's registers, nothing hanging, 51 mistakes beside the freestanding build with its words (but
  the 4 about the slowest clocks). A Wi-Fi program without them is the same app as before; programs that do not use
  Wi-Fi build to the same bytes. Not yet tried on a real board (docs/targets/esp-idf.md, "Pulse counters and bit streams
  in a Wi-Fi program").
- `Storage` (with `Settings` and `StorageBlocks`), `ConsolePort`, and the managed heap in the PSRAM in a program that
  uses `Wifi` on the ESP32-S3 and ESP32 boards (Wi-Fi wave 2, piece E3). Storage is ChipSharp's partition table's new
  data partition `storage`, from the end of a 1.5 MB app partition to the end of the flash (6592 KB on the S3 DevKitC-1,
  14784 KB on the N16R8, 2496 KB on the ESP32 boards), the same table for every Wi-Fi program of a board; it ends where
  the freestanding build's area ends, so what `Settings` keeps is in the same sectors in both builds. It is written
  through ESP-IDF's partition API (`src/ChipSharp.Runtime.EspIdf/espidf_storage.c`), which keeps the cache, the other
  core and the Wi-Fi driver's own flash writes safe, with the freestanding build's checks and answers. `ConsolePort` is
  UART0 as port 0, and the S3's USB Serial/JTAG port too, as without Wifi (`espidf_console_port.c`); the runtime's text
  goes nowhere from start-up on, and ESP-IDF's log is turned off at the port's first use. On `esp32s3-n16r8` (octal) and
  `esp32-cam` (quad) ESP-IDF brings the PSRAM up and the heap is the largest block of it, up to 8 MB and 4 MB
  (`espidf_psram.c`, `sdkconfig.psram`; the boards' `"espIdf": { "psram" }`), instead of the 64 KB static block, which
  the internal RAM gets back; the N16R8 runs the app from its PSRAM (`CONFIG_SPIRAM_XIP_FROM_PSRAM`), so the program's
  `[Interrupt]` handlers run while Storage writes the flash. The heap on the boards without PSRAM stays 64 KB.
  `ExternalFlash` stays refused, as without Wifi: no ESP32 board has one. Proven in Espressif's QEMU: Storage,
  `Settings` and `StorageBlocks` kept across a restart on all four boards, a freestanding program's settings read by its
  Wi-Fi build, `ConsolePort` echoing every byte value on both chips with a silent failure after, the PSRAM's heap filled
  on the N16R8 and the ESP32-CAM with the network up. A Wi-Fi program that uses none of them is the same app as before
  on the DevKitC boards (its partition table is the new one); programs that do not use Wi-Fi build to the same bytes.
  `chipsharp setup` needs nothing new. Not yet tried on a real board (docs/targets/esp-idf.md, "Storage, ConsolePort and
  the heap in the PSRAM in a Wi-Fi program").
- Wi-Fi and networking on the ESP32-C3, C6 and C5 (new, Wi-Fi wave 2's D2): `Wifi` and `Net` run on
  `esp32c3-supermini`, `esp32c6-supermini`, `esp32c5-devkitc` and `esp32c5-mini`, through ESP-IDF v6.1.1, as on the S3 and
  the ESP32: a program that uses them is built as an ESP-IDF app, every other program as before, byte for byte. A new
  runtime for the RISC-V chips, `espidf-riscv`: the program's task on the one core beside Wi-Fi, the CPU at 160 MHz (the
  C5 too, not ESP-IDF's 240, whose flash workaround warns at every start), the timer event on SYSTIMER's alarm 1, events
  on the program's own stack, `Interrupts.Off` on `mstatus.MIE` (it holds Wi-Fi off too on one core: ESP-IDF's interrupt
  watchdog is off). The C5 joins 2.4 and 5 GHz networks; its bootloader is at `0x2000`. Such a program has the serial port
  with the uart event, `I2c`, `Spi`, `Pwm`, `Adc` with the temperature sensor, `Bitstream` and `Ws2812Pin`, the C6's
  `PulseCounter`, `Storage` (with `Settings` and `StorageBlocks`) and `ConsolePort`, with the freestanding builds' pins,
  limits and messages (the Xtensa runtime's files, with the RISC-V chips' branches); `chipsharp check` refuses `Uart`'s
  line control and `Can` there, and says "not yet" for the access point and ESP-NOW. `chipsharp setup -t <board>
  --with-wifi` installs ESP-IDF's GCC for RISC-V (`riscv32-esp-elf` 15.2.0_20251204) and esptool. Proven in Espressif's
  QEMU on the esp32c3, esp32c6 and esp32c5 machines over its Ethernet card (Wi-Fi, `Net` against servers on the PC,
  Storage across a restart, the peripherals, `ConsolePort`); not yet on a real board. Six new examples:
  `esp32c3-wifi`, `esp32c6-wifi`, `esp32c5-wifi` and their `-web-get` (807.8 to 916.3 KB) (docs/targets/esp-idf.md,
  "The RISC-V chips").
- ESP-IDF builds: an app bigger than its 1536 KB partition stops with a plain message in place of ESP-IDF's log: the
  sizes in KB, the target, what of ESP-IDF's the program uses that takes room (only what it uses), ESP-IDF's own line
  and the log's path. Setup's `--with-wifi` line, the help and ESP-IDF's not-found messages name every feature built with
  ESP-IDF ("Wifi, Ble, EspNow, ThreadNetwork, Zigbee or Ethernet"), not "Wifi or Ble". On a test board of QEMU's network, a
  Disconnect and a Connect no longer lose frames (the MAC is started once; the images of real boards are unchanged).
  The lwIP port's PC test gets an address from a stand-in DHCP server, renews the lease and releases it.
- ESP-IDF builds, faster: a program whose runtime files are others than the last one's on the same configuration (one
  that makes objects after one that makes none) is only linked again, 10-26 s, where CMake configured the project
  again, 26-55 s (measured on the S3, switching back and forth). The component's `CMakeLists.txt` no longer names the
  objects: `objects\objects.rsp` lists them for the linker (`-Wl,@`, in the same place on the link line) and the link
  depends on `objects\objects.stamp`, their hash. The app's code and data are the same as before; ESP-IDF's image
  holds its ELF's SHA-256, which a change of the glue's sources changes (docs/targets/esp-idf.md, "What the build
  does").

#### Net, the access point and ESP-NOW

- Networking (new), the API and its check: `Net` is the network's sockets on the target's own IP stack: TCP both ways
  (`Connect` by name or address, `Listen`, `Accept`, `Write`, `Read`, `Available`, `IsConnected`, `Remote`), UDP
  (`OpenUdp`, `Send`, `Receive` with the sender), names (`Resolve`), `Close`, `Error` (a `NetError`: `Timeout`,
  `NotFound`, `Refused`, `Closed`, `NoNetwork`, `NoSocket`, ...) and `MaxSockets`; sockets are numbers, every wait has a
  timeout, nothing allocates. `IpEndPoint` (an address and a port, printed `10.0.2.2:8080` with no heap),
  `IpAddress.Loopback`, `Broadcast` and `TryParse`. `WifiAccessPoint` (`Start`, `Stop`, `IsStarted`, `Address`,
  `Stations`), the radio as a network of the board's own; `EspNow` (`Start`, `Stop`, `Send`, `Receive`, `Available`,
  `Address`) and `MacAddress` (printed `24:0a:c4:12:34:56`, `TryParse`, `Broadcast`), messages between ESP32s by MAC
  address. ChipSharp.Components: `INetwork`, `Net`'s members as an interface, with `NetStack`, the target's own stack;
  `IWifiAccessPoint`, which `WifiRadio` is too. `chipsharp check` refuses `Net`, `WifiAccessPoint` and `EspNow` on a
  target that lacks them, saying whether it has no radio, a radio ChipSharp does not drive yet, or Wifi but not this
  yet, and refuses each member that waits in an interrupt handler (every member of `Net`).  Every program that does not
  use them builds as before, byte for byte (docs/hardware/net.md, wifi-access-point.md, esp-now.md).
- Networking on the PC (new, networking's N1): `Net` runs on `-t host`, `host-c` and `host-vm` built on Windows, over
  Windows' own sockets (Winsock 2; only a program that calls `Net` imports `ws2_32.dll`), under the core every IP stack
  shares (`chipsharp_net.c`: the socket table, the number and kind checks, the errors, the deadlines). No network to
  join: the PC's is always there. A listener, and a UDP socket on a port of its own, are on the PC itself (127.0.0.1)
  unless `CHIPSHARP_NET_LISTEN=any`, so Windows' firewall does not ask for each new program. `Resolve` asks Windows,
  which keeps its own time; a refused connection to 127.0.0.1 takes about 2 seconds. A socket number that is not open,
  or of the wrong kind, stops the program with what to call instead (`Net.Read: socket 0 is a UDP socket: use
  Net.Receive.`). Not yet in a Linux build of `host`, which `chipsharp check` says. Every program that does not use
  `Net` builds as before, byte for byte (docs/hardware/net.md, "On the PC").
- The Wi-Fi access point and ESP-NOW on the PC (new): `WifiAccessPoint` and `EspNow` run on `-t host`, `host-c` and
  `host-vm` built on Windows, as stand-ins, so that a program's logic is tried without a board. `WifiAccessPoint.Start`
  checks its arguments and is up at 127.0.0.1, where the program's own servers are; no network is made, so nobody joins.
  ESP-NOW's other boards are peers that a script plays (`CHIPSHARP_ESPNOW_SCRIPT`: at a time, a message from an address;
  which peers acknowledge), with a trace of what the program sent (`CHIPSHARP_ESPNOW_TRACE`), as the Bluetooth LE
  stand-in's phone: a queue of 8 messages of up to 250 bytes, a `Send` that waits its timeout out when nobody
  acknowledges, 20 addresses from `Start` to `Stop`. A mistake in the script stops the program with its line and the
  reason. `chipsharp check` says that a Linux build of `host` has neither yet. ESP-NOW messages are not encrypted or
  authenticated, and an access point with an empty password is open to everyone: the docs say what that means. Every
  program that uses neither builds as before, byte for byte (docs/hardware/esp-now.md, wifi-access-point.md).
- Networking on the ESP32-S3 and ESP32 (new, networking's N2): `Net` runs on `esp32s3-devkitc`, `esp32s3-n16r8`,
  `esp32-devkitc` and `esp32-cam`, over ESP-IDF's lwIP: a program that uses it is built as an ESP-IDF app, with the
  Wi-Fi glue that starts the network (join with `Wifi.Connect` first; before that `Net` says `NoNetwork`), the same core
  as the PC's and lwIP's port under it. Names go through lwIP's own DNS client, waited for at most the call's timeout
  (`NotFound` for no such name, `Timeout` for no answer). Only a program that uses `Net` has lwIP's options
  (`CONFIG_LWIP_SO_RCVBUF`) and the new files, so a program with `Wifi` alone is built as before, byte for byte. Proven in
  Espressif's QEMU on both chips over its Ethernet card, against servers on the PC (names from a stand-in at the gateway,
  TCP both ways, UDP, a listener reached through `hostfwd`, 8 sockets, the stop under `Interrupts.Off`); the radio's
  network is the board's to try. A new example, `esp32s3-web-get`, fetches a web page (784.8 KB on the S3; the Wi-Fi
  example 764.4 KB) (docs/hardware/net.md, "On the ESP32-S3 and ESP32"; docs/targets/esp-idf.md).
- The Wi-Fi access point and ESP-NOW on the ESP32-S3 and ESP32 (new, networking's N5b): `WifiAccessPoint` and `EspNow`
  run on `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam`, through ESP-IDF, alone or beside `Wifi`,
  `Net` and each other, started and stopped in any order; built, not yet tried on a real board. The access point is at
  192.168.4.1 with ESP-IDF's DHCP server, WPA2 and WPA3 with a password, open only for `""`, for up to 15 stations;
  channels 1 to 11 (ESP-IDF's default country has no more). An ESP-NOW `Send` counts its own acknowledgement only, one that
  comes late never the next message's; an interrupt handler and `Main` may both `Receive`, each message with its own
  sender; a program with `EspNow` alone has no IP stack (658.0 KB on the S3). A `Start` that fails takes back what it did
  and waits 10 seconds at most (QEMU's S3 has no radio, and says so). `chipsharp check` names the four boards elsewhere, and
  refuses ADC2's pins in such a program, as with `Wifi`. Programs that use neither are built as before, byte for byte. Four
  new examples: `esp32s3-access-point`, `esp32s3-espnow-pair`, `esp32s3-clock-sync` and `esp32s3-mqtt`
  (docs/hardware/wifi-access-point.md, esp-now.md; docs/targets/esp-idf.md, "The access point and ESP-NOW").

#### Ethernet

- Ethernet on the ESP32's own MAC (new, native Ethernet A): `ChipSharp.Hardware.Ethernet` (`Connect` with DHCP,
  `Connect(address, subnetMask, gateway, nameServer)` with a fixed address in W5500.UseAddress's order, `IsConnected`,
  `Address`, `Disconnect`), native-only, with `Net` unchanged over it, on two new boards: the WT32-ETH01 (`wt32-eth01`) and
  the Olimex ESP32-POE (`olimex-esp32-poe`), each a LAN8720A whose address and pins are the board file's, every pin cited.
  Built with ESP-IDF's esp_eth and its generic IEEE 802.3 PHY driver (nothing ported, nothing more to install): 327 KB
  with Net, no Wi-Fi linked. A cable pulled and put back is connected again by itself. With Wifi too, Net goes over Wi-Fi
  while it is up; on the Olimex board, whose ESP32 makes the Ethernet's clock, `chipsharp check` refuses the radio beside
  Ethernet (Espressif's errata). Its code runs in QEMU over the OpenCores MAC (DHCP, a fixed address, Net to the PC); the
  boards' MAC and PHY are build-only. Four examples: `wt32-eth01-web-get`, `wt32-eth01-fixed-address`,
  `olimex-esp32-poe-web-get`, `olimex-esp32-poe-fixed-address` (docs/hardware/ethernet.md).
- Ethernet on the STM32H743's own MAC (new, native Ethernet B): `Ethernet` and `Net` on two new boards, ST's
  NUCLEO-H743ZI2 (`nucleo-h743zi2`, its chip the STM32H743ZI, `targets/chip/stm32h743zi.json`: ports A to G; its console
  on the ST-LINK's virtual COM port, its clock the ST-LINK's 8 MHz, every fact from UM2407 Rev 6) and the WeAct
  MiniSTM32H743 with a LAN8720 module (`weact-h743-lan8720`, with a wiring guide and its 50 MHz caution). Built with lwIP
  2.1.3, which `chipsharp setup -t <board>` downloads (pinned by SHA-256, never in the repository; THIRD-PARTY-NOTICES.txt
  entry 28), ChipSharp's port of its raw API (`NO_SYS`: lwIP runs only inside the program's calls of Ethernet and Net, so
  a program calls one of them often) and a polled MAC driver of ChipSharp's own: 57.4 KB of flash and 50.7 KB of DTCM.
  Two Nucleos talk TCP and UDP over Renode's switch; the port is tested on the PC as well. The WeAct boards' images are
  unchanged. Four examples: `nucleo-h743zi2-web-get`, `nucleo-h743zi2-fixed-address`, `weact-h743-lan8720-web-get`,
  `weact-h743-lan8720-fixed-address` (docs/hardware/ethernet.md).

#### Bluetooth LE

- `Ble` and `BleSerial` (new), Bluetooth LE on the chip's own radio, step 1: the API and its check. `Ble` is a beacon
  (`Advertise(name)`, with manufacturer data too) or a GATT peripheral that one phone at a time connects to
  (`Characteristic(service, uuid, access, maxLength = 20)` before `Start(name)`, then `Write`, `Read`, `IsConnected`,
  `IsSubscribed`, `Stop`), polled and heap-free; `BleAccess` is `Read`, `Write`, `Notify`. `BleSerial` is the Nordic
  UART Service with `ConsolePort`'s members (`Open(name)`, `Write`, `WriteByte`, `Read`, `ReadByte`, `Available`,
  `Flush`, `Connected`). No pairing, one connection, values of 20 bytes at most. `chipsharp check` refuses both on a
  target without a radio ChipSharp drives: "the target 'uno' has no Bluetooth radio", or, for the Pico W, whose file
  names its radio with its source, that ChipSharp does not drive it yet. It also refuses, on any target and without one,
  a constant UUID in neither of its forms ("180F", or 8-4-4-4-12), a constant name of no bytes or more than 26, a
  constant maxLength outside 1 to 20, and the members that wait for the radio in an interrupt handler. The hardware
  contract has the runtime's 14 functions (sections "Bluetooth LE" and "Bluetooth LE serial", guard `"ble"`, native code
  only); ChipSharp.Library checks the arguments the same way when a program runs (docs/hardware/ble.md). Every program
  that does not use them is built as before, byte for byte.
- `Ble` and `BleSerial` run on the PC (`-t host`, `host-c`; host.json says `"ble": true`), step 2 of Bluetooth LE: a
  stand-in, the PC having no radio, with a phone that a script plays (`CHIPSHARP_BLE_SCRIPT`: `connect`, `disconnect`,
  `subscribe`, `unsubscribe`, `write`, `read`, `end`, each at its millisecond) and a trace of what the radio and the
  phone did (`CHIPSHARP_BLE_TRACE`: the GATT table, each advertisement with its bytes, values, notifications, the
  phone's steps and why it refused one). Its clock moves 1 ms at each call that asks without waiting, so a program and
  its script always give the same trace. Under it is the core the nRF52840 and the ESP32s share (`chipsharp_ble.c`): the
  table of 8 characteristics and BleSerial's RX and TX, values, the phone's writes (4 wait, the oldest dropped),
  subscriptions, BleSerial's 256-byte buffer and 20-byte notifications, the advertising data (the flags, the complete
  local name, manufacturer data: 31 bytes) and the runtime's messages (a characteristic after `Start`, a ninth one, a
  number that is none of the program's, a value over its maxLength, a beacon that becomes a peripheral). Decided here:
  `Ble.Start` after `BleSerial.Open` is refused, as the other way round; `IsSubscribed` of a number that is none of the
  program's characteristics stops the program, as `Read` and `Write` do; `Ble.Read` into a shorter buffer copies what
  fits and returns that count, as `Stream.Read` does. A build for the interpreter (`host-vm`, `--engine interpreter`)
  refuses both as the native code's only; the interpreter itself is unchanged. `chipsharp setup` needs nothing new.
  Every program that does not use them is built as before, byte for byte (docs/hardware/ble.md).
- Bluetooth LE beacons on the nRF52840 SuperMini (`-t nrf52840-supermini`), step 3: `Ble.Advertise` and `Ble.Stop` run
  on the chip's own radio through Nordic's SoftDevice S140 6.1.1, which the board's UF2 bootloader keeps at
  0x1000-0x26000 (ChipSharp ships none of it). A program that calls `Ble` is linked for the SoftDevice, on the same
  board name (`chipsharp build` says so): VTOR left at the MBR's table, SVCall at the SoftDevice's priority 4, the RAM
  from 0x20003000 (the chip file's `"ble": { "ramStart" }`, a first guess; the heap 12 KB smaller). Its start checks the
  SoftDevice's information structure at 0x3000 and stops with one line when the board has none or another one
  (`INFO_UF2.TXT` says which); its first `Advertise` enables the SoftDevice with the board's 32.768 kHz crystal and the
  BLE stack with one advertising set and one peripheral link, and when the SoftDevice wants more RAM it says the address
  and which setting to change. `chipsharp check` refuses `Ble` and `BleSerial` on a board whose file names no SoftDevice
  or another one. The board files say `"ble": { "softDevice": "S140 6.1.1" }`; the capability stays false in the files.
  Tested in Renode on ChipSharp's own stand-in for the MBR and the SoftDevice (no Nordic binary): an MBR of a few
  instructions, the information structure, an SVC handler that answers as the 6.1.1 headers say and logs each call. New
  example `nrf52840-ble-beacon` (10.9 KB of flash, 140 bytes of RAM). Not yet tried on a real board. `chipsharp setup`
  needs nothing new. Every program that does not use `Ble` is built as before, byte for byte (docs/hardware/ble.md, "The
  nRF52840 beacon").
- The Bluetooth LE GATT peripheral on the nRF52840 SuperMini, step 4: every member of `Ble` runs there now
  (`Characteristic` in each of its forms, `Start`, `Stop`, `IsConnected`, `Write`, `Read`, `IsSubscribed`), over the
  SoftDevice S140 6.1.1's own GATT server: the table given to it at the first `Start` (128-bit UUIDs as bases it holds,
  10 at most, each over that stops the program with a line that says so), values in its memory, notifications one queued
  at a time (`Write` waits while it is full). Its events come in SWI2 at the runtime's priority: a phone connected or
  gone (advertising again by itself), its writes and CCCDs, and the requests answered at once (the system attributes,
  ATT MTU 23, the PHY and data length the SoftDevice chooses, pairing not supported, no memory for long writes, an ATT
  timeout dropping the phone). `Stop` drops the phone and waits for it; `Start` after it advertises the same table. The
  chip file's `"ble.roles"` gains "peripheral", so `chipsharp check` lets all of `Ble` through on `nrf52840-supermini`;
  its messages for chips without a radio say where Bluetooth LE runs now. The Renode stand-in answers the GATT server's
  calls and plays a phone from a script in the PC stand-in's format (plus mtu, phy, datalength, pair, prepare and
  timeout steps), its events raised through SWI2. New example `nrf52840-ble-led`, Nordic's LED Button Service (20.3 KB
  of flash, 1.9 KB of RAM); the beacon example carries the unused event pump. Not yet tried on a real board. `chipsharp
  setup` needs nothing new. Every program that does not use `Ble` is built as before, byte for byte
  (docs/hardware/ble.md, "The nRF52840 peripheral").
- Storage, the temperature and the USB console beside Bluetooth LE on the nRF52840 SuperMini, step 5: in a program that
  uses `Ble`, the runtime goes through the SoftDevice's own calls for the three peripherals it keeps. `Storage.Write`
  and `Erase` (and `Settings`, `StorageBlocks`) through `sd_flash_write` (256 bytes at a time from a buffer in RAM) and
  `sd_flash_page_erase`: done at once before the SoftDevice is enabled, after it each operation's end comes as a SoC
  event that the event pump takes (the program sleeps meanwhile, or polls with interrupts off; one the SoftDevice gives
  up on is tried again, 8 times in all). `Adc.Temperature` through `sd_temp_get` once the SoftDevice is enabled. On
  `nrf52840-supermini-usb`, POWER is handed to the SoftDevice before `sd_softdevice_enable` (IRQ 0 and its USB events
  off), VBUS's changes come as its USB events (`sd_power_usb*_enable`, `sd_power_usbregstatus_get`), the 1200-baud touch
  writes GPREGRET through `sd_power_gpregret_*`, and after the program's end the console drives POWER itself again.
  `chipsharp check` lets `Storage.Write`, `Storage.Erase` and `Adc.Temperature` through beside `Ble`, and `Ble` on
  `nrf52840-supermini-usb`. The Renode stand-in answers these calls (the flash written and erased a flash's way, with
  the Product Specification's times; before the enable at once), takes `vbus on|off`, `flash error` and `temperature
  <celsius>` steps in its script, and logs the USB console's writes to USBD's ENABLE and USBPULLUP (plain memory there).
  The beacon example 12.1 KB / 260 bytes (the pump takes the SoC's events now), the LED example unchanged in size. Not
  yet tried on a real board. `chipsharp setup` needs nothing new. Every program that does not use `Ble` is built as
  before, byte for byte (docs/hardware/ble.md, "Beside the SoftDevice").
- `BleSerial` on the nRF52840 SuperMini (`-t nrf52840-supermini`, `nrf52840-supermini-usb`), step 6: Nordic's UART
  Service (service 6E400001-B5A3-F393-E0A9-E50E24DCCA9E, RX 6E400002-... written with or without a response, TX
  6E400003-... notified) last in the SoftDevice's GATT table, through the same port as the peripheral: RX's bytes into
  the core's 256-byte buffer as they come, `Write` as TX's notifications of 20 bytes, one queued, while the phone has
  TX subscribed. The chip file's `"ble.roles"` gains "serial", so `chipsharp check` lets every member of `BleSerial`
  through there (a target whose roles stop at "peripheral" keeps the one "not yet BleSerial" line). In Renode the
  stand-in plays a terminal from a script (RX written, TX subscribed), and the same program and script give the same
  phone lines and console on the PC's stand-in (`host`, `host-c`). New example `nrf52840-ble-serial`: each line a phone's
  terminal (Serial Bluetooth Terminal, nRF Toolbox) sends comes back with its number, the count kept with Settings
  (23.2 KB of flash, 2.2 KB of RAM; 28.8 KB and 2.8 KB for `nrf52840-supermini-usb`). Not yet tried on a real board.
  `chipsharp setup` needs nothing new. Every other program is built as before, byte for byte (docs/hardware/ble.md,
  "BleSerial on the nRF52840").
- Bluetooth LE on the ESP32-S3 and the ESP32 (`-t esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc`, `esp32-cam`), step
  7: every member of `Ble` and `BleSerial` through ESP-IDF v6.1.1's NimBLE host. A program that calls them is built as
  an ESP-IDF app, as one that calls `Wifi` is (the feature `ble`: `chipsharp build` says `... an ESP-IDF 6.1.1 app, as
  the program uses ble`), and one that calls both has Wi-Fi and Bluetooth LE side by side through ESP-IDF's coexistence.
  The core every radio shares runs over a new NimBLE port (`src/ChipSharp.Runtime.EspIdf/espidf_ble.c`, after ESP-IDF's
  bleprph, ble_spp and bleprph_wifi_coex examples): the GATT table registered before NimBLE's task starts, advertising
  every 100 ms and again after each disconnect, a phone's reads and writes and subscriptions told to the core,
  notifications as the controller has room, one phone, no pairing, the ATT MTU kept at 23. Only such a program has
  NimBLE in its sdkconfig (`sdkconfig.ble`). The chip files' `"espIdf"` blocks name what their build drives, `"ble": {
  "roles": [...], "stackServices": {...} }`, so `chipsharp check` lets every member through there and refuses a
  characteristic in a service NimBLE makes itself (Generic Access, 1800; Generic Attribute, 1801), given as a constant.
  The freestanding builds keep `"ble": false`. New example `esp32s3-ble-serial`: `BleSerial`'s echo and a characteristic
  that counts the lines (416.4 KB of the S3's 1536 KB app partition and 119.1 KB of internal RAM; 391.7 KB and 128.6 KB
  on the ESP32). With Wi-Fi too a program is about 940 KB, and on the ESP32 its managed heap is 32 KB then (the chip
  file's `"ble.heapWithWifi"`: the controller keeps 54.8 KB of the static DRAM). Built, not yet tried on a real board:
  Espressif's QEMU has no Bluetooth. `chipsharp setup` needs nothing new (the ESP-IDF of `--with-wifi`). Every program
  without Ble, a Wi-Fi program too, is built as before, byte for byte (docs/hardware/ble.md, "The ESP32-S3 and the
  ESP32").
- Bluetooth LE on the ESP32-C3, C6 and C5 (new, Bluetooth LE step 8): `Ble` and `BleSerial` run on `esp32c3-supermini`,
  `esp32c6-supermini`, `esp32c5-devkitc` and `esp32c5-mini` through ESP-IDF's NimBLE, alone or beside `Wifi`, as step 7
  runs them on the S3 and the ESP32: the chips' blocks name the same roles, and the RISC-V runtime adds the same core,
  NimBLE layer and sdkconfig lines (no chip lines: their controllers take NimBLE's one connection). On these chips of
  one core NimBLE's tasks share the program's core, so a call that would wait for them between `Interrupts.Off` and
  `Interrupts.Restore` stops the program with a message, as `Net`'s do. The 64 KB heap stays 64 KB beside Wi-Fi. Built
  (427-586 KB alone, 1015-1241 KB with Wi-Fi, all within the 1.5 MB partition), not run: Espressif's QEMU stops in the
  controllers' start. `chipsharp check` names the five ESP32 boards where Bluetooth LE runs; the Pico W's radio is the
  one not driven yet. Three new examples, `esp32c3-ble-serial`, `esp32c6-ble-serial` and `esp32c5-ble-serial`, which print
  ESP-IDF's free memory before and after the radio starts (docs/hardware/ble.md, "The ESP32-C3, C6 and C5").

#### Thread and Zigbee

- Thread, the mesh network of IEEE 802.15.4 radios (new): `ThreadNetwork` makes, joins or is given one network, which the
  board keeps, and sends and receives UDP messages over IPv6; `Ipv6Address` is a board's address, or all of them. On
  `esp32c6-supermini` it runs on the chip's radio through ESP-IDF's OpenThread, in the ESP-IDF build such a program is built
  with by itself: 482 KB for an end device, 575 KB for a router; beside `Wifi`, `Net` and `Ble` too, which share the radio. On
  `-t host` and `host-c`, on Windows and on Linux, it is a stand-in with a network that a script plays
  (`CHIPSHARP_THREAD_SCRIPT`) and a trace (`CHIPSHARP_THREAD_TRACE`), which never shows credentials or codes. `chipsharp
  check` refuses it on every other target, for the interpreter and in an interrupt handler, and warns of a network's
  credentials or a joining code written in the program, and of a router in a program that uses Wi-Fi. A new example,
  `esp32c6-thread-button`: each board's button switches the LED of all of them. Tested on OpenThread's simulated radio (Linux)
  and, without the radio, on QEMU's ESP32-C6. Not yet tried on a real board. Programs that do not use it are unchanged
  (docs/hardware/thread.md).
- Thread on the nRF52840 SuperMini, on both its boards (new): `ThreadNetwork` runs on the chip's own 802.15.4 radio, with
  OpenThread, Nordic's open radio driver and mbedTLS built into the program by itself; `chipsharp setup -t
  nrf52840-supermini` installs their sources (18.6 MB), without the files of Nordic's SDK, whose license ties them to Nordic's
  chips, and a build refuses such a file. An end device takes 127 KB of flash, a router 187 KB. In such a program `Storage` is
  16 KB smaller and the heap 192 KB. `chipsharp check` refuses it beside `Ble` or `BleSerial`, which need the radio for
  themselves. A new example, `nrf52840-thread-button`, whose boards can share a network with `esp32c6-thread-button`'s. Two
  emulated boards talk to each other in Renode. Not yet tried on a real board. Programs that do not use it are unchanged
  (docs/hardware/thread.md, On the nRF52840; THIRD-PARTY-NOTICES.txt, entries 30 to 33).
- `ThreadNetwork.AddWithCode` (new): a board in a Thread network lets one new board in, by the code that board's
  `JoinWithCode` has, so two boards need nothing in common but a code typed into both, and no border router and no copied
  credentials. One board for each call; `false` with `Timeout`, `CodeRefused` or `Busy` (another board or an app is adding
  boards now) says why. On the ESP32-C6, the nRF52840 and, as a stand-in, the PC, whose script has a new step, `joiner`.
  `chipsharp check` warns of a code written in the program. Two emulated nRF52840 boards with nothing else in common join and talk
  in Renode. Not yet tried on a real board. Programs that do not call it are unchanged (docs/hardware/thread.md, "Two boards,
  one code").
- Zigbee, the radio network of many homes' lamps and sensors, on the ESP32-C6 and on the PC (new): `Zigbee` makes the board
  one or more of its standard devices (a light, a dimmable light, an outlet, a temperature sensor), joins a network that is open or, with an
  install code (`CreateCode`, `JoinWithCode`), one that knows the board, and keeps it; `Report` and `TryReadChange` carry the
  values both ways. It runs on the ESP32-C6's radio through Espressif's Zigbee stack, which `chipsharp setup -t
  esp32c6-supermini --with-wifi` now installs too, alone or beside `Wifi`, `Net` and `Ble`; and on `-t host` and `host-c`, on
  Windows and on Linux, as a stand-in with a network that a script plays (`CHIPSHARP_ZIGBEE_SCRIPT`) and a trace
  (`CHIPSHARP_ZIGBEE_TRACE`), which never shows codes. A board cannot make a Zigbee network. `chipsharp check` refuses it on
  every other target, beside `ThreadNetwork` on a chip, for the interpreter and in an interrupt handler, and warns of an install
  code written in the program and of a router in a program that uses Wi-Fi. A new example, `esp32c6-zigbee-light`: the board's
  LED is a light in the home's network. Not yet tried on a real board. Programs that do not use it are unchanged
  (docs/hardware/zigbee.md).

### ChipSharp.Hardware

#### New

- `Storage` (new): data that stays without power, in the chip's own memory (`Size`, `EraseSize`, `WriteSize`, `Read`,
  `Write`, `Erase`). The area is every byte of flash the program leaves free, from the first erase unit after it to the
  end of the flash, or the whole data EEPROM on the AVRs and the STM8S103. Flash is erased before it is written; a
  mistake in the arguments stops the program, and false means the memory failed. `chipsharp build` reports the area,
  and warns when a program grew into the area of the build before. `chipsharp check` refuses it on a target without
  it and in an interrupt handler. Every program that does not use it is built as before, byte for byte. The chips: the
  RP2040 and RP2350 (the boot ROM's flash functions), the ESP32, S3, C3, C5 and C6 (the ROM's; the cache stopped around
  each call where the heap is in PSRAM; on the ESP32 the ROM's extra dummy cycles for SPI1's clock, which ESP-IDF's
  bootloader leaves set for twice the clock ChipSharp runs SPI1 at), the nRF52840 (NVMC), the STM32F103, F411 and
  H743 (their flash interfaces), the CH32V003, and the data EEPROM of the Uno, Nano, Pro Micro, ATtiny85 and
  STM8S103. Checked in each chip's simulator (rp2040js, rp2350js, chipsim, Espressif's QEMU, avr8js, Renode); not
  yet tried on a real board (docs/hardware/storage.md).
- `Storage` on the ESP8266 (`d1-mini`): the flash after the program's code to the end of the 4 MB, so the 3 MB above
  the cache's first megabyte too (about 4020 KB for a small program). The runtime calls the ROM's `SPIRead`, `SPIWrite`
  and `SPIEraseSector` (their addresses checked in the ROM's code) from IRAM, with the cache off and the interrupts held
  off: 45 ms for each 4 KB erased (400 ms at most), about 1 ms for each 256 bytes written. The ROM reads the flash's sizes
  through a pointer in ChipSharp's RAM (0x3FFFC714, the heap's top): the runtime points it at its own copy for each
  call and puts the program's word back after. `Settings` works there too. chipsim's ESP8266 has the 4 MB flash and runs
  these ROM functions as the ROM's code does them, with the conformance suite's storage case. Every program that does
  not use Storage is built as before, byte for byte. Not yet tried on a real board.
- `ExternalFlash` (new): the board's own flash chip, which the chip maps into memory: on the WeAct MiniSTM32H743
  (`weact-h743`) the 8 MB W25Q64 on the STM32H743's QUADSPI, at 0x90000000. `Size` (from the flash's ID; 0 when none
  answers), `EraseSize` (4096), `WriteSize` (1), `Address`, `Read`, `Write`, `Erase`, with `Storage`'s rules. Between
  calls the flash reads at `Address` like memory, `Registers.Read` too; writes and erases run in indirect mode with
  interrupts on, and the mapped mode comes back after each. The first call brings the flash up (its pins, ST's
  sequence for erratum ES0392 2.7.4, the flash out of QPI and continuous read mode, its ID, QE set for quad reads),
  and every call stops the program when a pin of the flash was put to another use (I2C bus 0's SCL is PB6). Code can
  run from the window, but ChipSharp puts none there. `chipsharp check` refuses it on every other target and in an
  interrupt handler. A board says it has one with `"externalFlash": true`. Native code only. Every program that does
  not use it is built as before, byte for byte. Checked in Renode's STM32H743 with a W25Q64 model behind its QUADSPI;
  not yet tried on a real board (docs/hardware/external-flash.md; the example `h743-external-flash`).
- `Dac` (new): analog outputs, on the chips with a DAC: the ESP32's two 8-bit DACs (GPIO 25 and 26, `esp32-devkitc`)
  and the STM32H743's two 12-bit ones (PA4 and PA5, `weact-h743`). `Output` makes a pin a DAC output at 0 V (the step
  is set before the DAC is switched on), `Write` sets a step (0-255, 0-4095; outside stops the program), `Volts` the
  step nearest a voltage against 3.3 V (a half step up; below 0 V step 0, above the top the highest step; NaN stops
  the program), and `Stop` holds 0 V for 10 microseconds, then switches the DAC off and lets go of the pin. A new value
  is one register write: the output never dips on the way. `chipsharp check` refuses `Dac` on every other chip (the
  ESP32-CAM's DAC pins are its camera's: refused too), a constant pin that is not a DAC pin and a constant step
  outside the DAC's. Native code only (no interpreter). Checked in chipsim's ESP32, which models the DACs now, and in
  Renode's STM32H743 with a model of DAC1 in ChipSharp's overlay; Espressif's QEMU has no DAC. Not yet tried on a real
  board (docs/hardware/dac.md). A program that does not use `Dac` is byte for byte as it was.
- `Pwm` and `Dac` at a fatal stop: when a program fails for good (an exception nothing catches, a hardware failure
  message, a stack overflow, a CPU fault the runtime traps, an interrupt nothing handles), the runtime turns its
  interrupts off, takes every PWM output low (the pin its port's output, driven low, the timer stopped) and every DAC
  output to 0 V and off (as `Dac.Stop`), then stops. A program that ends, and an exception a `catch` takes, leave them as
  before; so does the interpreter. On every chip with PWM but the PFS154, whose failure stop is a reset already. Only a
  program that calls `Pwm.Output` or `Dac.Output` has the code: every other program is byte for byte as it was. Checked
  in the simulators (rp2040js, rp2350js, avr8js, chipsim, Renode); not yet tried on a real board (docs/hardware/pwm.md,
  dac.md, "At a fatal stop").
- `Adc` on the ESP32: the first `Adc.Read` takes the DACs' power from ADC1's controller (`SENS_SAR_MEAS_CTRL2`'s
  `SAR1_DAC_XPD_FSM` 0, as ESP-IDF v6.1's `adc_oneshot` does: at its reset value an ADC1 conversion makes GPIO 25 and 26
  put out a voltage, `Dac` or not). The note that a program with both calls `Dac.Output` before its first `Adc.Read`
  is gone: they start in any order. Every ESP32 program that uses `Adc` changes; the others are byte for byte as they
  were. chipsim's ESP32 now prints an ADC1 conversion made with the field set (docs/hardware/adc.md, dac.md).
- I2S audio, step 1 (new): `I2s.Open(bus, sck, ws, dataIn, dataOut, sampleRate, bits, channels)` makes the chip the
  bus's controller in the Philips format, receiving and/or sending as the data pins say (-1 for none), 8 to 96 kHz,
  16- or 32-bit slots; `Read` and `Write` take spans of `short` or `int` (a sample left-aligned: a short a slot's top 16
  bits, an int all 32), `Available` says how many wait, `Close`; `I2sChannels` `Stereo`, `Left`, `Right`, `Mono`. The
  chip moves the samples with DMA through rings in the runtime's memory, no heap and no interrupt: on the RP2040 and the
  RP2350 a PIO1 state machine and five DMA channels (one bus, WS the GPIO after SCK; what was written plays once, then
  silence, put back by the DMA itself), on the ESP32 and the ESP32-S3 their I2S0 and I2S1 with DMA descriptors (the
  ESP32's BBPLL started for PLL_D2_CLK on the first `Open`). `chipsharp check` refuses `I2s` on every other target, and
  in a Wi-Fi program on the ESP32s, and names each constant pin, rate, width and channels a target's `"i2s"` table
  does not have; I2s.Open's pins get the boards' caveats. The rp2040js harness has an INMP441 and a MAX98357A
  (`--i2s mic@...`, `--i2s speaker@...`). The ESP32 path builds but has not run (no emulator models its I2S); not yet
  tried on a real board. Every program that does not use `I2s` builds as before, byte for byte (docs/hardware/i2s.md).
- `esp32cam-i2s-probe` (new example): checks on the ESP32-CAM, with no parts, that the I2S clock runs and at the right
  speed, and prints `PASSED` or which check failed. The ESP32's I2S audio takes that clock from the chip's PLL, which
  ChipSharp starts itself and which no ChipSharp program has started on a real board yet. Not yet tried on a real board;
  in Espressif's QEMU, which has no I2S, it says so and goes on.
- USB device classes beside the console (new), on the boards whose console is the chip's own USB port (`pico-usb`,
  `rp2350-zero-usb`, `bluepill-usb`, `blackpill-f411-usb`, `weact-h743-usb`, `nrf52840-supermini-usb`): `UsbKeyboard`
  (`Press`, `Tap`, `Type` on the US English layout, the lights), `UsbMouse`, `UsbGamepad`, `UsbMidi` (notes, controls,
  `TryRead`) and `UsbDisk` (a USB drive whose blocks the program serves). No heap; what the program holds is let go when
  it ends or fails. `chipsharp check` refuses a target with no such USB port, and on the STM32F411, whose USB has
  endpoints for one function only, two of them together. The device's ids are pid.codes' test ids: get your own before you
  give a board away. A program that uses none of them is built as before, byte for byte. Checked in the RP2040's and the
  RP2350's simulators and in Renode (STM32F411, H743); the Blue Pill and the nRF52840 built only. Not yet tried on a real
  board (docs/hardware/usb-devices.md; the examples `pico-usb-keyboard`, `pico-usb-midi` and `pico-usb-drive`).
- `I2cTarget` and `SpiPeripheral` (new): the chip as a device on another board's I2C or SPI bus, at an address of its
  own or behind a select pin, on the RP2040, the RP2350, the ATmega328P (Uno, Nano, on its own), the STM32F103 and the
  STM32F411. `Open` takes two static buffers of the program's, the runtime's interrupt (DMA for the STM32s' SPI) moves
  the bytes, and the program answers whole messages with `Read` and `Reply`, in an `[Interrupt(Event.I2cTarget)]` or
  `[Interrupt(Event.SpiPeripheral)]` method or by asking in Main's loop. No heap. Bytes past a buffer's end are dropped,
  never stored. A late answer holds the I2C clock; SPI cannot wait, so the answer to a transfer goes out in the next one,
  once, and a late one shows as 255s. The RP2040's and RP2350's SPI takes modes 1 and 3 only, the others all four.
  `chipsharp check` refuses both classes on every other target, and names reserved addresses, pins and modes the chip has
  not, and buffers that do not last. `tools/rp2040-sim/two-chips.mjs` (new) runs two boards with their buses joined, and
  `tools/stm32-sim/device-mode.mjs` (new) an STM32 as the device in Renode. Every program that does not use them is built
  as before, byte for byte. Checked in the simulators; not yet tried on a real board (docs/hardware/i2c-target.md and
  spi-peripheral.md, both with the wiring of two boards).
- `I2cTarget` and `SpiPeripheral` on the ESP32-S3, and `SpiPeripheral` on the ESP32: both buses of each, on any of the
  board's pins, all four SPI modes. The ESP32-S3 holds the I2C clock at every byte of a write until it is taken, and its DMA
  moves transfers of up to 4095 bytes; the ESP32 takes 64 bytes a transfer, to 3.3 MHz. The ESP32 has no `I2cTarget`, as
  its I2C controller cannot hold the clock as a device, and `chipsharp check` gives that reason; nor has either chip these
  classes in a program that uses `Wifi`, which is built with ESP-IDF. Every other program is built as before, byte for byte.
  Checked in ChipSharp's simulator with a device side written for it; not yet tried on a real board.
- `ConsolePort` (new): the console's own port as raw bytes, every value both ways as it is (`Open`, `Write`,
  `WriteByte`, `Read`, `ReadByte`, `Available`, `Flush`, `Connected`), on every target with a console: the UART behind
  the board's USB bridge, the ESP32-S3's, C3's, C5's and C6's USB Serial/JTAG port, ChipSharp's USB CDC port on
  pico-usb, rp2350-zero-usb and promicro, the PC's standard output and input. On USB the PC waits while the receive
  buffer is full, so no byte is lost. A program that uses it owns the port: the runtime writes none of its own text
  there (its failure messages go nowhere), and `chipsharp check` refuses Console in the same program, `ConsolePort` on
  a target without a console and in a build for the interpreter. The Padauk chips' console only sends: there `Read`
  finds nothing. Every program that does not use it is built as before,
  byte for byte. Checked in the simulators; not yet tried on a real board (docs/hardware/console-port.md).
- `Uart.Close(port)` and `Uart.DetectBaud(port, timeoutMicroseconds)` (new). `Close` stops a port: what it was sending
  goes out, the UART is off, its buffer is dropped and its pins are inputs with no pull; a later `Open` starts it again.
  `DetectBaud` finds the speed of the next character on an open port (a 'U' is best), runs the port at it from the
  character's end and returns it: the standard speed when it is within 3%, else the speed measured; 0 at the timeout.
  On the Pico and the RP2350 the runtime times the edges on SysTick; on the ESP32 the UART's own autobaud hardware does.
  Other chips come next: until then `chipsharp check` refuses both there (a target says it has them with
  `"uartControl": true`). Every program that does not call them is built as before, byte for byte. Checked in rp2040js,
  rp2350js and chipsim; not yet tried on a real board (docs/hardware/uart.md).
- `Uart`'s line control (new), for RS485 with Modbus RTU, DMX512 and LIN: `Uart.Open(port, tx, rx, baud, UartParity,
  dataBits, UartStopBits)` opens a port with another frame format (7 or 8 data bits, parity none, odd or even, one or
  two stop bits: Modbus RTU's 8E1, DMX512's 8N2); `Uart.WaitSent(port)` waits, and `Uart.Sending(port)` tells, until the
  last stop bit has left the TX pin; `Uart.SendBreak(port, breakMicroseconds, markMicroseconds)` sends a break and its
  mark (DMX512's frame start, LIN's header); `Uart.BreakReceived(port)` takes a break that arrived, in its place among
  the bytes (reads stop at it until it is taken); `Uart.DriverEnable(port, pin)` gives the port an RS485 driver-enable
  pin, high while it sends and low once the last stop bit has gone, switched by the runtime's interrupt (the UART's TX
  complete, ESP32s' TX_DONE, the STM32s' TC; the Pico's timer alarm; the nRF52840's TIMER2) or, on the STM32H743's PA12,
  by the USART itself. On every chip with serial ports (not yet in a program that uses `Wifi`, built with ESP-IDF):
  the ATmega328P and ATmega32U4 boards, the RP2040 and RP2350, the STM32F103, F411 and H743, the ESP32, S3, C3, C5, C6
  and ESP8266, the nRF52840, the CH32V003 and the STM8S103. Which formats each chip sends is its target's
  `"uart.formats"` (the STM32F103/F411, CH32V003 and STM8S103 send 7 data bits only with parity; the nRF52840 8N1,
  8N2, 8E1 and 8E2), and `chipsharp check` refuses another given as constants, data bits other than 7 or 8, the methods
  on a target without `"uartLine": true` and `DriverEnable` on the ESP8266, whose UART cannot tell when it is done
  (`"uartDriverEnable": false`). Every program that does not use them is built as before, byte for byte (the examples
  against main's CLI). The simulators show it: rp2040-sim and rp2350-sim print a frame format other than 8N1 and each
  break, and with `--uart-timing` time the bytes sent as the PL011 does and print each run once its last stop bit has
  gone (`--break` puts a break in a receiver); avr-sim the same, its USART given the transmit buffer the chip has;
  chipsim's ESP32s', ESP8266's, CH32V003's and STM8S103's UARTs the formats and, the ESP32s', the breaks. Checked there
  with a Modbus request on a driver-enable pin, a DMX512 frame and a LIN header; the STM32s and the nRF52840 build only;
  not yet tried on a real board (docs/hardware/uart.md).
- `Uart.ReadByte`, `Read`, `Available` and `BreakReceived` take what is still in the UART's receive FIFO on the RP2040,
  RP2350, ESP32, ESP32-S3, C3, C5 and C6, so a program that polls has a byte with its stop bit. Before, it came with the
  receive interrupt: 32 bits after a lone byte on the RP2040 and RP2350 (1.6 ms at 19200 baud), 16 on the ESP32, 10 on the
  others. A LIN responder on these chips now answers in time with 1 to 8 bytes, from its loop or the timer event. The
  event of a port that `Uart.Watch` watches comes as before, and `Console.Read`, `KeyAvailable` and `ConsolePort` are as
  they were: every program that does not receive with `Uart` is built as before, byte for byte. Checked in the
  simulators with bytes, breaks and damaged bytes at random times; not yet on a real board (docs/hardware/uart.md, How
  soon a byte is there).
- `PulseCounter` (new): a pin's rising edges counted in hardware. `Open`, `Read` (a `uint`, no wait), `Clear`, `Close`;
  `Measure(pin, microseconds)`, the edges in exactly that time, timed by the chip's own clock; `Gate(pin, output,
  periods, timeoutMicroseconds)`, `output` high from a falling edge of `pin` until `periods` more, for a part clocked by
  that signal (a Padauk chip's calibration loop). On the ESP32, the ESP32-S3 and the ESP32-C6 (the PCNT), the RP2040
  and the RP2350 (PIO; `Gate` in hardware there); not on the ESP32-C3 (no PCNT) nor yet the C5. A target without one
  (capability `"pulseCounter"`) refuses it in `chipsharp check`, and so does a constant pin its
  `"pinFunctions"."pulseCounter"` does not list. Native code only. chipsim and the RP2 harnesses drive signals for it:
  `--wave` and `--loop`. Not yet tried on a real board (docs/hardware/pulse-counter.md).
- `SpiFrames` (new): frames of 1 to 16 bits on an SPI bus, for parts whose frames are not bytes (9-bit displays, 10- and
  12-bit converters, chains of shift registers), on every chip with `Spi`, heap-free. The frames go out in the bus's
  bytes, one right after another; the 1 to 7 spare bits go after the last or, for a part that keeps the last bits it
  gets, before the first (`SpareBits`). With them first the number of frames is given at the start, and another number
  stops the program with a message. `SpiFrames.Pack` only packs, for frames sent more than once, and runs on .NET.
  `chipsharp check` refuses a constant size outside 1 to 16. No runtime changed: every other program is built as before,
  byte for byte. Checked against bits set one by one on .NET and on the simulated Pico and Uno; not yet tried on a real
  board (docs/hardware/spi.md, Frames that are not bytes).
- `Spi.WriteFrames` and `Spi.TransferFrames` (new): the same frames of 1 to 16 bits in one call, sent, or sent and received,
  as many as you like through 32 bytes of the stack, on every chip with `Spi` and in interrupt handlers;
  `Spi.WriteFrames(0, 9, command, value)` takes the frames themselves. `SpareBits` is chosen after a span of frames, so that no
  frame can be taken for it. `chipsharp check` refuses a constant size outside 1 to 16. No longer frames: the wire has no mark
  between two, so 32 bits are 2 of 16. Every program without them is built as before, byte for byte. Checked against bits set
  and read one by one on the simulated Pico and Uno, and with the simulators' MAX31855 and XPT2046; not yet tried on a real
  board. The page has what each chip's own SPI could do, as background.
- CAN (new): `Can` drives the chips' own CAN controllers in CAN 2.0 (classic) mode, heap-free: `Open(bus, tx, rx,
  bitrate[, CanMode])` at the standard bitrates the chip's clock makes exactly (10 kbit/s to 1 Mbit/s), `Send` and
  `SendExtended` (11- and 29-bit ids, 0-8 bytes, remote frames through `CanFrame`), `Receive` into a `CanFrame` from a
  buffer of 16 frames an interrupt fills, `Available`, eight id-and-mask filters a bus (`Filter`, `FilterExtended`,
  `AcceptAll`), `State`, the error counters, `Lost`, `Recover` and `Close`; `CanMode.Loopback` (the controller hears its
  own frames, nothing wired) and `ListenOnly`. On the ESP32, ESP32-S3, ESP32-C3 and ESP32-C6 (TWAI), the ESP32-C5 (its
  TWAI, used for classic CAN), the Blue Pill (bxCAN; not on `bluepill-usb`, whose USB shares bxCAN's memory) and the
  STM32H743 (FDCAN1 and FDCAN2); `chipsharp check` refuses it on every other chip ("an MCP2515 module on SPI gives
  one") and in a Wi-Fi (ESP-IDF) program, and names constant pins, pairs, bitrates, filters and ids the target does
  not take. ChipSharp.Components' `ICanBus` and `CanBus` put the same calls behind one interface. Run in Renode (the Blue
  Pill with Renode's STM32 CAN model, the STM32H743) and, for sending, Espressif's QEMU; not yet on a real board. Every
  program without `Can` is built as before, byte for byte (docs/hardware/can.md).
- `Bitstream` on the AVRs (the ATmega328P, the ATmega32U4 and the ATtiny85: `uno`, `nano`, `nano-old-bootloader`,
  `atmega328p-bare`, `atmega328p-bare-16mhz`, `promicro`, `attiny85`, `digispark`), so `Ws2812Pin` drives WS2812 and
  SK6812 LEDs there, on any pin and any number of pins: the runtime sends the bits with a loop counted in the clock's
  cycles, interrupts off (some 30 µs an LED), every instruction's cycles from the AVR Instruction Set Manual. Two shapes
  of bit for each clock, the whole cycles nearest `Ws2812Timing.V5`'s and `Classic`'s times, every time inside the
  datasheets' tables: at 16 MHz a 0 high 313 ns and a 1 high 625 ns of 1250 (375 and 813 for `Classic`), at 8 MHz 250
  and 625 (375 and 750), at the Digispark's 16.5 MHz 303 and 606 of 1212 (424 and 788 of 1273). `Open` takes the shape
  nearest the times asked for, each within 150 ns, and refuses others. The loop writes the port with ST, one loop for
  every port, where that makes the same times as OUT (16 MHz), else with OUT, a loop for each port (8 MHz); a bit at a
  time where the clock leaves room (some 60 bytes), a byte's 8 bits written out at 8 MHz. The chips' files give the
  clocks the loops are made for (`"bitstream": { "clockHz": [8000000, 20000000] }`, the ATmega32U4's to 16 MHz), and
  `chipsharp check` refuses `Bitstream` on a board whose clock is outside, saying why, and a constant pin outside the
  board's `"pinFunctions"."bitstream"` (the Nano's A6 and A7). The bytes must be in RAM. New example
  `uno-ws2812-ring`: a ring of 16 LEDs on the Uno's D6 (5.6 KB). Every program that does not use it is built as before,
  byte for byte (every uno, nano, promicro, attiny85 and digispark example, and an empty program, compared with main's
  build). Not yet tried on a real board (docs/hardware/bitstream.md, "The AVRs").
- `Bitstream` on the ESP32 family, through the RMT, so `Ws2812Pin` drives WS2812 and SK6812 LEDs there:
  - the ESP32 (`esp32-devkitc`, `esp32-cam`): the RMT's 8 channels, 8 pins at once, ticks of 25 ns of the 40 MHz APB.
    A write that fits in the RMT's memory (63 bytes, 21 LEDs, on the first pin) goes out with interrupts on; a longer
    one is refilled as it goes, interrupts waiting about 30 µs an LED past that;
  - the ESP32-S3 (`esp32s3-devkitc`, `esp32s3-n16r8`: 4 pins), the C3 (`esp32c3-supermini`), the C5
    (`esp32c5-devkitc`, `esp32c5-mini`) and the C6 (`esp32c6-supermini`: 2 pins each), through the RMT's later design,
    in one shared file: ticks of 25 ns of the crystal (20.8 ns of the C5's 48 MHz), each TX channel's 48 words
    refilled half at a time as they go out, interrupts waiting about 30 µs an LED.
  A WS2812's times (V5's 300/950 and 625/625 ns, Classic's 400/850 and 800/450) come out exactly. The boards' own
  LEDs can be driven: GPIO 48 on the ESP32-S3 N16R8, 38 or 48 on the S3-DevKitC-1, 27 on the C5-DevKitC-1, 8 on the C6
  SuperMini. `chipsharp check` holds a constant pin to the board's `"pinFunctions"."bitstream"` (not the flash's,
  PSRAM's, USB's or camera's pins). New example `esp32s3n16r8-rgb-led`. Every program that does not use it is built as
  before, byte for byte (the code is compiled in the PWM file's object). chipsim models both RMT designs (`EspRmt`,
  `EspRmt2`); Espressif's QEMU has no RMT. Not yet tried on a real board (docs/hardware/bitstream.md).
- `Memory` (new): `Memory.HeapFree` and `Memory.HeapSize`, the bytes of the heap's free blocks and the bytes it has for
  objects, and `Memory.SystemFree`, in an ESP-IDF build the internal RAM ESP-IDF's own heap has left
  (`heap_caps_get_free_size(MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT)`: what Wi-Fi and lwIP take from), 0 elsewhere.
  Numbers read at once, no object made; a program that reads one has a heap, as with `GC.GetTotalMemory`, and a
  target without a heap refuses them. Every target with a heap, ESP-IDF builds included; checked on the PC, the Pico
  and the ESP32-S3 freestanding and as an ESP-IDF app in QEMU (docs/language/memory.md, "How much is free").
- `Console.KeyAvailable` (new): true when the console's input waits, so `Console.Read` returns at once; it never waits,
  makes no object and may be read in an interrupt handler. Every chip whose console reads has it (each runtime's
  `ChipSharp_Runtime_ConsoleKeyAvailable`, a new function of the hardware contract's "console's input"), on UART and
  USB consoles, and an ESP-IDF build; a target whose console does not read refuses it. The STM8S103's is compiled only
  into a program that reads it (`chipsharp_console_key.h`), as SDCC links a runtime file whole; every other program is
  built as before, byte for byte. Checked in the simulators of the Pico (UART0, USB), the RP2350 and the Uno, and in
  QEMU on the ESP32, the S3 and the S3's ESP-IDF build (docs/hardware/uart.md, "Is a key waiting?").

#### Names, not numbers

- Names, not numbers (new): `I2c.ReadByte`, `WriteByte`, `ReadRegisters` and the 16- and 32-bit reads and writes with
  their byte order named (`ReadUInt16BigEndian`, `TryReadInt16LittleEndian`, `WriteUInt32BigEndian`, ...) give and take a
  register's value with no buffer of the program's (-1 or false when the device does not answer); `Spi.WriteByte`,
  `ReadByte` and `TransferByte` one byte; `Bits` a number's bits and bytes by name (`IsSet`, `With`, `Field`,
  `HighByte`, `Word`, ...). `BleCompany`, `BleService` and `BleCharacteristic` name the Bluetooth SIG's assigned numbers
  (its Assigned Numbers document), and `Ble.Advertise(name, company, data)` and `Ble.Characteristic(BleService,
  BleCharacteristic, ...)` take them, so a beacon needs no company bytes by hand (`examples/nrf52840-ble-beacon`). All
  heap-free C# over the buses' existing functions: every chip that has the bus has them, and a program that does not
  call them is built byte for byte as before (docs/hardware/names.md).
- `Bytes8`, `Bytes16`, `Bytes32`, `Bytes64`, `Bytes128`, `Bytes256`, `Text16` and `Text32` (new): ready-made buffers of
  bytes and chars on the stack (`Bytes16 reply = default; I2c.Read(bus, address, reply);`), indexed, sliced and passed
  where a span is wanted. `I2c.Write` and `Spi.Write` take a `params` span: `I2c.Write(bus, address, register, value)`
  sends the bytes themselves (docs/language/what-compiles.md, "Stack buffers").
- The bytes themselves (new): `Uart.Write`, `ConsolePort.Write`, `BleSerial.Write`, `Bitstream.Write`,
  `Storage.Write`, `ExternalFlash.Write`, both `Ble.Advertise` with data and `Ble.Write` take a `params` span, as
  `I2c.Write` and `Spi.Write` do: `Uart.Write(0, 13, 10)`, `Bitstream.Write(16, 0, 255, 0)`, kept on the stack. A call
  that passes a span builds as before. `Storage.Erased` and `ExternalFlash.Erased` (new) name what erased flash reads,
  255 (docs/hardware/names.md, "The bytes themselves: params").

#### Fixed

- `bluepill-usb`, fixed: once the program has ended (or failed) the Blue Pill now sleeps between the PC's USB
  requests, as the Black Pill and the WeAct H743 do; SysTick's interrupt stayed on and, once pending, woke every sleep,
  so the chip polled without stopping and drew its full current. SysTick goes on counting the USB code's time.
- `Pwm.PulseMicroseconds` on the AVRs, fixed: a pulse longer than 40 ms (80 ms on the 8 MHz `atmega328p-bare`) now
  holds the pin high for the whole period, as a pulse between the period and 40 ms already did. It came out as a short
  pulse of about 3 ms (6 ms at 8 MHz) every period, because the runtime worked the time out in C's `unsigned int`,
  which is 16 bits on an AVR, and the number overflowed. It hit Timer0's and Timer2's pins (D3, D5, D6, D11) on the
  Uno, the Nano and the bare ATmega328P boards, and D3 and D5 on the Pro Micro; D9, the servo pin, and the ATtiny85
  were not affected. Only programs that call `Pwm.PulseMicroseconds` change (the servo examples are a few bytes
  smaller); every other program is built byte for byte as before. Checked in avr8js; not yet tried on a real board.
- `Pwm` on D9 of the Uno, the Nano, the bare ATmega328P boards and the Pro Micro makes pulses and gaps of 20 us and
  more (40 us on the 8 MHz board) at their counts, to the half microsecond. Each edge's interrupt took some 50 us (100 at
  8 MHz) before it set Timer1's compare to the next edge, so a pulse or gap from 20 to some 50 us came out about 50 us
  long: `examples/uno-pwm-fade`'s first pulse, 20 us, measured 49.63. Now the interrupt sets the compare first thing,
  from the edge's own count, some 7 us after it (14 at 8 MHz); the instructions make an edge only when its count comes
  first, as after a handler of the program's that ran long, as before. Shorter pulses are still not made, the pin left
  low or high. Every program that uses `Pwm` on those boards grows by 286 bytes; no other AVR image changes
  (docs/targets/uno.md, "The chip's timers, clock and buses"; atmega328p.md).
- `Spi.Open` on the ATtiny85 and the Digispark takes RX -1 (no receive pin), as the Uno's does: it stopped the program
  with `... RX (DI) on pin 0 (PB0), not bus 0 on pins 2, 1 and -1.`, though `chipsharp check` passed it. With -1 the
  runtime leaves PB0's direction and level alone, so it stays a pin of the program's (a shift register's latch, a chip
  select). Only the images of programs that call `Spi` on those targets change, by 43 bytes (docs/targets/attiny85.md,
  "The ATtiny85's runtime").
- `Spi.Open` with an RX pin the chip does not have, fixed: on the ESP32-C3, C5, C6 and S3 (and in the S3's ESP-IDF
  build) it stopped the program saying `GPIO 22 is not a TX pin: ... (Parameter 'tx')`; it now names the RX pin, `GPIO
  22 is not an RX pin: SPI2 can use GPIO0 to GPIO21 and GPIO26 to GPIO48, or -1 for none. (Parameter 'rx')`. Only the
  images of programs that call `Spi` on those chips change.
- The USB console of the Pico, the RP2350-Zero and the nRF52840 SuperMini (`pico-usb`, `rp2350-zero-usb`,
  `nrf52840-supermini-usb`): a PC that had the port open and took nothing (a terminal that hangs) stopped the program
  for good once the 256-byte buffer was full, in `Console.Write` or in a failure's message: the chip slept, and nothing
  was left to wake it when the 100 ms were over. It now looks at the time until then, and drops the bytes as the docs
  say; it still sleeps in `Console.Read`. The STM32 boards always woke, by SysTick, and build as before, byte for byte,
  as every board without the USB console does. The simulators' USB host has `--usb-pause` for such a PC
  (docs/hardware/simulator.md).
- The STM32 boards' USB console docs: bytes the PC does not take are dropped after about 100 ms, up to about 230 ms on
  the STM32F103 and F411 and about 130 ms on the H743, as the wait ends at the next SysTick interrupt; they said 100 ms
  (docs/targets/bluepill.md, blackpill.md, h743.md).
- `Timing.DelayMilliseconds`, `DelayMicroseconds` and `Delay(TimeSpan)` on the PC (`host`, `host-c`, `host-vm`), fixed:
  such a program passed `chipsharp check` and then failed to link (`undefined symbol:
  ChipSharp_Runtime_DelayMilliseconds`); the PC's runtime now waits at least the time given, by the performance counter
  (Windows' `Sleep` for all but the last 16 ms). `Pin`'s calls and `Registers.Read` and `Write`, which failed to link
  the same way, are refused by the check on the PC, which has neither (`ChipSharp.Hardware.Pin needs a chip's pins, and
  the target 'host' has none`) (docs/hardware/index.md, "On the PC").
- An interrupt handler may print with `Console.WriteLine(x)` and `Console.WriteLine("{0}", x)` a number, bool, char,
  enum, date or `IpAddress` (`Console.WriteLine(Wifi.Address)`, as docs/hardware/wifi.md says): `chipsharp check`
  refused their box as an object, though the print makes none (the value waits in a slot; no heap). The check now also
  finds what a handler's text does make, which the runtime stopped while the check let it through: kept text (`var s =
  $"n {count}";`) and the ToString a hole of a struct or an object runs when it builds text, each refused at its place.
  `examples/esp32s3-wifi` writes its status line from the timer event in one `Console.WriteLine` now
  (docs/language/interrupts.md).

### ChipSharp.Components

#### Names, not numbers

- Every I2C part takes its address by name (new): `Lcd.Open(bus)` (the usual backpack and a 16x2 by default) and
  `LcdAddress`; `Bme280Address`, `Mpu6050Address`, `Sht31Address`, `Bh1750Address`, `Ads1115Address`, `Ssd1306Address` by
  the level of their address pin; `AddressPins` (`A0` to `A5`, `[Flags]`) for `Pcf8574` (and `Pcf8574Chip`), `Mcp23017`,
  `Pca9685`, `At24c` and `I2cMux`; `Ina219Pin` for the INA219's two pins. Colours by name (new): `Color` (CSS's colours),
  `Rgb` and `Hsv` with whole-number conversions, taken by `Ws2812`, `Ws2812Pin` and `Tft`. Named options: `Segments` for
  `SevenSegment` and `SevenSegmentDigits`, `I2cMuxChannels` for `I2cMux.Connect`. The overloads that take numbers stay
  (docs/hardware/names.md).
- `Picture.Row(".##..##.")` (new): a row of a picture drawn as text, '#' a pixel on and '.' off, its first char the
  most significant bit, for `LedMatrix.Show`, `Max7219.Show`, `Lcd.Character` and `Frame.Picture`, which take the
  rows one by one (docs/hardware/names.md, "Pictures drawn as text").
- `Lcd.Character(code, rows)` and `Lcd.WriteCharacter(column, row, code)` (new): the HD44780's 8 characters of the
  program's own, 5 by 8 pixels each, made and shown; the simulators' LCD shows them as `▯` (docs/components/lcd.md,
  "Characters of your own"). `Frame.Picture(frame, width, x, y, rows)` (new) draws a picture of 8-pixel rows on an
  SSD1306's buffer.
- The parts that send or keep a few bytes take them one by one too (`params`): `LedMatrix.Show`, `Max7219.Show`,
  `Tm1637.Show`, `Hc595.Write`, `I2cDevice.Write`, `Settings.Set`, `Nrf24.Address`, `Listen` and `Send`,
  `ModuleLink.Write`, the memories' `Write` (`At24c`, `Eeprom25`, `Sram23`, `Mb85rs`, `Aps6404`, `IByteMemory`,
  `StorageArea`, `ExternalFlashArea`), `W25q.Program`, `Ds1302.WriteRam`, `IBlePeripheral`'s and `BleRadio`'s `Advertise`
  and `Write`, and the checks `Crc8.Sensirion` and `Maxim`, `Rc522.CrcA` and `Bcc`, `SdCard.Crc7` and `Crc16`.

#### Sensors, converters and audio

- Seventeen more I2C parts (new), each a heap-free struct (the clock a static class) with its addresses by name, checked
  against its maker's datasheet and run in the simulated Pico and Uno against a model written from it; none has been tried
  on a real board yet:
  - `Qmc5883l` and `Hmc5883l`, the two compasses of the GY-273 modules, with a heading in tenths of a degree in whole
    numbers; `Adxl345`, an accelerometer; `Ina226`, current and power up to 36 V, with averaging; `Max17048`, how full a
    LiPo cell is.
  - `Sht4x` (temperature and humidity, with its heater), `Bmp180` (pressure, by the datasheet's whole-number algorithm),
    `Mcp9808` and `Lm75` (temperature; `Lm75Resolution` for the 9-bit ones).
  - `Vl53l0x`, distance in millimetres. It holds the 80 settings of ST's own library (BSD 3-clause), in the order of
    Pololu's (MIT): their notices are in THIRD-PARTY-NOTICES.txt and go with a program that uses it. `Tcs34725`, colour;
    `Apds9960`, proximity, colour and a hand's swipe; `Max30102` with `HeartBeat`, a finger's pulse, which is not a medical
    device.
  - `Pcf8563`, a clock used as `Ds1307` and `Ds3231` are, with an alarm and a square wave; `Mpr121`, twelve touch pads;
    `Pcf8575`, sixteen more pins; `Mcp4725`, a voltage from 0 to its supply that it can keep for power-on.
  - `Open` waits for a first measurement where the part needs one, and says `false` for a part that is not there. `chipsharp
    check` names their addresses. The simulators have a model of each (`--i2c 0:0x29=vl53l0x@150`, `0:0x39=apds9960@left`,
    `0:0x57=max30102@72`, ...: docs/hardware/simulator.md). Six examples: `pico-compass`, `pico-environment`,
    `pico-distance-light`, `pico-battery-clock`, `pico-pulse` and `pico-touch-pads`. Every program that uses none of these
    parts is built as before, byte for byte (docs/components/i2c-sensors.md, i2c-spi-parts.md, ds1307.md).
- Eleven more sensors (new), each a heap-free struct written from its maker's datasheet and run in the simulated Pico and Uno
  against a model of it, as slow as the datasheet lets it be; none has been tried on a real board yet:
  - Air, which are hobby sensors and not safety alarms: `Scd4x` (CO2, temperature, humidity), `MhZ19` (CO2, on a serial port),
    `Pms5003` (dust, on a serial port), `Sgp30` and `Ens160` (volatile organic compounds). `Read` says `false` while one warms up.
    No calibration starts by itself but the sensors' own: `Scd4x.Recalibrate` and `MhZ19.CalibrateZero` change a sensor for good
    and are refused until it has run as long as its maker asks.
  - `Mlx90614`, the temperature of a thing without touching it (not a medical thermometer; it never writes the chip's EEPROM);
    `Veml7700`, light up to full sun; `Ltr390`, light and the UV index.
  - `Mpu9250`, acceleration, rotation and the magnetic field, whose magnetometer it reaches through the chip's own bus; `Bno055`,
    how a thing lies in the room, with its calibration to keep and give back.
  - `Pn532` and `Pn532Spi`, an NFC reader on I2C or SPI: a card's id, and the pages and the NDEF message of a MIFARE Ultralight or
    NTAG tag, which `Ndef` takes apart. Every length a tag gives is checked. A card's id can be copied: it is no key.
  - `chipsharp check` names the addresses of the `Ens160`, `Mpu9250` and `Bno055`. The simulators have a model of each
    (docs/hardware/simulator.md). Four examples: `pico-air-quality`, `pico-light-heat`, `pico-orientation` and `pico-nfc-reader`.
    Every program that uses none of these parts is built as before, byte for byte (docs/components/i2c-sensors.md,
    serial-bus-parts.md, radio-parts.md).
- `Max6675` and `Max31855` (new): the two thermocouple converters, on SPI with a chip select each. `Max6675`: type K, 0
  to 1023.75 °C, and an open thermocouple told apart (`IsOpen`); it keeps the chip's 0.22 s between reads, since a read
  stops the measurement under way. `Max31855`: temperatures below 0 °C too, the chip's own temperature (the cold
  junction) and what is wrong with the thermocouple by name (`Max31855Faults`: open, shorted to ground, shorted to the
  supply). Quarters and hundredths of a degree in whole numbers. Checked in the simulated Uno and Pico against models of
  the chips' datasheets (`--spi 0=max6675@17=25.75`, `--spi 0=max31855@17=-0.25/25`, new); not yet tried on a real
  board (docs/components/i2c-spi-parts.md).
- `Mcp4822` (new): Microchip's MCP4822 dual 12-bit SPI DAC, with its internal 2.048 V reference, and the 10- and 8-bit
  MCP4812 and MCP4802 (`bits:`): `Write` (a step, gain 1x or 2x), `Millivolts` (the step and the gain worked out),
  `Shutdown`, `Latch` (LDAC on a pin: both outputs change together; or LDAC tied to GND), `Highest`. Two analog outputs
  for a board without a DAC; `chipsharp check`'s message for `Dac` on such a board now names it. Checked on the PC
  against a model of the chip (DS20002249B, Register 5-1); not yet tried on a real board
  (docs/components/i2c-spi-parts.md).
- `Ads1115`: a data rate for a reading: `Read(channel, samplesPerSecond)`, `ReadDifferential(positive, negative,
  samplesPerSecond)` and `Millivolts(channel, samplesPerSecond)` convert at one of the chip's 8, 16, 32, 64, 128, 250,
  475 or 860 samples a second (another number: the slowest of them that is as fast, `Ads1115.DataRate`) and wait that
  conversion and a tenth more (`Ads1115.ConversionMicroseconds`: 1.28 ms at 860, 137.5 ms at 8) before they look at OS.
  The readings without it stay at 128 a second, and a program that uses only them is built byte for byte as before
  (the struct stays 4 bytes). Checked on .NET and on the simulated Pico; not yet tried on a real board
  (docs/components/i2c-sensors.md).
- `Ina219.Open` writes the calibration before the configuration and waits for the first measurement (CNVR, about
  1.1 ms, 10 ms at most), as `Ina226.Open` does since pack A: a `Read` right after it gave 0 mA and 0 mW, worked out
  with the chip's calibration of 0 from power-up, and said true. Only programs that use `Ina219` change (212 to
  820 bytes more, with the wait) (docs/components/i2c-sensors.md).
- `Inmp441` (new), TDK InvenSense's I2S MEMS microphone: 24-bit samples in 32-bit slots, its L/R pin as
  `Inmp441Channel.Left` or `Right`, `Read`, `Level`, and `Inmp441.Peak` and `Rms` in whole numbers; `Max98357a` (new),
  the I2S class-D amplifier: `Write`, `Tone` (a square wave from a stack buffer), `Silence`, `Mute` and `Unmute` on its
  SD pin, the GAIN pin's wiring in its notes. On ChipSharp.Hardware's I2s (docs/components/audio.md).

#### Displays, LEDs and clocks

- `Max7219.Digit`, fixed: 10 to 15 now show A b C d E F, as its documentation says; they showed '-', because it
  took the digit's shape from `SevenSegment.Pattern(int)`, which stops at 9. Only programs that call `Digit` change.
- `LcdPins` (new): a character LCD (HD44780) with no I2C backpack, its RS, E and D4 to D7 on six of the chip's pins, RW
  on GND, and an optional pin for the backlight. It has `Lcd`'s members (`Write`, `Line`, `Clear`, `Character`,
  `WriteCharacter`, `Backlight`), is a struct of 9 bytes with no heap, and waits by the datasheet's times at its slowest
  oscillator, as the busy flag cannot be read. 4.4 KB on the Uno for text and a number. Checked in the simulated Uno,
  Pico and RP2350; not yet tried on a real board. `Lcd` and every program that uses it are built as before, byte for
  byte (docs/components/lcd.md#without-a-backpack-lcdpins).
- `Ds1302` (new): the DS1302 real-time clock of the starter kits on three plain pins (the module's CLK, DAT, RST), its
  3-wire bus made bit by bit at the 2.0 V times of Maxim's datasheet (REV 120208), so they hold at 3.3 V and 5 V and on
  every chip from 8 to 240 MHz. `Open`, then `Read`, `Write` and `Running` as `Ds1307` has them, so a program changes
  clocks by its `Open` line; also `Run` (the clock-halt bit), `WriteProtected` and `Protect` (each write clears the
  bit for itself and sets it back), `ReadRam` and `WriteRam` (31 bytes, in a burst from byte 0) and `TrickleCharge`.
  The date and time go in one burst each way. The charger stays off unless asked (`Open` turns off one left on): the
  modules hold a CR2032. Checked on the PC against a model of the chip that takes each bit on the datasheet's edges and
  holds every time of its table; not yet tried on a real board (docs/components/ds1302.md).
- `SevenSegmentDigits` (new): 2 to 8 seven-segment digits that share their segment pins, one select pin each (the
  4-digit displays with 12 pins), lit one at a time by `Refresh()`, which the program calls every 1 to 3 ms: the timer
  event is the program's own, and a struct shared with a handler is refused by `chipsharp check` (a display can still
  be refreshed from the program's timer handler; the page shows how). `Number`, `Time`, `Text` (the letters of the
  SevSeg library's table, points), `Digit`, `Write`, `Point`, `Blank`; common cathode or anode, transistors on the
  digits, or two 74HC595s (three pins). `SevenSegment` is as it was. Checked on the PC with fake pins, and the scan
  seen on the simulated Uno's pins; not yet tried on a real board (docs/components/seven-segment.md).
- `LedMatrix` (new): a bare 8x8 LED matrix with 16 pins, the 1088AS (rows are cathodes) or the 1088BS (rows are
  anodes, `commonAnode: true`), scanned row by row on 16 pins or through two 74HC595s, drawn as `Max7219` draws (`Row`,
  `Show`, `Char`, `Clear`) and a pixel at a time (`Pixel`). Checked on the PC with fake pins; not yet tried on a real
  board (docs/components/displays.md).
- `IPins` and `BoardPins` (new): the pins as a part's logic reaches them, so the drivers above run over fake pins in the
  PC tests. Every program that uses none of the new parts is built as before, byte for byte (the SevenSegment,
  traffic-light and clock examples, and a program of `Max7219`, `Tm1637`, `Hc595`, `Ds1307` and `Ds3231`, compared).
- `Xpt2046` (new): the touch controller of the resistive screens on TFT modules, on SPI: where the screen is pressed and
  how hard (`Read`, `IsTouched`, with or without its T_IRQ pin), the middle one of three measurements each way, and no
  touch when the finger lifts halfway. The pressure is the contact's resistance by the datasheet's equation 3, so it is
  the same all over the screen. `TouchCalibration` turns the chip's measure into pixels in whole numbers, for a screen
  turned any way, and works itself out from three presses (`FromTaps`). Checked in the simulated Uno and Pico against a
  model of the chip and its panel (`--spi 0=xpt2046@17,22=1200/3000/400`, new); not yet tried on a real board
  (docs/components/i2c-spi-parts.md).
- `Pcd8544` (new): the 84x48 LCD of the Nokia 5110, on SPI. Text as `Ssd1306` writes it, with no buffer (14 chars on
  each of 6 rows), and a picture drawn with `Frame` on 504 bytes of the program's; `Contrast`, `Invert`, `On`. Checked
  in the simulated Uno and Pico against a model of the chip that writes the picture it holds to a PNG file (`--spi
  0=pcd8544@17,20,21=screen.png`, new); not yet tried on a real board (docs/components/displays.md).
- `Ssd1680` (new): black and white e-paper on SPI, the 2.13-inch (122x250) and 2.9-inch (128x296) panels behind an SSD1680.
  A picture is drawn with `Frame` and shown with `Show`, in any of four rotations; the Pico, the ESP32s and the nRF52840
  hold a whole one (4000 or 4736 bytes), and the Uno and the CH32V003 draw it in bands of 250 or 296 bytes (`FirstBand`,
  `Write`, `Refresh`). BUSY is waited for, with an end to every wait; `Start` and `IsBusy` for a program that does not
  want to; `Sleep`. Whole refreshes only, and no red. Checked in the simulated Uno and Pico against a model of the panel
  that writes what it shows to a PNG file (`--spi 0=ssd1680-213@17,20,21,22=paper.png`, new): whole and banded pictures the
  same to the pixel; not yet tried on a real panel (docs/components/displays.md).
- `Gc9a01` (new): the round 1.28-inch colour TFT of 240x240 pixels, on SPI, with `Tft`'s members and `Tft`'s own drawing
  code. Its set-up has the panel maker's values, most of them for registers the chip's datasheet does not mention: the
  table marks which. A struct of its own, so every program that uses `Tft` is built as before, byte for byte. Checked in
  the simulated Uno and Pico against a model of the documented commands (`--spi 0=gc9a01@17,20,21=dial.png`, new); not yet
  tried on a real board (docs/components/displays.md).
- `St7796` and `Ili9488` (new): the 3.5- and 4.0-inch colour TFTs of 320x480 pixels, on SPI, with `Tft`'s members, in any of
  four rotations. The ILI9488 takes no RGB565 over SPI: its driver sends three bytes a pixel, with no picture in RAM and the
  same colours for the program, which takes one and a half times as long on the same bus. `TftOptions` says how a module's
  glass is wired (IPS panels are `Inverted`), with the common modules by name in the docs. The set-up tables are Adafruit's
  and esp_lcd_ili9488's (both MIT; THIRD-PARTY-NOTICES.txt, 21 and 22). `Rgb.FromRgb565` (new). Every program that uses
  `Tft` or `Gc9a01` is built as before, byte for byte. Checked in the simulated Uno and Pico against a model of the
  datasheets' commands (`--spi 0=st7796@17,20,21=screen.png`, new); not yet tried on a real board
  (docs/components/displays.md).
- `Tft3Wire` (new): the ILI9341, ST7789 and ST7735 TFTs by their 3-wire interface, with no DC pin, `Tft`'s members and the
  same picture. For boards whose interface pins can be set to it; the docs say how, and that most cheap modules may be fixed to
  4 wires. Every program that uses `Tft` is built as before, byte for byte. Checked in the simulated Pico and Uno beside
  `Tft`, every panel in every rotation, against a model of the three chips that writes the picture to a PNG file (`--spi
  0=ili9341@17,20,21=screen.png` and `0=ili9341-3wire@17,21=screen.png`, new); not yet tried on a real panel
  (docs/components/displays.md). Example `pico-tft-3wire`: a knob's position as a bar and a number.
- New examples for the MAX31855 and MAX6675, the XPT2046, the PCD8544, the GC9A01 and the SSD1680, on the Pico:
  `pico-thermocouple` (a MAX31855 and a MAX6675 read once a second), `pico-touch-paint` (painting with a finger, after
  three presses that calibrate the screen) and `pico-displays` (the Nokia 5110's LCD, a round TFT and an e-paper panel
  on one bus). Every program that uses none of these parts is built as before, byte for byte.
- New examples for the ST7796 and ILI9488 TFTs and the SX1262, on the Pico: `pico-large-tft` (the chip's temperature as
  large digits and a graph) and `pico-lora-sx1262` (`pico-lora-button` on Waveshare's Pico-LoRa-SX1262).

#### Networks and radios

- `EspAt` networks (new): an ESP-AT Wi-Fi modem on any board's serial port has `Net`'s members, so an Uno or a Pico opens TCP
  connections, serves clients, sends and receives datagrams and looks up names, over the modem's own IP stack.
  `EspAtNet` (new) is it as an `INetwork`, for `HttpClient`, `MqttClient` and `Sntp`, and `EspAtCore` is one too. The modem
  keeps what it receives until the program asks for it, so nothing has to hold more than one `Read`: ESP-AT 2.1 and
  later, or the ESP8266's AT 1.7; an older one still joins, and says `NotSupported`. Every length the modem gives is
  taken as untrusted, a lost byte ends a connection rather than leave a gap, and every wait ends. A TCP client takes
  7.3 KB of flash and 80 bytes of RAM over the join on the Uno; a program that only joins has nothing of it. Run on the
  simulated Pico and Uno against real servers on the PC; not yet tried with a module
  (docs/components/radio-parts.md).
- `EspAt.Connect` refuses a network name or password with a control character: a line end in one would have ended the
  command, and the rest been the modem's next one. And on a port the console shares (the Uno's, the CH32V003's: port 0) a
  join no longer takes the modem's `ERROR` to the program's own text for its answer: it sends `AT` and waits for `OK`
  first. The two make a program that only joins 256 bytes larger on the Uno.
- New example `pico-espat-web`: an ESP-01S on a Pico reads a page and serves one. Its network's name and password are two
  empty constants, and it says so until they are filled in.
- HTTP, MQTT and SNTP clients (new), in plain C# over any network part (`INetwork`), with no heap. `HttpClient`:
  HTTP/1.1, `Get`, `Post` and `Send` to one server, the header lines and the body handed out as they come, chunked
  bodies too. `MqttClient`: MQTT 3.1.1 with QoS 0 and 1, a user and password, a will, `Publish`, `Subscribe`,
  `Unsubscribe` and `Poll`, which keeps the connection alive; messages wait in a buffer of the program's. `Sntp`:
  `Query`, the time from a time server, and `Sync`, which sets the clock to it. Each call has one timeout for all it
  does, what a server sends is checked, and what the program passes cannot turn one request into two. None is encrypted:
  TLS comes later. They run on the PC today, over `NetStack` (example `pc-network`), and over any `INetwork` on a chip;
  a GET program takes 13.5 KB on the Uno, one that subscribes 14.9 KB. Checked on .NET over a scripted network, against
  servers on the PC, and in the simulated Uno and Pico; not yet tried on a real board
  (docs/components/network-protocols.md).
- `W5500` (new): a wired network for any chip with SPI, through WIZnet's W5500 Ethernet chip and its own eight sockets, as an
  `INetwork`: TCP both ways, UDP and names, so `HttpClient`, `MqttClient` and `Sntp` run over it. `RequestAddress` and
  `KeepAddress` get an address from the router (DHCP) and keep it renewed, `UseAddress` gives a fixed one; the program gives the
  module its hardware address. No heap; about 70 bytes of RAM. An HTTP GET with a fixed address fits the Uno. `W5500Core<TDevice>`
  is for a second chip. Example `pico-ethernet-page`. Checked on .NET against a model of the chip, with 70,000 changed DNS and
  DHCP answers, and in the simulated Pico and Uno (`--spi 0=w5500@17`, new: the program's sockets are the PC's own, on
  127.0.0.1); not yet tried with a real module (docs/components/ethernet.md).
- `IBlePeripheral` (new), `Ble`'s members as an interface, with `BleRadio`, the chip's own radio, and `BleSerialPort`,
  `BleSerial` as an `ISerialPort` (as `UartPort` is a UART): code over a `TRadio : struct, IBlePeripheral` or a `TPort :
  struct, ISerialPort` (`EspAtCore` among them) runs over any Bluetooth part, with no heap and no boxing. Refused where
  `Ble` is. The UART modules `Hm10`, `Hc05` and `Hc06` (below) are `ISerialPort`s; ESP-AT's Bluetooth LE commands as an
  `IBlePeripheral` come later (docs/components/radio-parts.md).
- `Hm10`, `Hc05`, `Hc06` (new): cheap Bluetooth modules on a UART, so any chip with a serial port talks to a phone.
  `Hm10` is the HM-10 BLE module and its clones, which take different AT commands: Jinan Huamao's HM-10, the CC41-A and
  the BT05, MLT-BT05 and AT-09 boards with Bolutek's kind of firmware, and the JDY-08 (`Hm10Variant`; `Open` tells them
  apart by how they answer `AT`). `Hc05` and `Hc06` are the classic Bluetooth serial modules (no iPhones); the HC-06's
  old firmware (linvor, hc01.comV2.0) and its firmware 3 are both handled. Each driver is an `ISerialPort`
  (`ReadByte`, `WriteByte`), so code written for a serial port runs over Bluetooth, and sets the module up while no
  phone is connected: `Name`, `Baud`, `Address`, `Restart`, `Password` on the HC-05/06, `Sleep` and `Wake` on the
  HM-10. `IsConnected` reads the STATE pin, or the HM-10's `OK+CONN` and `OK+LOST`, which `ReadByte` takes out of the
  phone's bytes. The HC-05's KEY pin goes high for each command and low after, at the data speed, and its role is kept
  slave. The commands come from the HM-10 data sheet (V609/V705), Bolutek's CC41-A sheet, the JDY-08 manual, HC's user
  manual and ITead's HC-05 data sheet, cited in the docs. No heap, and every wait has a time-out, counted in the
  driver's own waits (`IModulePins`, `ModulePins`), so the PC tests run each core against a model of each module with
  no real time involved. Checked on the PC (the models, and a program of all three checked for the Uno and the
  CH32V003), and `Hm10` on the simulated Pico against a CC41-A's scheduled replies on UART1; not yet tried on a real
  module. Every program that does not use them is built as before, byte for byte.
  `chipsharp setup` needs nothing new (docs/components/bluetooth-modules.md).
- `Sx1262` (new): LoRa packets with an SX1262, with `Sx1276`'s members, so a program changes radio with the line that makes
  it. The module's TCXO voltage and antenna switch are named (`Sx1262Tcxo`, DIO2 or pins of the board), with the common
  modules in the docs; `Error` says why it did not start. No frequency by default, -9 to 22 dBm within the data sheet's
  limits, a time-out on every wait, the remedies of the data sheet's chapter 15. Checked in the simulated Uno and Pico
  against a model of the chip (`--spi 0=sx1262@17,21,20=868100000`, new), with the same program and the same output as an
  `Sx1276`; not yet tried on a real module (docs/components/serial-bus-parts.md).

#### Storage and memory

- `Settings` (new): values kept under int keys in the storage area's last two units (`Get`, `Set`, `Remove`, `GetInt`,
  `SetInt`; 0 to 64 bytes a value), as a log that survives a power cut in the middle, so a bigger program never reaches
  them. `StorageBlocks` (new): the storage area as an `IBlockDevice`, so `Fat` mounts a volume in the internal flash,
  where the erase unit is 4 KB or less. Their logic runs on .NET in the tests (`SettingsCore`, `StorageBlocksCore`).
- `Fat` reads and writes FAT12 volumes, the kind of fewer than 4085 clusters (floppies, small memories): its 12-bit
  entries, two in three bytes, and those across a FAT's block boundary. FAT16 and FAT32 are as before. `Fat.Format()`
  (new) makes an empty volume over a whole device and mounts it, for a device no PC can format: FAT12 up to 2 MB, FAT16
  above, up to about 2 GB, with one FAT, a root of 16 entries per 64 KB and the smallest cluster that fits (32 KB holds
  61 clusters of 512 bytes, 2 MB 4051). The tests' FAT reader, three new FAT12 images made by mkfs.fat and mformat, and
  fsck.fat, mtools, 7-Zip and pyfatfs check what it reads and writes (docs/components/sd-card-fat.md#format). Programs
  that use `Fat` grow by 0.2 to 0.5 KB (1.1 KB on the Uno); every other program is built as before, byte for byte.
- `ExFat` (new): reads exFAT, what SD cards of 64 GB and more come formatted with and `Fat` refuses: mount, list, find,
  open, read and seek, with long names, files over 4 GB and volumes up to 2 TB, over any `IBlockDevice` and a buffer of
  512 bytes, with no heap. It never writes: `Create`, `Append`, `Write`, `Delete` and `CreateDirectory` are refused with
  `FatError.ReadOnly`. A damaged volume gives `FatError.Damaged`, with no hang and no read outside it. Written from
  Microsoft's exFAT specification. A type of its own, so programs that use only `Fat` are built as before, byte for byte;
  reading takes 6.8 KB of flash on the Pico and 15.7 KB on the Uno. Checked on .NET over made, damaged and other tools'
  volumes and in the simulated Pico, RP2350 and Uno; not yet tried on a real card (docs/components/sd-card-fat.md#exfat).
- `SdCardSdio` (new): an SD card on a chip's own 4-bit SD bus instead of an SPI bus, four bits a clock at up to 25 MHz,
  with every CRC made and checked by the hardware: the microSD slots of the WeAct STM32H743 and the ESP32-CAM, and cards wired
  to the STM32F411 Black Pill (`blackpill-f411-usb`), the ESP32-DevKitC and the ESP32-S3 boards. It is an `IBlockDevice`, so `Fat` and `ExFat` run on it as
  they are. A write counts as done only when the card took the command, said that the CRC was right, finished, and
  reported no error; a block that fails leaves the card ready for the next one. `SdBus` in ChipSharp.Hardware (new) is
  the bus under it, commands and blocks with no card's protocol. `chipsharp check` refuses both elsewhere, and says why
  on `blackpill-f411`, whose console is on one of the pins. On the ESP32 the bus has fixed pins, three of them strapping pins:
  a pull-up on data line 2 keeps the board from starting, which `check` warns of, with the flash LED the ESP32-CAM's slot
  shares a pin with (`"sdBus.pinWarnings"` in a board file, new); `I2s.Open` on the bus's pins is refused. Its clock is the
  chip's PLL, which no ChipSharp program has started on a real board yet. An example, `esp32cam-sd-card`, reads the
  ESP32-CAM's slot, times the bus's clock with no card, and writes only when asked. Checked on .NET over a scripted card, in Renode and in Espressif's QEMU; not yet tried on
  a real board or a real card. `SdCard` and every other program are built as before, byte for byte
  (docs/components/sd-card-fat.md#sd-card-on-the-sd-bus, docs/hardware/sd-bus.md).
- `Sram23` (new): Microchip's 23-series SPI SRAM, the 23K640, 23K256, 23LC512 and 23LC1024 (8 to 128 KB): `Open`
  (sequential mode, read back), `Read`, `Write`, `Size`. Not memory-mapped, so not heap: a program keeps big buffers or
  tables there and copies them in and out. Checked against a model of the chips and in the simulated Pico and Uno; not
  yet tried on a real board (docs/components/external-memory.md).
- `Aps6404` (new): the 8 MB SPI PSRAM sold as the APS6404L, ESP-PSRAM64H and LY68L6400: `Open` (reset, then the ID),
  `Read`, `Write`, `Size`, `Id`. Given the bus's clock, it keeps every transfer within the chip's chip-select limit
  (tCEM, 8 us) and inside its 1 KB pages, and reads with Fast Read above 33 MHz. Not heap, as `Sram23`. Checked against a
  model of the chip and in the simulated Pico at 33 and 62.5 MHz; not yet tried on a real board.
- `Mb85rs` (new): SPI FRAM, Fujitsu's MB85RS and the Cypress and Infineon FM25 and CY15B parts (512 bytes to 2 MB):
  `Open`, `Read`, `Write` (no wait, no wear to speak of), `Size`. Fujitsu's I2C FRAMs (MB85RC) work with `At24c`, as the
  docs show, the MB85RC1MT as two of 64 KB. Checked against a model of the chips and in the simulated Pico and Uno; not
  yet tried on a real board.
- `Eeprom25` (new): SPI EEPROM, Microchip's 25AA and 25LC, Atmel's AT25 and ST's M95 (128 bytes to 512 KB): `Open`,
  `Read`, `Write` (split at the pages, each waited for and read back), `Size`, `PageSize`. Checked against a model of the
  chips and in the simulated Pico and Uno; not yet tried on a real board. The docs page has a short "which memory chip
  for what". Every program that does not use these is built as before, byte for byte.
- `Mb85rsBlocks`, `Eeprom25Blocks`, `At24cBlocks` (new): an SPI FRAM, an SPI EEPROM and an I2C EEPROM or FRAM as
  512-byte blocks for `Fat`, so files live on them. The EEPROMs' blocks are read first and only the bytes that changed
  are written (a log line costs two page writes, not sixteen). Their shared logic is `MemoryBlocks<TMemory>` over the new
  `IByteMemory`, which `At24c` and the cores of `Mb85rs` and `Eeprom25` implement. Checked against models of the chips
  and in the simulated Pico (an MB85RS256, a 25LC256 and an MB85RC256V formatted, written and read back); not yet tried
  on a real board (docs/components/external-memory.md#files-on-fram-and-eeprom). The simulators' SPI memories take a
  file of their bytes, as the W25Q does (`--spi 0=mb85rs256@17=fram.bin`).
- `ExternalFlashArea` (new): `ExternalFlash` as an `IStorageArea`, so `StorageBlocksCore` puts a FAT volume there and
  `SettingsCore` keeps values at its end. Checked in Renode (a FAT12 volume, a file and a setting in the W25Q64).
- `UsbDrive` (new): any `IBlockDevice` (an SD card, `StorageBlocks`, `MemoryBlocks`, RAM) as a USB drive on the PC,
  read-only or writable, over `UsbDisk`. The PC reaches the device's blocks and nothing else (docs/hardware/usb-devices.md).

#### Motors, buses and the camera

- DMX512 and LIN (new), over `Uart`'s breaks: `DmxSender` (whole frames, or a piece at each call at a refresh rate; the
  RS485 driver held on between frames), `DmxReceiver` (the slots a lamp wants, other start codes and a lost signal told
  apart, and a frame dropped rather than shown in the wrong slots when the program came too late for its bytes),
  `LinCommander` (`Send` and `Request`, every byte compared with what comes back on the wire) and `LinResponder`
  (headers, `Respond` and `Receive`, from the program's loop or the port's event); `Lin`'s protected identifiers and
  classic and enhanced checksums, `Dmx`'s numbers, `IBreakPort`. The examples `pico-dmx-sender` and `pico-lin`.
  `tools/rp2040-sim/two-chips.mjs` joins two simulated boards' serial ports, crossed (`--uart`) or on one wire (`--lin`),
  bit by bit, with `--low`, `--input` and `--show`. Run on .NET and between a simulated Pico and Uno; not yet tried on a
  real board. By the port's event an RP2040 hears a LIN header 32 bits late, so only its 8-byte responses are in time from
  there; a program that polls answers every length in time (docs/components/dmx-lin.md).
- `AnalogMux` and `I2cMux` (new): two multiplexer drivers, each for a whole family of chips. `AnalogMux`: a
  select-pin analog mux, 2 to 16 channels on one analog input or digital pin, picked with 1 to 4 select pins (the
  74HC4051 and CD4051B with 3, the CD74HC4067 and CD4067B with 4, the HCT parts; the dual 4052 as two on the same select
  pins, the triple 4053 as three on one each): `Select`, `Read` (the ADC's reading), `ReadDigital`, `Write`, `Off`,
  `Channel`. With an enable pin the mux is off while the select pins change, so no other channel is connected for a
  moment; after each switch it waits 5 us by default (the slowest switch of the family, 720 ns, plus the common's 50 pF
  charged from a 10 kOhm source), or as asked. `I2cMux`: one I2C bus fanned out to 2, 4 or 8, TI's TCA9548A and NXP's
  PCA9548A, PCA9546A and PCA9545A (any set of buses at once), PCA9544A, PCA9542A and PCA9547 (one at a time; the
  channel number and an enable bit), chosen with `I2cMuxChip`: `Select`, `Connect`, `Disconnect`, `Connected` (read
  back), `Interrupts`, `Reset`, the address 0x70 to 0x77. Every other I2C driver works unchanged on the bus selected,
  so two BME280s at 0x76 sit behind one. Both are structs with nothing on a heap, their logic over `IMuxPins` and
  `II2cDevice` (new), with `MuxPins` and `I2cDevice` the board's. Checked on the PC against models of the chips' function
  tables and control registers (TI SCHS122O, SCHS209D, SCHS047O, SCPS207H; NXP's datasheets) and by `chipsharp check`
  for the Uno; not yet tried on a real board (docs/components/multiplexers.md). `chipsharp setup` needs nothing new, and
  every program that does not use them is built as before, byte for byte.
- `TwoPinMotor` (new): a DC motor on a driver with two inputs per motor and no enable pin, a DRV8833 module or an "L298N
  mini" (an MX1508), both inputs on PWM pins, with `Motor`'s members (`Speed`, `Brake`, `Coast`, `Drive`, `Pulse`). The
  speed runs in slow decay, one input high and the PWM on the other, so the motor brakes between pulses and its speed
  follows the share asked for (TI's DRV8833 datasheet, Table 2); both low is free, both high a brake. A struct of its own,
  so every program of `Motor` is built as before, byte for byte. Checked on the PC against both chips' truth tables;
  not yet tried on a real board (docs/components/pin-pwm-serial-parts.md).
- `Ov2640` (new): the ESP32-CAM's camera, JPEG pictures of up to 400 x 296 into a buffer of the program's, in the board's
  PSRAM too. A picture that is too big and one that is damaged are told apart, one that lost bytes is never given as good,
  and a camera that is not there is said so in words. The camera makes the JPEG; its start-up settings are Espressif's, from
  esp32-camera (Apache-2.0), with their licence. `CameraBus` in ChipSharp.Hardware (new) is the parallel bus under it, on
  the ESP32's I2S0 in its camera mode: a frame of up to 32 KB goes whole into 64 KB of internal RAM by DMA, so the program
  never has to keep up. It takes I2S bus 0 (`I2s` keeps bus 1) and, with `Ov2640`, one I2C bus. `chipsharp check` refuses
  both on every other board, and beside `Wifi`. An example, `esp32cam-snapshot`. Checked on the PC over a made-up camera
  and in Espressif's QEMU, which has none; **no real picture has been taken yet**. Every program without a camera is built
  as before, byte for byte (docs/components/camera.md, docs/hardware/camera-bus.md).

#### Serial and bus parts

Five parts, each a struct with no heap in which every wait ends, for every chip with the bus, the Uno included. Each has run
on the simulated Pico against a model of its chip written from the datasheet; none has been tried on a real part yet
(docs/components/serial-bus-parts.md).

- `DfPlayer` (new): a DFPlayer Mini MP3 player on a serial port. Tracks by folder and number, volume, equalizer, repeats,
  announcements, sleep, what it is doing, and `Poll` for the end of a track or a card put in or taken out.
- `Tmc2209` (new): a TMC2209 stepper driver's settings over its one-wire serial port, beside `StepDir`, which moves the
  motor: the current in milliamperes, 1 to 256 microsteps, StallGuard's load reading and threshold, its faults. Each write
  is checked and sent again once when it was lost.
- `Mcp2515` (new): a CAN bus over SPI for a chip that has no controller of its own, as an `ICanBus`, so the code for `Can`'s
  buses runs over it: 10 kbit/s to 1 Mbit/s from an 8 or a 16 MHz crystal, standard, extended and remote frames in order, six
  filters each with its own mask, the error state.
- `Sx1276` (new): LoRa packets with an SX1276 or an RFM95W (not LoRaWAN). The program must give the frequency, as the bands,
  the power and the duty cycle allowed are each country's law; the power is the least unless it asks for more, and
  `TimeOnAir` helps to keep to a duty cycle.
- `ModbusMaster` (new): a Modbus RTU master on RS485, over the UART's 8E1, `WaitSent` and driver-enable pin: reads and
  writes coils and registers, one or many, with a unit's refusals by name. `Crc16.Modbus` (new) is its CRC. Not with a
  driver-enable pin on the ESP8266, nor beside `Wifi` on the ESP32s.
- `ISerialLine` and `SerialLine` (new): a serial port with a clock, for parts whose protocol has times of its own.
- Three examples: `pico-music-box`, `pico-modbus-can` and `pico-lora-button`. Each waits for a button.
- `tools/rp2040-sim`: `--serial` puts a device on a UART (`dfplayer`, `tmc2209`, `modbus`), and `--spi` takes an `mcp2515` with a
  CAN bus and an `sx1276` with a second radio (docs/hardware/simulator.md).

#### LED boards, LED strips, OLEDs and a 433 MHz radio

Six parts over `Pin`, `I2c`, `Spi` and `Uart` alone, each a struct with no heap, for every chip with the bus or pins, the
Uno included. Each has run on the simulated Pico (the TM1638, HT16K33 and APA102 on the simulated Uno too) against a model
of its chip written from its datasheet; none has been tried on a real part yet (docs/components/displays.md, docs/components/radio-parts.md).

- `Tm1638` (new): a TM1638 LED and key board on three pins (STB, CLK, DIO), the "LED&KEY" board: 8 digits (numbers,
  text, raw segments), 8 LEDs, its 8 buttons, the chip's 24-key scan and raw memory for other boards.
- `Ht16k33` (new): Holtek's HT16K33 on I2C, 112 to 119 (`AddressPins`): 8x8 matrix backpacks (pictures drawn with
  `Picture.Row`), 4-digit 7-segment backpacks (numbers, a time with its colon), raw COM lines, brightness, blinking,
  standby, and its 39-key scan.
- `Apa102` (new): APA102 and SK9822 LED strips on SPI, with `Ws2812`'s members and colours (`Color`, `Rgb`, `Hsv`) and the
  LEDs' own 5-bit brightness (`Current`); the start, reset and end frames that both chips need.
- `Ssd1309` (new): the 2.42-inch 128x64 OLEDs, drawing as `Ssd1306` does (text, `Frame` pictures), with the SSD1309's own
  set-up from its datasheet (no charge pump) and its RES pin.
- `Ssd1327` (new): 128x128 greyscale OLEDs, 16 greys: text in any grey with no buffer, rectangles on the panel itself,
  pictures of 16 greys or `Frame` pictures in one grey. Its set-up is Adafruit_SSD1327's (BSD-3-Clause), in
  `Ssd1327Settings.cs` and THIRD-PARTY-NOTICES.txt entry 26.
- `Hc12` (new): HC-12 433 MHz serial radio modules: transparent serial both ways (an `ISerialPort`), and with its SET pin
  the channel, power, mode, speed, sleep and factory settings in command mode, with the manual's waits. The program must
  give the channel and power, as each country's law decides them; the example stops until it has one.
- `chipsharp check` hints at `Ht16k33`'s address pins and `Ssd1309`'s and `Ssd1327`'s SA0, as for the other I2C parts.
- Six examples: `pico-led-keys`, `pico-apa102`, `pico-oleds` and `pico-hc12-radio`, and `uno-led-keys` and `uno-apa102`.
- `tools/rp2040-sim`: `--tm1638` puts a TM1638 board on three pins (in tools/avr-sim too); `--i2c` takes an `ht16k33`
  (shown as digits, a matrix or COM lines, keys held), an `ssd1309` and an `ssd1327` (rows of text read back, and a PNG of
  the panel after a second `=`); `--spi` takes an `apa102` chain (the I2C and SPI ones in tools/avr-sim too); `--serial`
  takes an `hc12` with a second module in the air (docs/hardware/simulator.md).

### Chips and boards

#### Padauk

- ChipSharp's own Padauk back end (new, W6f): a code generator, an assembler and a linker of ChipSharp's own, without
  SDCC. They build the flash chips (PFS154, PFS172, PFS122, PFS173) by default. The one-time programmable PMS chips keep
  SDCC until the own back end has run on real chips; `--backend own|sdcc` and a board's `"padauk.backend"` choose.
  - **Smaller, less RAM:** values only as wide as their range, frames that share RAM by the call graph, ret k tables, a
    peephole pass. Programs are 8 to 13% smaller and need less RAM: `padauk-traffic-light` on the PFS154 is 1285 words
    and 51 bytes against SDCC's 1423 and 72.
  - **More fits:** `padauk-pwm-fade` fits the PMS150C. Of the shared samples, own builds 10 on the PFS154 and 13 on the
    PFS173, against SDCC's 6 and 11, and every one prints what .NET prints in chipsim.
  - **The stack's depth** is found at build time from the program's words and checked against the RAM; the SDCC route
    keeps its run-time check.
  - **Not yet:** recursion and floats are refused under own, the message naming `--backend sdcc`.
  - **Docs:** the instruction sets are a project of their own (`ChipSharp.Isa.Padauk`), and chipsim uses it too. The
    route is in docs/contributing/padauk-backend.md; the size tables are in docs/targets/pfs154.md, pms150c.md and
    pfs173.md.
  - **Also new:** the Padauk runtime writes `long`, `ulong` and, through SDCC, `float` on the console, on both routes.
- One runtime for the Padauk PDK14 chips: `src/ChipSharp.Runtime.Pfs154` is now `src/ChipSharp.Runtime.Padauk`, runtime
  `"padauk"` (`targets/chip/pfs154.json` says so). What differs from chip to chip is data in the chip's target file,
  which the runtime writes into files of each build: the registers' addresses (`"ioRegisters"`) and interrupt bits
  (`"interruptSources"`) for the assembly, whether the chip has TM3, the factory's IHRC trim (`"padauk": {
  "factoryIhrcTrim": "0x7ed" }`, the flash chips') and the write of the code options (`"ioRegisters.rop"` and
  `"padauk.rop"`, on the chips that have a ROP register). The PFS154's images are the same, byte for byte (the five
  examples and an empty program). Not yet tried on a real board.
- The Padauk runtime builds for the PDK13 and PDK15 cores too, besides the PDK14: `targets/arch/pdk13.json` (`sdcc
  -mpdk13`, the PMS150C's core: 13-bit words, 1K words, 64 bytes of RAM, 32 I/O registers) and `targets/arch/pdk15.json`
  (`-mpdk15`, the PFS173's: 15-bit words, 4K words, 256 bytes, 128 I/O registers), each inheriting `pdk14.json` with its
  core as data (`"pdk": { "core", "ioSpace", "programWords", "ramBytes" }`, which `pdk14.json` gains too). The PDK13 has
  no `cneqsn` and no `swapc`: the runtime's assembly takes a form without them there (a word more for each `cneqsn`; the
  console's bit put on its pin by two skips, as many cycles either way). A chip without port B (the PMS150C) leaves the
  port's code out; its PWM pins and their timer outputs, and the PDK14 chips', are data (`"padauk": { "pwmOutputs": {
  "3": "tm2.2", ... } }`), as is PADIER's value (`"padauk.padier"`). `Registers` reaches the core's whole I/O space
  (0x00-0x7f on the PDK15). SDCC's assemblers cut an address too wide for the core to its width without a word, another
  register, so the runtime refuses a chip file's I/O address, factory trim or ROP past the core's. On the PDK15
  `Pin.Toggle` reads, changes and writes the port with interrupts off (free-pdk marks `xor io, a` as not there on the
  PFS173) until a real chip says. easypdkprog's OTP check and calibration marker take the core's codes (`and a, #k`
  0x1400 on the PDK13, 0x5400 on the PDK15; blank words 0x1FFF, 0x7FFF). Every PDK14 board builds the same images as
  before, byte for byte (docs/targets/padauk-cores.md).
- `pfs154-bare`: a program may take 2016 words of program memory, not 2048. The chip's last 32 words (0x7E0-0x7FF)
  are the system's: the factory's trims and the fuse (PFS154 datasheet, 5.1, Table 1), which easypdkprog leaves
  alone. A program of 2017 to 2048 words built before, but would not have been written whole. The memory report says
  `of 2016 words`; the images are the same.
- `pfs172-bare` (new): the Padauk PFS172 (2K words of flash, 2016 for a program; 128 bytes of RAM), discontinued by
  Padauk, on the Padauk runtime as data (`chips/pfs172.json`, `targets/chip/pfs172.json`): its own register map (PB at
  0x15, TM2 at 0x30-0x33, TM3 at 0x34-0x37, MISC at 0x26), PA5 a push-pull output, the code options (ROP, 0x3d) written
  0 at start-up. Pins, the delays, the clock, the timer and pin events (PA0, PB0), PWM on TM2 and TM3, Registers. Not
  yet: its pull-lows (`Pull.Down`) and its 8-bit ADC, which `chipsharp check` refuses. Runs in chipsim; not yet tried on
  a real board (docs/targets/pfs172.md).
- `pfs122-bare` (new): the Padauk PFS122, the PFS172's replacement, with its register map and pins and a 12-bit ADC
  (ADCRH, ADCRL), the same way: what the PFS122's datasheet leaves out and free-pdk has no header for (the factory's
  trims at 0x7ed and 0x7ee, the fuse, IHRCR's and ROP's addresses, ILRCR, BGTR, MISC2, MISCLVR) is assumed to be the
  PFS172's, and the files say so. easypdkprog 1.3 has no `PFS122`: the board flashes it as `PFS172`, which
  easypdkprog's development branch lists the PFS122 under (the same chip id), unchecked on a chip. Runs in chipsim;
  not yet tried on a real board (docs/targets/pfs122.md).
- `pms154c-bare` (new): Padauk's PMS154C, the PFS154's one-time programmable twin: 2K words of OTP program memory
  (a program has 2024: word 0 and 0x7E8-0x7FF are the system's), 128 bytes of RAM, the PFS154's registers, pins and
  timers. Data only on the Padauk runtime: its chip files, no factory IHRC trim (the start-up skips the call, two
  words), `"memory": { "program": { "otp": true } }`. **Each real write burns a chip.** chipsim runs it
  (`chipsim pms154c`); the five Padauk examples build for it and run there. Not yet tried on a real board
  (docs/targets/pms154c.md).
- `pms171b-bare` (new): Padauk's PMS171B, one-time programmable: 1.5K words (a program has 1512: word 0 and
  0x5E8-0x5FF are the system's), 96 bytes of RAM, T16, TM2, TM3, an 8-bit ADC (not used yet). Data only on the Padauk
  runtime, which takes its moved registers from the chip's file: MISC at 0x17 (the PFS154's TM2S), TM2S at 0x1e, TM3B at
  0x3f, MISCLVR at 0x35 (the PFS154's TM3B). No factory IHRC trim; the start-up writes the code options (ROP, 0x3a) 0,
  so PA0 and PB0 interrupt and TM2 and TM3 count 16 MHz as on the PFS154. PB0 is open drain with no pull-high (datasheet
  3, 6.17): chipsim models it (`Pdk14ChipModel.PortBPushPull`, `PortBPullHigh`). **Each real write burns a chip.**
  chipsim runs it (`chipsim pms171b`); the blink, button, timer blink and PWM fade build for it and run there; the
  traffic light needs 24 bytes more RAM than its 96 bytes leave beside the 48 of stack. Not yet tried on a real board
  (docs/targets/pms171b.md).
- `pms152-bare` (new): Padauk's PMS152, one-time programmable: 1.25K words (a program has 1254: word 0 and
  0x4E6-0x4FF are the system's), 80 bytes of RAM, T16 and TM2, no TM3. Data only on the Padauk runtime: no "tm3c" in
  its file, so the runtime leaves TM3's parts out and PWM is TM2's alone, one output on PA3, PB2 or PB4 (`chipsharp
  check` refuses PB5-PB7); no factory IHRC trim; the start-up writes the code options (ROP, 0x3a) 0. **Each real write
  burns a chip.** chipsim runs it (`chipsim pms152`); the blink, button and timer blink build for it and run there; the
  PWM fade needs 13 bytes more RAM than the 32 its 80 leave beside the 48 of stack; the traffic light is 168 words and
  40 bytes too big. Not yet tried on a real board (docs/targets/pms152.md).
- `pms150c-bare` and `pms150c-bare-8mhz` (new): the Padauk PMS150C on its own, the first chip on the PDK13 core and the
  smallest ChipSharp builds for: 1K words of one-time programmable memory (1008 for a program), 64 bytes of RAM, 6 pins
  (PA0, PA3-PA7: no port B), T16 and TM2 (PWM on PA3 or PA4), the pin event on PA0, the console on PA7 (57600 baud at 2
  MHz, 115200 at 8 MHz); no factory trim, no code options, no clock for `DateTime` and `Stopwatch` (`"clock": false`).
  The target keeps 36 bytes of RAM for the stack, not 48, measured in chipsim with `--stack`: the timer blink goes 38
  bytes deep at worst and leaves 2 of the 64. The blink (247 words, 9 bytes), the button (362, 12), the timer blink
  (585, 23) and the hello (435, 21 at 8 MHz) fit and run in `chipsim pms150c`; the PWM fade needs 17 bytes more RAM, the
  traffic light 355 words and 44 bytes more. `chipsharp flash` writes it after its OTP check (the program run in
  chipsim, the chip read back as 13-bit words). **Each real write burns a chip.** The SOP8 and DIP8 go into the
  programmer's socket as the PFS154's middle pins. Not yet tried on a real board (docs/targets/pms150c.md).
- `pfs173-bare` and `pfs173-bare-8mhz` (new): the Padauk PFS173 on its own, the chip of the PDK15 core: 3K words of
  flash (3008 for a program), 256 bytes of RAM, the PFS154's pins, timers and 16-pin pinout, its own register map (PB at
  0x13, TM2 at 0x30, ILRCR, BGTR and ROP at 0x60, 0x63 and 0x67), the factory's trim at word 0xBED; the start-up writes
  its code options (ROP) 0. Every Padauk example fits, at the PFS172's sizes, 8 words more where it toggles a pin (the
  PDK15's `Pin.Toggle` without `xor io, a`), and runs in `chipsim pfs173`. Discontinued by Padauk. Not yet tried on a
  real board (docs/targets/pfs173.md).
- `pms150g-bare` and `pms150g-bare-8mhz` (new): the Padauk PMS150G on its own, the PMS150C's successor on the PDK13
  core: its registers at the PMS150C's addresses with pull-lows added (PAPL; `Pull.Down` still refused, the runtime does
  not drive them yet), VDD from 1.8 V, the ILRC at 57 kHz. Every example builds to the PMS150C's image, byte for byte
  (the blink 247 words, the button 362, the timer blink 585, the hello 434 and 435 at 8 MHz), and runs in `chipsim
  pms150g`. easypdkprog 1.3 cannot write it (its words are scrambled in the chip, its write asks a higher VDD), so
  `chipsharp flash -t pms150g-bare` uses ChipSharp's own client of the Easy PDK protocol (`easypdk-client`). **Each real
  write burns a chip.** Not yet tried on a real board (docs/targets/pms150g.md).
- The Padauk chips' console (new): `Console.Write` and `Console.WriteLine` of text, chars, ints, uints and bools on all
  six Padauk chips, as .NET writes them. The chips have no UART: the runtime sends each byte bit by bit on PA7, 8N1, the
  Easy PDK programmer's line to its UART, at 57600 baud at 2 MHz and 115200 at 8 MHz (each bit a whole number of cycles:
  35, 0.8% slow; 69, 0.6% fast), interrupts off for each byte. Before the first byte it sends a `U` by itself, so that
  easypdkprog's run mode (`easypdkprog start`) finds the speed and shows the text. In assembly, no buffer: about 225
  words and 12 bytes of RAM for text, 100 words and 4 bytes more for ints; no `Console.Read` and no hex digits yet (the
  build stops at the link; ChipSharp's own Padauk back end added `long`, `ulong` and, through SDCC, `float`), and
  failures still say nothing. `ConsolePort` sends raw bytes there (no `U`). The chip files say `"console": true` and the
  pin (`"consoleTx"`), the boards the speed. Every program that does not write to the console is built as before, byte
  for byte (the five examples and an empty program on the six boards). Runs in chipsim; not yet tried on a real board
  (docs/targets/pfs154.md, "The console").
- `pfs154-bare-8mhz`, `pfs172-bare-8mhz`, `pfs122-bare-8mhz`, `pms154c-bare-8mhz`, `pms171b-bare-8mhz`,
  `pms152-bare-8mhz` (new): each Padauk chip's board with the system clock at 8 MHz (the IHRC / 2), which the flasher
  trims when it writes the program, as free-pdk's examples run. The delays, the clock and the timer and pin events are
  the same at either clock; PWM's settings on the system clock change (1000 Hz is 1008 Hz in 256 steps instead of 64; 15
  Hz is the lowest frequency, not 4); the console runs at 115200 baud. The chips need VDD 3.5 V (PFS154, PMS154C,
  PMS152) or 3.0 V (PFS172, PFS122, PMS171B) at 8 MHz. The five Padauk examples take the same words and RAM there. Runs
  in chipsim; not yet tried on a real board (docs/targets/pfs154.md, "At 8 MHz").
- The Padauk examples are one set for every Padauk chip. `examples/pfs154-*` are now `examples/padauk-blink`,
  `padauk-button`, `padauk-timer-blink`, `padauk-pwm-fade` and `padauk-traffic-light` (projects `PadaukBlink`, ...):
  the same C#, built for a chip with its board (`-t pfs154-bare`, `-t pms171b-bare`, ...). Each README has a table, a
  row per chip, of the words and the RAM the example takes there, or that it does not fit and by how much, measured
  with `--no-cache` (four of the old READMEs' sizes were 10 words stale), and the pins in each package. The tests
  (`PadaukExampleTests`) build every example for every Padauk board, hold each README's table to the build, and run
  each example in chipsim on every chip it fits. The fade's PWM moved from PB5 (TM3) to PA3 (TM2), the one PWM pin of
  all six chips, in every package; its two loops now share one variable, 6 bytes of RAM less, so it fits the PMS171B
  (47 bytes beside the 48 of stack, 1 to spare). Its images changed (on the PFS154: 868 words and 47 bytes, were 872
  and 53); the other four examples' images are the same, byte for byte. What fits: the blink, the button and the timer
  blink on all six chips; the fade on all but the PMS152; the traffic light on the PFS154, PFS172, PFS122 and PMS154C,
  in their 16-pin packages. Not yet tried on a real board.
- `examples/padauk-hello` (new): `Hello World!` on the console every half second, ChipSharp's own hello-world for the
  Easy PDK programmer's run mode, at 8 MHz on all six chips (421 words and 21 bytes of RAM on the PFS154): `chipsharp
  flash -t pfs154-bare-8mhz`, then `chipsharp start -t pfs154-bare-8mhz --port COM6` shows the lines. Runs in chipsim;
  not yet tried on a real board.

#### The ESP32 family

- Code in the flash on the ESP chips: a program too big for the SRAM (the ESP32's IRAM and DRAM, the S3's, C3's, C5's
  and C6's SRAM, which their ROMs load the whole program into) runs its own code from the flash and reads its constants
  from there, through the cache (docs/language/memory.md, "Code in the flash on the ESP chips"):
  - The build links every program as before first; only one that does not fit is built again with its code and
    constants in the flash. Every program that fits builds to the same bytes as before (all 44 ESP examples: their
    .elf, app and ROM-direct image).
  - What goes to the flash: every function ChipSharp compiles from C# (the program, the library, the components) and its
    constants. The runtime stays in SRAM: the start-up, the interrupt entry and handlers, the heap, Storage, the PSRAM's
    bring-up, the delays and timing loops.
  - How much: the ESP32 up to 3.2 MB of code (IROM) and 4 MB of constants (DROM); the S3 16 MB of windows on the DevKitC
    (after its optional PSRAM's 256 MMU pages) and 24 MB on the N16R8 (after its PSRAM's 128), the C3 8 MB, the C5 32 MB, the C6 16 MB; all within the board's flash. Before: the
    ESP32 128 KB of code and 48 KB of constants and variables, the S3 about 118 KB for all three, the C3 98 KB, the C5
    129 KB, the C6 161 KB.
  - The images: the app carries the code and constants as segments ESP-IDF's bootloader maps; the ROM-direct image has
    them after its RAM segments as esptool's `elf2image --ram-only-header` writes them (checked against esptool: the
    same bytes but for the SHA-256 of the RAM part, which ours appends so that the C6's ROM, which checks it, finds
    it), and the start-up maps them itself as ESP-IDF's bootloader does. `chipsharp build` reports `code in flash ...
    constants in flash ...`.
  - While Storage erases or writes the flash, the cache is off and the interrupts wait (an [Interrupt] method is in the
    flash too). Storage's area starts after the image's code and constants.
  - A board file asks for it whatever the size with `"link": { "flash": { "use": "always" } }`.
  - Checked in Espressif's QEMU: a program of about 170 KB of code and 64 KB of constants on the ESP32, the S3, the C3
    and the C6, booted by the ROM (and behind two ESP-IDF bootloaders on the ESP32 and the S3); timer events, a read
    line and Storage with the code in the flash, on the S3 N16R8 and the ESP32-CAM with their heaps in the PSRAM too.
    The C5 by its images only (QEMU has no C5). Not yet tried on a real board.
- Bigger heaps: the heap takes RAM that nothing used (docs/language/memory.md):
  - `esp32-devkitc`: 256 KB (was 128 KB). The ESP32's DRAM is now SRAM2 from 0x3FFB0000 and all of SRAM1 (320 KB),
    the stack at the top of SRAM1; what the image loads stays clear of the ROM's data and stack while it boots.
  - `weact-h743`: 864 KB (was 512 KB): the AXI SRAM, then SRAM1-SRAM3 (288 KB; the runtime turns their clocks on) and
    SRAM4 (64 KB). Not the ITCM (for code; its addresses are null's and small numbers') nor the 4 KB backup SRAM.
  - `esp32s3-devkitc`: 309 KB (was 256 KB): the ROM's boot stacks (21 KB) and the first half of SRAM2 (32 KB) too.
  - `esp32c3-supermini`: 266 KB (was 256 KB) and `esp32c6-supermini`: 331 KB (was 320 KB): the ROM's stack and start-up
    memory after their SRAM, free once the ROM has jumped to the program.
  - `esp32-cam`: 4224 KB: SRAM1's 128 KB beside the 4 MB of PSRAM; small objects fill SRAM1 first.
  - The ESP ROMs' data that their functions use while a program runs stays out (the ESP32's SPI flash functions' in
    SRAM2); the ESP32's UART, delay and interrupt functions' data at the start of SRAM1 is heap now, as ChipSharp calls
    none of them. The ESP32-C5 keeps its heap (its interpreter firmware is built from the same chip file).
- A heap in several RAMs: `"link.heap"` may list memory regions; the heap starts in the first (a RAM of its own, or
  between the variables and the stack) and takes the others whole, and `"capabilities.heap"` is its bytes in all of
  them. The collector's marks stay in the first region; an object never spans two. Collections take no longer: on the
  ESP32-S3 in chipsim, 8000 live objects took 28.7 ms in three regions (309 KB), 30.4 ms in one of 256 KB before.
  `chipsharp build` reports each region: `heap 512 KB in axisram (512 KB) + 288 KB in sram123 + 64 KB in sram4:
  864 KB in all`. A target whose heap is in one region builds byte for byte as before; every board not named above
  does, the interpreter's firmware too. Checked in chipsim, Espressif's QEMU (booted by the ROM and behind ESP-IDF's
  bootloader) and Renode, with `--verify-heap` across the regions. Not yet tried on a real board.
- A PSRAM the module may not have joins the heap when it answers (docs/language/memory.md). No new key: a region in the
  chip's PSRAM window that `"link.heap"` lists after the first is optional. A program that makes objects brings it up
  when its heap starts; found, it becomes the heap's first region (its marks in it), as much of it as the PSRAM has;
  not found, the program runs on the SRAM, without an error. A PSRAM listed first (`esp32-cam`, `esp32s3-n16r8`) is
  still required. `chipsharp build` reports it: `309 KB in all, and up to 16384 KB in psram when it answers`.
  - `esp32s3-devkitc`: the octal PSRAM of an N8R8, N16R8, N32R8 (8 MB) or N32R16V (16 MB) module, its size from its
    MR2 register, up to the first 16 MB of the data cache's window (the MMU's entries 0-255). A program whose code runs
    from the flash maps it from entry 256 on that board (16 MB of windows). An N8 has none; an N8R2's quad PSRAM does
    not answer the octal commands and is not used.
  - `esp32-devkitc`: a WROVER's quad PSRAM (GPIO16 and 17), up to the cache's 4 MB window, on an ESP32 of revision 3
    alone (the WROVER-E's ESP32-D0WD-V3): older revisions need code built with the PSRAM cache bug's fix, which would
    change every image of the board. When nothing answers, the pins and SPI controllers the probe used are put back.
  - Programs without objects on both boards build as before, byte for byte; programs with objects there change (the
    probe and the heap's code for the optional region). The ESP32-CAM, the S3 N16R8 and every other board build as
    before, byte for byte. chipsim's ESP32-S3 runs the probe as a module without PSRAM. Checked in Espressif's QEMU
    with 8, 4 and 2 MB of PSRAM (octal and quad on the S3) and without, on the ESP32 with revision 3's eFuses and
    without; Storage with the PSRAM in the heap and without. Not yet tried on a real board.
- `esp32-cam` (new): the AI-Thinker ESP32-CAM on its ESP32-CAM-MB USB board, the ESP32 of `esp32-devkitc`. Its board
  file has the MB's CH340 for `chipsharp setup` and `flash`, the red LED (GPIO 33, lit when low) and the flash LED (GPIO
  4). `chipsharp check` leaves a program the headers' GPIO 0-4 and 12-15 and the red LED's 33; it refuses the flash's
  6-11, the PSRAM's 16 and 17 and the camera's pins, and its messages give each pin's use as the reason (`GPIO 16 is the
  PSRAM's CS`). One example, `esp32cam-blink`, checked in chipsim and in Espressif's QEMU. Not yet tried on a real board
  (docs/targets/esp32-cam.md).
- `esp32-cam`: the heap is the board's 4 MB of PSRAM, not 128 KB of DRAM. A program that makes objects brings the
  PSRAM up before its first one (CS on GPIO16, CLK on GPIO17, 40 MHz, quad) and the PRO CPU's cache maps it at
  0x3F800000; a program without objects never touches it. When the PSRAM does not answer, the program stops with a
  fatal error that says so. The board builds its code with esp-clang's `-mfix-esp32-psram-cache-issue`, so the PSRAM is
  safe on ESP32 revisions 0 to 2 too (many ESP32-CAMs carry revision 1). No new key: the board file sets
  `memory.psram`, `link.heap` and `capabilities.heap`, as the H743 does for its AXI SRAM, and `chipsharp build` reports
  `heap 4096 KB in psram`. DMA is not affected: ChipSharp's ESP32 runtime uses none. Checked in Espressif's QEMU with
  4 MB of PSRAM (`-m 4M`): 1 MB of arrays kept and 3 MB of garbage collected, booted by the ROM and behind ESP-IDF's
  bootloader. Every other board's images are unchanged, byte for byte. Not yet tried on a real board
  (docs/targets/esp32-cam.md, "The heap in the PSRAM").
- `esp32s3-n16r8` (new): the USB-C ESP32-S3 N16R8 boards (the DevKitC-1 clones with 2 x 22 pins), the DevKitC-1's
  pins with the module's whole memory. Its images say 16 MB of flash. Its heap is the module's 8 MB of octal PSRAM,
  not 256 KB of SRAM, so SRAM1 keeps 373.75 KB for the code, the constants and the variables (117.75 KB on the
  DevKitC). A program that makes objects brings the PSRAM up before its first one (`esp32s3_psram.c`, ESP-IDF's octal
  driver's steps: CS1 on GPIO26, the mode registers through the ROM's OPI command function, octal DDR at 20 MHz, the
  crystal's 40 MHz over 2, which needs no timing tuning) and the data cache maps it at 0x3C000000; a program without
  objects never touches it. When the PSRAM does not answer, is smaller than the heap or does not keep what is written,
  the program stops with a fatal error that says so. No new key: the board file sets `memory.psram`, `link.heap` and
  `capabilities.heap`, as the ESP32-CAM does, and `chipsharp build` reports `heap 8192 KB in psram`. `chipsharp setup`
  names the COM port's CH343P; the RGB LED is on GPIO 48; `chipsharp check` says what the flash's and the PSRAM's
  pins are when it refuses them (`GPIO 26 is the octal PSRAM's CS`). Checked in Espressif's QEMU with 8 MB of octal PSRAM: 2 MB of arrays kept and 8 MB of
  garbage collected, booted by the ROM from 16 MB of flash and behind two ESP-IDF bootloaders, and the fatal errors
  without PSRAM and with 4 MB. `esp32s3-devkitc` and every other board build to the same bytes as before. Not yet
  tried on a real board (docs/targets/esp32-esp32s3.md, "The ESP32-S3 N16R8").
- `esp32c5-mini` (new): the small ESP32-C5 Mini (an ESP32-C5HF4, 4 MB of flash, one USB-C port, a red LED on GPIO 23),
  from its schematic; not yet tried on a real board. `chipsharp setup -t esp32-devkitc` and `-t esp32s3-devkitc` also
  name the clones' USB-UART bridges: the CH340 of DevKit V1-type ESP32 boards, the CH343P of the USB-C ESP32-S3 boards.
- `esp32s3-devkitc`: the docs and the board file say where the RGB LED (a WS2812) is on each board: GPIO 38 on a
  DevKitC-1 v1.1 (its `RGB_LED`), 48 on a v1.0 and on the USB-C N16R8 clones (`esp32s3-n16r8`'s `RGB_LED`). Both pins
  are a program's on either board. No behaviour change (docs/targets/esp32s3.md, "Pins").
- `"pinUses"` (new board-file key): what a pin is on the board, an object of texts by pin number (`"26": "the
  camera's SIOD"`). When `chipsharp check` refuses the pin (by `"pinFunctions"` or a bus's pins), it gives the text as
  the reason: `GPIO 26 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 26 is the camera's SIOD. A pin a
  program uses can be GPIO 0 to 4, 12 to 15 or 33.` `"pinNames"` stays the labels the board prints (the Uno's `D13`).
  The ESP32-CAM's and the ESP32-S3 N16R8's pin roles moved from `"pinNames"` to `"pinUses"`, so their messages say
  `GPIO 26`, not `pin 26 (camera SIOD)`. A board that inherits the file keeps its uses and takes one back with `null`.
  A function with no pin at all on the board now says `No pin of the target can be a DAC output.` (was `It has none.`).
  No image changes (docs/targets/index.md, "A board's pins").
- `"pinWarnings"` (new board-file key): the pins a program may use, but with a caveat, an object of texts by pin
  number as `"pinUses"` is. Where a program gives such a pin to `ChipSharp.Hardware` as a constant, `chipsharp check`
  and `chipsharp build` print a warning on standard error, one line a pin with its places, after the notes: `warning:
  GPIO 2 has a caveat on the target 'esp32-devkitc': 1 place in ... GPIO 2 is a strapping pin: held high at reset, it
  keeps the ROM from its download mode, so esptool cannot flash the board.` A warning does not fail. `--quiet-warnings`
  (new, for `build` and `check`) leaves them out; a board file that inherits the board drops one with `null`. A pin
  used as the board means it gets none: an entry may be `{ "text": ..., "except": ["input"] }`, the uses that are the
  board's own (the LED driven, the BOOT button read, the board's SDA and SCL labels as I2C); any other use is warned
  of (`Pwm.Output(9, ...)` on BOOT). The boards with warnings: `esp32-devkitc` (the strapping pins 0, 2, 5, 12 and 15),
  `esp32-cam` (its strapping pins and the microSD slot's 2, 4 and 12-15), `esp32c3-supermini` (2, 8 and 9: the LED and
  BOOT) and `esp32c6-supermini` (4, 5, 8, 9 and 15); their shipped examples build without a warning. No image changes
  (docs/targets/index.md, "A board's pins").
- `chipsharp flash` names each ESP board's own ports and buttons (new board-file keys in `"esptool"`: `"ports"`,
  `"buttons"`, `"board"`, `"connector"`). The port it takes is one of the board's kinds (the C5 Mini's, C3's and C6's
  SuperMinis' chip USB only; the ESP32-CAM's MB's CH340; the N16R8's USB, then COM), what to plug in names its ports
  (`Plug the ESP32-S3 N16R8 board in by USB: either USB-C port works, the one marked "USB" (...) or the one marked
  "COM" (...)`), and when esptool cannot connect it names its buttons: `hold the IO0 button, press and release RST,
  then release IO0` on the ESP32-CAM (was BOOT and EN), BOOT and RST on the SuperMinis, the C5 Mini and the N16R8,
  BOOT and EN on the ESP32 boards, and on the D1 Mini, which has no boot button, `wire GPIO 0 (D3) to GND, press and
  release RST, then take the wire off`. A file that names none keeps its chip's devkit's. `chipsharp run` finds the
  console's port by the board's ports too. No image changes (docs/targets/index.md, "Flashing an ESP board").

#### The RP2040 and RP2350

- `pico-plus2` (new): the Pimoroni Pico Plus 2, an RP2350B with 16 MB of flash and 8 MB of PSRAM (an APS6404L) on the
  QMI's chip select 1 (GPIO 47), from Pimoroni's schematic and pico-sdk's board header. Its heap is the PSRAM and 480 KB
  of SRAM, 8672 KB in all; the static fields and the stack keep the last 40 KB of SRAM. A program that makes objects
  brings the PSRAM up before its first one (`rp2350_psram.c`, from RAM: the PSRAM reset, its ID, QPI; window 1 at
  0x11000000, cached, reading 0xEB and writing 0x38 on four lines at 75 MHz, CS1 low at most 7.25 us and high at least
  20 ns; writes allowed); a program without objects never touches it. When the PSRAM does not answer, is smaller than
  the heap or does not keep what is written, the program stops with a fatal error that says so. `Storage` cleans the
  XIP cache and keeps window 1 around each flash write on this board. No new key: the board file sets `memory.psram`,
  `link.heap` and `capabilities.heap`, as the ESP32-CAM does. The runtime's pins stay GPIO 0-29: `chipsharp check`
  refuses the B's GPIO 30-47 (`pin 47 (PSRAM CS)`) and the analog inputs, which are GPIO 40-47 on the B. Checked in
  rp2350js with a PSRAM model that answers only a right bring-up (`run.mjs --psram`, `--no-psram`): 1 MB of arrays kept
  and 8 MB of garbage collected, Storage from and into arrays in the PSRAM, the fatal error without one. The RP2350-Zero's
  and the Pico's programs build to the same bytes as before. Not yet tried on a real board (docs/targets/pico-plus2.md).
- `rp2040-w25q128` and `rp2040-w25q128-usb` (new): a bare RP2040 board on Raspberry Pi's reference design ("Hardware
  design with RP2040", chapter 2), for one's own RP2040 boards: the 12 MHz crystal, 16 MB of flash (a W25Q128JV), the
  USB port, BOOTSEL, and no LED or board pins of its own. Only a board file each: the flash's 16 MB (the memory report,
  the linker and `Storage` reach the end of it), the Pico's boot2 (`boot2_w25q080.bin`, which the W25Q128JV answers as
  the Pico's W25Q16JV does: the same 35h, 01h, Quad Enable bit and EBh), and GPIO 0-29 all free, with `chipsharp check`
  refusing a constant pin above 29 for `Pin` and `Pin.Watch`; `-usb` has the console on the USB port, as `pico-usb`.
  `chipsharp setup -t rp2040-w25q128` installs what the Pico's does. A new example, `rp2040-w25q128-blink`, has its
  LED's pin as a setting (GPIO 25 until set). A program that does not use `Storage` builds to the Pico's bytes; every
  other board's images are unchanged. Run in rp2040js only, not yet on a real board (docs/targets/rp2040-w25q128.md).
- `pico-w`: `chipsharp check` refuses GPIO 23, 24, 25 and 29, the CYW43439 radio's power switch and SPI, for every
  function: `Pin`, `Watch`, `Adc`, `Pwm`, `PulseCounter`, the serial ports and the I2C and SPI buses. Each refusal
  says what the pin is (`GPIO 25 is the CYW43 radio's SPI chip select (WL_CS), not an LED: the Pico W's LED is on the
  radio.`). A program has GPIO 0-22 and 26-28; the analog inputs are 26-28. The Pico keeps all of GPIO 0-29. No image
  changes (docs/targets/pico.md, "The RP2040's pins").

#### The AVR, ARM and RISC-V boards

- `atmega328p-bare` and `atmega328p-bare-16mhz` (new): the Uno's ATmega328P on its own, an ATmega328P-PU on a breadboard
  with no bootloader, flashed through ISP (an Uno as ISP, or a USBASP). `atmega328p-bare` runs at 8 MHz from the chip's
  internal oscillator with the fuses as they come: the start-up sets the clock prescaler to 1 (the board's `"clock": {
  "source": "rc", "divider": 1 }`), undoing a new chip's divide-by-8. `atmega328p-bare-16mhz` runs from a 16 MHz crystal
  once `chipsharp fuses -t atmega328p-bare-16mhz` has written its fuses (the crystal, CKDIV8 off). Both have the whole
  32 KB, the Uno's pin numbers (the Uno's examples build for both as they are) and the console on USART0 (PD0, PD1)
  through a USB-UART adapter, at 115200 baud (111111 at 8 MHz, 3.5% slow). The ATmega328P runtime now takes the board's
  clock, 16 or 8 MHz, from its file; the Uno's and the Nano's programs build to the same images as before, byte for
  byte. Not yet tried on a real chip (docs/targets/atmega328p.md).
- `bluepill-usb` (new): the Blue Pill with its console on its own USB port. The program makes the STM32F103's USB a
  CDC serial port, a "USB Serial Device" that Windows 10 and 11 drive themselves (USB 1209:0001), so `Console.Write`,
  `Console.Read`, the failures' messages and `ConsolePort` need no USB-UART adapter, and USART1 (PA9, PA10) is the
  program's serial port 0 alone. A new driver of the chip's USB full-speed device peripheral (RM0008 chapter 23) under
  the CDC function the Pico and the RP2350-Zero share; it takes 5.1 KB of flash and 641 bytes of RAM. The start-up holds
  D+ low for 10 ms so the PC sees the board anew after each reset; the 1200-baud touch restarts the program; PA11 and
  PA12 are refused as pins (`chipsharp check`) and ignored by the runtime. Flashed through the ST-LINK as `bluepill`,
  with the same `chipsharp setup` tools. Many Blue Pills need R10 (PA12 to 3.3 V) changed to 1.5 kohm for every PC to
  see them: docs/targets/bluepill.md says how to check. New example `bluepill-usb-serial`. Every other board's images
  are the same, byte for byte. Not yet tried on a real board; in Renode, a smoke run only (docs/targets/bluepill.md,
  "The console on the USB port").
- `blackpill-f411-usb` and `weact-h743-usb` (new): the Black Pill and the WeAct MiniSTM32H743 with their console on
  their own USB-C port, a CDC serial port ("USB Serial Device", Windows' own driver), as `pico-usb` has it: no USB-UART
  adapter, USART1 left to `Uart` alone, PA11 and PA12 no pins of the program's. Both run on one new driver of Synopsys'
  DWC2 USB core, the STM32F411's OTG_FS and the STM32H743's second OTG core (`chipsharp_dwc2_usb.c`, from RM0383 and
  RM0433, checked against TinyUSB's); the H743's takes its 48 MHz from PLL3 on the crystal (ES0392 2.2.3 rules out the
  HSI48 with the CRS), turns the USB supply's detector on, and arms every empty IN packet as ES0392 2.25.7 says. The
  1200-baud touch restarts the program (both are flashed through the ST-LINK). Flashing and `chipsharp setup` are the
  base boards' (LLVM, probe-rs, the ST-LINK's driver; Renode with `--with-emulators`). Examples `blackpill-usb-serial`
  and `h743-usb-serial`; in Renode, its DWC2 model and USB host terminal enumerate the device, open the port and type
  into it. Not yet tried on a real board.
- `nrf52840-supermini-usb` (new): the nRF52840 SuperMini with its console on its own USB-C port, a CDC serial port
  ("USB Serial Device" on Windows 10 and 11, no driver to install), so no USB-UART adapter is needed; UARTE0 stays the
  program's serial port 0. The same chip, pins, bootloader and .uf2 as `nrf52840-supermini`. USB starts once VBUS is
  there, and a 1200-baud touch restarts the board into its UF2 bootloader (GPREGRET 0x57), so `chipsharp flash` copies
  the next program with no button press. The runtime drives the chip's USBD for the CDC function the Pico and the
  RP2350-Zero share, with Nordic's workarounds for anomalies 171, 187 and 199; the USB console takes about 5.5 KB of
  flash and 645 bytes of RAM. New example `nrf52840-usb-serial`. Every `nrf52840-supermini` program builds to the same
  .uf2 as before, byte for byte. Renode has no USB for the nRF52840, so only smoke runs there; not yet tried on a real
  board (docs/targets/nrf52840.md, "The console on USB").
- On the STM32H743 `Registers.Write` waits until what the program wrote to memory before it is there, and `Registers.Read`
  reads its register before anything the program reads after it: a program that fills a buffer and then starts a DMA. The
  Cortex-M7 may reorder the two by Arm's and ST's manuals, though nobody has seen it go wrong; a `dmb` instruction in each
  keeps the order, 8 bytes in all. The D-cache, which is off, is another matter. Other chips' programs do not change. New
  page: docs/hardware/registers.md, with an example of a DMA's buffer (and docs/targets/h743.md, with the sources).
- `ch32v003-core` (new): the small black CH32V003F4P6 core board with a USB-C port, sold without a maker's name on
  AliExpress and elsewhere. The same chip as `ch32v003-evt`, flashed the same way (wlink through a WCH-LinkE, on its
  `SWD`, `V`, `G` header), and every program builds to the same bytes for both. What differs is the board: no crystal,
  so PA1 and PA2 are a program's there; no LED a program can switch (its red LED is on PD1, the LinkE's wire); a button
  from PC0 to the supply, which `chipsharp check` and `build` warn of when a program drives PC0; USB-C for power only.
  From its silkscreen, Zephyr's file for it and Tod Kurt's notes, as no schematic is published; not yet tried on a
  real board (docs/targets/ch32v003.md, "The CH32V003 core board", says what to check with a multimeter).

### Simulators

- chipsim runs the RP2040 and the RP2350 (new), with no Node.js: `chipsim rp2040` (the Pico's chip), `chipsim rp2350`
  (the RP2350-Zero's; the Pico Plus 2's with `--psram`) and `chipsim two-chips` (two programs at once, wired together),
  each with the options of `tools/rp2040-sim/run.mjs`, `tools/rp2350-sim/run.mjs` and `tools/rp2040-sim/two-chips.mjs`,
  printing their lines to the same stream, writing the same files and ending with the same exit code. rp2040js 1.4.1 and
  rp2350js (at the commit `tools/rp2350-sim/setup.mjs` pins, with its fixes) are ported to C#, the Cortex-M0+ and the
  Cortex-M33 with its FPU among them (MIT; THIRD-PARTY-NOTICES.txt entries 21, 22 and 27). Every recorded run of the
  three (`tests/scenarios/rp2040`, `rp2350` and `two-chips`, 911 runs) prints the same in chipsim, byte for byte, and
  the RP2040, RP2350 and two-chip tests run chipsim; the Node versions stay, as the reference new runs are recorded
  from. The RP2350 boots through Raspberry Pi's own boot ROM (release A2's `bootrom-combined.bin`, 32 KB), which
  ChipSharp does not carry: `chipsharp setup -t rp2350-zero --with-emulators` fetches it (setup's `rp2350-bootrom`,
  pinned by its SHA-256), or `CHIPSHARP_RP2350_BOOTROM` names it. The Cortex-M33 core is shared
  (`src/ChipSharp.Simulators/CortexM`) with an ARMv7-M profile, beside Renode's STM32 peripheral models ported to C#,
  for the STM32 boards in chipsim to come; those boards still run in Renode (docs/hardware/simulator.md, "The RP2040 and
  RP2350 in chipsim"; docs/contributing/chipsim-rp2.md, chipsim-arm.md).
- chipsim runs the AVR chips (new), with no Node.js: `chipsim atmega328p` (the Uno, the Nano, the bare boards), `chipsim
  atmega32u4` (the Pro Micro, with its USB) and `chipsim attiny85` (the ATtiny85, the Digispark), with
  `tools/avr-sim/run.mjs`'s options and lines (`--chip attiny85` hands over, as run.mjs does). avr8js's CPU and
  peripherals are ported to C# (MIT, THIRD-PARTY-NOTICES.txt entry 20), its behaviours that differ from the silicon kept
  and listed (docs/contributing/chipsim-avr.md); attiny85.mjs's own Timer1, USI and console, and usb32u4.mjs, are ported
  too. All 354 recorded avr-sim runs print the same in chipsim (`tests/scenarios/avr`). `tools/avr-sim` stays.
- chipsim runs the AVR boards' real bootloaders (new): `--boot <bootloader.hex>` with SPM, BOOTRST, IVSEL, the
  receiver's 2-byte FIFO and the watchdog's reset as on the chip, and `--serial-tcp <port>` serving the serial port (the
  Pro Micro's USB console) on TCP, so `chipsharp flash --port socket://127.0.0.1:<port>` writes the simulated board.
  avr-serial wrote, read back and started a program through Optiboot, ATmegaBOOT and Caterina
  (`tests/scenarios/avr-boot`; docs/tools/avr-serial.md). Caterina's binary is in the repository (LUFA's licence,
  entry 25); Optiboot and ATmegaBOOT, GPL-2.0-or-later, are not: setup/tools.json has Arduino's AVR core 1.8.8 for them
  (the tool `arduino-avr-core`, pinned by the SHA-256 Arduino publishes), the AVR boards' emulator tool in place of
  Node.js: the AVR tests run chipsim, in process, and the recorded scenarios run as tests.
- chipsim's shared device layer has every part of `tools/rp2040-sim/devices`' catalog (new on chipsim): the sensors of
  packs A and D, the PN532, the W5500 with the PC's sockets, the ST7796 and ILI9488 TFTs, the SX1262, the HT16K33, the
  SSD1309 and SSD1327 OLEDs, the APA102, and `--tm1638`, each checked against its .mjs step by step
  (docs/hardware/simulator.md). chipsim's chips keep time, schedule, and read their pins through members a chip can
  override (nanoseconds, alarms, external pins), which the RP2 chips use too.
- chipsim's PFS154 is now one PDK14 chip of several: `Pdk14Chip` runs what a chip's model says (`Pdk14ChipModel`, one
  file a chip in `src/ChipSharp.Simulators/Pdk14/Models`: the PFS154's first): its program memory (2048, 1536 or 1280
  words; past it the words are blank), RAM, ILRC, factory trims, port A's push-pull pins, its I/O registers' addresses,
  TM3 or none, and ROP, which it runs at 0 only (a write of anything else stops the run). The PFS154 runs as before.
- `chipsim pfs172` (new): the PFS172's model (`Pdk14Models.Pfs172`): its register map, PA5 push-pull, ROP at 0x3d, the
  ILRC at about 56 kHz. Its pull-lows and ADC are registers only.
- `chipsim pfs122` (new): the PFS122's model (`Pdk14Models.Pfs122`), the PFS172's under its name.
- chipsim's Padauk chips run on one CPU with a decode table per core (`PdkCore`): PDK13 (13-bit words, 1K words, the
  PMS150C's), PDK14 (the PFS154's, as before) and PDK15 (15-bit words, 4K words, the PFS173's); each model says its
  core, whether it has port B, the pins its timers drive and the instructions it lacks. The tables were checked against
  SDCC's three Padauk assemblers, every form; every PDK14 run is as before, instruction by instruction.
- `chipsim pms150c` and `chipsim pfs173` (new): the PMS150C's model (PDK13, 64 bytes of RAM, no port B, TM2's PWM on
  PA3 or PA4) and the PFS173's (PDK15, 256 bytes, PB at 0x13, ROP at 0x67, the factory trims at 0xBED and 0xBEE; `xor
  io, a` stops the run there, as the chip may not have it). Their target files come with the chips. Not yet tried on a
  real board.
- chipsim's `--stack` (new): at the end of a run on a Padauk chip, how deep the program's stack went, from where the
  start-up put it to its deepest, and the worst the run shows with the interrupt on top, against the chip's RAM
  (docs/targets/pfs154.md, "Examples for the PFS154").
- chipsim's `--console <pin>[@<baud>]` (new): the text a program sends bit by bit on a pin, 8N1, read as a USB-UART
  adapter or easypdkprog's run mode reads it (the Padauk chips' console, `--console PA7`): its speed the one given or
  its first character's (a `U`, which, as easypdkprog does, it leaves out of the text), each line printed as
  `CONSOLE: ...`, and an error for bits more than 2% off the speed or a missing stop bit.
- `chipsim pms150g` and `--padauk pms150g` (new): the PMS150G's model (the PMS150C's, its ILRC at 57 kHz), and a
  PMS150G in the simulated programmer's socket, which answers with its id 0x639, keeps the program's words (`file=`
  holds what `chipsim pms150g` runs) and sends and takes them scrambled on the lines as the chip does; its write must
  come within 5 % of VDD 6.6 V and VPP 6.5 V (free-pdk's development table, which reports ~6.6 V works for its 7.0 V).
- `--padauk` (new): a Padauk chip in a programmer's socket, in programming mode, in the Pico and RP2350 simulators and
  in chipsim's ESP32, for checking a programmer's firmware end to end: the PFS154, PFS173, PFS172, PFS122, PMS150C,
  PMS154C, PMS171B, PMS152 and PMS133 (or an empty socket), each answering easypdkprog 1.3's key with its id, read,
  written (a word's bits only going from 1 to 0, an OTP chip's once) and, the flash chips, erased; the supplies worked
  out from the programmer's DAC or PWM outputs, and a write or erase at other voltages than the chip's refused with a
  line. Its measurement can feed the programmer's ADC or an ADS1115, so the firmware's regulation runs as on a board.
  PdkSharp's ESP32, Pico and RP2350-Zero firmware find every chip with it; not a model of the silicon beyond the
  protocol (docs/hardware/simulator.md, "A Padauk chip in a programmer's socket").
- tools/avr-sim's `--pin <pin>=ws2812|ws2812-classic|sk6812rgbw` (new): the RP simulators' WS2812 chain
  (tools/rp2040-sim/devices/ws2812-pin.mjs) on a pin of the Uno, the Nano, the Pro Micro (`--pin D6=ws2812`) or the
  ATtiny85 (`--chip attiny85 --pin PB1=ws2812`), watching its edges at the cycle avr8js makes them, so the AVRs' bit
  streams are decoded into colours and held to the datasheets' tables; the pin's own changes are not printed then.
- chipsim's `--pin <pin>=ws2812|ws2812-classic|sk6812rgbw`: the Pico and RP2350 simulators' WS2812 chain on a pin, in
  C#, with the same lines, so the ESP32s' bit streams are decoded and held to the datasheets' tables as the RP chips'
  are. A pin a device watches is not printed edge by edge, and a peripheral's edges are timed by the tick they were made
  for, not the end of the instruction during which they came.
- An ADS1115 and an MCP4822 on the Pico, RP2350 and AVR simulators' buses (new; tools/rp2040-sim/devices):
  `--i2c 0:0x48=ads1115`, a 16-bit converter whose inputs' voltages `--adc` gives by its address (`--adc
  0x48:A0=1.25V`, or from a time on), with its registers, single-shot and continuous conversions at the data rate's
  time and its six ranges; `--spi 0=mcp4822@17`, a two-channel DAC whose every write is a line (channel, code, gain, on
  or shut down). Checked with `Ads1115` and `Mcp4822` programs on the simulated Pico, RP2350-Zero and Uno
  (docs/hardware/simulator.md, "Buses in the simulator").
- `--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>` (new) in `tools/rp2040-sim`, `tools/rp2350-sim` and
  `tools/avr-sim`: a character LCD on pins of its own, with no backpack. It prints its rows, a byte lost because the
  display was busy, and a pulse shorter than the datasheet's (docs/hardware/simulator.md#pins-in-the-simulator).
- `--spi <bus>=sdcard@<chip select pin>=<disk image>` (new) in the same three: an SD card in its SPI mode over a file, which
  `SdCard`, `Fat` and `ExFat` run on (docs/hardware/simulator.md#buses-in-the-simulator).
- The Pico's and the RP2350's simulators' USB host reads the USB classes (new): the reports of a keyboard, a mouse and a
  gamepad, MIDI both ways, and the drive by the Bulk-Only Transport; `--usb-lights`, `--usb-midi`, `--usb-scsi`,
  `--usb-disk-read`, `--usb-disk-raw`, `--usb-disk-reset` and `--usb-control` (docs/hardware/simulator.md). In the Pico's,
  a `switch` compiled to a jump table works in an interrupt handler: rp2040js starts a handler with an odd PC.
- The simulators have the modem (new): `--serial 1=espat` in `tools/rp2040-sim`, whose connections are the PC's own sockets, to
  127.0.0.1 alone unless asked for more. `tools/avr-sim` has `--serial` for the Uno's port, with the same devices; such a run
  takes an interrupt one instruction after they are allowed again, as the chip does (docs/hardware/simulator.md).
- chipsim's ESP8266 keeps its flash with `--flash-file`, as its CH32V003 and ESP32-C3 do: the first run wrote nothing
  to the file and the next stopped with `the ESP8266 keeps nothing the simulator writes, for --flash-file.` Now each run
  writes the module's 4 MB to the file and the next starts from it, the image's own bytes taken from the image, so
  `examples/d1mini-storage` says `boot 1`, then `boot 2` (docs/hardware/simulator.md, "Storage in the simulators").

### Examples, docs and licences

- Wave 7, the AVR boards: `uno-` and `nano-pwm-fade` and `-storage`; `atmega328p-blink` and `-serial` (the bare chip,
  ISP wiring, 38400 baud so both clocks are within 0.2 %); `promicro-timer-blink`, `-adc-pwm`, `-lcd-clock`,
  `-spi-shift-register` and `-storage`; `attiny85-timer-blink`, `-adc-pwm`, `-i2c-lcd1602` (the chip only: it needs 7.0
  KB, over the Digispark's 5.9), `-spi-shift-register` and `-storage`; and `digispark-button`. READMEs for the Uno's
  first seven examples; uno-led-keys' address in decimal; the fuse steps marked optional; the ATtiny85 page no longer
  says its EEPROM is unused.
- Wave 7, the ESP32, ESP32-S3 and D1 Mini: `esp32-adc-pwm`, `esp32-spi-shift-register`, `esp32-storage`, and the
  ESP-IDF apps `esp32-wifi` and `esp32-ble-serial`; `esp32s3-adc-pwm`, `-spi-shift-register` and `-storage`;
  `d1mini-pwm-fade`, `-lcd-clock`, `-spi-shift-register` and `-storage`. The ESP32 storage examples boot twice from one
  flash file in Espressif's QEMU, the D1 Mini's once in chipsim. Every esp32s3-* README has a section for the ESP32-S3
  N16R8 board, and the ESP32, ESP32-CAM, ESP32-S3 and D1 Mini READMEs say `chipsharp flash` writes with ChipSharp's own
  esp-rom, esptool the fallback; README.md's esptool row says the same.
- Wave 7, the RP2040, RP2350, STM8S103 and CH32V003: `stm8-button`, `stm8-timer-blink`, `stm8-spi-shift-register`,
  `stm8-storage` (the EEPROM); `ch32v003-pwm-fade`, `ch32v003-spi-shift-register`, `ch32v003-storage`; `pico-storage` and
  `rp2350zero-storage` (a boot count kept with `Settings`); `rp2040-w25q128-usb-serial`. The 13 core pico examples have
  READMEs; every RP2040 and RP2350 README gives the chipsim command first, the Node simulators as the reference; the
  Padauk and STM8 READMEs flash with ChipSharp's own clients (easypdk-client, `chipsharp start`, stlink-swim). The Pico
  rows of docs/tools/samples-and-examples.md give what the build prints. `padauk-pwm-steps` was tried and dropped: it
  needs 89 of the PMS152's 80 bytes of RAM and 77 of the PMS150C's and PMS150G's 64.
- Wave 7, the ESP32-C3, C5 and C6: each gets `-adc-pwm` (a potentiometer sets an LED's brightness),
  `-spi-shift-register` (a 74HC595 counting on a 7-segment digit) and `-storage` (a boot count kept with `Settings` in
  the flash), each run in chipsim; `esp32c5mini-blink` blinks the ESP32-C5 Mini's own LED. Their READMEs now say
  `chipsharp flash` writes with ChipSharp's own flasher (`esp-rom`, `--flasher esptool` the fallback), no longer that the
  C3 and C6 SuperMinis are on order, and nine esp32c5-* READMEs have a section for the Mini.
- Wave 7, the ARM boards: `bluepill-`, `blackpill-` and `nrf52840-` each get `-adc-pwm` (a knob sets an LED's
  brightness), `-spi-shift-register` (a 74HC595 counts 0 to 9) and `-storage` (a boot count kept with Settings);
  `h743-adc-pwm`, `h743-lcd-clock`, `h743-storage`, and `nucleo-h743zi2-blink`. Each README is the board's checklist; the
  storage examples, the H743's three and the Black Pill's shift register run in Renode, the rest are built only there (no
  ADC, SPI or PWM model). The servo rows of docs/targets/bluepill.md, blackpill.md and nrf52840.md give what the build prints.
- New example `esp32c6-rgb-led`: the ESP32-C6 SuperMini's own WS2812 RGB LED (GPIO 8) cycles six colours through
  `Ws2812Pin` on the RMT; with two numbers changed, a 16-LED ring on GPIO 2 shows them turning. The ESP boards' files
  name their LEDs with sources (the S3-DevKitC-1's GPIO 38 on v1.1 and 48 on v1.0 from Espressif's user guide, the
  N16R8 clones' 48 from VCC-GND's YD-ESP32-S3), and the texts that still said ChipSharp had no driver for the ESP
  boards' WS2812s (the C6 SuperMini's file, `Ws2812`'s remarks, the ESP32-S3 page, the blink examples) are put right.
  Run in chipsim; not yet tried on a real board.
- No hex where a program is written or read: the examples give parts their addresses by name (`Lcd.Open(bus)`,
  `Mpu6050.Address`, `LcdAddress.Pcf8574` in the traffic lights' `Screen`), the MPU-6050 examples read and write their
  registers with `I2c.ReadByte`, `WriteByte` and `ReadRegisters`, the 7-segment tables name their segments (`A | B |
  C`), the simulator commands give I2C addresses in decimal (`--i2c 0:39=lcd1602`, which every simulator takes), and the
  programs print addresses in decimal ("No LCD answers at address 39: check its wiring."). The docs' and the XML docs'
  snippets use the names, the helpers, `params` calls and the ready-made buffers. Memory maps, USB ids and what the
  tools print keep the form those have.
- Licences: the TFT's and the SSD1306's set-up tables, which are Adafruit's values (Adafruit_ILI9341, Adafruit's ST7735
  and ST7789 library, Adafruit_SSD1306), now live in `TftSettings.cs` and `Ssd1306Settings.cs` with Adafruit's author and
  license lines, the upstream files and commits named, and THIRD-PARTY-NOTICES.txt has them as entries 16 to 18. No
  value changed: the images are byte-identical.

## 0.2.0 (2026-12-06)

**The chipsharp command**

- `chipsharp setup -t <board>` (new): installs the tools a board needs to build and flash (its target file's
  `"tools"`: LLVM, Zig, Espressif's LLVM, SDCC, avrdude, esptool, probe-rs, wlink, micronucleus, stm8flash,
  easypdkprog), each one ChipSharp does not find already, into `%LOCALAPPDATA%\ChipSharp\tools` (or `CHIPSHARP_TOOLS`,
  or `--tools-dir`), each tool in `<id>-<version>`. Every download over https, its SHA-256 checked before anything is
  unpacked (one that differs is deleted, and nothing is installed); installers are unpacked by 7-Zip, never run; no
  PATH change, no administrator. It names the drivers a board needs (a USB-serial chip's, the ST-LINK's, the
  WCH-LinkE's, the Digispark's libusb), which it does not install. `--check` only says where each tool is or that it
  is missing (exit code 1), and what the missing ones would download; `--all` sets up every board; `--with-emulators`
  adds Node.js, Espressif's QEMU and Renode. The tools and their hashes are listed in `setup/tools.json`
  (docs/tools/setup-tools.md); docs/tools/setup.md says the rest.
- Every place ChipSharp looks for a tool keeps its order (the `CHIPSHARP_*` variable, the PATH, the usual folders) and
  looks in the tools folder last, so a tool you installed yourself is still taken first.

## 0.1.0 (2026-12-06)

The first release on nuget.org: the `chipsharp` tool (`dotnet tool install -g ChipSharp`), and the
libraries a program references, `ChipSharp.Hardware` and `ChipSharp.Components`. It is an early version: only the Arduino Uno
has run every example on a real board, and the Arduino Nano most of its own. Every other board has run in simulators
and emulators only, so expect a first run on a real board to find things.

**The compiler**

- A C# program built with `dotnet build` is compiled ahead of time from its IL: the whole program, only the methods
  it uses, through ChipSharp's typed IR into LLVM IR (`llvm`) or C (`c`, compiled by SDCC or clang). No .NET runtime,
  VM or operating system on the chip: the program, a small runtime in C, and a heap when the program needs one.
- On every chip, a heap or not: numbers, `float` and `double` bit for bit as .NET, structs, enums, `ref`/`out`/`in`,
  arrays on the stack, spans, generics, static fields and constructors, text printed with no string made, `Math`,
  `TimeSpan`, `DateTime`, `try`/`finally`, and interrupts (the timer, pin and serial events).
- On a chip with a heap: classes, interfaces and virtual methods, delegates, lambdas and events, iterators, boxing,
  records, strings, `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>` and `Stack<T>` (.NET 10's own
  code), and a garbage collector.
- Exceptions: `throw` on every chip, and `try`/`catch` (filters, rethrow, nesting, `finally` on the way) on every chip
  with a heap, ChipSharp's own checks caught as the exceptions .NET throws there.
- `chipsharp check` says what does not compile yet, where, and what to write instead; it refuses what a chip cannot do
  (a `catch` without a heap, `double` on the SDCC chips) before the build.

**Chips and boards** (`chipsharp targets list`)

- Tested on a real board: the Arduino Uno (`uno`), all seven examples. Partly: the Arduino Nano (`nano`,
  `nano-old-bootloader`), most of its eight.
- In simulators and emulators, not yet tried on a real board: the Raspberry Pi Pico (`pico`, `pico-w`, `pico-usb`),
  the RP2350-Zero (`rp2350-zero`, `rp2350-zero-usb`), the Pro Micro (`promicro`), the ATtiny85 and the Digispark
  (`attiny85`, `digispark`), the ESP32-C5, ESP32-C6 and ESP32-C3 (`esp32c5-devkitc`, `esp32c6-supermini`,
  `esp32c3-supermini`), the ESP32 and ESP32-S3 (`esp32-devkitc`, `esp32s3-devkitc`), the ESP8266 (`d1-mini`), the
  CH32V003 (`ch32v003-evt`), the Blue Pill, the Black Pill, the WeAct H743 (`bluepill`, `blackpill-f411`,
  `weact-h743`), the nRF52840 SuperMini (`nrf52840-supermini`) and the STM8S103 (`stm8s103-board`).
- In ChipSharp's simulator only, with no board planned: the Padauk PFS154 (`pfs154-bare`).
- The PC: `host`, a small Windows x64 program, and `host-c`, through C; both checked against .NET.

**ChipSharp.Hardware**

- Pins with pulls, open-drain lines and pulses, delays, the timer and pin events, the clock, serial ports (the console
  and more), I2C, SPI, analog inputs, PWM, bit streams timed by the chip (WS2812 LEDs on the RP2040's and the RP2350's
  PIO). The console on the chip's own USB port on the Pico, the RP2350-Zero and the Pro Micro. `Wifi` (connect, and
  the address) runs on the PC only so far; a chip joins Wi-Fi through an ESP-AT module (`EspAt`, in the components).

**ChipSharp.Components**

- Displays: character LCDs, 7-segment displays, SSD1306 and SH1106, MAX7219, TM1637, ST7735, ST7789 and ILI9341,
  WS2812B and SK6812 LEDs.
- Sensors: BMP280 and BME280, MPU-6050, AHT20, SHT31, BH1750, INA219, ADS1115, AS5600, HC-SR04, DHT22 and DHT11,
  DS18B20 on 1-Wire, HX711.
- Clocks, memory and buses: DS1307 and DS3231, AT24C, W25Q flash, SD cards with a FAT file system, 74HC595 and
  74HC165, MCP3008, PCF8574, MCP23017, PCA9685.
- Input, motion and radio: a debounced button, a rotary encoder, a keypad, NEC infrared remotes, relays, a buzzer,
  servos, DC and stepper motors, step/direction drivers, GPS receivers, the RC522 RFID reader, the nRF24L01+ radio and
  ESP-AT Wi-Fi modems.

**The chipsharp command**

- `build` (an `.exe`, `.uf2`, `.bin`, `.hex` or `.elf`, and how much of the chip's flash and RAM it takes), `flash`
  (avrdude, a copy to the UF2 drive, esptool, wlink and minichlink, probe-rs, stm8flash, easypdkprog, micronucleus),
  `check`, `il`, `tir`, `targets list` and `targets show`; a build cache shared by parallel builds.
- `chipsharp --version` (new): the version, and the commit it was built from.
- An interpreter mode (`--engine interpreter`, `chipsharp run --live`) is experimental and frozen.

**Packages** (new)

- `ChipSharp` (the tool, with the target files, the runtimes' C and the library substitutes inside: no checkout of the
  repository is needed), `ChipSharp.Hardware` and `ChipSharp.Components`, one version for all three, with symbols
  and Source Link for the libraries. `tools\pack.ps1` packs and checks them; `tools\publish.ps1` and the Release
  workflow publish them (see docs/contributing/releasing.md).
