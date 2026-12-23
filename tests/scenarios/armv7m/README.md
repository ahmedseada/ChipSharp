# Renode's runs on the ARMv7-M boards

Renode 1.17.1's runs of ChipSharp programs on the Blue Pill (the STM32F103C8), the Black Pill (the STM32F411CE, which
Renode runs on its STM32F412 platform), the WeAct MiniSTM32H743 and the NUCLEO-H743ZI2 (the STM32H743, on Renode's
STM32H743 platform) and the nRF52840 SuperMini (on Renode's nRF52840 platform), on ChipSharp's platforms, overlays and
watches (tests/ChipSharp.Tests/Renode/RenodeMachine.cs, RenodeRun.cs, RenodeScript.cs; the Nucleo's machine is
Stm32h743EthernetTests.Nucleo, in tests/ChipSharp.Tests/Ethernet/Stm32h743EthernetTests.cs), so that chipsim's ARMv7-M
chips can be compared with Renode run for run ([chipsim's ARMv7-M chips](../../../docs/contributing/chipsim-arm.md)).
75 runs: 35 on the Blue Pill (33 for the board `bluepill`, 2 for `bluepill-usb`), 35 on the Black Pill (33 for
`blackpill-f411`, 2 for `blackpill-f411-usb`), 4 on the STM32H743 (3 for `weact-h743`, 1 for `nucleo-h743zi2`) and 1 on
the nRF52840 (`nrf52840-supermini`). The STM32H743's and the nRF52840's, 0071 to 0075, are for chips chipsim has yet to
build: they are phase 3's ([chipsim's phases](../../../docs/contributing/chipsim-arm.md#phases)), the Blue Pill's and
the Black Pill's phase 2b's.

Recorded on Linux, each run twice and both times byte-identical: 0001 to 0067 on 2026-12-22, ChipSharp at commit
ba6b5f5e; then all 75 on 2026-12-23, ChipSharp at commit a9c7990d (main), 0001 to 0067 with their programs of ba6b5f5e,
whose stops, events files and serial bytes came out byte for byte as at ba6b5f5e (see "Recorded again" below).

## The runs

- 0001 to 0021, every program tests/ChipSharp.Tests/Renode ran on the two boards at ba6b5f5e, with the test's time and
  inputs:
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
- 0068 to 0075, the runs wave 7 added to BluePillRenodeTests, BlackPillRenodeTests, H743RenodeTests and
  Nrf52840RenodeTests (their tests new since commit f9185e6a), with the test's time, voltages and resets:
  - the boot count on each board (examples/bluepill-storage, blackpill-storage, h743-storage and nrf52840-storage: 0068,
    0070, 0073, 0075), the core reset at 200 and 400 ms: each start reads the count the flash's storage area keeps, adds
    one, keeps it there and says it, then ends: boot 1, boot 2, boot 3;
  - examples/blackpill-spi-shift-register (0069) for 1200 ms with nothing on SPI1's bus: SPI1 sends each digit's
    segments, the bytes 3f, 06 and 5b, half a second apart, and after each PB0, the latch, goes high, then low again;
  - examples/h743-adc-pwm (0071), the knob on PA0 given 0 V, then 1.65 V from 100 ms and 3.3 V from 300 ms: the console
    says each reading, and TIM3's PWM on PB0 follows it;
  - examples/h743-lcd-clock (0072) with nothing on I2C1: no LCD answers, and it says so and ends;
  - examples/nucleo-h743zi2-blink (0074) on the Nucleo's machine: LD1 (PB0) toggled every half second.

The suite's other cases are not here, as they are skipped on these adapters: I2C, SPI and the analog input (the
machines' gaps, `RenodeMachine.Gaps`), the DAC, the pulse counter and the serial port's speed detection (the targets have
none). Nor are the tests whose runs are not RenodeRun's: Stm32DeviceModeRenodeTests (tools/stm32-sim/device-mode.mjs puts
ChipSharp's own I2C and SPI models in place of Renode's), BluePillCanRenodeTests and PinPullLinkTests (built, not run).
Nor are wave 7's examples that their tests build and do not run in Renode (the knob on the Blue Pill, the Black Pill and
the nRF52840, whose platforms have no ADC, and the 74HC595 on the Blue Pill and the nRF52840: the summaries of
BluePillRenodeTests, BlackPillRenodeTests and Nrf52840RenodeTests say why), nor the STM32H743's and the nRF52840's other
Renode runs (H743RenodeTests' and Nrf52840RenodeTests' tests from before wave 7, and their other classes, such as
H743UsbRenodeTests and Nrf52840ThreadRenodeTests).

## The files

- `scenarios.jsonl`: one run a line:
  - `id`; `board`, ChipSharp's target the program is built for; `machine`, the Renode machine (`bluepill`, its copy
    named `bluepill-usb`, `blackpill-f411`, `blackpill-f411-usb`, `weact-h743`, `nucleo-h743zi2`,
    `nrf52840-supermini`: RenodeMachine's BluePill, BluePill with the target bluepill-usb, BlackPill, BlackPillUsb,
    H743, Stm32h743EthernetTests.Nucleo, Nrf52840SuperMini);
  - `program`, a file of `programs/` (the .elf Renode loads, named by its SHA-256); `source`, where its C# is (an
    example's folder, or `sources/<name>/Program.cs`); `builtAt`, the commit the program was built at (ba6b5f5e for
    0001 to 0067, a9c7990d for 0068 to 0075): an example's folder is the one of that commit, so read it with `git show
    <builtAt>:<path>`, since a later compiler or example can build other bytes; `test`, the test that runs it (its class
    and method);
  - `ms`, the simulated time; `inputs`, the pins driven from outside (`pin`, by ChipSharp's numbering, port times 16
    plus the bit, the nRF52840's port times 32 plus the bit; `level`; `at`, in milliseconds); `sends`, the bytes a
    serial port receives (`port`, `at`, `bytes`, a file of `inputs/`, and `text`, the same bytes when they are plain
    text); `voltages`, an analog input's voltage from a time on (`pin`; `volts`; `at`), which the monitor gives the
    pin's ADC channel in microvolts (`SetVoltage`, RenodeMachine.AnalogInputs); `resets`, the times in milliseconds the
    core is reset (RenodeOptions.Resets; "The machines" says what a reset does). Each time is the one Renode ran: where
    the test asked for another, `asked` (and `askedMs` for the whole run) has the test's (see "Time" below); every
    reset ran at the test's own time. A run with none of them has an empty list;
  - `renode`: `platform` and `script`, files of `machines/`, and `monitor`, every command the run gave Renode's monitor,
    in order (RenodeRun then sends `quit`, which is not in the list), with `{platform}`, `{program}`, `{script}` and
    `{terminal0}` (the port of serial port 0's socket terminal) in place of the run's own paths and port. A reset is
    three of them: `python "chipsharp_emit('reset 0 cpu')"`, `cpu Reset` and `cpu VectorTableOffset` with the machine's
    vector table (RenodeRun.Reset);
  - `expected`: the files below; `exit`, how the run ended (RenodeRun's RenodeStop): `Finished` (the core in
    chipsharp_halt), `Failed` (in chipsharp_unhandled_exception or chipsharp_halt_failure) or `TimeUp`.
- `machines/<machine>.repl`: the platform file the run loads (RenodeMachine.Description: Renode's own platform, from its
  folder, with ChipSharp's overlay over it); `machines/<machine>.py`: the watches the run includes
  (RenodeMachine.Script), with `{events}` in place of the events file's path.
- `expected/<id>.txt`: how the run ended and where the core was then, as one line ended by LF: the exit, ` in `, and
  the last line of Renode's answer to `sysbus FindSymbolAt `cpu PC`` after the last RunFor (`TimeUp in wait_until`;
  RenodeRun.cs); for a run that ran out of time, the function the core happened to be in.
- `expected/<id>.events.txt`: the events file the watches wrote, byte for byte: a line a change, the virtual time in
  milliseconds (six decimals), then `pin <n> <state>` (a pin's new state as the GPIO's registers make it: `low`, `high`,
  `input`, `input pull-up`, `input pull-down`, `input analog`, `alternate`; the nRF52840 has no `alternate` or
  `input analog`: a peripheral's pins are not GPIO's in Renode), `edge <n> <0 or 1>` (a peripheral's level on a pin in
  alternate mode, such as TIM1's PWM), `baud <port> <speed>` (the UART's speed register written: its clock over the
  value; the nRF52840's UARTE0, the speed its BAUDRATE value stands for in the chip's table, RenodeScript.NrfGpio),
  `spi <bus> <byte>` (a byte written to a watched SPI controller's transmit register: ChipSharp's bus number and the
  byte in two hex digits, the write's low 8 bits whatever its width; RenodeScript.SpiWatch) or `reset 0 cpu` (the core
  reset, written by the run's monitor at the reset's time, before `cpu Reset`).
- `expected/<id>.serial0.bin`: the bytes serial port 0 sent (USART1; the Nucleo's USART3; the nRF52840's UARTE0;
  Renode's USB host terminal on the `-usb` machines), as Renode's server socket terminal gave them.
- `inputs/<id>.send<n>.bin`: the bytes of a send.
- `sources/<name>/Program.cs`: the C# of the programs that are not examples, byte for byte the string the test compiles
  (`Echo`, H743UsbRenodeTests.EchoProgram; `StorageFat`, StorageBlocksRenodeTests' source; each conformance case's as
  ConformanceTests.RunAsync makes it, the same for both boards, whose pins are the same; `Mixed` and `Payloads`,
  StackBufferPrograms').

A run's expected files are Renode's, not the test's verdict.

## Time

- **The files keep nanoseconds.** The watches write each time as Renode's virtual time in milliseconds with six
  decimals (RenodeScript's `'%.6f'` of the machine's elapsed time, which Renode keeps in whole nanoseconds), so the
  files are exact: no time in them is rounded. Every one of them is a whole multiple of 10 ns: the time of one
  instruction (below).
- **The core runs at 100 MIPS.** Renode's Cortex-M takes 10 ns of virtual time an instruction, its PerformanceInMips of
  100, on every machine here, whatever the chip's clock (72 MHz on the Blue Pill, 96 MHz on the Black Pill, 400 MHz on
  the STM32H743 as its start-up sets it, RenodeMachine.H743; 64 MHz on the nRF52840, targets/chip/nrf52840.json): code
  takes the time of its instruction count at 100 million a second. The timers, SysTick and the UARTs count at the clocks
  the platform and the overlay give them. Renode's time quantum is its default, 100 microseconds (the emulation's and the
  machine's), and RenodeRun sets `emulation SetAdvanceImmediately true`. Neither ChipSharp's overlays nor its script
  set the quantum or the MIPS. (Read from Renode 1.17.1 itself: `cpu PerformanceInMips` and the time sources'
  Quantum, on every machine's platform file.)
- **RunFor's times are to the microsecond.** RenodeRun gives each `emulation RunFor` a TimeSpan of 100 ns ticks
  printed with six decimals of a second, which drops what is below a microsecond. Only the echo of every byte value
  (0036 and 0059) has times that are not whole microseconds (its 38 pieces of 8 bytes 0.76389 ms apart, as at 115200
  baud): Renode ran each step for 0.763 ms, so the pieces came at 20 ms plus multiples of 0.763 ms and the run ended at
  299.967 ms. Their `at` and `ms` are those, `asked` and `askedMs` the test's.
- **Renode read each RunFor exactly.** Renode reads a RunFor's decimals as a double, multiplies by 10^9 and truncates
  (TimeInterval.TryParse), which can lose a nanosecond (0.001041666 s runs 1041665 ns). Every RunFor time these runs
  gave was checked by Renode's own TimeInterval: each is its exact number of nanoseconds. The recorder works out each
  act's time that way too (RenodeRun's loop, then Renode's reading of each RunFor) and checks the RunFor times against
  the run's monitor commands.
- **Acts come between RunFor steps.** A pin driven, a byte received, a voltage given or a reset is a monitor command run
  while the emulation is paused, at the end of a RunFor, so it takes effect at that exact time (a reset's line in the
  events is at it: 200.000000 and 400.000000 ms). Renode can show an event a model makes from a thread of its own
  inside a long RunFor a few nanoseconds late (the quantum's synchronisation); no time in these files is off the 10 ns
  grid.
- **Rounding.** A comparison at the microsecond (three decimals of a millisecond) meets times that are exactly on a half
  microsecond in 0006 (0.028500 ms), 0018 (560.476500 and 681.851500 ms, TIM1's PWM edges), 0049 (2.009500 ms) and
  0071 (eight of TIM3's PWM edges, from 116.328500 to 266.825500 ms): compare those at the nanosecond.

## The machines

What the platform files are, as Renode 1.17.1 and ChipSharp's overlay make them (RenodeMachine's own comments say why
each overlay line is there):

- **The Blue Pill** (`machines/bluepill.repl`): Renode's STM32F103 (the Cortex-M3 with its NVIC and SysTick at 72 MHz,
  USART1 to 5, GPIO A to G with AFIO, EXTI, TIM1 to TIM14, I2C1 and I2C2, DMA). Its flash is one memory of 512 MB from
  address 0, so the flash's own address is in it but address 0 is not the same bytes: the run sets the core's vector
  table to the program's. Its SRAM is 256 MB, not 20 KB. It has no RCC (the overlay's tags answer the start-up's waits:
  the oscillator and the PLL ready, the PLL the system clock), no flash interface (the overlay's Python model: the keys,
  a page erased, a half-word programmed), no SPI, no ADC, no CAN and nothing at the USB device's place: the
  `bluepill-usb` console's start-up runs (D+ held low 10 ms) and the program then waits for the port for ever. Its
  timers count 10 MHz (the overlay: TIM1 to TIM4 at 72 MHz), USART1 its default clock (the overlay: 72 MHz). Its own
  start-up would fetch an SVD file from the network; the overlay's replaces it.
- **The Black Pill** (`machines/blackpill-f411.repl`): Renode's STM32F412 (stm32f412.repl over stm32f4.repl: the
  Cortex-M4F, the STM32F4's RCC, PWR and flash interface, GPIO A to K, EXTI, USART1 to 6, TIM1 to TIM14, I2C1 to 3, SPI1
  to 5, DMA), with the STM32F411CE's memory (512 KB of flash, 128 KB of SRAM), SysTick at 96 MHz (the platform: 72),
  TIM1 to TIM5 and USART1 at 96 MHz (the platform: 10 MHz for TIM1, 50 MHz for TIM2 to TIM5). It has no SYSCFG: the
  overlay puts plain memory there, and every port's pin n reaches EXTI's line n whatever SYSCFG says. It has no ADC.
  Its GPIO keeps no OTYPER (BlackPillRenodeTests' LCD clock says what that does). When the watches start, the pins that
  are a peripheral's from reset (PA13 to PA15, PB3, PB4: the debug port) show `edge <n> 0` at 0 ms: the script's
  receivers getting the lines' levels as they connect, not the program. SPI1's data register is watched (`spi 0
  <byte>`; RenodeMachine.BlackPill, whose runtime writes it as the whole 32-bit register): nothing is on its bus, but
  what the program sends is seen.
- **The Black Pill's USB port** (`machines/blackpill-f411-usb.repl`): the Black Pill with Renode's DWC2 core
  (USB.DesignWare_USB_OTG) where the STM32F411's OTG_FS is, its interrupt on NVIC line 67, and Renode's USB host
  terminal (USB.USB_UART) on it as serial port 0: it enumerates the device, opens the port with DTR on (about 2 s into
  a run) and never sends SET_LINE_CODING.
- **The WeAct H743** (`machines/weact-h743.repl`): Renode's STM32H743 (stm32h743.repl over stm32h7.repl: the
  Cortex-M7, the RCC as a model that computes the clocks from the program's settings, PWR as a script, the flash
  controller, SYSCFG and EXTI, GPIO A to K, USART1 to 6, TIM1 to TIM17, I2C1 to 4, SPI4 and QUADSPI, ADC1/2 and ADC3;
  SPI1 to 3, 5 and 6 only as tags), with the board's 25 MHz crystal as the RCC's HSE (PLL1 then makes the start-up's
  400 MHz), USART1 at 100 MHz, TIM1 to TIM5 at 200 MHz, SPI1 as the H7's SPI model with nothing on it, DAC1 as a Python
  model that keeps what is written, and a W25Q64 on QUADSPI. The watches: GPIO A to E, USART1's speed, the bytes SPI1
  and SPI4 send, and DAC1's outputs (`dac` lines, which no run here makes); ADC1's inputs take a run's voltages
  (RenodeMachine.H743).
- **The NUCLEO-H743ZI2** (`machines/nucleo-h743zi2.repl`): the WeAct's machine with the ST-LINK's 8 MHz clock as the
  RCC's HSE (the model takes the bypass clock the same), its console on USART3 at 100 MHz (its kernel clock,
  rcc_pclk1's) and the board's PHY on the Ethernet MAC's MDIO (Stm32h743EthernetTests.Nucleo).
- **The nRF52840 SuperMini** (`machines/nrf52840-supermini.repl`): Renode's nRF52840 (nrf52840.repl: the Cortex-M4,
  which the overlay makes Renode's "cortex-m4f" for the program's FPU instructions, its NVIC, UARTE0 and UARTE1, GPIO P0
  and P1, GPIOTE, TIMER0 to 4, RTC0 to 2, the legacy TWI0 and TWI1, SPIM2, CLOCK, PPI, the watchdog; no SAADC, TEMP,
  PWM or TWIM). The overlay's tags make FICR read 0 (the start-up applies none of Nordic's workarounds for a chip's
  revision) and UICR's PSELRESET 0 (P0.18 a GPIO), in place of the platform's start-up, which would fetch an SVD file
  from the network. It has no NVMC: the overlay's Python model, READY always 1, a 4 KB page erased, a word written
  going straight into the flash's memory. The program starts from its own vector table, where it is linked: no MBR,
  SoftDevice or bootloader runs before it (RenodeMachine.Nrf52840SuperMini). The watches: P0 and P1, UARTE0's speed.
- **A reset** (`resets`): the core alone, as the board's reset button does it. The run writes `reset 0 cpu` in the
  events, resets the core (`cpu Reset`) and sets its vector table again (the reset puts VTOR back to 0); the memories
  keep what they hold, the flash's storage area among them, and Renode's peripherals are not reset: the program's
  start-up sets up again what it uses (RenodeOptions.Resets, RenodeRun.Reset).
- **On all**: Renode's STM32 GPIO models have no pulls, and its nRF52840's loses them once a pin was an output
  (RenodeScript.NrfGpio); the watches drive an input nothing outside drives to its pull's level, as the pad would. An
  I2C address byte with nothing on the bus is not acknowledged (the LCD clocks).

## How they were recorded

By a scratch console app that loaded the Release build of tests/ChipSharp.Tests (ChipSharp.Tests.dll at commit ba6b5f5e
for the first recording, at a9c7990d for the second) and called its helpers by reflection: RenodeMachine for the machine
(Stm32h743EthernetTests.Nucleo for the Nucleo's), RenodeRun.RunAsync with RenodeOptions (the program, the time, the
inputs, sends, voltages and resets above). No test ran. RenodeRun does what each test's run does: it writes the
machine's platform and script into the run's folder, starts Renode (`--disable-gui --plain`, a configuration of its
own, its monitor on a socket), gives the monitor the commands of `monitor`, reads each serial port's socket terminal
until Renode quits, and reads the events file. Renode is the one `chipsharp setup` installs
(setup's tools folder, its renode-1.17.1, renode-1.17.1.linux-portable.tar.gz pinned by its SHA-256 in
setup/tools.json), found through CHIPSHARP_RENODE as RenodeTools finds it; its platforms are its own
(platforms/cpus/stm32f103.repl, stm32f412.repl over stm32f4.repl, stm32h743.repl over stm32h7.repl, nrf52840.repl).

The programs were built as their tests build them, with LLVM 23.1.6 as `chipsharp setup` installs it
(CHIPSHARP_LLVM_BIN), 0001 to 0067 at ba6b5f5e and 0068 to 0075 at a9c7990d (each row's `builtAt`):

- the examples: `dotnet build -c Release --artifacts-path <folder>` of the example's project, then
  `chipsharp build <dll> -t <board> -o <folder>` (the tests' chipsharp.dll and targets; for the nRF52840 with `--keep`,
  which writes the .elf Renode loads beside the .uf2, as Nrf52840ExampleTests.BuildAsync does);
- `Echo` and `StorageFat`: the tests' CSharpCompiler (Roslyn in memory) against ChipSharp.Hardware (and
  ChipSharp.Components, copied beside the program, for StorageFat), then ChipSharpBuilder with the tests' targets folder
  (StorageFat keeping its intermediates, as its test does);
- the conformance cases: the adapter's own Build (RenodeChipSimulator.Build), the program made as
  ConformanceTests.RunAsync makes it: its statements and members read with Roslyn from the test's source, the holes of
  an interpolated one filled as the test fills them (ConsolePortConformanceTests.Bytes' length), and the stimulus as
  the adapter's RunAsync turns it into RenodeOptions (a time not given is 0; ConsolePortConformanceTests.Burst for the
  echo's bytes).

At ba6b5f5e every run was made twice, all 67 once and then all 67 again, two Renodes at a time (RenodeRun's own limit),
and kept only when both were the same: the stop and its function, the events file, each serial port's bytes, the
monitor's commands and the platform and script files. All 67 were. The whole set was then recorded again the same way,
twice, with the same programs: every expected file came out the same byte for byte. At a9c7990d the 75 were recorded
the same way, all 75 once and then all 75 again, each kept only when both were the same: all were; 0068 to 0075 were
then recorded twice more on their own, and every file came out the same byte for byte.

## Recorded again

On 2026-12-23 all 75 were recorded at commit a9c7990d (main), with what RenodeRun, RenodeMachine and RenodeScript had
become since ba6b5f5e (`git diff ba6b5f5e a9c7990d -- tests/ChipSharp.Tests/Renode`): RenodeOptions.Resets, the core
reset at given times; RenodeMachine.Models, C# models a run includes before the platform (no machine here has any, so
no run includes one); RenodeScript.SpiWatch, which hooks the transmit register's 8-, 16- and 32-bit writes where it
hooked the 8-bit ones alone; and the Black Pill's SPI1 watched. 0001 to 0067 ran with their own programs (`programs/`,
built at ba6b5f5e and not built again, since a later compiler can build other bytes) and their own times, inputs and
sends:

- each one's stop, events file and serial bytes, and the monitor's commands, came out byte for byte as at ba6b5f5e;
- `machines/blackpill-f411.py` and `machines/blackpill-f411-usb.py` gained the SPI watch (RenodeScript.SpiWatch and
  its call for SPI1's data register), which every Black Pill run includes now. No program of 0012 to 0021 or 0045 to
  0067 writes that register: none of their events files has an `spi` line. The other machine files are as they were;
- each line of `scenarios.jsonl` gained `builtAt`, `voltages` and `resets`; the rest of the lines of 0001 to 0067 is as
  it was, character for character.
