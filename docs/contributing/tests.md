# Tests

While working, run the tests the change needs; before merging into a `main` that has moved since the branch left it,
run them all:

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\test.ps1          # the tests the changes need, and the smoke tests
powershell -ExecutionPolicy Bypass -File .\tools\test.ps1 -Full    # every test
```

`tools\test.ps1` builds ChipSharp (Release), picks the tests and runs them with `dotnet test`, showing a line for each as
it ends (`PASS` with its time, `FAIL` with the message, `SKIP`, `HANG`) and the counts at the end; its exit code is the
tests' (0, 1 when a test failed, 3 when one hung) or the build's. It prints what it picked and the `dotnet test` it runs.

- **`-Changed`** (the default): the files changed since the branch left `main` (committed or not; `-Base origin/main`
  for another base), each mapped to the tests it needs by the table in `tools\test-map.json`, and the smoke tests (the
  hardware contract, the targets and chips, the parts' registry, a few PC programs and the map's own checks: under a
  minute). A chip's runtime runs that chip's tests everywhere, an example its tests, a target file its chip's, a test
  file its group and the groups that use what it declares; what every program goes through (the frontend, the IR, the
  library, the hardware API, the build, the targets, the llvm code generator, the PC's toolchain and runtime, the
  tests' shared helpers) runs every test, and so does a file no rule names; a document runs the smoke tests only.
  `-Explain` shows how each file maps, and the commands, without running anything.
- **`-Area esp32c5,sdcc`**: the tests whose group or name contains one of the texts (the same as
  `$env:CHIPSHARP_FILTER = "esp32c5|sdcc"`).
- **`-Full`**: every test.
- `--list`: the tests it would run, one a line, and how many (nothing built or run).
- `--progress`: a live line with a bar, the share done, tests a second, the time left, the counts so far and the test
  running longest (in place on a terminal, a line a minute when redirected).
- `--failures-only`: only the `FAIL`, `HANG` and `SKIP` lines and the summary.
- `--failures-file test-output/fails.txt`: the header, the `FAIL` and `HANG` lines and the summary also go to the file as
  they happen (`test-output\` is where the runs write, `dotnet test`'s own output too; git ignores it).
- `$env:CHIPSHARP_TIMEOUT = 300`: a test still running after that many seconds (900 by default here) is a `HANG` line,
  and the run stops.

Every test has a group: the folder of `tests\ChipSharp.Tests` it is in (`Esp32c5`, `Conformance`, `Backends`, `Sdcc`,
`Lowering`, ...; `Targets` and `Components` for the few at its top), which the lines write first in lower case, then
what the test checks and a theory case's values: `esp32c5: Each program prints over UART0 what dotnet prints
("Square")`. `CHIPSHARP_FILTER` keeps a test whose name or class contains one of its texts, ignoring case: `esp32c5`
keeps the esp32c5 group and every test on the ESP32-C5 elsewhere (the conformance and backend cases on
`esp32c5-devkitc`, chipsim's ESP32-C5), `sdcc` the SDCC group and every test that names SDCC, `il:` the il group alone.
Plain `dotnet test` honours the same variables (`$env:CHIPSHARP_FILTER = "esp32c5"; dotnet test -c Release
--no-build`), and each test has its group as the trait `Group` (`dotnet test --filter Group=avr`). A test in a new
folder, a new project, example, target, chip or sample, or a test class the table names taken away, fails the runner's
tests until `tools\test-map.json` knows it.

Every test, without the script:

```powershell
dotnet build -c Release
dotnet test -c Release --no-build
```

The 7,059 tests (the runner's count; all of them took about 8 minutes on 16 processors, the build cache warm, when they
were 4,962; the smoke tests about 20 seconds, one chip's, `-Area esp32c5`, about 2 minutes) check each stage on its own (reading IL, the
whole-program pass, TIR, the LLVM code, linking, the `.uf2` and the `.hex`), then compile C# programs and run them: on
the PC, on the simulated Pico and on the simulated Uno, comparing what they print, byte for byte, with what .NET prints
for the same program; the library code (collections, `StringBuilder`, sorting, `TimeSpan`, `DateTime` and its formats)
runs next to .NET's own on thousands of random operations, and the math functions on hundreds of thousands of values,
computed both with the PC's float hardware and in software as the Pico computes them. The PC tests need LLVM; the Pico
tests also need Node.js and `npm ci` in `tools\rp2040-sim` (the Uno's, Zig and `npm ci` in `tools\avr-sim`; the ESP32's
and the ESP32-S3's, Espressif's LLVM, and Espressif's QEMU for those that run in it), and are skipped, saying why,
without them. The example projects are built with `dotnet build` and `chipsharp build` and run in the simulators, with
what their circuits would give them: the traffic lights with the button pressed, the clocks with a simulated LCD and
DS1307, the servo with a knob turned; and their Wokwi circuits are checked, wire by wire.
`chipsharp flash` runs no real tool in the tests: avrdude, easypdkprog, stm8flash, esptool, wlink and minichlink are
batch files that keep the command line they were given and print what the real ones print (their failures included),
the serial ports, ST-LINKs and WCH-LinkEs are records as the registry would give them, the answers to the Easy PDK
programmer's version request are bytes a stand-in gives (no port is opened), and the Pico's drive a folder.
The SDCC chips' tests build hand-written C and assembly for the PFS154 and the STM8S103 with SDCC (skipped without it)
and compare the `.hex` and the memory report with SDCC's own map; the PFS154's runtime tests build C# for it and run it
in `chipsim` (a blink, a button, the timer event, PWM, the clock). The hardware contract's tests keep its header, its
C# list, the frontend and every chip runtime in step; the conformance suite runs the same C# programs on every chip's
simulator (the Pico's, the Uno's, the ESP32-C5's, the CH32V003's, the ESP32's, the ESP32-S3's, the PFS154's and the
STM8S103's, and its console's cases on the ESP32 and the ESP32-S3 in Espressif's QEMU too); the chip
descriptions' tests read them and the RP2040's SVD, compile the headers made from them with SDCC and clang, and fail
when the kept ones are out of date (`CHIPSHARP_REGENERATE=1` writes them). On `chipsim`, every form of every
instruction SDCC's assemblers encode is decoded to its length (and the STM8's to its listed cycles), the flags of each
core's ALU are checked an instruction at a time, and C programs run: the arithmetic of every width through SDCC's
helpers (each result compared with C's), the timers' interrupts and PWM to the microsecond, inputs on a timeline, UART1
both ways, and the ways a run stops. The C code generator's tests run every sample, and programs of every operation on
the values where C and C# part ways, through `host-c` and `host` against C#, and compile and link the C for both chips
with SDCC. The backend conformance suite runs every program of every corpus through every backend, on the PC, on
both simulated SDCC chips (see [PFS154 and STM8S103](../targets/pfs154-stm8s103.md)), on the simulated
ESP32-C5, on the simulated CH32V003 (see [What runs on the CH32V003](../targets/ch32v003.md#what-runs-on-the-ch32v003)) and on the ESP32 and
the ESP32-S3, simulated and in Espressif's QEMU (see [What runs on the ESP32 and the
ESP32-S3](../targets/esp32-esp32s3.md#what-runs-on-the-esp32-and-the-esp32-s3)), and measures what narrowing saves on the SDCC chips.
The SDCC chips' float routines are checked against .NET on the PC, a million random values for each, and on the
simulated STM8 in chipsim and in uCsim (see [Floats on the two chips](../targets/pfs154-stm8s103.md#floats-on-the-two-chips)).

The simulator, rp2040js 1.4.1, has one known fault: it sets the overflow flag of `SBCS` wrong when the borrow takes the
subtrahend to 0x80000000, so a comparison of extreme `long` values, such as `long.MaxValue` with `long.MinValue`, gives
the wrong answer on the simulated Pico only (a real RP2040 and the PC are right). The Pico tests leave those values to
the PC tests.

The Uno's, avr8js 0.21.1, ends a fast PWM pulse one count of its timer early (at OCR, where the ATmega328P ends it at
OCR + 1), and moves a timer's edge by a clock cycle when the program reads the timer at its count; the Uno's PWM tests
allow for both. Its TWI takes no time on the bus: the I2C transfers' timing is the program's own.

The AVR tests still run `tools/avr-sim`. chipsim runs the same programs in .NET (`chipsim atmega328p`, `atmega32u4`,
`attiny85`: [The AVR chips in chipsim](../hardware/simulator.md#the-avr-chips-in-chipsim)) and keeps avr8js's ways, the
two above among them, so that the tests can move to it with no change to their expected text
([The AVR simulator in chipsim](chipsim-avr.md)). `tests/scenarios/avr` holds every run of `run.mjs` the tests made
(354), with what it printed, and each prints the same in chipsim; `tests/scenarios/avr-boot` holds four flashes
through the real bootloaders, recorded from chipsim and `chipsharp flash` and played back (each folder's `README.md`
says how). The two GPL bootloaders are not in the repository: `chipsharp setup -t uno --with-emulators` installs them
with Arduino's AVR core (setup/tools.json's tool `arduino-avr-core`), and a scenario without them is skipped, saying
which file it needs (`Avr/AvrScenarioTests` and `Avr/AvrBootScenarioTests` run the two folders).

## Espressif's QEMU: the ESP32 and the ESP32-S3

The Xtensa chips' CPU, ROM, boot and UARTs are checked in a simulator ChipSharp did not write: Espressif's QEMU
(`qemu-system-xtensa`, machines `esp32` and `esp32s3`, with the chips' ROM images; `CHIPSHARP_ESP_QEMU`, the PATH or
`D:\Tools\esp-qemu\qemu\bin`), run by `tests/ChipSharp.Tests/Qemu/EspQemu.cs` (`-Area qemu` runs its tests and every
test that runs in it). The tests' own programs are C built with esp-clang (`CHIPSHARP_ESP_CLANG` or
`D:\Tools\esp-clang\esp-clang\bin`); without QEMU or esp-clang they are skipped, saying why.

- **Loading.** An ELF whose segments are all in the chip's RAM QEMU loads itself (`-kernel`: no ROM, the CPU starts at
  the entry with the reset state, a1 not set), which is quick; anything else is a flash image the chip's ROM boots: a
  full one (2, 4, 8 or 16 MB, as `esptool merge-bin` makes it) or an ESP image, which the runner puts at the ROM's boot
  offset (0x1000, 0x0). QEMU ships no ESP-IDF bootloader, so `Name.rom.bin` is what boots there on its own; `Name.bin`
  boots behind the prebuilt ESP-IDF bootloaders the image tests bring (see [The two images and the
  boot](../targets/esp32-esp32s3.md#the-two-images-and-the-boot)).
- **The console.** The three UARTs are sockets both ways (bytes sent reach the receiver at their simulated time); a
  breakpoint at the ELF's entry marks where the program's output starts, what UART0 said before being the ROM's
  (`rst:0x1 (POWERON_RESET),boot:0x12 ...`, `entry 0x...`). QEMU sends a byte at once, whatever the baud rate. The S3's
  USB Serial/JTAG is a stub that reads 0 there: the S3's console writes UART0 too, and its USB half, finding no host,
  drops its bytes after 50 ms.
- **The stops**, as the hardware contract has them, through QEMU's gdbstub: breakpoints at the WAITIs of
  `chipsharp_halt` (found by decoding it, and what it calls, CALLn or L32R and CALLXn) end the run as finished when
  nothing can wake the CPU there: the WAITI masks the interrupts (level 5 or more), INTENABLE is 0, or, events running
  on, the CPUs sleep there with no timer set; at the BREAKs of `chipsharp_halt_failure` as failed when PS.INTLEVEL is
  below the debug level 6 (a BREAK at level 15 is passed over, on the chip as in QEMU, and the runner says so); a reset
  (a watchdog, `RTC_CNTL` SW_SYS_RST) ends QEMU (`-no-reboot`).
- **Time.** `-icount shift=2,align=off,sleep=off`: 4 ns of QEMU's time an instruction, the same instructions every
  run; a CPU in WAITI skips to its next timer, and with none the run ends at once (asleep for good). The limit is
  simulated time from the entry (QMP's instruction count, read every 20 ms), and a wall clock limit (3 minutes) stands
  behind it. The S3's QEMU runs its APP CPU from reset, which would count in that time: the runner parks it in a WAITI.
  Loops that read registers are slow under `-icount` (the ESP32's ROM spends about 300 ms of QEMU's time on its way to
  the program, 75 million instructions at shift 2, some 10 s): its flash boots are run at shift 6.
- **What QEMU does not model** (the cases that need it run in chipsim's Xtensa core): GPIO (only the strapping
  register: a pin driven reads 0 and its level is seen nowhere), the IO MUX, the ADCs and touch, RMT, PCNT, I2S, the RTC
  watchdog; on the S3 also I2C, SPI2/3, LEDC, MCPWM, USB (reads 0, writes dropped). It models the CPUs, the ROMs, the
  flash and its cache, eFuses, the interrupt matrix, the timer groups and their watchdogs, RTC_CNTL, the UARTs, the
  crypto blocks, TWAI and SD/MMC; on the ESP32 the FRC timers, I2C (a TMP105 at address 72), SPI and LEDC's registers, on the
  S3 SYSTIMER and GDMA. Neither chip's SRAM buses alias in QEMU as they do on the chips. `QemuModelTests` checks the list.
- **In the suites**: the conformance adapters `esp32-devkitc` and `esp32s3-devkitc` run the console's cases in QEMU
  (the pin cases are chipsim's), and the backend conformance suite runs the corpus on both boards in QEMU, the console
  on UART0, each built as `chipsharp build` builds it with its runtime's own console (the S3's writes UART0 too: [The
  ESP32-S3's runtime](../targets/esp32s3.md#the-esp32-s3s-runtime)), keeping the `.elf` next to the images for the runner's entry and stops
  (`XtensaBuild.QemuSink`, the tests' own console on UART0, is for a runtime without one). Samples built from C# with
  the xtensa runtime and the chip's run there from reset to the runtime's halt, and print what .NET prints. The image
  tests boot ESP-IDF's bootloader and app through the same runner, without
  an ELF, until UART0 says what they wait for.

## OpenThread's simulated radio: Thread

The Thread code that every chip shares (`chipsharp_thread.c`, and `chipsharp_thread_openthread.c`, which calls OpenThread)
runs on OpenThread itself in `tests/ChipSharp.Tests/OpenThread`, group `openthread:`. OpenThread has a simulated platform:
each board is a program, and the radio between them is UDP on the computer's own loopback. The tests build two boards from
`node.c` with the OpenThread that ESP-IDF brings, one that can lead and route and one for end devices only, and give them
commands: make a network, join by credentials and by code, send and receive, cut the power, forget.

- **Where**: Linux only, OpenThread's simulated radio needs a POSIX system. They need ESP-IDF, CMake and Ninja, found as an
  ESP-IDF build finds them (`chipsharp setup -t esp32s3-devkitc --with-wifi`, or `CHIPSHARP_ESP_IDF`), and a C and a C++
  compiler (`cc`, `c++`). Without one of them they are skipped, saying why.
- **The first run builds OpenThread**, under a minute on 4 processors, into a folder of its own in the temp folder; nothing
  is written into ESP-IDF. Later runs use it again.
- **What they show**: OpenThread's own rules, keys and times with ChipSharp's calls, and a program and OpenThread running
  side by side with a lock, as on a chip. **What they do not**: a real radio, a chip's flash and memory, or its ESP-IDF glue.

## Two boards on one air: Thread on the nRF52840

`Nrf52840ThreadRenodeTests` and `Nrf52840ThreadExampleTests` run the nRF52840's own images in Renode, two boards on its
802.15.4 medium. They need Renode and OpenThread's sources (`chipsharp setup -t nrf52840-supermini --with-emulators`), and are
skipped without them, saying why. Renode's radio, timer and PPI models did not send such a frame to its end, so changed copies
of the three are in `Renode/Models`, which Renode compiles when it loads them; each file's head says what was changed.

## Measurements

The size tables in `docs/components` come from one command, with 35 short programs beside it (not in the solution, so
builds and tests don't grow): `dotnet run -c Release tools/size-tables/measure.cs [tables] [--boards uno,pico]`. It
measures whole tables, never single rows; all of them take 869 builds, 3.5 to 7 minutes. `SizeTableTests` hold the pages
to it: every program compiles for its boards, and one row of each table, named by the `held` lines at the start of its
programs, takes on the Uno and the Pico what the page says, within 5 %. When one is off, measure its whole table again.

The test project is also a command that measures every program of the corpora, and every example on its own chip, on
the PC, the Pico, the Uno, the STM8S103, the ESP32-C5 and the CH32V003, as `chipsharp build` builds them (each target's
flags as they are), for an engine (`native`, `interpreter`; the hybrid is not built). It does not measure the ESP32 and
the ESP32-S3 yet: their sizes are in [What runs on the ESP32 and the ESP32-S3](../targets/esp32-esp32s3.md#what-runs-on-the-esp32-and-the-esp32-s3).

```powershell
dotnet build -c Release
dotnet tests\ChipSharp.Tests\bin\Release\net10.0\ChipSharp.Tests.dll measure [--engines native,interpreter,hybrid]
    [--chips host,pico,uno,stm8,esp32c5,ch32v003] [--programs <regex>] [--jobs <n>] [--out <folder>] [--with <csv>]
```

It writes `measurements\` (git ignores it): `measurements.csv`, a row for each program, chip and engine: the flash
(the program's code, constants and data, the runtime, an engine's VM and bytecode, read from the linker's map), the
RAM (the variables, and the stack's deepest point in the run), and the CPU cycles of the simulated run (rp2040js,
avr8js and chipsim each count them: the same every run), from `chipsharp_entry` to the end, the start-up left out, the
runtime's waits for the console, the buses and delays counted apart from the computing; `methods.csv`, the functions
that took the most; and `summary.md`, the tables, with an engine's against native: from which size of program its build
is the smaller, what too big natively fits with it, its slowdown and its RAM cost. A program too big for a chip is
linked with more memory to be measured. The native numbers of today are in
[tests/ChipSharp.Tests/Measurements/baseline-native.md](../../tests/ChipSharp.Tests/Measurements/baseline-native.md), and the
interpreter's against them in
[tests/ChipSharp.Tests/Measurements/baseline-interpreter.md](../../tests/ChipSharp.Tests/Measurements/baseline-interpreter.md)
(see [Interpreter mode](../tools/interpreter-mode.md)).
