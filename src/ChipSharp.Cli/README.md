# ChipSharp

**C# compiled ahead of time for microcontrollers.** You write an ordinary C# program and build it with `dotnet build`
as usual; `chipsharp` then compiles it into native code for the chip, a file you flash onto an Arduino, a Raspberry Pi
Pico, an ESP32 or an STM32 board as you would a program written in C. There is no .NET runtime, virtual machine or
operating system on the chip: only your program, a small runtime written in C and, when the program needs one, a heap
with a garbage collector.

This package is the `chipsharp` command, a .NET tool. Your program references
[ChipSharp.Hardware](https://www.nuget.org/packages/ChipSharp.Hardware) for pins, timers, serial ports, I2C, SPI,
analog inputs and PWM, and [ChipSharp.Components](https://www.nuget.org/packages/ChipSharp.Components) for the parts
(LCDs, sensors, motors, ...).

**Status: early.** Only the Arduino Uno has run every example on a real board, and the Arduino Nano most of its
own; every other board has so far run in simulators and emulators only
([status by chip](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/index.md#status-by-chip)).

## Install

```powershell
dotnet tool install -g ChipSharp
chipsharp --version
chipsharp setup -t uno          # the compilers and flashers that board needs (from 0.2.0)
```

It needs the [.NET 10 SDK](https://dot.net). ChipSharp is developed and tested on Windows, and its PC target (`host`)
makes Windows x64 programs. Everything `chipsharp build` needs of its own is inside this package: the target files,
the chips' runtimes and the library substitutes. The compilers and flashers it runs are installed apart:
`chipsharp setup -t <board>` (from 0.2.0) downloads the ones that board needs into `%LOCALAPPDATA%\ChipSharp\tools`,
each checked by its SHA-256, nothing run and no PATH changed, and `chipsharp setup -t <board> --check` says what is
there and what is missing ([chipsharp setup](https://github.com/ahmedseada/ChipSharp/blob/main/docs/tools/setup.md)).
The table below is the same, by hand.

## Use

```powershell
dotnet new console -n Blink
cd Blink
dotnet add package ChipSharp.Hardware
```

Write `Program.cs`:

```csharp
using ChipSharp.Hardware;

Pin.Output(13);                 // the Uno's LED "L", on D13
while (true)
{
    Pin.Toggle(13);
    Timing.DelayMilliseconds(500);
}
```

```powershell
dotnet build -c Release
chipsharp build bin\Release\net10.0\Blink.dll -t uno               # chipsharp-output\uno\Blink.hex
chipsharp flash bin\Release\net10.0\Blink.dll -t uno --port COM5   # builds, then flashes it with avrdude
```

- `-t` names the board: `uno`, `nano`, `pico`, `esp32c3-supermini`, `bluepill`, ... (`chipsharp targets list`; the
  [chips and boards](https://github.com/ahmedseada/ChipSharp#chips-and-boards)). Without it, `build` makes a
  Windows `.exe` of the program (`-t host`), which needs no .NET to run.
- `chipsharp check <program.dll> -t <board>` says whether the program compiles for the board, and if not, where and
  what to write instead.
- [The chipsharp command](https://github.com/ahmedseada/ChipSharp/blob/main/docs/tools/chipsharp-command.md) has
  every command, option and environment variable.

## What each board needs

| For | Install |
|---|---|
| The Arm and RISC-V boards (`pico`, `rp2350-zero`, `bluepill`, `blackpill-f411`, `weact-h743`, `nrf52840-supermini`, `ch32v003-evt`, `ch32v003-core`, `esp32c3-supermini`, `esp32c5-devkitc`, `esp32c5-mini`, `esp32c6-supermini`), and the PC | [LLVM](https://github.com/llvm/llvm-project/releases) (clang and ld.lld; ChipSharp is tested with 23.1): `winget install LLVM.LLVM`. Found in `C:\Program Files\LLVM\bin`, on the PATH, or where `CHIPSHARP_LLVM_BIN` says |
| The AVR boards: `uno`, `nano`, `promicro`, `attiny85`, `digispark` | [Zig](https://ziglang.org/download/) 0.17 or later alone (no LLVM needed), whose clang has the AVR code generator LLVM's Windows builds lack: [setting up for the Uno](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/uno.md#setting-up-for-the-uno) (`CHIPSHARP_ZIG`) |
| The Xtensa boards: `esp32-devkitc`, `esp32-cam`, `esp32s3-devkitc`, `esp32s3-n16r8`, `d1-mini` | [Espressif's LLVM](https://github.com/espressif/llvm-project/releases) (esp-clang, esp-22.1.4) alone (no LLVM needed): [setting up for the ESP32 and the ESP32-S3](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/esp32-esp32s3.md#setting-up-for-the-esp32-and-the-esp32-s3) (`CHIPSHARP_ESP_CLANG`) |
| `pfs154-bare`, `stm8s103-board` | [SDCC](https://sdcc.sourceforge.net/) 4.6: [PFS154 and STM8S103](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/pfs154-stm8s103.md) (`CHIPSHARP_SDCC`) |
| Flashing an Uno, a Nano, a Pro Micro, an ATtiny85 or an ATmega328P on its own | avrdude, which comes with the [Arduino IDE](https://www.arduino.cc/en/software): [build, simulate and flash](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/uno.md#build-simulate-and-flash); a chip with no bootloader through an Uno as ISP or a USBASP (`--programmer usbasp`): [flashing through ISP](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/atmega328p.md#flashing-through-isp) |
| Flashing a Pico, an RP2350-Zero or an nRF52840 SuperMini | Nothing: `chipsharp flash` copies the `.uf2` onto the board's boot drive |
| Flashing an ESP32, ESP32-S3, ESP32-C3, -C5, -C6 or ESP8266 board | [esptool](https://github.com/espressif/esptool) (`py -m pip install esptool`) |
| Flashing a Blue Pill, a Black Pill or a WeAct H743 | [probe-rs](https://probe.rs) and an ST-LINK: [flashing the Blue Pill](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/bluepill.md#flashing-the-blue-pill) |
| Flashing a CH32V003 | [wlink](https://github.com/ch32-rs/wlink) and a WCH-LinkE: [flashing the CH32V003](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/ch32v003.md#flashing-the-ch32v003) |
| Flashing a Digispark, an STM8S103 or a PFS154 | micronucleus, stm8flash, easypdkprog: [ATtiny85](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/attiny85.md#setting-up-for-the-attiny85), [flashing the PFS154 and the STM8S103](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/pfs154-stm8s103.md#flashing-the-pfs154-and-the-stm8s103) |

No board? The simulators in the repository run the same `.uf2` and `.hex` files, and so does
[Wokwi](https://wokwi.com) in the browser: [run it](https://github.com/ahmedseada/ChipSharp#run-it).

## Two kinds of chips

**Tier 1, chips without a heap** (the Uno, the Nano, the Pro Micro, the ATtiny85, the CH32V003, ...): numbers, floats,
structs, enums, arrays and spans, generics, static fields, text printed without making strings, and interrupts. No
`new` of a class. This one, for the Uno (`-t uno`), counts the presses of a button with a debounce in a timer
interrupt:

```csharp
// Tier 1, a chip without a heap: an Arduino Uno (2 KB of RAM). A timer interrupt every 5 ms reads a push button on
// D2 (to GND), debounced, and blinks the LED "L" on D13; Main counts the presses and prints them on the serial port
// (115200 baud). Static fields, a struct, an interrupt handler and a volatile flag: no object is ever made.
using ChipSharp.Hardware;

Pin.Output(Board.Led);
Pin.Input(Board.Button, Pull.Up);   // high until the button pulls it to GND
Timing.EveryMilliseconds(5);        // Board.Tick runs every 5 ms, whatever Main is doing

var presses = 0;
while (true)
{
    if (Board.TakePress())
    {
        presses++;
        Console.WriteLine($"presses: {presses}");
    }
}

static class Board
{
    public const int Led = 13;      // the LED "L"
    public const int Button = 2;    // D2

    static Debouncer button;        // the interrupt's alone
    static int ticks;
    static volatile bool pressed;   // set by the interrupt, taken by Main

    public static bool TakePress()
    {
        if (!pressed)
        {
            return false;
        }

        pressed = false;
        return true;
    }

    [Interrupt(Event.Timer)]
    static void Tick()
    {
        if (button.Update(!Pin.Read(Button)))
        {
            pressed = true;
        }

        if (++ticks == 100)         // 100 ticks of 5 ms: the LED changes every half second
        {
            ticks = 0;
            Pin.Toggle(Led);
        }
    }
}

// A button that counts only once it has read the same for 4 ticks in a row (20 ms), so its bounces do not.
struct Debouncer
{
    byte _count;
    bool _down;

    // True once for each press.
    public bool Update(bool down)
    {
        if (down == _down)
        {
            _count = 0;
            return false;
        }

        if (++_count < 4)
        {
            return false;
        }

        _count = 0;
        _down = down;
        return down;
    }
}
```

**Tier 2, chips with a heap and the garbage collector** (the Pico, the RP2350, the ESP32s, the STM32s, the
nRF52840, ...): the whole language, with classes, strings, `List<T>` and `Dictionary<TKey, TValue>`, and `try`/`catch`.
This one, for the Pico (`-t pico`), is a small command prompt on its console:

```csharp
// Tier 2, a chip with a heap and the garbage collector: a Raspberry Pi Pico. A small command prompt on its console
// (UART0, GPIO 0 and 1 at 115200 baud; build for pico-usb to have it on the Pico's own USB port). A class, a List and a
// Dictionary, strings, and try/catch: a mistyped command is answered, and the prompt goes on.
using ChipSharp.Hardware;

var prompt = new Prompt(led: 25);
Console.WriteLine("Commands: led on, led off, blink <times>, sum <numbers>, history");
while (true)
{
    Console.Write("> ");
    var line = Console.ReadLine();
    try
    {
        Console.WriteLine(prompt.Run(line ?? ""));
    }
    catch (FormatException)
    {
        Console.WriteLine("whole numbers only, e.g. sum 1 2 3");
    }
    catch (OverflowException)
    {
        Console.WriteLine("that number is too big");
    }
    catch (IndexOutOfRangeException)
    {
        Console.WriteLine("that command needs a number, e.g. blink 3");
    }
    catch (ArgumentException e)
    {
        Console.WriteLine(e.Message);
    }
}

sealed class Prompt
{
    readonly int _led;
    readonly List<string> _history = new();
    readonly Dictionary<string, int> _counts = new();

    public Prompt(int led)
    {
        _led = led;
        Pin.Output(led);
    }

    public string Run(string line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "";
        }

        var command = words[0];
        _history.Add(line);
        _counts[command] = _counts.TryGetValue(command, out var count) ? count + 1 : 1;
        switch (command)
        {
            case "led" when words.Length == 2 && words[1] is "on" or "off":
                Pin.Write(_led, words[1] == "on");
                return $"LED {words[1]}";
            case "blink":
                var times = int.Parse(words[1]);
                for (var i = 0; i < times; i++)
                {
                    Pin.Write(_led, true);
                    Timing.DelayMilliseconds(200);
                    Pin.Write(_led, false);
                    Timing.DelayMilliseconds(200);
                }

                return $"blinked {times} times";
            case "sum":
                var total = 0;
                for (var i = 1; i < words.Length; i++)
                {
                    total += int.Parse(words[i]);
                }

                return $"= {total}";
            case "history":
                return string.Join("\n", _history.ToArray()) + $"\n({_counts.Count} different commands)";
            default:
                throw new ArgumentException($"unknown command '{command}'");
        }
    }
}
```

Both were built with this package's `chipsharp`, from projects that reference the `ChipSharp.Hardware` package. What
compiles where, in full: [what C# compiles today](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/what-compiles.md).

## More

- [The README](https://github.com/ahmedseada/ChipSharp#readme): the boards, the quick start, how it works
- [The documentation](https://github.com/ahmedseada/ChipSharp/blob/main/docs/index.md): a page for each chip, the
  language, the hardware and the parts
- [The examples](https://github.com/ahmedseada/ChipSharp/tree/main/examples): a project for each board and part
- [Changes](https://github.com/ahmedseada/ChipSharp/blob/main/CHANGELOG.md)

Copyright 2026 Ahmed Seada, under the [Apache License 2.0](https://github.com/ahmedseada/ChipSharp/blob/main/LICENSE).
The runtime pieces others wrote, which are compiled into the programs, keep their own licenses: `THIRD-PARTY-NOTICES.txt`
in this package.
