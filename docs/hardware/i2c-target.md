# I2C target: the chip as a device on the bus

With [`I2c`](i2c.md) the chip is the bus's controller: it asks, and the sensors answer. `I2cTarget` is the other side:
the chip has an address of its own, and another board writes to it and reads from it, as it would a sensor. This is a
Pico that keeps one number, a level, which the other board writes and reads:

```csharp
using ChipSharp.Hardware;

Pin.Output(25);
I2cTarget.Open(0, sda: 4, scl: 5, address: 66, Received, Prepared);
while (true)
{
    Pin.Write(25, Level > 127);                  // Main goes on with its own work
}

partial class Program
{
    const byte StoreLevel = 1, AskLevel = 2;     // what this device understands: its own "registers"

    static readonly byte[] Received = new byte[8];   // the runtime's from Open on: the controller's writes,
    static readonly byte[] Prepared = new byte[8];   // and the reply
    static volatile byte Level;

    [Interrupt(Event.I2cTarget)]
    static void OnBus()
    {
        Bytes8 message = default;
        var length = I2cTarget.Read(0, message);     // 0 at the start of a read: nothing was written
        if (length == 2 && message[0] == StoreLevel)
        {
            Level = message[1];
        }
        else if (length == 1 && message[0] == AskLevel)
        {
            I2cTarget.Reply(0, Level);               // what the read after this write gets
        }
    }
}
```

The other board, any that has `I2c`, writes 200 and reads it back:

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
I2c.Write(0, 66, 1, 200);                        // the command StoreLevel, and its value
int level = I2c.ReadByte(0, 66, 2);              // AskLevel, then one byte: 200 (-1 when nothing answers)
```

| Method | What it does |
|---|---|
| `I2cTarget.Open(bus, sda, scl, address, received, reply)` | Answers at `address` (8 to 119; the others are reserved) on the pins `I2c.Open` takes for the bus. `received` takes the controller's writes, `reply` keeps the bytes of `Reply`: each at least one byte, as long as the longest message its way. Both must last as long as the bus is open, so they are `static readonly` arrays (or a static `Bytes32` and the like). The controller makes the clock |
| `I2cTarget.Read(bus, data)` | Takes the write that waits into the span and returns its length; 0 when none waits. The write is gone after it |
| `I2cTarget.IsRequested(bus)` | Whether the controller is reading and waits for its first byte |
| `I2cTarget.Reply(bus, data)` | What reads get from now on, as a span or the bytes themselves (`I2cTarget.Reply(0, high, low)`); `false`, and nothing changed, when it cannot be the answer now: a write waits to be read first, or the reply before is on its way out |
| `I2cTarget.Close(bus)` | Leaves the bus; the pins are inputs again, the buffers the program's |
| `I2cTarget.Filler` | 255, what the controller reads past the reply's end |

- **A write** goes into `received` up to the controller's stop, then waits for `Read`. Bytes past the buffer's end are
  acknowledged and dropped, never stored: a controller that sends too much cannot write past the buffer. (I2C has a way
  to refuse a byte, but the RP2040 cannot use it in the middle of a message, so no chip does here.)
- **A read** gets the reply from its first byte, then 255 for each byte past it. A reply stands: any number of reads get
  it, until the program takes the controller's next write with `Read`. From then on it is gone, so a controller never
  gets the answer to an older question.
- A device with nothing to ask it, such as a sensor with one value, needs no writes: it calls `Reply` whenever it has a
  new value, or in the handler while `IsRequested`, which is before the first byte of that very read goes out.

## Events or polling

The runtime's own interrupt moves the bytes on every chip, whether or not the program has a handler. A program can then
answer whole messages in two ways, with the same methods:

- **In an `[Interrupt(Event.I2cTarget)]` method**, which runs after each write and at the start of each read. This is
  the way to take: the answer is there within microseconds, whatever `Main` does.
- **In `Main`'s loop**, asking with `Read`. Right for a program that does nothing else, or whose answers take too long
  to work out in a handler. The bus waits for the loop to come round:

```csharp
Bytes8 message = default;
while (true)
{
    if (I2cTarget.Read(0, message) > 0)
    {
        I2cTarget.Reply(0, Measure(message[0]));     // the controller's read waits here, its clock held
    }
}
```

There is no event for each byte: at 400 kHz a byte is 22 µs, which on the 8-bit chips is most of what a handler takes.

## When the program is late

I2C lets a device hold the clock low until it is ready (clock stretching), so a late program loses nothing. The chip
holds it

- when a read comes after a write, until the program has taken the write and called `Reply`. A program with no answer
  calls `Read` once more, as a loop or the handler's next run does by itself, and the controller then reads 255;
- when a write comes and the one before it is not read yet.

While the clock is held the whole bus stands still, the other devices too, and controllers do not wait for ever:
ChipSharp's `I2c` gives up after 1 ms and 50 clocks and returns `false` (or -1), and some controllers do not support a
held clock at all. So answer in the handler, or within a millisecond, and take every write with `Read`, also one the
program has no use for. When a controller has given up, repeat the message: a write that returned `true` always arrived.

[`Storage`](storage.md) writes and erases on every chip but the Uno keep the interrupts waiting while the flash works, up
to 400 ms for a sector, far longer than a controller waits: save when the bus is quiet, or have the controller ask again.

**In a handler** `Read`, `IsRequested` and `Reply` are safe: none of them waits or allocates. Keep the handler to
microseconds: the bus stands still while it runs, and so do the program's other handlers. Share values with `Main`
through `volatile` fields, and turn [interrupts off](interrupts-open-drain-pulses.md) around a pair that belongs
together. `chipsharp check` refuses a `Timing.Delay...` in a handler.

## What each chip does

| Chip | Bus, SDA, SCL | Clock | What to know |
|---|---|---|---|
| RP2040 (Pico, Pico W), RP2350 | 0 and 1, on the pins of `I2c.Open` | to 1 MHz | A 16-byte FIFO: the write after an unread one is held once its 16 bytes are full, so a shorter one is held at the message after it |
| ATmega328P (Uno, Nano, on its own) | 0: A4 (18), A5 (19) | to 400 kHz | An interrupt for every byte, which holds the clock for as long as it runs and slows the program while a message goes by. An unread write holds the next message from its address on |
| STM32F103 (Blue Pill), STM32F411 (Black Pill) | 0: PB7 (23), PB6 (22) | to 400 kHz | The byte interrupt has the highest priority, as the F103's errata ask. The bus needs its own pull-up resistors: these chips add none |
| ESP32-S3 | 0 and 1, on any two of the board's pins | to 400 kHz | An interrupt for every byte of a write, which holds the clock for some 13 µs, and one for every 32 bytes of a read. An unread write holds the next one at its first byte. The chip lets a clock it holds go by itself after 105 ms: that message is lost, and its controller sees no acknowledgement or reads 255s |

A bus is a controller's or a device's, not both: call `I2cTarget.Close` before `I2c.Open` on the same bus, and the other
way round. `chipsharp check` refuses the class on every other target:

```
ChipSharp.Hardware.I2cTarget makes the chip a device on another chip's I2C bus, which ChipSharp does not do on the target 'esp32-devkitc' (no "i2cTarget" in its file)
```

Those boards can be the controller, with `I2c`. The check also names an address that is reserved, a pin the bus does not
have, and a buffer that does not last (a `stackalloc`, a local).

**The ESP32 (not the S3) has no `I2cTarget`**: its I2C controller cannot hold the clock as a device. Espressif says so
("does not support clock stretching when operating as a slave"), and that "communication errors or data loss may occur" when
the program is late, which is what this page promises does not happen. An ESP32 can be the bus's controller, or
[an SPI peripheral](spi-peripheral.md).

On the ESP32-S3 a program that uses `Wifi` has neither class yet: it is built with ESP-IDF, and `chipsharp check` says so.

Both classes are the native code's alone: a build for the interpreter (`--engine interpreter`) is refused, by `chipsharp
check` and `build` alike ("ChipSharp.Hardware.I2cTarget is the native code's only, and this build of the target 'pico' is
for the interpreter ... Build the program to native code (--engine native, the default).").

## Wiring two boards

Three wires: SDA to SDA, SCL to SCL, and **GND to GND**. Without the common ground neither board can tell what the
other's levels are, also when both hang on one PC. Each board keeps its own supply: do not join their 5 V or 3.3 V pins
when each has its own USB cable.

**Pull-ups.** No board drives an I2C line high; resistors do. Fit one from SDA and one from SCL to 3.3 V (to 5 V
between two Unos), on one place of the bus: 4.7 kΩ up to 100 kHz, 2.2 kΩ at 400 kHz. The chips' own pull-ups are 20 to 80 kΩ, too weak but for a few
centimetres at a low clock, and the Blue Pill and the Black Pill use none at all. A sensor module on the bus usually has
the resistors already.

**A 5 V Uno or Nano with a 3.3 V board.** The Uno's pull-ups take the lines to 5 V, which the RP2040 does not stand
(its pins take 3.8 V at the most), and 3.3 V is less than the 3.5 V the Uno needs to be sure of a high. Put a two-channel
I2C level shifter between them (the small boards with two or four BSS138 MOSFETs; not a one-way buffer such as a
74AHCT125, as both boards pull both lines): its low side to the 3.3 V board's 3V3, SDA and SCL, its high side to
the Uno's 5V, A4 and A5, its GND to both. It carries the pull-ups, 10 kΩ each side, enough for 100 kHz. The ESP32-S3's
pins take 3.6 V at the most, so it needs the shifter too.

| Pico | Shifter, low side | Shifter, high side | Uno |
|---|---|---|---|
| GP4 (SDA) | LV1 | HV1 | A4 (SDA) |
| GP5 (SCL) | LV2 | HV2 | A5 (SCL) |
| 3V3 | LV | HV | 5V |
| GND | GND | GND | GND |

The Blue Pill's and the Black Pill's PB6 and PB7 stand 5 V while the board has power, so they can go straight to the
Uno, with 4.7 kΩ from each line to the Uno's 5V and none to 3.3 V.

## Checked how

`tools/rp2040-sim/two-chips.mjs` runs two programs on two simulated boards with their buses joined
([Two boards in the simulator](simulator.md#two-boards-in-the-simulator)): a Pico, an RP2350 and an Uno, each as the
controller of another, passed. The STM32F103 and F411 run in Renode with a script as the controller (`Stm32DeviceModeRenodeTests`), and the ESP32-S3 in ChipSharp's own
simulator, the same way. The simulators have no device side of their own, so it was written for this from the same
datasheets as the runtime: it shows that the two agree, not that a chip does the same. **Not yet tried on a real board.**

The facts are from:

- [RP2040 datasheet](https://datasheets.raspberrypi.com/rp2040/rp2040-datasheet.pdf), 4.3 (I2C) and
  Table 643 (the pins' highest voltage); [RP2350 datasheet](https://datasheets.raspberrypi.com/rp2350/rp2350-datasheet.pdf),
  12.2 (I2C).
- [ATmega328P datasheet](https://ww1.microchip.com/downloads/aemDocuments/documents/MCU08/ProductDocuments/DataSheets/ATmega48A-PA-88A-PA-168A-PA-328-P-DS-DS40002061B.pdf),
  Microchip DS40002061B: 22 (the two-wire interface), Table 29-14 (0.7 VCC for a high, and the pull-ups by clock and
  line). Its errata sheet, DS80000855, 2.3.1, "TWI Data Setup Time Can Be Too Short", is about a device on the bus; the
  runtime waits between the byte and the clock, as it asks. (The sheet itself could not be downloaded when this was
  written: its text is known from an extract, and the datasheet's 41.8 names the same erratum.)
- [RM0008](https://www.st.com/resource/en/reference_manual/rm0008-stm32f101xx-stm32f102xx-stm32f103xx-stm32f105xx-and-stm32f107xx-advanced-armbased-32bit-mcus-stmicroelectronics.pdf)
  Rev 21, 26 and [RM0383](https://www.st.com/resource/en/reference_manual/rm0383-stm32f411xce-advanced-armbased-32bit-mcus-stmicroelectronics.pdf)
  Rev 4, 18: the STM32s' I2C.
- [ES096](https://www.st.com/resource/en/errata_sheet/es0096-stm32f101x8b-stm32f102x8b-stm32f103x8b-device-errata-stmicroelectronics.pdf)
  Rev 15, 2.8.1, the errata of the STM32F103x8 and xB: a byte handled late may be read twice or missed, hence the highest
  priority. [ES0287](https://www.st.com/resource/en/errata_sheet/es0287-stm32f411xcxe-device-errata-stmicroelectronics.pdf)
  Rev 6 (the STM32F411) has no such entry.
- [DS5319](https://www.st.com/resource/en/datasheet/stm32f103c8.pdf) Rev 20 and
  [DS10314](https://www.st.com/resource/en/datasheet/stm32f411ce.pdf) Rev 8: PB6 and PB7 are 5 V tolerant.
- [ESP32-S3 Technical Reference Manual](https://documentation.espressif.com/esp32-s3_technical_reference_manual_en.pdf)
  v1.8, 27.4.3 (the held clock), 27.4.8 (the 105 ms) and 27.4.10 (the FIFOs);
  [ESP32-S3 datasheet](https://documentation.espressif.com/esp32-s3_datasheet_en.pdf) v2.2, the DC characteristics (3.6 V).
  Its [errata](https://docs.espressif.com/projects/esp-chip-errata/en/latest/esp32s3/index.html), v1.4, have nothing on I2C.
- The ESP32: [ESP-IDF v6.1.1's I2C page](https://docs.espressif.com/projects/esp-idf/en/v6.1.1/esp32/api-reference/peripherals/i2c.html)
  (the two quotations), and its [Technical Reference Manual](https://documentation.espressif.com/esp32_technical_reference_manual_en.pdf)
  v5.9, 21.3.3 ("the SCL becomes an input signal") and 21.4, whose registers have nothing to hold the clock with. Its
  [errata](https://docs.espressif.com/projects/esp-chip-errata/en/latest/esp32/index.html), v3.1, do not mention I2C.
