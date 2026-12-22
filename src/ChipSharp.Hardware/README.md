# ChipSharp.Hardware

What a [ChipSharp](https://github.com/ahmedseada/ChipSharp) program references to use the chip: pins, delays, timers
and interrupts, serial ports, I2C, SPI, analog inputs and outputs, PWM, bit streams and storage. ChipSharp compiles C# ahead of
time into native code for microcontrollers (Arduino, Raspberry Pi Pico, ESP32, STM32 and more); the
[`chipsharp` tool](https://www.nuget.org/packages/ChipSharp) builds a program that references this package for the
board you name, and each call here becomes the chip's own code. On .NET itself the members throw
`PlatformNotSupportedException`: they run on a chip, or in its simulator.

**Status: early.** Only the Arduino Uno has run every example on a real board, and the Arduino Nano most of its
own; every other board has so far run in simulators and emulators only
([status by chip](https://github.com/ahmedseada/ChipSharp/blob/main/docs/targets/index.md#status-by-chip)).

## Install and use

```powershell
dotnet tool install -g ChipSharp        # the chipsharp command
dotnet new console -n Blink
cd Blink
dotnet add package ChipSharp.Hardware
```

The project file then has:

```xml
<PackageReference Include="ChipSharp.Hardware" Version="0.2.0" />
```

```powershell
dotnet build -c Release
chipsharp build bin\Release\net10.0\Blink.dll -t uno               # chipsharp-output\uno\Blink.hex
chipsharp flash bin\Release\net10.0\Blink.dll -t uno --port COM5   # builds, then flashes it
```

`chipsharp build` runs LLVM's clang (and, for an AVR board such as the Uno, the clang inside Zig; for the Xtensa
boards, Espressif's LLVM); `chipsharp flash` runs the board's flasher (avrdude, esptool, probe-rs, ...). The
[`ChipSharp` tool's page](https://www.nuget.org/packages/ChipSharp) says what each board needs, and
[the README's quick start](https://github.com/ahmedseada/ChipSharp#quick-start) how to set them up.

## What is in it

| Type | What for | Page |
|---|---|---|
| `Pin` | Outputs, inputs with pull-ups and pull-downs, open-drain lines, pulses, and the pin event | [Pins](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/pins.md) |
| `Timing`, `Clock` | Delays, the timer event (`EveryMilliseconds`), and the date and time (`Clock.Start`, `DateTime.Now`) | [Interrupts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/interrupts.md), [date and time](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/date-and-time.md) |
| `[Interrupt(Event...)]`, `Interrupts` | A method the chip runs on a timer, pin or serial event; interrupts off around shared data | [Interrupts](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/interrupts.md) |
| `Uart` | Serial ports (the console is `Console`) | [Serial ports](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/uart.md) |
| `ConsolePort` | The console's own port as raw bytes, for a binary link with a PC, with no runtime text on it | [The console's port](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/console-port.md) |
| `I2c`, `Spi`, `SpiFrames` | The buses, and frames of 1 to 16 bits on SPI | [I2C](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/i2c.md), [SPI](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/spi.md) |
| `I2cTarget`, `SpiPeripheral` | The chip as a device on another board's bus, at an address or behind a select pin (the Pico, the RP2350, the Uno and Nano, the Blue Pill, the Black Pill, the ESP32-S3, and the ESP32 for `SpiPeripheral` only) | [I2C target](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/i2c-target.md), [SPI peripheral](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/spi-peripheral.md) |
| `Adc`, `Pwm` | Analog inputs and PWM outputs | [ADC](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/adc.md), [PWM](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/pwm.md) |
| `Dac` | Analog outputs, where the chip has a DAC (the ESP32's, the STM32H743's) | [Analog outputs](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/dac.md) |
| `Bitstream` | Pins the chip times itself, for WS2812 LEDs (the RP2040's and the RP2350's PIO, the ESP32s' RMT) | [Bit streams](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/bitstream.md) |
| `PulseCounter` | A pin's edges counted in hardware, a frequency measured, a pin held high for an exact number of periods | [Pulse counters](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/pulse-counter.md) |
| `Storage` | The flash the program leaves free, or the data EEPROM: bytes that stay without power | [Storage](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/storage.md) |
| `ExternalFlash` | The board's own flash chip, mapped into memory (the WeAct STM32H743's 8 MB): read, written and erased | [External flash](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/external-flash.md) |
| `UsbKeyboard`, `UsbMouse`, `UsbGamepad`, `UsbMidi`, `UsbDisk` | The board as a USB keyboard, mouse, gamepad, MIDI device or drive, beside the console on the chip's own USB port | [USB devices](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/usb-devices.md) |
| `SdBus` | The 4-bit SD bus of a chip with an SD host controller, under ChipSharp.Components' `SdCardSdio` | [SD bus](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/sd-bus.md) |
| `CameraBus` | The parallel bus of a camera sensor on the ESP32-CAM, under ChipSharp.Components' `Ov2640` | [Camera bus](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/camera-bus.md) |
| `Bytes8` … `Bytes256`, `Text16`, `Text32` | Buffers of bytes and chars on the stack, with no heap, passed where a span is wanted | [Stack buffers](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/what-compiles.md#stack-buffers) |
| `I2s` | Digital audio on an I2S bus: microphones and amplifiers, with DMA | [I2S audio](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/i2s.md) |
| `Memory` | How much of the heap is free, and ESP-IDF's own free RAM in a Wi-Fi program | [How much is free](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/memory.md#how-much-is-free-memory) |
| `Registers` | A chip's registers, read and written directly | [Hardware](https://github.com/ahmedseada/ChipSharp/blob/main/docs/hardware/index.md) |

Drivers for parts (LCDs, sensors, motors, ...) are in
[ChipSharp.Components](https://www.nuget.org/packages/ChipSharp.Components), which brings this package with it.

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

Both were built with the `chipsharp` tool from projects that reference this package. What compiles where, in full:
[what C# compiles today](https://github.com/ahmedseada/ChipSharp/blob/main/docs/language/what-compiles.md).

## More

- [The README](https://github.com/ahmedseada/ChipSharp#readme): the boards, the quick start, how it works
- [The documentation](https://github.com/ahmedseada/ChipSharp/blob/main/docs/index.md) and
  [the examples](https://github.com/ahmedseada/ChipSharp/tree/main/examples)
- [Changes](https://github.com/ahmedseada/ChipSharp/blob/main/CHANGELOG.md)

Copyright 2026 Ahmed Seada, under the [Apache License 2.0](https://github.com/ahmedseada/ChipSharp/blob/main/LICENSE).
