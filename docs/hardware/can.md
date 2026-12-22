# CAN bus

```csharp
Can.Open(0, tx: 5, rx: 4, bitrate: 500_000);     // bus 0 on GPIO 5 (TX) and GPIO 4 (RX), 500 kbit/s
Can.Send(0, 291, 1, 2, 3);                       // a standard frame: id 291, three data bytes
Can.SendExtended(0, 100_000, 42);                // an extended (29-bit) frame
if (Can.Receive(0, out var frame))
{
    Console.WriteLine($"{frame.Id}: {frame.Length} bytes, the first {frame.Data[0]}");
}
```

CAN (Controller Area Network, CAN 2.0, also called classic CAN) is the two-wire bus of cars, machines and industrial
sensors. Every node hears every frame. A frame carries an id, 11 bits in a standard frame or 29 in an extended one, and
0 to 8 data bytes; the id also sets the frame's priority (the lower id wins when two nodes start together). The bus
checks every frame and repeats one that failed, so a program sends a frame and moves on.

`ChipSharp.Hardware.Can` drives the CAN controllers that some chips have of their own. Nothing in it uses the heap: a
frame is a `CanFrame`, a 20-byte struct.

| Member | What it does |
|---|---|
| `Can.Open(bus, tx, rx, bitrate)` | Starts the bus on two pins at a standard bitrate, as a normal node; it receives every frame from then on |
| `Can.Open(bus, tx, rx, bitrate, mode)` | The same in a mode: `CanMode.Normal`, `CanMode.Loopback` (it hears its own frames, nothing wired) or `CanMode.ListenOnly` (it never drives the bus) |
| `Can.Send(bus, frame)` | Sends a `CanFrame`: standard or extended, data or remote. True once it waits in a transmit buffer |
| `Can.Send(bus, id, bytes...)` | Sends a standard data frame, id 0 to 2047, 0 to 8 bytes |
| `Can.SendExtended(bus, id, bytes...)` | Sends an extended data frame, id 0 to 536870911 |
| `Can.Receive(bus, out frame)` | Takes the oldest frame received: true and the frame, or false when none has come. It does not wait |
| `Can.Available(bus)` | How many frames wait to be received |
| `Can.Filter(bus, filter, id, mask)` | Filter 0 to 7 lets standard ids through whose bits where `mask` has a 1 are `id`'s |
| `Can.FilterExtended(bus, filter, id, mask)` | The same for extended ids |
| `Can.AcceptAll(bus)` | Every filter off: every frame arrives again |
| `Can.State(bus)` | `CanState.Active`, `Warning`, `Passive` or `BusOff` |
| `Can.TransmitErrors(bus)`, `Can.ReceiveErrors(bus)` | The controller's two error counters |
| `Can.Lost(bus)` | How many frames were lost to a full buffer since `Open` |
| `Can.Recover(bus)` | Brings a bus that is off back |
| `Can.Close(bus)` | Stops the bus and lets go of its pins |

`CanFrame` has public fields: `Id`, `Extended` (true for a 29-bit id), `Remote` (a remote frame: a request for data,
with none of its own), `Length` (0 to 8) and `Data` (a `Bytes8`: `frame.Data[0]` to `frame.Data[7]`).
`new CanFrame(291, 1, 2, 3)` makes a standard data frame; set `Extended` or `Remote` for the others. There is no hex
anywhere: ids are numbers, and `CanFrame.MaxStandardId` (2047) and `CanFrame.MaxExtendedId` (536870911) are the
masks that match every bit.

## Which chips have it

| Chip (boards) | Buses | TX and RX pins | Bitrates |
|---|---|---|---|
| ESP32 (`esp32-devkitc`, `esp32-cam`) | bus 0 (TWAI) | TX any pin that drives (GPIO 0-19, 21-23, 25-27, 32, 33), RX any pin | 20000 to 1000000 (not 10000) |
| ESP32-S3 (`esp32s3-devkitc`, `esp32s3-n16r8`) | bus 0 (TWAI) | any GPIO, both | every standard one |
| ESP32-C3 (`esp32c3-supermini`) | bus 0 (TWAI) | any GPIO, both | every standard one |
| ESP32-C6 (`esp32c6-supermini`) | buses 0 and 1 (TWAI0, TWAI1) | any GPIO, both | every standard one |
| ESP32-C5 (`esp32c5-mini`, `esp32c5-devkitc`) | buses 0 and 1 (TWAI0, TWAI1) | any GPIO, both | every standard one |
| STM32F103 (`bluepill`) | bus 0 (bxCAN) | TX PA12 with RX PA11, or TX PB9 with RX PB8 (pins 12 and 11, 25 and 24) | every standard one |
| STM32H743 (`weact-h743`, `weact-h743-usb`) | bus 0 (FDCAN1), bus 1 (FDCAN2) | bus 0: TX PB9 or PD1, RX PB8 or PD0; bus 1: TX PB6 or PB13, RX PB5 or PB12 | every standard one but 800000 |

The standard bitrates are 10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000 bits per second
(CiA 301's table, and 100 kbit/s, which most tools list too). A chip takes those its controller's clock makes exactly:
the ESP32's TWAI counts APB's 40 MHz with a prescaler of at most 128, too little for 10 kbit/s; the STM32H743's FDCAN
counts the board's 25 MHz crystal, which does not divide into 800 kbit/s. The sample point is the one CiA 301
recommends (87.5% of the bit, 80% at 800 kbit/s, 75% at 1 Mbit/s), as near as the controller makes it, with at most 25
time quanta a bit.

On the ESP32s the GPIO matrix takes TX and RX to any pin (the board's free pins: `chipsharp check` holds a constant pin to
them). On the Blue Pill the two go in pairs, because the chip's remap moves both: PA12 and PA11 are the board's USB
port too (D+ and D-), which `bluepill` does not use; PB9 and PB8 are free pins. On the WeAct STM32H743 board PA11 and
PA12 are its USB-C port, so bus 0 is on PB8/PB9 or PD0/PD1; bus 1's PB6 is the board's QUADSPI flash's chip select, so a
program with `ExternalFlash` puts bus 1 on PB12/PB13.

Every other chip ChipSharp has a target for has no CAN controller: the RP2040 and RP2350, the STM32F411 (the Black
Pill), the ESP8266, the nRF52840, the CH32V003, the STM8S103, the AVRs and the Padauk chips. `chipsharp check` refuses
`Can` there:

```
ChipSharp.Hardware.Can needs a CAN controller of the chip's own, and the target 'pico' has none: 12 places in the top-level statements (IL_0009, IL_0059, IL_0069 and 9 more). 'pico' has no CAN controller; an MCP2515 module on SPI gives one. These chips have one of their own: the ESP32, ESP32-S3, ESP32-C3, ESP32-C5 and ESP32-C6 (their TWAI), the Blue Pill's STM32F103 (bxCAN) and the STM32H743 (FDCAN).
```

The Blue Pill whose console is its USB port (`bluepill-usb`) has none either: the STM32F103's bxCAN and its USB share
the same 512 bytes of memory and cannot run together (RM0008, 24.1), so `chipsharp check` says so and points to
`bluepill`. A program that uses `Wifi` on the ESP32 or the ESP32-S3 is built with ESP-IDF, whose runtime has no CAN
driver yet: `chipsharp check` refuses `Can` beside `Wifi` there ([ESP-IDF builds](../targets/esp-idf.md)).

`chipsharp check` also names a constant bus, pin, pair, bitrate or mode that the target does not have, a filter number
outside 0 to 7, and an id or a mask too big for its kind:

```
GPIO 34 is not a TX pin of CAN bus 0 (Can.Open's tx) on target 'esp32-devkitc'. Its TX pins are GPIO 0 to 5, 12 to 19, 21 to 23, 25 to 27, 32 and 33.
a CAN bitrate of 400000 bits per second (Can.Open's bitrate) is not one target 'esp32-devkitc' makes. It makes 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000: the standard bitrates its clock makes exactly.
pin 12 (PA12) and pin 24 (PB8) are not a pair of CAN bus 0's pins (Can.Open's tx and rx) on target 'bluepill'. Its TX and RX go in pairs: TX pin 12 (PA12) with RX pin 11 (PA11), or TX pin 25 (PB9) with RX pin 24 (PB8) (AFIO's remap moves both).
CAN id 4096 (Can.Send's id) is not a standard frame's. A standard id has 11 bits: 0 to 2047 (CanFrame.MaxStandardId); Can.SendExtended and Can.FilterExtended take a 29-bit id.
```

A value known only when the program runs is checked on the chip, and a mistake stops the program with a message that
says what is wrong, e.g. `System.ArgumentOutOfRangeException: A CAN frame has 0 to 8 data bytes, not 9. (Parameter
'data')`.

## Wiring: a transceiver

The chip's TX and RX pins are logic levels; the bus is two wires, CAN_H and CAN_L, driven differentially. A CAN
transceiver sits between them, one per node:

```
   chip                 transceiver module                 the bus
   TX pin  ---------->  TXD (CTX)          CANH  --------+--------------+---- CAN_H
   RX pin  <----------  RXD (CRX)          CANL  --------|--+-----------|-+-- CAN_L
   3.3 V   -----------  VCC                              |  |           | |
   GND     -----------  GND                            120 ohm        120 ohm
                                                       (this end)     (the far end)
```

- **SN65HVD230** (or SN65HVD231/232, the "VP230" modules): runs at 3.3 V, so its RXD is safe for every chip here. The
  best choice for the ESP32s, the Blue Pill and the STM32H743.
- **TJA1050** (and MCP2551): a 5 V part. Supply it with 5 V; its TXD takes 3.3 V logic, but its RXD gives 5 V, which
  the ESP32s and the STM32H743 must not see: put a divider (e.g. 10k over 20k) or a level shifter on RXD. The Blue
  Pill's PB8 and PA11 are 5 V tolerant (FT pins, DS5319 Table 5), so a TJA1050's RXD can go straight to them. A
  TJA1051T/3 or SN65HVD230 avoids the question.
- **The terminations**: one 120 ohm resistor across CAN_H and CAN_L at each end of the bus, two in all (most modules
  carry one, often with a jumper or a solder bridge to take it off on nodes in the middle). Two modules on a short
  bench cable with both their resistors are a correctly terminated bus (60 ohm between CAN_H and CAN_L, measured with
  the power off).
- **The ground**: the nodes share a ground (or the bus has a third wire for it).

The 74HC/SN74LVC125A buffers that some kits have are not CAN transceivers: they drive one wire, not the bus's pair, and
cannot hear a dominant bit from another node while sending.

## Bitrate, acknowledgements and errors

Every node on a bus uses the same bitrate. A frame needs at least one other node to acknowledge it: a node alone on a
bus (or one with no transceiver) never sees its frame acknowledged, so the controller sends it again and again. Then
`Send` gives true for the frames the controller's buffers hold and false once they are full (after waiting as long as
16 frames take at the bitrate: 5 ms at 500 kbit/s), and `Can.TransmitErrors` climbs to 128 (`CanState.Passive`). That is
the first thing to look at when nothing arrives on the other side: the other node's bitrate, its power, and the
terminations.

A node whose frames keep failing (a short between the wires, a missing transceiver supply) reaches 256 errors and goes
bus-off (`CanState.BusOff`): it no longer takes part, and `Send` gives false at once. `Can.Recover` brings it back: the
frames still waiting are dropped, and the controller joins again once it has seen the bus quiet for 128 times 11 bits.

## Receiving and filters

From `Open` on, an interrupt takes each frame the controller receives into a buffer of 16 frames for the bus, also while
the program is busy, so `Receive` and `Available` never wait and an interrupt handler can call them. When the buffer is
full, the frames that come after are lost, and `Can.Lost` counts them: call `Receive` often enough, or filter.

A filter lets frames of its kind through when their id has the filter's bits where the mask has a 1:

```csharp
Can.Filter(0, 0, 512, 2040);                          // standard ids 512 to 519 (2040: every bit but the lowest three)
Can.Filter(0, 1, 291, CanFrame.MaxStandardId);        // standard id 291 alone
Can.FilterExtended(0, 2, 77_777, CanFrame.MaxExtendedId);   // extended id 77777 alone
```

A bus has eight filters, 0 to 7, on every chip. Once one is set only the frames some filter lets through arrive; a
standard filter never lets an extended frame through, nor the other way round. `Can.AcceptAll` takes them all off. On
the Blue Pill and the STM32H743 the controller's own filter banks do it, so the frames others need never reach the
program; on the ESP32s the TWAI's one acceptance filter cannot hold eight nor tell the two kinds apart, so the receive
interrupt checks each frame against the bus's filters as it arrives.

## Loopback: a first test with nothing wired

```csharp
Can.Open(0, tx: 5, rx: 4, bitrate: 500_000, CanMode.Loopback);
Can.Send(0, 291, 1, 2, 3);
Timing.DelayMilliseconds(5);
if (Can.Receive(0, out var frame))
{
    Console.WriteLine($"heard my own frame: {frame.Id}");
}
```

`CanMode.Loopback` is the controller's self test: it receives every frame it sends (the filters still apply) and needs
no other node to acknowledge it, so one board with no transceiver and no wires tries the whole path, interrupt and
buffer included. On the Blue Pill (bxCAN's silent loopback) and the STM32H743 (FDCAN's internal loop back) the frames
stay inside the chip and the TX pin stays high. On the ESP32s the TX pin still sends the frames, and the controller
reads them back from the TX pin itself inside the chip: leave nothing on that pin that minds, or wire it to a
transceiver. The RX pin is not used in loopback (`chipsharp check` does not hold it to the bus's pins).

`CanMode.ListenOnly` receives every frame and never drives the bus: no acknowledgement, no error frame, and `Send` gives
false. It watches a bus without changing it. On the ESP32s the controller is held error-passive for that (its receive
counter starts at 128: the TWAI still sends an error frame in listen-only mode otherwise, an erratum ESP-IDF works around
the same way), so `Can.State` says `Passive` there.

## Code that works over any CAN part

ChipSharp.Components' `ICanBus` is one open bus, `Can`'s members without the bus number; `CanBus` is the chip's own
controller behind it. Code written once over `TBus : struct, ICanBus` runs on any of them, with no heap, and over an
MCP2515 module on SPI (`Mcp2515`, for chips with no CAN controller of their own:
[CAN bus over SPI](../components/serial-bus-parts.md#can-bus-over-spi-mcp2515)):

```csharp
static void Echo<TBus>(ref TBus bus) where TBus : struct, ICanBus
{
    while (bus.Receive(out var frame))
    {
        frame.Id++;
        bus.Send(frame);
    }
}

Can.Open(0, tx: 5, rx: 4, bitrate: 500_000);
var bus = new CanBus(0);
Echo(ref bus);
```

## How each chip does it

- **ESP32, ESP32-S3, ESP32-C3, ESP32-C6**: the TWAI controller, an SJA1000 in its PeliCAN mode (each chip's technical
  reference manual, "Two-wire Automotive Interface"; ESP-IDF's twai_ll.h). One transmit buffer, so frames go in the order
  sent; a 64-byte receive FIFO that the interrupt empties. The ESP32 (not the newer chips) has errata in its TWAI
  (a receive FIFO that overran to 64 frames, a frame after a bus error in the data, a receive counter left after
  bus-off): the runtime works around them as ESP-IDF does, resetting the controller where ESP-IDF does.
  Not yet tried on a real board. Espressif's QEMU models the TWAI of the ESP32, S3 and C3 for sending (frames go out,
  the transmit buffer comes free) but has no self reception, so a loopback receives nothing there.
- **ESP32-C5**: its TWAI controllers are CAN FD controllers (CTU CAN FD's design), used here for classic frames only.
  One transmit buffer of its four is used, so frames go in order. Not yet tried on a real board; no simulator models it.
- **STM32F103 (Blue Pill)**: bxCAN (RM0008, chapter 24), three transmit mailboxes sent in the order filled, receive
  FIFO 0 of three, 14 filter banks of which the bus's eight filters are banks 0-7. Not yet tried on a real board; it runs
  in Renode with Renode's STM32 CAN model added (loopback, filters).
- **STM32H743**: FDCAN1 and FDCAN2 (RM0433, chapter 56) in classic mode, each with its part of the 10 KB message RAM:
  8 standard and 8 extended filter elements, a receive FIFO of 16 and a transmit FIFO of 8. Not yet tried on a real
  board; it runs in Renode's STM32H743 (its FDCAN model: loopback, filters).

The CAN code is compiled into a program that uses `Can` only; every other program is built exactly as before.
