# The Renode model differentials

chipsim's port of Renode's framework and STM32 models (src/ChipSharp.Simulators/Renode, ported from
renode-infrastructure at the commit Renode 1.17.1 pins) checked against Renode 1.17.1 itself: the same steps run in
Renode and on the port, and every line the two write compared, its time in nanoseconds included. These are the checks
that proved the port in W6g (phase 1: the framework, the NVIC with SysTick, the RCC, GPIO, AFIO, EXTI and USART models;
phase 2a: the timers, I2C, SPI, the IWDG, PWR, the flash controller, the RTC and the DMA controllers, and W7's DWC2 USB
core with Renode's USB host terminal, the STM32F103's flash interface (ChipSharp's model of the overlay's) and the
F412's SYSCFG memory; [the contract](../../../docs/contributing/chipsim-arm.md), "How it is proven"). Rerun them after
any change to the port's framework or models. If every run stays identical, the port does what Renode does, quirks
included.

This is a dev tool, run by hand. Its C# runner is not in ChipSharp.slnx, and no test builds or runs it
(tools/test-map.json maps tools/chipsim-diff/renode to no tests).

## What each differential checks

Each steps file in steps/ is one differential. There are three kinds.

**The framework and the NVIC** (steps/framework, a first line `cfg`): Renode's monitor commands, one a step, each output
after a marker. Renode runs them on a platform of its NVIC and a halted core (or on FrameworkProbe, a peripheral both
sides compile from renode/FrameworkProbe.cs); the runner runs them on the port and prints what the monitor would.

| Differential | Checks |
|---|---|
| `framework/basic_m3`, `basic_m4` | The NVIC of a Cortex-M3 and an M4 (a priority mask of four bits, SysTick at 72 MHz): every register's reset value; the enables, set and clear; the priorities by words, bytes and half words (the bus's read, modify and write); pending by register and by line; taking, nesting and returning from interrupts; the system handlers; the fault and control registers the core keeps. |
| `framework/systick_m3`, `systick_m4` | SysTick: RELOAD, CURRENT and their quirks (the counter's first top value, CURRENT written, RELOAD 0), COUNTFLAG, TICKINT and the pending SysTick, CALIB, at times from a nanosecond to milliseconds. |
| `framework/frame` | The register framework (every field mode, flags, value and enum fields, conditional registers, soft reset), LimitTimer and ComparingTimer (limits, dividers, directions, one shot, auto update), ScheduleAction, the managed threads, GPIO and CombinedInput, each callback with the clock source's time. |

**The models** (steps/models, a first line `board`): the models of the Blue Pill (`bluepill`) or the Black Pill
(`blackpill`) as Renode's platform and ChipSharp's overlay make them (tests/scenarios/armv7m/machines), the core in a
WFI loop. A step writes or reads a register through the system bus, drives a model's line, sends a byte to a UART, puts
a trace device on an I2C or SPI controller (renode/TraceDevices.cs), sets a property, resets a model or runs the time;
each step and each change of a watched line is a line with its time. Renode does this in its Python
(renode/recorder.py); the runner does it on the port, the models wired as Renode's platform loader wires them (read from
the same platform files).

| Differential | Board | Checks |
|---|---|---|
| `models/rcc_f1`, `rcc_f4` | both | The Blue Pill's RCC (the overlay's two tags: the start-up's waits, a byte of a tag, the rest unmapped); the STM32F4's RCC: every offset's reset value, the Black Pill's start-up, each ready flag following its enable, every register written all ones and zeros, SWS, TIM9RST's pulse, BDCR's RTC switch. |
| `models/gpio_f1`, `gpio_f4`, `mapr2_f1` | both | The STM32F1 GPIO and AFIO: every mode, ODR, BSRR, BRR, inputs from outside, CRH, the alternate functions before and after MAPR, TIM1's remap; the STM32F2+ GPIO: MODER, OSPEEDR, PUPDR, ODR, BSRR, BRR, inputs, analog pins, the alternate functions (inverted ones), LCKR's sequence; MAPR2's remaps. |
| `models/exti_f1`, `exti_f4` | both | EXTI behind AFIO's EXTICR (Blue Pill) and behind every port at once (Black Pill): the edges, the pending flags and the handler's clear, masked lines, the shared NVIC inputs, SWIER, the direct lines. |
| `models/uart_f1`, `uart_f4`, `uart2_f1`, `probe_rx` | both | USART1 (and USART2 at the platform's 8 MHz): every register, disabled, the runtime's start, sending, TC and its interrupt, TXE, receiving at the baud rate, RXNE, IDLE, the DMA request line. |
| `models/reset_f1`, `reset_f4` | both | Each phase 1 model reset in the middle of its work: pins up, a pin event pending, bytes on their way in. |
| `models/timer_f1` | Blue Pill | TIM2 (72 MHz, 16 bits) and TIM1: every register; counting up and down, the update period and its interrupt, PSC and ARR (ARPE) written while counting, UG, URS, UDIS, one-pulse; compare interrupts; PWM modes 1 and 2 on PA0 and PA8 through AFIO (duty 0, above ARR, the polarity bit, the output disabled); the compare modes; input capture from PA1 (edges, prescaler, overcapture, the cross input); the reset, gated and trigger slave modes; encoder mode 3; TIM1's repetition counter and BDTR; TIM4 and TIM5's lines; a reset; the counter's width; ARR 0. |
| `models/timer_f4` | Black Pill | TIM2 and TIM5 (32 bits at 96 MHz) and TIM9: every register, the 32-bit wrap; PWM on PA0 (TIM2 and TIM5 through AF1 and AF2) and PA8 (TIM1, with CC2 to CC4); input capture on PA1 by two timers at once; TIM6 at 50 MHz; TIM9 reset by the RCC's TIM9RST; TIM12's gated mode. |
| `models/i2c_f1`, `i2c_f4` | both | STM32F1_I2C on I2C1 and I2C2 (Blue Pill) or I2C1 and I2C3 (Black Pill), with two trace devices each: every register by words and half words; FREQ's limits; master writes and reads (SB, ADDR, TRA, TxE, RxNE, BTF and their timing), a single-byte read, reads of three bytes at a time, a repeated START, an address no device has (AF), a write in the wrong state; the event and error interrupt pulses; FREQ changed during a byte; a reset. |
| `models/fmpi2c_f4` | Black Pill | The F412's FMPI2C (STM32F7_I2C) with a trace device: master writes and reads, AUTOEND, RELOAD and TCR, NACKF, START with STOP, NBYTES changed, PE cleared, DMA receive, a reset. |
| `models/spi_f4` | Black Pill | STM32SPI on SPI1 with a trace device, SPI3 and SPI5 without: every register by words, half words and bytes; exchanges, RXNE, the buffer of four and OVR; the interrupts; DMASend; slave mode, CRC and I2S; SPI2's receive feeding DMA1 stream 3. |
| `models/dma_f4` | Black Pill | STM32DMA: memory to memory (words; bytes to half words with the source fixed), the flags in LISR and HISR and their clears, memory to peripheral (USART2 sending), peripheral to memory waiting for requests, FIFO mode, refused transfers, a reset. |
| `models/dma_f1` | Blue Pill | STM32G0DMA on DMA1 and DMA2: every register, an access past the last channel, memory to memory, memory to USART1, USART1's receive feeding channel 5, circular mode fed by TIM2's update, refused requests, a reset. |
| `models/iwdg_f4` | Black Pill | The IWDG: the key, the writes it guards, the count, the reload, the machine's reset (and when Renode does it), the prescaler's reset value. |
| `models/pwr_flash_f4` | Black Pill | PWR: CR and CSR, VOS and VOSRDY, ODEN and ODSWEN. The flash controller: the keys, the lock, sector and mass erases (the sector sizes), the option keys, OPTSTRT, the option bytes, a reset. |
| `models/rtc_f4` | Black Pill | The RTC: every register, the write protection, INIT, the time and date set and rolling over (the day, the weekday, the year), RSF, alarms A and B with masks and sub-seconds, the wakeup timer (its clocks), the prescaler, the 12-hour format, the RCC switching it off the bus, a reset. |

**The replayed ones** (steps/replay, a first line `replay`): the steps run in Renode alone, on the Blue Pill, the Black
Pill or the Black Pill with its USB core (`blackpill-usb`, machines/blackpill-f411-usb.repl), logged by
renode/replay.py; on the USB board renode/usbdriver.py drives the core's device side as ChipSharp's runtime does
(chipsharp_dwc2_usb.c's every register access, the CDC requests, an echo console), reading registers and choosing what
to write from what it reads. The runner then replays Renode's log on the port (its runs, its writes, the reads it made,
the host terminal's registration and the bytes typed): what the models answer (each read's value, the core's interrupt
line, the bytes the host terminal receives) is the port's own, so a model that answers otherwise shows as a line that
differs.

| Differential | Board | Checks |
|---|---|---|
| `replay/usb_full` | Black Pill, USB | The core's every register after reset and after a core reset; the host terminal from the start, the driver's start-up, the enumeration at 1 and 2 s, the port's opening, bytes both ways, packets of 100 and 64 bytes and one of 70 dropped, a NAKing endpoint, the FIFOs flushed, the status read without a pop, an empty FIFO read, the session request interrupt, the interrupt line masked. |
| `replay/usb_try`, `usb_late`, `usb_retry`, `usb_giveup` | Black Pill, USB | A short run; the driver connecting after the host's first try; endpoint 0 refused once, and for good (the host gives up after three tries). |
| `replay/usb_offgrid` | Black Pill, USB | Steps off the quantum's grid: the terminal's bytes and the host's packets wait for the next sync point. |
| `replay/flash_f1` | Blue Pill | The flash interface (Stm32F103FlashInterface, the overlay's Python model in Renode): every register at each width, the keys and wrong sequences, LOCK, page erase (in the flash, in the SRAM, at nothing), mass erase, programming while locked, SR's clears, a byte write of CR, quad words, a reset. |
| `replay/syscfg_f4` | Black Pill | SYSCFG as the overlay places it (ArrayMemory): EXTICR as the runtime writes them, each width, unaligned accesses, its last bytes, a reset. |

### What "identical" covers

- A framework run: each step's output (the monitor's printing of a value, a list or a trace) is the same, and Renode
  reached the script's end.
- A model run or a replayed one: each line is the same, the time in nanoseconds, the event and its values. Renode can
  log an event a model makes inside a run (a watched line's change, a byte sent, a device's call, the machine's reset) a
  few nanoseconds late, its virtual time read within the CPU's quantum: such a line, the same event with Renode's time
  later by 10 ns or less, is counted apart as "late in Renode", not as identical, and does not fail the run.
- "Identical" means the port does what Renode does, quirks included (the contract's table lists those kept). It does not
  mean the models behave as the silicon does.
- Only what is watched is compared: the models a steps file names on its `watch` lines (all their lines), or phase 1's
  set (the UARTs, EXTI, AFIO, the ports, the RCC's line) when it names none.

## Setting up

1. Install the .NET SDK on PATH, and Node.js 22 for the script.
2. Install Renode 1.17.1: `chipsharp setup -t bluepill --with-emulators` (or `-t blackpill-f411`) unpacks its portable
   release, pinned by its SHA-256, into setup's tools folder. The runner finds it as the Renode tests do: `--renode
   <file>`, else `CHIPSHARP_RENODE` (the program or its folder), else `renode` on the PATH, else setup's tools folder
   (`CHIPSHARP_TOOLS`, else %LOCALAPPDATA%\ChipSharp\tools, elsewhere $XDG_DATA_HOME/ChipSharp/tools or
   ~/.local/share/ChipSharp/tools) and its renode-1.17.1 folder. Another version records other runs.
3. The script builds the runner (`dotnet build cs -c Release`, on src/ChipSharp.Simulators by relative path, with 0
   warnings under the repository's Directory.Build.props).

## Running

`node tools/chipsim-diff/renode/scripts/diff.mjs [names] [options]` builds the runner, runs each differential (all of
them, or those named: a file's name without .steps, or a folder, `models`, `replay` or `framework`) in Renode and on the
port, prints a line for each with its lines, how many are identical and how many differ, then a total, and exits with 0
when no run differs. Options: `--jobs N` (how many Renodes at once, 3 by default), `--keep` (keep every run's files in
out/runs/; a run that differs always keeps them), `--renode <file>`, `--coarse` (below).

```
node tools/chipsim-diff/renode/scripts/diff.mjs                       # all 37: 2 min with --jobs 4
node tools/chipsim-diff/renode/scripts/diff.mjs models/timer_f1       # 6 s
node tools/chipsim-diff/renode/scripts/diff.mjs framework --coarse    # 15 s
```

Times are on a shared 4-core machine; each run is one Renode, 5 to 50 seconds (rtc_f4, with 22 seconds of virtual time,
is the longest). The last full run: 37 differentials, 15,923 lines, 15,794 identical, 129 late in Renode by 10 ns or
less (the UARTs', the I2C controllers' byte timing and one of TIM2's events), none different.

`--coarse` runs the framework differentials with the port's alarms rounded as chipsim's 16 MHz chips round them (to 62.5
ns, at least one step), which shows the one-step slips the contract describes: 8 different lines in systick_m3, 14 in
systick_m4, 8 in frame. These differ by design.

## Reading a difference

The runner prints the first ten lines that differ, Renode's and the port's, and keeps the run's files in
out/runs/<name>/: renode.resc (the script Renode ran), renode.log (Renode's lines, a model or replayed run), renode.out
(Renode's console; a framework run's output is there), port.log (the port's), and platform.repl (a framework run's
platform).

A model run's lines, "<nanoseconds> <event>":

- `s NAME LEVEL`: a watched line's level when the watch starts; `g NAME LEVEL`: it changed. NAME is the model and its
  line: `timer2.UpdateInterrupt`, `gpioPortA.0` (a port's pin), `dma1.4` (a numbered line), `rtc.AlarmIRQ`.
- `w`, `ww`, `wb ADDRESS VALUE`: a write of 32, 16 or 8 bits, logged before it is done; `r`, `rw`, `rb ADDRESS VALUE`: a
  read.
- `tx UART BYTE`: a byte a UART sent; `rx UART BYTE`: one it was given.
- `dev NAME ...`: what a trace device was asked: `i2cw` (bytes written), `i2cr COUNT BYTES` (a read and its answer),
  `i2cf` (the end of a transfer), `spi SENT ANSWER`, `spif`. `device NAME KIND CONTROLLER ADDRESS FIRST`: the device put
  on its controller.
- `pin`, `af`, `set`, `reset NAME`, `en NAME 0|1`: the steps that drive a model, set a property, reset a model, or ask
  whether the bus has a model switched on.
- `mreset`: the machine's reset (a watchdog's): Renode resets every peripheral at its next synced state, the end of the
  quantum (100 microseconds, counted from the start of the run) the request falls in, or the run's end; the runner does
  the same, through W7's SyncedStateTimeSource, whose sync points its runs make at the same places.
- `err TYPE`: a step threw (the .NET type's name); `at`: the end of a run.

A replayed run's lines are a model run's (its 16-bit accesses spelled `wh` and `rh`, 64-bit ones `wq` and `rq`), with
`run N` (a run starts), `register` (the host terminal put on the core), `isr LEVEL` (the driver's interrupt pass and the
core's line then), `send`, `say NAME` and `call NAME` (the driver's). A framework run's lines are "S<n> <output>", the
step's number among the steps (comments and blank lines not counted) and what the monitor printed.

The traces print numbers in hexadecimal: they are the values the two sides compare.

To run one side alone, from tools/chipsim-diff/renode after a build: `dotnet cs/bin/Release/net10.0/renodediff.dll port
<steps> <out>` (the port's log; a replayed one's needs Renode's log after it), `... renodediff.dll script <steps> <resc>
<log>` (the Renode script, then `renode --disable-gui --plain --console <resc>` from Renode's folder), and `...
renodediff.dll compare <steps> <Renode's log or console> <port's log>`.

## Writing a steps file

Addresses and values are numbers, in hexadecimal with its prefix or in decimal, as the bus sees them. The first line is
`board bluepill` or `board blackpill` (a model run), `replay bluepill`, `replay blackpill` or `replay blackpill-usb` (a
replayed run), or `cfg kind=nvic cpu=cortex-m3 freq=<Hz> mask=<mask>` or `cfg kind=probe` (a framework run); `#` starts
a comment. A model run's steps:

| Step | Does |
|---|---|
| `watch NAME...` | Watches every line of these models (only before the other steps). |
| `w`, `ww`, `wb ADDRESS VALUE` | Writes 32, 16 or 8 bits through the system bus. |
| `r`, `rw`, `rb ADDRESS` | Reads them. |
| `run NANOSECONDS` | Runs the time (Renode's `emulation RunFor`). |
| `pin MODEL N LEVEL` | Drives a model's input N (a port's pin from outside, a timer's channel, a DMA request). |
| `af PORT PIN FUNCTION LEVEL` | Drives a port's alternate-function input. |
| `rx UART BYTE` | Gives a UART a byte to receive. |
| `device NAME i2c CONTROLLER ADDRESS [FIRST]`, `device NAME spi CONTROLLER [FIRST]` | Puts a trace device on a controller; FIRST is its first answer. Its name must be new to the machine. |
| `set MODEL PROPERTY VALUE` | Sets a model's property (a number, or 0 and 1 for a flag). |
| `reset MODEL`, `en MODEL` | Resets a model; asks whether the bus has it switched on. |

The models' names are the platform's (timer1, i2c1, spi5i2s5, gpioPortA, dma2, flash_controller and the rest). The
replayed runs' steps are TraceRun.cs's ReplayScript's (the driver's start-up, connect, isr, poll, call, say, rxs and the
rest); scripts/usbsteps.mjs writes the USB ones but usb_try. The framework runs' steps are the monitor commands
MonitorRun.cs lists. The first run of a new steps file shows what Renode does; if the port differs, the port is what
changes.

## Layout

- cs/: the runner (renodediff): Program.cs (the commands, finding Renode, running and comparing), TraceRun.cs (the model
  runs and the replayed ones: the boards, the watches, the steps, their Renode scripts, the replay), Platform.cs (the
  connections of Renode's platform files, wired between the ported models), MonitorRun.cs (the framework runs),
  HarnessChip.cs (a chip whose time is whole nanoseconds), SparseMemory.cs (the platforms' memories), FakeCortexM.cs
  (the core's side of the NVIC).
- renode/: what Renode runs: recorder.py (the model runs), replay.py and usbdriver.py (the replayed ones), and the C#
  both sides compile (FrameworkProbe.cs, TraceDevices.cs; the runner defines CHIPSHARP, which picks the port's
  namespaces).
- steps/: the differentials.
- scripts/diff.mjs: builds the runner and runs it; scripts/usbsteps.mjs: writes the USB steps files.
- out/: the runs' files (git-ignored).

When the port's types move or change, change cs/ with them; the steps and Renode's side stay as they are.
