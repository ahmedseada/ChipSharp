# The AVR simulator in chipsim (W6e, AVR half)

tools/avr-sim (Node.js, avr8js) moves into chipsim (C#): the ATmega328P (Uno, Nano, the bare boards), the ATmega32U4 (Pro
Micro, with its USB device and a USB host) and the ATtiny85 (Digispark), with every device avr-sim has today. The Node
version stays until the tests switch to chipsim. This page is the contract the pieces are built against.

## Sources and licences

- **avr8js** (github.com/wokwi/avr8js), tag v0.21.1, commit `bee6f0a94e0e27786f6bc21aee3c775849fb50fd`, MIT
  ("Copyright (c) 2019-2025 Uri Shaked"): src/cpu and src/peripherals are ported to C#, file by file. Each ported file
  starts with avr8js's whole MIT text and a line "Ported to C# from avr8js (github.com/wokwi/avr8js) src/<path> at commit
  bee6f0a..., changed: ...". THIRD-PARTY-NOTICES.txt has the entry (20).
- **ChipSharp's own** (Apache-2.0): tools/avr-sim/run.mjs, usb32u4.mjs, attiny85.mjs, device-mode.mjs and
  tools/rp2040-sim (devices, profile). Their C# goes in files of their own, with no avr8js header.
- **ChipSharp's fixes to avr8js's behaviour** (SPM, BOOTRST, IVSEL, the receiver's FIFO) and to usb32u4's host
  (VBUSTI, endpoint 0's size, a stalled SET_CONTROL_LINE_STATE) go in files of their own, or in clearly marked blocks of
  ChipSharp's own files, never silently inside a ported file. Where the only place to hook a fix is inside ported code
  (the guard against avr8js's endless pin-update recursion in AvrGpio.cs; IVSEL's vector base in AvrCpu.cs's interrupt
  entry), it is a block marked "ChipSharp's own, not avr8js's", kept as small as it can be, and named in that file's
  "Changed:" line.

## Where things go

| Path | What | Origin |
|---|---|---|
| src/ChipSharp.Simulators/Avr/AvrCpu.cs | the CPU: data space, hooks, clock events, interrupts | avr8js cpu.ts, interrupt.ts |
| src/ChipSharp.Simulators/Avr/AvrGpioContract.cs | IAvrGpioPort, AvrPinOverrideMode | avr8js gpio.ts (part) |
| src/ChipSharp.Simulators/Avr/AvrInstruction.cs | one instruction, with its cycles | avr8js instruction.ts |
| src/ChipSharp.Simulators/Avr/Avr{Gpio,Timer,TimerAttiny,Clock,Watchdog,Eeprom,Usart,Spi,Twi,Adc}.cs | the peripherals and their configs | avr8js peripherals/*.ts |
| src/ChipSharp.Simulators/Avr/Atmega328pChip.cs, Atmega32u4Chip.cs, Attiny85Chip.cs | the chips: chipsim's SimulatedChip, wired as avr-sim wires them | run.mjs, attiny85.mjs |
| src/ChipSharp.Simulators/Avr/Usb32u4.cs | the ATmega32U4's USB device and the USB host | usb32u4.mjs |
| src/ChipSharp.Simulators/Devices/*.cs | the devices, for every chip (not AVR only) | tools/rp2040-sim/devices |

## Rules for every piece

- **Port, do not redesign.** The same names (PascalCase), the same order of operations, the same arithmetic, the same
  cycle counts: a program must run cycle for cycle as in tools/avr-sim, and print the same lines.
- **The CPU's API is AvrCpu.cs.** Peripherals take `(AvrCpu cpu, <Config> config[, long clockHz])` as avr8js's do; a
  config is a C# record with avr8js's fields; avr8js's default configs (portBConfig, timer0Config, ...) are static
  instances. A GPIO port implements IAvrGpioPort.
- **Output.** A chip prints exactly the lines tools/avr-sim prints, with its time stamps worked out from the cycles as
  run.mjs works them out, so that a test's expected text needs no change.
- **Devices are chip-neutral.** They hang on chipsim's buses (Devices/I2cBus.cs, SpiBus.cs), pins (GpioPort) and serial
  ports, and print what the JS device prints. The catalog's names and option syntax are tools/rp2040-sim/devices/
  catalog.mjs's. chipsharp-Cloud-2 reuses them for rp2040-sim and rp2350-sim.
- **Owner's rules:** no new tests and no test suites run (prove by building and running by hand); plain words; every
  fact cites its source; no hex literals in user-facing docs; Windows behaviour unchanged; small what/why commits.

## Where avr8js differs from the silicon (kept for now)

chipsim's AVR chips keep these behaviours of avr8js, so that a program runs as in tools/avr-sim and the tests move with
no change. Each differs from the chip; a later piece can fix them on purpose (and change the tests' expected text with
it). The chip's behaviour is the AVR Instruction Set Manual's (Microchip), and the datasheets'.

| What | avr8js (and chipsim, for now) | The chip |
|---|---|---|
| H (half carry) in ADD, ADC, SUB, SUBI, SBC, SBCI, CP, CPC, CPI, NEG | worked out from bit 0 | the carry (or borrow) out of bit 3 |
| H in SBIW | set as above | not changed (SBIW changes S, V, N, Z and C only) |
| V in NEG | never set | set when the result is 128 (the two's complement overflow) |
| Z in FMULSU | the opposite of the result's zero test | set when the 16-bit product is 0 |
| Z in SBC, SBCI, CPC | cleared when the difference is -256, though the result byte is 0 | kept when the result byte is 0, cleared otherwise |
| CBI | one cycle | two cycles, as SBI (AVRe: the ATmega328P, ATmega32U4 and ATtiny85); a pin toggled with SBI and CBI runs a little faster than on the chip |
| SLEEP | nothing (one cycle) | the sleep mode SMCR chooses; an interrupt wakes it |
| SPM, SPM Z+ | nothing (one cycle), unless `--boot` is given: then Avr/AvrSpm.cs, ChipSharp's own, does what the chip does | writes the page buffer, erases or writes a flash page, the CPU halted for a page in the NRWW section |
| BREAK | nothing (one cycle; run.mjs stops on it) | the same as a NOP unless on-chip debugging is on (OCDEN or JTAGEN programmed, no lock bits) |
| An unallocated opcode | nothing (one cycle) | not defined |
| Flash the .hex leaves empty | 0, a NOP (run.mjs's program memory starts at 0); with `--boot`, erased (all ones), run through to the bootloader | an erased word, all ones |
| The watchdog's time-out made shorter while one runs | the next check stays at the old time-out's (Optiboot's 16 ms reset comes up to about 250 ms late) | the new time-out counts from the watchdog's next reset (WDR) |

## How each piece is proven

- **The CPU:** a differential trace: the same .hex run in avr8js (tools/avr-sim's node_modules) and in AvrCpu with
  AvrInstruction, no peripherals, the PC, cycles, SREG, SP and the registers compared after every instruction, over
  millions of instructions of several real programs.
- **The peripherals and chips:** every avr-sim scenario (the tests' runs of run.mjs: program, options) run in both,
  the output compared line for line; any difference listed with its reason.
- **The bootloaders:** Optiboot, ATmegaBOOT and Caterina against ChipSharp's avr-serial flasher, in chipsim, with a
  serial port on TCP.

## Phases

| Phase | Worker | Piece | Files it owns | Depends on |
|---|---|---|---|---|
| 0 | lead | the CPU's API, this contract | AvrCpu.cs, AvrGpioContract.cs, this page | |
| 1 | W1 | the instructions; the differential trace | AvrInstruction.cs | phase 0 |
| 1 | W2 | the device layer (the catalog's parts, LCD on pins, WS2812 on a pin, the profiler) | Devices/*.cs | |
| 1 | W3 | GPIO, timers (and the ATtiny's), clock, watchdog, EEPROM | AvrGpio.cs ... AvrEeprom.cs | phase 0 |
| 2 | W1 | USART, SPI, TWI, ADC; then device-mode.mjs (the TWI and SPI as a bus's device, ChipSharp's own) | AvrUsart.cs ... AvrAdc.cs, AvrDeviceMode.cs | phase 1 |
| 2 | W2 | first, the shared layer chipsharp-Cloud-2 needs too: virtual time on SimulatedChip (nanoseconds, alarms with a "signal" flag, Print's time stamp), GpioPort's external-pin mode, a pin-level rule; the shared devices moved off Ticks and At. Then the ATmega328P chip, run.mjs's options and lines, device-mode, chipsim's AVR commands, the scenario comparison | SimulatedChip.cs, GpioPort.cs, Atmega328pChip.cs | phase 1; Cloud-2's interface spec |
| 2 | W3 | the ATmega32U4 and usb32u4, with the host's three fixes | Atmega32u4Chip.cs, Usb32u4.cs | phase 1 |
| 3 | W1 | the ATtiny85: attiny85.mjs's own Timer1 (it counts up to OCR1C, where avr8js's ATtinyTimer1 counts up and down in PWM mode) and its own USI, as ChipSharp's code; Timer0 is avr8js's AVRTimer. AvrTimerAttiny.cs (ported in phase 1) is not on avr-sim's path | Attiny85Chip.cs | phase 2 |
| 3 | W2 | SPM, BOOTRST, IVSEL, the receiver's FIFO; the bootloader scenarios; a serial port on TCP | their own files | phase 2 |
| 3 | W3 | every scenario compared (and the runs main's later tests add, recorded the same way); setup without Node for the AVR boards; docs; THIRD-PARTY-NOTICES entry 20 (avr8js) | | phase 2 |

Phase 3 also takes what main added to the Node simulators after phase 2 started (merged at `d59d05b`): pack D's devices
(air.mjs, light-heat.mjs, motion-fusion.mjs, pn532.mjs, air-serial.mjs: scd4x, sgp30, ens160, mlx90614, veml7700,
ltr390, mpu9250, bno055, pn532 on I2C and SPI) and the W5500 (w5500.mjs with pc-sockets.mjs, c81ed15: an SPI part,
with the catalog's quiet pins, whose chip-select edges run.mjs no longer prints) in the shared catalog (this plan's);
run.mjs's --serial 0=<device> on the AVR chips, reusing the serial devices chipsharp-Cloud-2 writes once in the shared layer (Devices/Serial*.cs and
Espat*.cs: serial-devices.mjs's, dfplayer, tmc2209, modbus-unit, pms5003, mhz19, espat; Cloud-2's, not this plan's),
and with it the chip's interrupt delay (one instruction after SEI or RETI before an interrupt, ATmega328P datasheet 6.7), which run.mjs applies only when --serial is given; and the usage text that
changed with them, so the recorded scenarios that print it are recorded again from run.mjs as main has it.

Devices the phase-1 device worker does not finish (and pack A's 17 I2C parts, which reached main after it started) are
given to a later worker or to chipsharp-Cloud-2, one owner each.

## SPI frames wider than 8 bits (planned)

ChipSharp will support SPI frames of other widths (9 bits for 3-wire displays, 16 for whole words), and buses.mjs will
hand a device the whole frame (Chipsharp-Remote's r/spi-frame-bits). When that Node change reaches main, the shared
layer follows it: ISpiDevice gets a Transfer that carries the frame's bits and its width, with a default that calls
today's 8-bit Transfer for an 8-bit frame and does for a wider one what buses.mjs then does for a device that takes bytes;
SpiBus passes the width the chip's controller sets. Every 8-bit device and every output stays byte for byte as it is (the
AVR's SPI is 8 bits only; the RP2 chips' controllers set the width).

## PNG files

A device that writes a picture (an e-paper or OLED display's --i2c or --spi file) writes it as a PNG. chipsim's PNG has
the same header (IHDR) and the same pixels as the Node simulators' picture.mjs writes, but other compressed bytes:
.NET's deflate is not Node's zlib, and chipsim keeps its Optimal compression. So a scenario, a check or a test compares
a PNG by its decoded content, the header and every pixel, never by its bytes (the coordinator's ruling).

## Known differences (phases 2 and 3)

- `--wave` and `--loop` on chipsim's other chips now place their edges as tools/rp2040-sim's pin-waves.mjs does: each
  edge rounded to a whole nanosecond, then to a tick, a half up, at least one tick ahead. Before, each edge was the
  start plus the edge's time in ticks, a half to even. At a frequency whose half period is a whole number of ticks
  (every one the tests and scenarios use) nothing moves; at another (1234 Hz, 12345 Hz) about one edge in 300 comes a
  tick (62.5 ns) earlier or later than it did. Kept: the coordinator's ruling (a).
- The MPU-6050 rounds a reading exactly halfway up, as mpu6050.mjs's Math.round does, on every chipsim chip.
- `--clock` keeps a fraction (16000000.5) on every AVR chip, as run.mjs and attiny85.mjs do: the clock is a double in
  AvrClock, AvrUsart, AvrTwi, AvrSpi, Usb32u4 and the --boot model, as avr8js's is a JavaScript number.
- An option value with a newline at its end is read as the .mjs reads it (the newline part of the value, so mostly
  refused), on every chip: the AVR commands' patterns and the Devices/ parsers end in `\z`. The SPI parts' and the AVR's
  --lcd patterns still let `.` take a carriage return or a Unicode line separator, which JavaScript's `.` does not.
- The error messages of --i2c and --spi on chipsim's other chips list every catalog part now, as catalog.mjs's lists do;
  the substrings chipsim's tests compare are kept.
- The OLEDs read their text back with Devices/Font5x7Copy.cs, a byte-for-byte copy of ChipSharp.Components' Font5x7
  table, not a reference to ChipSharp.Components: chipsim and the CLI then ship no library of the programs, and the tests,
  which see both assemblies, keep one public Font5x7. Change both tables together.
- A Caterina run exits 3: Caterina stalls SET_CONTROL_LINE_STATE, and Usb32u4's third fix opens the port all the same
  (as a PC's driver does) but still counts the stall as an error, as usb32u4.mjs counts every stall. Kept (the
  coordinator's ruling): chipsim and the Node simulators print the same, and usb32u4.mjs has no third fix to change with
  it (the bootloader scenarios run in chipsim only).

## The bootloader model's known gaps (`--boot`)

Found by the phase-3 review; none shows in the three bootloaders' runs, which rewrite what they need at once:

- The start-up after a reset holds the chip 14 CK and 65 ms; as the ATmega328P datasheet's 9.2.1 and Table 9-4 read,
  the oscillator's 16K CK may add to it (about 1 ms at 16 MHz).
- IVCE is not cleared by the hardware 4 cycles after it is written, and interrupts are not held off in the timed
  sequence.
- SIGRD with Z at 1 (the RC calibration byte) reads all ones; the 32U4's extended fuse reads with its unused bits as
  0, where the chip reads them as 1; the SPM-ready interrupt (SPMIE) is not modelled.
- After a watchdog reset WDTCSR's prescaler and WDIE keep the program's values (the chip clears them, WDE set).
- A watchdog reset on a tick where the PC was already 0 and WDRF was never cleared is taken for the program's own jump.
- The PC's bytes still waiting when the chip resets (--reset, the watchdog) arrive after the reset, where on a board
  they would be lost during it.
- --serial-record's file is written when the run ends: a run stopped from outside (Ctrl+C) loses the session.

## Phase 3: what was done, what is left

Done: the ATtiny85 (`chipsim attiny85`, attiny85.mjs's own Timer1, USI and console; `--chip attiny85` through the ATmega
commands hands over to it); `--boot` with SPM, BOOTRST, IVSEL (a marked block in AvrCpu.cs), the receiver's 2-byte
FIFO, the 328P's watchdog and resets that go on, all only with `--boot`; the serial port on TCP (`--serial-tcp`, with
record and replay) and the 32U4's USB console on it with the 1200-baud touch; Optiboot, ATmegaBOOT and Caterina flashed
through by avr-serial (tests/scenarios/avr-boot; the two GPL bootloaders read from setup's arduino-avr-core or a folder
given, never committed); pack D, the W5500 with quiet pins, pack E2 and pack E in the shared catalog; main's run.mjs
changes on the AVR chips (the quiet chip selects, --tm1638); scenario 0266 recorded again at main's run.mjs; setup's
tool `arduino-avr-core` (Arduino's AVR core 1.8.8, pinned) for the GPL bootloaders; the AVR commands' output in UTF-8
on every system, as Node writes it.

After phase 3: the ATmega chips' fractional --clock; SimulatedChip.RunsTickEvents, false on the AVR chips, so a shared
device's use of SimulatedChip.At throws at once there instead of queueing an event their loop never runs.

Left: run.mjs's `--serial 0=<device>` and its interrupt delay, once chipsharp-Cloud-2's serial devices are in main; the
SPI frame width (above), once its Node change lands; the tests moved from tools/avr-sim to chipsim (the test agent's),
and with them targets/arch/avr.json's emulators' tool from node to arduino-avr-core and the setup tests that name node
(SetupTargetToolsTests, SetupCommandTests): setup reaches a tool only through a board's list, so until then nothing
installs arduino-avr-core and the bootloader scenarios take the folder of the GPL bootloaders from their runner.
