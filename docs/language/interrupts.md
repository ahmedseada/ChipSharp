# Interrupts

A `static void` method with no parameters marked `[Interrupt(...)]` runs when its event happens, whatever `Main` is
doing; nothing in the program calls it. Plain calls start the events:

```csharp
using ChipSharp.Hardware;

Pin.Output(25);
Timing.EveryMilliseconds(500);   // or EveryMicroseconds, AfterMilliseconds (once), AfterMicroseconds; Stop
while (true)
{
}

partial class Program
{
    [Interrupt(Event.Timer)]
    static void Toggle() => Pin.Toggle(25);
}
```

`Pin.Watch`, `WatchRising` and `WatchFalling` run the `[Interrupt(Event.Pin)]` method when a pin changes (`Pin.Unwatch`
stops it), `Uart.Watch` the `[Interrupt(Event.Uart)]` method when bytes arrive on a serial port, and a chip that is a
device on another board's bus runs `[Interrupt(Event.I2cTarget)]` ([I2C target](../hardware/i2c-target.md)) and
`[Interrupt(Event.SpiPeripheral)]` ([SPI peripheral](../hardware/spi-peripheral.md)) for each message. The target file says which interrupt each event uses; a PC has none, so such a program builds for a chip
only. `chipsharp check` enforces the rules, naming the place that breaks one:

| Rule | Why |
|---|---|
| One `static void` method without parameters per event, and one for every event the program starts | The chip calls it with nothing to pass, and an event without a handler would stop the chip |
| A static field shared with `Main` is `volatile`, and an `int`, `uint`, `bool`, ... (not a `long`, a `double` or a struct) | Otherwise `Main` may keep a copy and never see the change, or see half of it |
| A handler does not wait (`Timing.Delay...`, `Console.Read`, `Console.ReadLine`, `Pin.PulseIn`) | The interrupt that ends the wait cannot come while a handler runs; a pulse's wait holds every other event back |
| A handler makes no object (`new`, a box, text, a lambda, `+=` on an event); printing numbers, bools, chars, enums, dates and `IpAddress`es makes none: `Console.WriteLine($"{count} at {Wifi.Address}")`, `Console.WriteLine(x)` and `Console.WriteLine("{0}", x)` write them straight to the console, their box never made | The heap may be in the middle of an allocation or a collection |
| A handler stores no object: no reference but `null` into a static field, an object, an array or through a `ref` | The collector may be half way through: an object moved to where it has already looked would be freed while in use. Read objects, store numbers and bools, keep references in locals |

**What a `volatile` field promises.** One `volatile` flag hands over everything else, as C# says: what you write before you
set it is in memory when the handler sees it set, and what you read after you have read it is read then, not earlier. So
arrays, objects' fields and structs in arrays need nothing more:

```csharp
data[0] = 11;                // static readonly int[] data: ordinary ints
ready = true;                // static volatile bool ready: from here on the handler may read data
while (!done) { }            // static volatile bool done: the handler sets it last
Console.WriteLine(data[1]);  // what the handler wrote there before it set done
```

It costs no instruction, but the compiler may keep fewer values in registers across it. `Interrupts.Off` and `Restore`,
`Registers.Read` and `Write` and every other call of ChipSharp.Hardware keep the same order. It holds between `Main` and
the handlers, which run on one core on every target: a second core is never started, and in an ESP-IDF build on the ESP32
or the ESP32-S3 both run on core 1, beside ESP-IDF's own tasks on core 0. C# lets a `volatile` read come before an earlier
`volatile` write of another field; here they stay in the order you wrote them.

A struct a handler fills goes in an array (`static readonly Packet[] Box = new Packet[1];`) beside a `volatile` flag. A copy
of it is yours from the statement that makes it, whatever its size and wherever it goes from there:

```csharp
if (full)                    // static volatile bool full: the handler sets it when Box[0] is whole
{
    var packet = Box[0];     // copied here, once
    full = false;            // from here on the handler may fill Box[0] again
    Handle(packet);          // still the packet that was copied
}
```

Take the copy before you clear the flag: a handler that writes `Box[0]` while it is copied leaves you half of each packet, as
on .NET.

The rules hold for everything a handler runs: the methods it calls, virtual calls and the delegates it invokes. A chip
may watch fewer pins than it has: the PFS154 only PA0 and PB0, and the CH32V003 one pin of each number at a time (PC3
or PD3, its EXTI lines); `check` refuses the others given as constants (see [CH32V003](../targets/ch32v003.md)).
`examples/pico-traffic-light-m3` shows the usual shape: the handler sets a `volatile bool`, and `Main` does the rest.
