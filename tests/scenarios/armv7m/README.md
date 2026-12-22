# Renode's runs on the Blue Pill and the Black Pill

Renode 1.17.1's runs of ChipSharp programs on the Blue Pill (the STM32F103C8) and the Black Pill (the STM32F411CE, which
Renode runs on its STM32F412 platform), on ChipSharp's platforms, overlays and watches
(tests/ChipSharp.Tests/Renode/RenodeMachine.cs, RenodeRun.cs, RenodeScript.cs), so that chipsim's ARMv7-M chips can be
compared with Renode run for run ([chipsim's ARMv7-M chips](../../../docs/contributing/chipsim-arm.md)). 67 runs: 34 on
the Blue Pill (32 for the board `bluepill`, 2 for `bluepill-usb`), 33 on the Black Pill (31 for `blackpill-f411`, 2 for
`blackpill-f411-usb`). Recorded on Linux on 2026-12-22, ChipSharp at commit ba6b5f5e; each run twice, and both times
byte-identical.

## The runs

- 0001 to 0021, every program tests/ChipSharp.Tests/Renode runs on the two boards, with the test's time and inputs:
  - the board's eight examples each (examples/bluepill-* and examples/blackpill-*: blink, button, timer-blink, serial,
    traffic-light, classes, servo, lcd-clock), as BluePillRenodeTests and BlackPillRenodeTests run them: the button
    pressed, the commands typed, the traffic light's green cut short;
  - examples/bluepill-blink built for `bluepill-usb` (BluePillUsbRenodeTests), and examples/bluepill-usb-serial, which no
    test runs in Renode, for 1600 ms with nothing typed: Renode's STM32F103 has no USB device, so it waits for the port
    for ever;
  - `StorageFat` on the Blue Pill (StorageBlocksRenodeTests: a FAT volume in the storage area, through the overlay's
    model of the flash interface);
  - examples/blackpill-usb-serial and the `Echo` program on the Black Pill's USB port (BlackPillUsbRenodeTests), the USB
    host terminal typing.
- 0022 to 0067, the conformance suite's cases on the two boards (tests/ChipSharp.Tests/Conformance, the adapters
  `RenodeChipSimulator.BluePill` and `BlackPill`), 23 on each, in the suite's order: the pins (outputs, an input, the
  pull-up, no pull, the pull-down, the pin event), the time (the delays, the timer event, After, the clock), the console
  and the serial port (Console.Write, Console.Read, both ways at 9600 baud, the UART event), ConsolePort (the echo of
  every byte value, two failures), PWM (the pulses, a failure), a failure's message, the stack buffers' two programs, and
  Storage.

The suite's other cases are not here, as they are skipped on these adapters: I2C, SPI and the analog input (the
machines' gaps, `RenodeMachine.Gaps`), the DAC, the pulse counter and the serial port's speed detection (the targets have
none). Nor are the tests whose runs are not RenodeRun's: Stm32DeviceModeRenodeTests (tools/stm32-sim/device-mode.mjs puts
ChipSharp's own I2C and SPI models in place of Renode's), BluePillCanRenodeTests and PinPullLinkTests (built, not run).

## The files

- `scenarios.jsonl`: one run a line:
  - `id`; `board`, ChipSharp's target the program is built for; `machine`, the Renode machine (`bluepill`, its copy
    named `bluepill-usb`, `blackpill-f411`, `blackpill-f411-usb`: RenodeMachine's BluePill, BluePill with the target
    bluepill-usb, BlackPill, BlackPillUsb);
  - `program`, a file of `programs/` (the .elf Renode loads, named by its SHA-256); `source`, where its C# is (an
    example's folder, or `sources/<name>/Program.cs`); `test`, the test that runs it (its class and method);
  - `ms`, the simulated time; `inputs`, the pins driven from outside (`pin`, by ChipSharp's numbering, port times 16
    plus the bit; `level`; `at`, in milliseconds); `sends`, the bytes a serial port receives (`port`, `at`, `bytes`, a
    file of `inputs/`, and `text`, the same bytes when they are plain text);
  - `renode`: `platform` and `script`, files of `machines/`, and `monitor`, every command the run gave Renode's monitor,
    in order, with `{platform}`, `{program}`, `{script}` and `{terminal0}` (the port of serial port 0's socket terminal)
    in place of the run's own paths and port;
  - `expected`: the files below; `exit`, how the run ended (RenodeRun's RenodeStop): `Finished` (the core in
    chipsharp_halt), `Failed` (in chipsharp_unhandled_exception or chipsharp_halt_failure) or `TimeUp`.
- `machines/<machine>.repl`: the platform file the run loads (RenodeMachine.Description: Renode's own platform, from its
  folder, with ChipSharp's overlay over it); `machines/<machine>.py`: the watches the run includes
  (RenodeMachine.Script), with `{events}` in place of the events file's path.
- `expected/<id>.txt`: how the run ended and where the core was then (`TimeUp in wait_until`: Renode's sysbus
  FindSymbolAt of the PC, after the last RunFor); for a run that ran out of time, the function the core happened to be in.
- `expected/<id>.events.txt`: the events file the watches wrote, byte for byte: a line a change, the virtual time in
  milliseconds (six decimals), then `pin <n> <state>` (a pin's new state as the GPIO's registers make it: `low`, `high`,
  `input`, `input pull-up`, `input pull-down`, `input analog`, `alternate`), `edge <n> <0 or 1>` (a peripheral's level on
  a pin in alternate mode, such as TIM1's PWM) or `baud <port> <speed>` (the UART's speed register written: its clock
  over the value).
- `expected/<id>.serial0.bin`: the bytes serial port 0 sent (USART1, or Renode's USB host terminal on the `-usb`
  machines), as Renode's server socket terminal gave them.
- `inputs/<id>.send<n>.bin`: the bytes of a send.
- `sources/<name>/Program.cs`: the C# of the programs that are not examples, byte for byte the string the test compiles
  (`Echo`, H743UsbRenodeTests.EchoProgram; `StorageFat`, StorageBlocksRenodeTests' source; each conformance case's as
  ConformanceTests.RunAsync makes it, the same for both boards, whose pins are the same; `Mixed` and `Payloads`,
  StackBufferPrograms').

A run's expected files are Renode's, not the test's verdict.

## How they were recorded

By a scratch console app that loaded the Release build of tests/ChipSharp.Tests (ChipSharp.Tests.dll at commit ba6b5f5e)
and called its helpers by reflection: RenodeMachine for the machine, RenodeRun.RunAsync with RenodeOptions (the
program, the time, the inputs and sends above). No test ran. RenodeRun does what each test's run does: it writes the
machine's platform and script into the run's folder, starts Renode (`--disable-gui --plain`, a configuration of its
own, its monitor on a socket), gives the monitor the commands of `monitor`, reads each serial port's socket terminal
until Renode quits, and reads the events file. Renode is the one `chipsharp setup` installs
(/root/.local/share/ChipSharp/tools/renode-1.17.1, renode-1.17.1.linux-portable.tar.gz pinned by its SHA-256 in
setup/tools.json), found through CHIPSHARP_RENODE as RenodeTools finds it; its platforms are its own
(platforms/cpus/stm32f103.repl, stm32f412.repl over stm32f4.repl).

The programs were built as their tests build them, with LLVM 23.1.6 as `chipsharp setup` installs it
(CHIPSHARP_LLVM_BIN):

- the examples: `dotnet build -c Release --artifacts-path <folder>` of the example's project, then
  `chipsharp build <dll> -t <board> -o <folder>` (the tests' chipsharp.dll and targets);
- `Echo` and `StorageFat`: the tests' CSharpCompiler (Roslyn in memory) against ChipSharp.Hardware (and
  ChipSharp.Components, copied beside the program, for StorageFat), then ChipSharpBuilder with the tests' targets folder
  (StorageFat keeping its intermediates, as its test does);
- the conformance cases: the adapter's own Build (RenodeChipSimulator.Build), the program made as
  ConformanceTests.RunAsync makes it: its statements and members read with Roslyn from the test's source, the holes of
  an interpolated one filled as the test fills them (ConsolePortConformanceTests.Bytes' length), and the stimulus as
  the adapter's RunAsync turns it into RenodeOptions (a time not given is 0; ConsolePortConformanceTests.Burst for the
  echo's bytes).

Every run was made twice, all 67 once and then all 67 again, two Renodes at a time (RenodeRun's own limit), and kept
only when both were the same: the stop and its function, the events file, each serial port's bytes, the monitor's
commands and the platform and script files. All 67 were.
