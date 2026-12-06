# {Chip}

> **A chip page's template.** For a new chip:
>
> 1. Copy this file to `docs/targets/{chip}.md`, the chip's name in lower case as the other pages have it
>    (`esp32c6.md`, `stm32f103c8.md`, `nrf52840.md`, `atmega32u4.md`).
> 2. Replace every `{...}` and fill the tables from the chip's target files and its manuals. Keep the headings and
>    their order, so every chip's page reads the same; leave a section out only when the chip has nothing for it.
> 3. Link the page: a line in [the documentation's index](../index.md#targets), the boards in the README's
>    [chip tree](../../README.md#chips-and-boards), a row in [Status by chip](index.md#status-by-chip), and the boards in
>    the tables of [Targets: what a chip has](index.md).
> 4. Two chips that share most of what is said of them (as the ESP32 and the ESP32-S3 do) keep a page each for what is
>    their own and a shared page for the rest, as [ESP32 and ESP32-S3 (Xtensa)](esp32-esp32s3.md) does.
>
> Then delete this note.

Milestone {M?} ({done, or planned}) is {Vendor}'s {Chip} (`{board-target}`, the {board's name}): {cores and
instruction set}, {clock}, {flash} of flash and {RAM} of RAM{, a heap of N KB | , so no heap}. It is built through the
`{llvm | c}` code generator ({triple, CPU and flags; the toolchain}), with the chip's facts as data
(`targets/chip/{chip}.json`, each with its source) and its registers from {the vendor's SVD} (`chips/{chip}.json`).
On it run {the whole language, with the heap and the garbage collector | the language without a heap} and
{what of `ChipSharp.Hardware`}. What the chip does not do, and what has not been tried on a real board, is in
[The {Chip} limits](#the-chip-limits).

```powershell
cd examples\{chip}-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\{Name}.dll -t {board-target}      # chipsharp-output\{board-target}\{Name}.{bin | hex | uf2}
chipsharp flash bin\Release\net10.0\{Name}.dll -t {board-target}      # builds, then {the flasher} writes it
chipsim {chip} chipsharp-output\{board-target}\{Name}.{bin | hex | elf} --ms 1600  # or run it in the simulator
```

```
{the memory report chipsharp build prints}
```

## What the chip has

| | {board's name} (`{board-target}`) |
|---|---|
| The program's core | {the core, its FPU; other cores held in reset} |
| CPU clock | {the clock, and who sets it: the ROM, the runtime} |
| Memory for the program | {flash and RAM, their addresses} |
| Heap, stack | {the heap, or none; the stack's reserve} |
| Flash, the image | {the image format and where the flasher writes it} |
| USB, the console | {the board's USB ports; where `Console` goes, its baud rate} |
| Time | {the timer the clock counts on, its ticks a microsecond} |
| Pins a program has | {the GPIOs; those that are inputs only or not brought out} |
| Serial ports | {the UARTs, their pins, their baud rates} |
| I2C | {the buses, their pins, their clocks} |
| SPI | {the buses, their pins, their clocks} |
| Analog inputs | {how many, their bits, the reference; a temperature sensor} |
| PWM | {how many outputs, on how many frequencies, from what to what} |
| The board's LED | {the pin, and whether it is lit high or low} |
| Wokwi's part | {the part, or none} |

## Setting up for the {Chip}

From ChipSharp 0.2.0, `chipsharp setup -t {board}` installs {the tools its target file's `"tools"` names}:
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| {The toolchain} | {why this chip needs it; where ChipSharp looks for it (`CHIPSHARP_...`, `D:\Tools\...`, the PATH); the tests that need it are skipped, saying why, without it} |
| {The flasher} | Only to flash a board: {where to get it; where ChipSharp looks for it} |
| {The USB driver} | {the board's USB bridge or the chip's own USB, and its driver} |

## Build, simulate and flash

- **Build.** `chipsharp build -t {board-target}` {what it writes, and what it prints}.
- **In the simulator.** `chipsim {chip} {Name}.{image} --ms 2000` {what it runs, and the options for the pins and buses
  it has: `--input`, `--send`, `--i2c`, `--spi`, `--adc`}.
- **In Wokwi.** {what to upload, or: Wokwi has no {Chip} part}.
- **On a board.** `chipsharp flash {Name}.dll -t {board-target}` {the tool it runs, the port, the USB ids, what to do
  when it cannot connect}.

## The {Chip}'s pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take {the numbers a program gives: GPIO numbers, or port * 8 + bit}.
`chipsharp check -t {board-target}` names them as {the board's labels} do, and refuses a pin the chip does not have.

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| {n} | {label} | {the serial port, PWM, an analog input, a bus, a strapping pin} |

## The console

{Where `Console.Write` goes and where `Console.Read` reads, at what speed; what a failure prints.}

## The {Chip}'s runtime

{The runtimes it is built from (`src/ChipSharp.Runtime.{Chip}`), and how each part of the hardware contract is done:}

- **The clock.** {the CPU's clock, the timer that counts the time}
- **The events.** {the timer, pin and uart events, their interrupts}
- **The buses.** {I2C and SPI: the peripherals, their pins and clocks}
- **The analog inputs and PWM.** {the ADC and its calibration; the PWM's timers}

## What runs on the {Chip}

{What the conformance suite and the corpora show on the chip: what prints what .NET prints, and what is refused.}

## Examples for the {Chip}

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t {board-target}` in their folders, or flashed with
`chipsharp flash ... -t {board-target}`; each has a `README.md` with its wiring and a `chipsim {chip}` command.

| Example | What it does | {Chip} |
|---|---|---|
| `{chip}-blink` | {what it does} | {flash, RAM} |

## The {Chip} in chipsim

{What `chipsim {chip}` models, from which manuals, and how it was checked.}

## The {Chip} limits

What the {Chip} does not do, and what has not been tried on a board. A limit a program can reach is refused by
`chipsharp check` or the build before the program runs, unless the row says otherwise.

| What | Where it stands |
|---|---|
| The heap | {its size, or none: what is refused} |
| The flash | {its size; what does not fit} |
| Pins | {the pins a program cannot have} |
| **Not yet tried on a real board** | {what has run only in chipsim} |
