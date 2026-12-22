# SPI peripheral: the chip as a device on the bus

With [`Spi`](spi.md) the chip is the bus's controller. `SpiPeripheral` is the other side: another board selects the chip
and clocks it, as it would a display or a memory. A transfer is everything between the select pin going low and going
high again; the controller's bytes come in while the reply's go out, one for one. This is a Pico that keeps one number,
a level, which the other board writes and reads:

```csharp
using ChipSharp.Hardware;

Pin.Output(25);
SpiPeripheral.Open(0, sck: 18, tx: 19, rx: 16, select: 17, mode: 1, Received, Prepared);
while (true)
{
    Pin.Write(25, Level > 127);                  // Main goes on with its own work
}

partial class Program
{
    const byte StoreLevel = 1, AskLevel = 2;     // what this device understands
    const byte Ready = 100;                      // the first byte of its answers: not 255, which is no answer

    static readonly byte[] Received = new byte[8];   // the runtime's from Open on: the controller's bytes,
    static readonly byte[] Prepared = new byte[8];   // and the reply
    static volatile byte Level;

    [Interrupt(Event.SpiPeripheral)]
    static void OnTransfer()
    {
        Bytes8 message = default;
        var length = SpiPeripheral.Read(0, message);
        if (length == 2 && message[0] == StoreLevel)
        {
            Level = message[1];
        }
        else if (length > 0 && message[0] == AskLevel)
        {
            SpiPeripheral.Reply(0, Ready, Level);    // what the next transfer gets
        }
    }
}
```

The other board, any that has `Spi`, writes 200 and reads it back:

```csharp
Pin.Write(17, true);                             // the select, high before it is an output
Pin.Output(17);
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 1);

Span<byte> answer = stackalloc byte[2];
Exchange([1, 200], answer);                      // StoreLevel; what comes back is nothing yet
Exchange([2], answer[..1]);                      // AskLevel: the answer to it is in the next transfer
Exchange([0, 0], answer);                        // 100 200

static void Exchange(ReadOnlySpan<byte> write, Span<byte> read)
{
    Pin.Write(17, false);
    Spi.Transfer(0, write, read);
    Pin.Write(17, true);
    Timing.DelayMicroseconds(50);                // the device gets ready for the next one
}
```

| Method | What it does |
|---|---|
| `SpiPeripheral.Open(bus, sck, tx, rx, select, mode, received, reply)` | Listens on the bus: 8 bits, the most significant first, in the controller's SPI `mode`. `tx` sends and `rx` receives, as this chip sees them. `received` takes the controller's bytes, `reply` keeps the bytes of `Reply`: each at least one byte, as long as the longest transfer. Both must last as long as the bus is open, so they are `static readonly` arrays (or a static `Bytes32` and the like) |
| `SpiPeripheral.Read(bus, data)` | Takes the bytes of the transfer that waits into the span and returns how many; 0 when none waits. The transfer is gone after it |
| `SpiPeripheral.Reply(bus, data)` | What the next transfer gets, as a span or the bytes themselves, once; again before that transfer replaces it. `false`, and nothing changed, when it cannot be the next one's: a transfer waits to be read first, or one is running |
| `SpiPeripheral.Close(bus)` | Leaves the bus; the pins are inputs again, the buffers the program's |
| `SpiPeripheral.Filler` | 255, what the controller reads when there is no reply, and past a reply's end |

## SPI cannot wait

The controller's clock takes a byte whether the device has one or not. There is no line to say "not yet", so:

- **The answer to a transfer goes out in the next one**, and must be there before it starts. That is why the controller
  above sends the question, pauses, and then reads.
- **A reply goes out once.** A transfer that finds no new reply reads 255s, so a late program shows as filler and never
  as an old answer. Begin answers with a byte that is not 255 (`Ready` above) and the controller knows which it has;
  when it reads 255 there, it asks again.
- **A transfer the program has not read yet is kept, and the next one is dropped** whole, and reads filler. The bytes
  past the received buffer's end are dropped, never stored: a controller that sends too much cannot write past it.
- **A transfer the chip could not follow is dropped whole**: one that began before the chip was ready again, or whose
  bytes came faster than it could take them. The program never sees one with a hole in it.
- **A pause between transfers** is the controller's to leave: the chip's own time in the table below, and the handler's.

When a device needs time to work out an answer, give it a spare pin that it raises when the reply is there, and let the
controller wait for the pin.

## Events or polling

The runtime moves the bytes on every chip, whether or not the program has a handler. The program deals with whole
transfers, with the same methods either way:

- **In an `[Interrupt(Event.SpiPeripheral)]` method**, which runs when the select goes high. This is the way to take:
  the reply is there within microseconds, and the controller can come back soon.
- **In `Main`'s loop**, asking with `Read`. The controller must then leave a pause as long as the loop takes at its
  longest, or read filler and ask again.

**In a handler** `Read` and `Reply` are safe: neither waits nor allocates. Bytes keep coming while the program's *other*
handlers run (a timer's, a pin's), and those are what makes a chip miss some: keep every handler of the program within
the time in the table. `Main` may be as slow as it likes, but for `Interrupts.Off` and, on every chip but the Uno, a
[`Storage`](storage.md) write or erase, which count like a handler (an erase is up to 400 ms). Share values with `Main`
through `volatile` fields.

## What each chip does

| Chip | Bus: SCK, TX, RX, select | Modes | Clock | Longest other handler | Pause between transfers, the longest handler on top |
|---|---|---|---|---|---|
| RP2040 (Pico, Pico W) | 0: 2/6/18/22, 3/7/19/23, 0/4/16/20, 1/5/17/21; 1: 10/14/26, 11/15/27, 8/12/24/28, 9/13/25/29 | 1, 3 | to 10.4 MHz | any, in transfers of 8 bytes or fewer; else the time of 4 bytes | 10 µs |
| RP2350 | the RP2040's | 1, 3 | to 12.5 MHz | the same | the same |
| ATmega328P (Uno, Nano, on its own) | 0: D13, D12, D11, D10 | 0 to 3 | 125 kHz with the bytes back to back; to 2 MHz with 10 µs between them | half a clock (4 µs at 125 kHz), or the pause between the bytes | 150 µs |
| STM32F103 (Blue Pill), STM32F411 (Black Pill) | 0: PA5 (5), PA6 (6), PA7 (7), PA4 (4) | 0 to 3 | to 4 MHz; as fast as the chip (18 and 25 MHz) when no transfer is longer than its reply | any: DMA moves the bytes | 10 µs |
| ESP32 | 0 and 1, each on any of the board's pins | 0 to 3 | to 3.3 MHz, 64 bytes a transfer | any | 100 µs; 200 µs with messages of 64 bytes |
| ESP32-S3 | 0 and 1, each on any of the board's pins | 0 to 3 | to 40 MHz, 4095 bytes a transfer | any: DMA moves the bytes | 60 µs; 100 µs with messages of 64 bytes |

- **The RP2040 and the RP2350 take modes 1 and 3 only.** In modes 0 and 2 their controller takes one byte each time it
  is selected, and most controllers keep the select low for a whole transfer. `chipsharp check` refuses the other two.
  Give the *controller* the same mode: `Spi.Open(..., mode: 1)`.
- **The RP2040 and the ESP32 drive their TX all the time**, selected or not: each must be the only device on the
  controller's RX. The others let go of the line while they are not selected, and can share it.
- **On the ESP32** a transfer has 64 bytes at the most: what comes after them is dropped, and what the controller reads
  there is nothing sure. (The chip has a DMA for longer ones, but it loses transfers whose length is not a multiple of 4.)
  `Open` stops the program when a buffer is longer than a transfer can be, here and on the ESP32-S3.
- **On the ESP32-S3** the DMA reaches the chip's own RAM only. That is where a `static readonly` array of a constant length
  is, on every board. An array whose length is worked out as the program runs is in the heap, on the `esp32s3-n16r8` in the
  PSRAM, and `Open` stops the program there.
- **On the ESP32 and the ESP32-S3** the controller must hold the select low for half a microsecond before its first clock,
  or the first byte it reads may be 255: on a fast controller, put `Timing.DelayMicroseconds(1)` between `Pin.Write` and
  `Spi.Transfer`. A transfer that comes sooner than the pause is dropped whole, but it may read something else than 255:
  on the ESP32 all 0s, on the ESP32-S3 what the transfer before it left of its reply. A first byte such as `Ready` tells
  the controller.
- **On the Uno** the next byte must be ready half a clock after the one before, and there is no FIFO: the interrupt has
  it waiting. Another handler that runs at that moment spoils the transfer, so a program with a timer or a pin event
  wants a controller that pauses between the bytes (`Spi.TransferByte`, then `Timing.DelayMicroseconds`), or one that
  asks again when it reads 255. In a mixed pair, make the Uno the controller when the choice is free. An ATmega328P at
  8 MHz (`atmega328p-bare`) wants half those clocks and twice those pauses.
- **On the STM32s** pin 20 (PB4) cannot be watched with `Pin.Watch` while the bus is open: it shares the select's
  interrupt.
- On every chip leave the select pin to `SpiPeripheral` (no `Pin.Watch` on it), and close the bus before `Spi.Open`
  uses it as a controller.

`chipsharp check` refuses the class on every other target, and names a pin, a bus or a mode the chip does not have, and
a buffer that does not last (a `stackalloc`, a local):

```
ChipSharp.Hardware.SpiPeripheral makes the chip a device on another chip's SPI bus, which ChipSharp does not do on the target 'esp32c3-supermini' (no "spiPeripheral" in its file)
```

On the ESP32 and the ESP32-S3 a program that uses `Wifi` has no `SpiPeripheral` yet: it is built with ESP-IDF, and the check
says so.

`SpiPeripheral` is the native code's alone: a build for the interpreter (`--engine interpreter`) is refused, by `chipsharp
check` and `build` alike ("ChipSharp.Hardware.SpiPeripheral is the native code's only, and this build of the target 'pico'
is for the interpreter ... Build the program to native code (--engine native, the default).").

## Wiring two boards

Five wires. **RX and TX cross**: they are named from each chip's own side.

| Controller | Device | |
|---|---|---|
| SCK | SCK | the clock |
| TX | RX | MOSI |
| RX | TX | MISO |
| any output pin | select | low during a transfer |
| GND | GND | without it neither board can tell the other's levels, also when both hang on one PC |

On an Uno as the device MISO is still D12 and MOSI D11: the numbers do not change, what they do does (D12 is its `tx`,
D11 its `rx`). Each board keeps its own supply: do not join their 5 V or 3.3 V pins when each has its own USB cable.
The chips turn on the select's own pull-up, so an unplugged controller selects nothing; with wires longer than some
10 cm add 10 kΩ from the select to the 3.3 V. Start slow, 100 kHz to 1 MHz, and keep the wires short.

**A 5 V Uno or Nano with a 3.3 V board.** SPI's lines go one way each, so only the ones the Uno drives need changing.
Bring each down to 3.3 V with two resistors, 1 kΩ from the Uno's pin to the other board's and 2 kΩ from there to GND,
good to about 1 MHz, or with a 74LVC125 or 74AHC125 run at 3.3 V:

- the Uno as the controller: SCK (D13), TX (D11) and the select (D10);
- the Uno as the device: only its TX (D12).

The 3.3 V board's outputs go straight to the Uno, which reads 3.0 V and above as high at 5 V. That leaves little to
spare: keep the wires short, or use a 74AHCT125 at 5 V. The RP2040's pins take 3.8 V at the most, the ESP32's and the
ESP32-S3's 3.6 V, and the Blue Pill's PA4 to PA7 are not 5 V tolerant either; the Black Pill's are, while it has power.

## Checked how

`tools/rp2040-sim/two-chips.mjs` runs two programs on two simulated boards with their buses joined
([Two boards in the simulator](simulator.md#two-boards-in-the-simulator)): a Pico with a Pico, an RP2350 with an RP2350,
an Uno with an Uno and a Pico as the controller of an Uno. The pauses in the table are what worked there, with some to
spare. The STM32F103 and F411 run in Renode with a script as the controller (`Stm32DeviceModeRenodeTests`), and the ESP32 and the ESP32-S3 in ChipSharp's own simulator,
the same way. The simulators have no device side of their own, so it was written for this from the same datasheets as the
runtime: it shows that the two agree, not that a chip does the same. **Not yet tried on a real board.**

The pauses of the ESP32 and the ESP32-S3 are counted, not measured. ChipSharp's simulator counts the core's cycles, with an
estimate of 4 more for each access to a peripheral's register. In it the ESP32 needed 45 µs, and 105 µs with messages of
64 bytes; the ESP32-S3 30 µs and 60 µs (tried in steps of 5). With 16 more in place of the 4 they needed 60 and 120 µs, and
40 and 70 µs. The table has at least 1.4 times those. The program's method was short; a longer one, or another handler that
runs at that moment, comes on top.

The facts are from:

- [RP2040 datasheet](https://datasheets.raspberrypi.com/rp2040/rp2040-datasheet.pdf), 4.4 (4.4.3.4 the clock,
  4.4.3.10 and 4.4.3.12 the modes) and Table 643 (the pins' highest voltage);
  [RP2350 datasheet](https://datasheets.raspberrypi.com/rp2350/rp2350-datasheet.pdf), 12.3.
- [ATmega328P datasheet](https://ww1.microchip.com/downloads/aemDocuments/documents/MCU08/ProductDocuments/DataSheets/ATmega48A-PA-88A-PA-168A-PA-328-P-DS-DS40002061B.pdf),
  Microchip DS40002061B: 19 (SPI; 19.2 the clock and the single buffer) and Table 30-1 (0.6 VCC for a high).
- [RM0008](https://www.st.com/resource/en/reference_manual/rm0008-stm32f101xx-stm32f102xx-stm32f103xx-stm32f105xx-and-stm32f107xx-advanced-armbased-32bit-mcus-stmicroelectronics.pdf)
  Rev 21, 25 and [RM0383](https://www.st.com/resource/en/reference_manual/rm0383-stm32f411xce-advanced-armbased-32bit-mcus-stmicroelectronics.pdf)
  Rev 4, 20: the STM32s' SPI. [DS5319](https://www.st.com/resource/en/datasheet/stm32f103c8.pdf) Rev 20, Table 43 and
  [DS10314](https://www.st.com/resource/en/datasheet/stm32f411ce.pdf) Rev 8, Table 60: their clocks.
- The errata: [ES0287](https://www.st.com/resource/en/errata_sheet/es0287-stm32f411xcxe-device-errata-stmicroelectronics.pdf)
  Rev 6, 2.11.1 and 2.11.5, say that the STM32F411's BSY flag may stay high on a device, so the runtime goes by the
  select's edge; [ES096](https://www.st.com/resource/en/errata_sheet/es0096-stm32f101x8b-stm32f102x8b-stm32f103x8b-device-errata-stmicroelectronics.pdf)
  Rev 15 has nothing on the STM32F103's SPI as a device but its CRC, which is off.
- [ESP32 Technical Reference Manual](https://documentation.espressif.com/esp32_technical_reference_manual_en.pdf) v5.9, 20.3
  (the 64 bytes), 20.4.2 (the clock) and Table 20.4-2 (the modes), and the "Restrictions and Known Issues" of
  [ESP-IDF v6.1.1's SPI slave page](https://docs.espressif.com/projects/esp-idf/en/v6.1.1/esp32/api-reference/peripherals/spi_slave.html)
  (its DMA, and the TX that is always driven); [ESP32-S3 Technical Reference Manual](https://documentation.espressif.com/esp32-s3_technical_reference_manual_en.pdf)
  v1.8, 30.5.6 (the DMA), 30.7 (the clock) and Table 30.7-2 (the modes). The two chips'
  [errata](https://docs.espressif.com/projects/esp-chip-errata/en/latest/), v3.1 and v1.4, have nothing on them. The pins'
  3.6 V: the [ESP32](https://documentation.espressif.com/esp32_datasheet_en.pdf) (v5.3) and
  [ESP32-S3](https://documentation.espressif.com/esp32-s3_datasheet_en.pdf) (v2.2) datasheets, the DC characteristics.
