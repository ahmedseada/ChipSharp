# DMX512 and LIN

Two protocols on a chip's serial port whose frames begin at a break: `DmxSender` and `DmxReceiver` for stage lighting,
`LinCommander` and `LinResponder` for the one-wire bus of car seats, windows and lamps. They are structs in
`ChipSharp.Components` over [`Uart`](../hardware/uart.md#breaks), with no heap. **Not yet tried on a real board.**

> **What they must not be used for.** DMX512 has no error check and no answer: never let it control anything where a
> failure could hurt someone, such as hoists, moving stages or fireworks. A LIN bus in a real car belongs to the car:
> frames of yours on it can disturb the car's windows, seats, lamps, wipers or alarm. Try LIN on the bench, on a bus of
> your own.

They run on every board whose serial ports have breaks ([which chips](../hardware/uart.md#which-chips-have-it)), in the
native code, but for the STM8S103, whose 8 KB of flash they do not fit: only `DmxSender.Send` does, alone, in 7.4 KB. Not
yet in a program that uses `Wifi`, which `chipsharp check` says. What a small program with one of them takes (the
programs are in [tools/size-tables](../../tools/size-tables/measure.cs)):

| | Uno (flash, RAM) | Pico (flash, RAM) | ESP32-S3 (IRAM) | nRF52840 (flash) |
|---|---|---|---|---|
| `DmxSender` | 5.5 KB, 86 bytes | 6.8 KB, 960 bytes | 9.2 KB | 8.3 KB |
| `DmxReceiver` | 5.0 KB, 88 bytes | 6.4 KB, 960 bytes | 8.9 KB | 7.1 KB |
| `LinCommander` | 6.9 KB, 88 bytes | 6.2 KB, 960 bytes | 9.8 KB | 7.4 KB |
| `LinResponder` | 5.4 KB, 88 bytes | 6.4 KB, 960 bytes | 9.2 KB | 7.2 KB |

The slots come on top: a byte each.

## Sending DMX512

```csharp
Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two);
var dmx = new DmxSender(port: 1, driverEnable: 6);   // DE and /RE of the RS485 transceiver on GPIO 6
Bytes32 slots = default;                             // slots 1 to 32, all 0
while (true)
{
    slots[0] = 255;                                  // slot 1 full on
    dmx.Update(slots);                               // 40 frames a second, a piece at each call
}
```

A frame is a break, a mark, a start code and up to 512 slots of one byte: slot 1 is the first one. A lamp takes the
slots from its address on, and expects the frames to go on coming.

| Member | What it does |
|---|---|
| `new DmxSender(port, driverEnable = -1, rate = 40)` | A sender on a port that the program opens as above. `rate` is the frames a second `Update` sends, 2 to 830; 512 slots take 23 ms, so 43 a second are the most of those. Touches no pin yet |
| `Update(slots, startCode = 0)` | Sends the next 16 slots at most, or begins a frame when it is time. It never waits for the frame. `true` when the frame's last slots went to the port |
| `Send(slots, startCode = 0)` | Sends one whole frame, and waits while it goes out: 44 us a slot |
| `Stop()` | Waits for the last slot, then lets go of the line. Lamps take that as a lost signal |

What goes out: a break of 176 us, a mark of 16 us, the start code, the slots. The least that DMX512 allows is 92 and
12. Two breaks start at least 1204 us apart, so a frame of few slots is followed by more mark.

**When the program is busy**, the line rests high until the next `Update`, in the middle of the frame or after it.
DMX512 allows that for less than a second, and an interrupt handler only makes a mark longer, never a bit. So the
levels stay right and the frames come less often. After 0.9 s the frame is given up and a new one begins. For frames
that keep coming whatever `Main` does, send them from the timer event:

```csharp
partial class Program
{
    static DmxSender dmx = new DmxSender(port: 1, driverEnable: 6);   // the handler's alone
    static readonly byte[] slots = new byte[512];

    static void Main()
    {
        Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two);
        Timing.EveryMicroseconds(1000);           // 16 slots each millisecond: 31 frames of 512 a second
        while (true)
        {
            slots[0]++;
            Timing.DelayMilliseconds(50);
        }
    }

    [Interrupt(Event.Timer)]
    static void Send() => dmx.Update(slots);
}
```

On a chip whose port has no send FIFO (the Uno, the STM32s, the CH32V003, the nRF52840) each piece keeps the handler for
0.7 ms.

The driver-enable pin goes high at the first frame and stays high. A DMX512 line has one sender, which drives it between
the frames too; `Uart.DriverEnable`, made for RS485 lines that answer, would let go of it after each piece. So a sender
works on the ESP8266 too, which has no `Uart.DriverEnable`.

## Receiving DMX512

```csharp
Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two);
var dmx = new DmxReceiver(port: 1, firstSlot: 17);   // the lamp's address
Bytes8 slots = default;                              // slots 17 to 24
while (true)
{
    switch (dmx.Update(slots))
    {
        case DmxEvent.Frame:
            Pwm.Duty(15, slots[0] / 255.0);
            break;
        case DmxEvent.SignalLost:
            Console.WriteLine("no signal");
            break;
    }
}
```

| Member | What it does |
|---|---|
| `new DmxReceiver(port, firstSlot = 1)` | A receiver that keeps the slots from `firstSlot` (1 to 512) on |
| `Update(slots, inHandler = false)` | Takes what has come. `slots` is as long as the slots wanted: 8 bytes for a lamp of 8. Nothing is ever written past it. It never waits |
| `HasSignal` | Frames of levels come, at most 1.25 s apart |
| `Count` | How many of the program's slots the last frame brought. A shorter frame leaves the others as they were |
| `Slots` | How many slots the last whole frame had |
| `StartCode` | The last frame's start code, 0 for levels |
| `Lost` | How many frames were given up because the program did not call `Update` often enough |

| `DmxEvent` | When |
|---|---|
| `Frame` | The last slot the program wants has come, or the frame ended before it. The slots are one frame's until the next call |
| `OtherFrame` | A frame began whose start code is not 0. Its slots are no levels, and are not stored |
| `SignalLost` | No frame of levels for 1.25 s. The slots keep the last levels: the program says what its lamp does |

DMX512's 250,000 baud bring a byte every 44 us. The port's interrupt puts them in the runtime's buffer, and the program
must come for them before it is full:

| Chip | The buffer | Call `Update` at least every |
|---|---|---|
| RP2040, RP2350, ESP32, S3, C3, C5, C6, ESP8266 | 256 bytes | 10 ms |
| ATmega328P (Uno, Nano), ATmega32U4 (Pro Micro), STM32F103, F411, H743, nRF52840 | 64 bytes | 2.5 ms |
| CH32V003 | 16 bytes | 0.6 ms |

A program that comes later loses bytes, and the slots after them would be the wrong lamp's. `Update` notices, drops the
rest of that frame and counts it in `Lost`; a frame it is not sure of is dropped, not shown. So a program that is away
for 20 ms now and then only misses a frame.

A program that is away for longer receives in the port's event:

```csharp
static class Lamp
{
    static DmxReceiver dmx = new DmxReceiver(port: 1, firstSlot: 17);   // the handler's alone
    static Bytes8 slots;
    public static volatile int Level, Frames;                           // Main sees no frames for a while: no signal

    [Interrupt(Event.Uart)]                                             // Main: Uart.Watch(1) after Uart.Open
    static void Received()
    {
        while (dmx.Update(slots, inHandler: true) is var what && what != DmxEvent.None)
        {
            if (what == DmxEvent.Frame)
            {
                Level = slots[0];
                Frames++;
            }
        }
    }
}
```

There it needs no clock, so it never returns `SignalLost`. On the CH32V003 it does not notice a full buffer either: its
other handlers must be done in 0.6 ms.

**The Uno** has 704 clock cycles for each byte. With all 512 slots of 44 frames a second, `Update` in the loop takes 46%
of its time, in the event 88%: it keeps up both ways, but call it from the loop if you can. 512 slots take 512 of its
2,048 bytes of RAM; a lamp's 8 take 8. The Pico is busy for about 3% of its time.

**Noise.** A changed bit is a wrong level for one frame. Noise that looks like a break, or hides a byte, moves the slots
after it by a place or more until the next frame, 23 ms later. The receiver cannot tell: the frame has no checksum, and
the port does not say which bytes came damaged or how long a break was.

### Wiring DMX512

Between the chip and the cable goes an RS485 transceiver that runs at the chip's voltage: a THVD1410 or a MAX3485 at
3.3 V, a MAX485 at 5 V for the Uno. A 5 V one's RO must not go straight into a 3.3 V chip.

| Transceiver | To |
|---|---|
| DI | the port's TX |
| RO | the port's RX (a sender needs none) |
| DE and /RE | a sender's `driverEnable` pin, with 10 kOhm to GND, which keeps the line free until the program runs. A receiver's: GND |
| A (+) | the 5-pin XLR's pin 3, data + |
| B (-) | the XLR's pin 2, data - |
| GND | the XLR's pin 1, common |

- A resistor of 120 ohm between data + and data - at the far end of the cable, once: the terminator. Without it frames
  come damaged on long cables.
- Up to 32 receivers, one after the other, no star. Equipment for the stage should be isolated: a transceiver with
  isolation, and its own supply.
- A transceiver with a fail-safe receiver (the THVD1410 has one) reads an unplugged cable as rest, not as noise.
- On a board with one serial port (the Uno, the Nano) that port is the USB port's too: take RO off D0 while you flash,
  and print nothing while the line runs, as the console's text would go out as slots.

## LIN: the commander

```csharp
Uart.Open(1, tx: 4, rx: 5, Lin.Baud);                // 19200 baud, a LIN transceiver's TXD and RXD
var bus = new LinCommander(port: 1);
Span<byte> state = stackalloc byte[2];
while (true)
{
    bus.Send(id: 16, 1, 128);                        // two data bytes to whoever takes frame 16
    if (bus.Request(id: 17, state) == LinStatus.Ok)  // the responder's two bytes of frame 17
    {
        Console.WriteLine($"{state[0]} {state[1]}");
    }

    Timing.DelayMilliseconds(10);
}
```

One node of a LIN bus, the commander (the master in older documents), begins every frame: a break, a sync byte and an
identifier, 0 to 63. Then either the commander or the one responder (slave) whose identifier it is sends 1 to 8 data
bytes and a checksum. Both ends must agree beforehand on each identifier's length and who sends it.

| Member | What it does |
|---|---|
| `new LinCommander(port, baud = 19200)` | The commander on a port that the program opens at `baud`, 1000 to 20000 |
| `Send(id, data)` | A whole frame, `id` 0 to 61, 1 to 8 bytes. Waits until it has gone and come back: 4 ms for 2 bytes at 19200 baud, 7 ms for 8 |
| `Request(id, data)` | The header, then as many bytes as `data` holds from the responder. `data` changes only when it says `Ok`. 8 ms for 2 bytes when nobody answers, 13 ms for 8 |
| `Checksum` | `LinChecksum.Enhanced` (LIN 2.x) unless set to `LinChecksum.Classic` (LIN 1.x). Frames 60 and 61 are always classic |

| `LinStatus` | What it means | Look at |
|---|---|---|
| `Ok` | The frame is right | |
| `NoResponse` | The header went out, nobody answered | The responder's supply, its identifier |
| `Incomplete` | The answer stopped early | Both ends' length |
| `BadChecksum` | The checksum is wrong | Noise; `Checksum`, when the responder is a LIN 1.x one |
| `TooLong` | More bytes came than asked for | Both ends' length |
| `Disturbed` | What came back on the wire is not what was sent. The rest was not sent | Two responders with one identifier, a second commander, noise |
| `Silent` | Nothing came back, not even what was sent | The transceiver's 12 V and its enable pin, the pull-up, a wire to GND |
| `Refused` | Nothing was sent: no such identifier or length | |

The diagnostic frames are `Lin.CommanderRequest` (60) and `Lin.ResponderResponse` (61). The bus goes to sleep with
`bus.Send(Lin.CommanderRequest, 0, 255, 255, 255, 255, 255, 255, 255)`; waking it up, event-triggered frames and node
configuration are not there.

## LIN: a responder

```csharp
Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
var node = new LinResponder(port: 1);
while (true)
{
    switch (node.Update())
    {
        case LinEvent.Header when node.Id == 17:
            node.Respond(level, state);              // publishes two bytes
            break;
        case LinEvent.Header when node.Id == 16:
            node.Receive(length: 2);                 // subscribes to two
            break;
        case LinEvent.Received:
            Pin.Write(25, node[0] != 0);
            break;
    }
}
```

| Member | What it does |
|---|---|
| `new LinResponder(port, baud = 19200)` | A responder on a port that the program opens at `baud` |
| `Update(inHandler = false)` | Takes what has come: a `LinEvent`. It never waits |
| `Respond(data)` | Answers the header that `Update` has just returned, with 1 to 8 bytes and the checksum. `false` when nothing was sent |
| `Receive(length)` | Takes the bytes that follow that header |
| `Id` | The last header's identifier |
| `node[i]`, `Length` | The bytes that came, until the next header |
| `Status` | What went wrong, as a `LinStatus` |
| `Checksum` | As the commander's |

| `LinEvent` | When |
|---|---|
| `Header` | The commander asks: respond, receive, or leave it |
| `Received` | The data is here and its checksum is right |
| `Sent` | The response went out and came back as it was sent |
| `Error` | A frame went wrong: `Status`. A short frame is known at the next break |

LIN wants each responder to publish one bit, `response_error`: set it at `Error`, clear it at `Sent`
([pico-lin](../../examples/pico-lin/README.md) does). A header with wrong parity bits or no sync byte is an `Error` too
(`BadParity`, `BadSync`), and is not answered.

### Answering in time

A response, with everything before and in it, may take 1.4 times its own bits: 8 bits to spare with 1 data byte, 12 with
2, 36 with 8. At 19200 baud a bit is 52 us. Every chip has the time for every length when the program polls the port.
The port's event is late on some:

| Chip | Hears a header by polling | In the port's event | Answers in time from the event with |
|---|---|---|---|
| ATmega328P, ATmega32U4, STM32F103, F411, H743, CH32V003, nRF52840, ESP8266 | at once | at once | 1 to 8 bytes |
| ESP32-S3, C3, C5, C6 | at once | 10 bits late | 2 to 8 bytes |
| ESP32 | at once | 16 bits late | 4 to 8 bytes |
| RP2040, RP2350 | at once | 32 bits late | 8 bytes only |

The late ones have a receive FIFO, whose event comes once the line has been quiet for so long, while a program that polls
takes the bytes [from the FIFO](../hardware/uart.md#how-soon-a-byte-is-there). Whether a commander minds a late answer is
its own affair: ChipSharp's waits for one, and so does any whose next frame is far enough off. Every chip is good as the
commander.

- **In the program's loop**: the loop must come round within the time to spare: every 0.4 ms for 1 byte at 19200 baud,
  0.6 ms for 2, 1.8 ms for 8. On a chip with no send FIFO `Respond` returns once most of the bytes have gone, 4 ms for 8.
  When the loop was away so long (2.1 ms for 1 byte, 3.6 ms for 8) that the answer could run into the next frame,
  `Respond` sends nothing and says `false`, with `LinStatus.Late`.
- **In the port's event** (`Uart.Watch(port)`, `[Interrupt(Event.Uart)]`, `Update(inHandler: true)` until it returns
  `None`), on a chip of the first row: the answer begins within a bit whatever `Main` does. Each byte waits for the one
  before to come back, so a disturbed response stops at that byte, as LIN wants it.
- **In the timer event**, on the others, for an answer in time whatever `Main` does: poll every 200 us, 4 bits, without
  `Uart.Watch`. `Update()` as in the loop, without `inHandler`: the whole response goes to the send FIFO at once.

```csharp
partial class Program
{
    static LinResponder node = new LinResponder(port: 1);   // the handler's alone

    static void Main()
    {
        Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
        Timing.EveryMicroseconds(200);
        while (true)
        {
            Timing.DelayMilliseconds(50);                   // whatever else there is to do
        }
    }

    [Interrupt(Event.Timer)]
    static void Poll()
    {
        while (node.Update() is var what && what != LinEvent.None)
        {
            if (what == LinEvent.Header && node.Id == 17)
            {
                node.Respond(1, 2);
            }
        }
    }
}
```

The clock must be within 0.5% for the commander and 1.5% for a responder, which does not measure the sync byte. So a chip
on its own oscillator (the CH32V003, an ATmega328P with no crystal) needs a crystal, or a look at how far
off it is.

### Wiring LIN

Each node needs a LIN transceiver, such as a TLIN1029-Q1, a TJA1021 or an MCP2003B, between its serial port and the wire,
and the bus needs a 12 V supply (8 to 18 V).

| Transceiver | To |
|---|---|
| TXD | the port's TX |
| RXD | the port's RX, and 4.7 kOhm to the chip's supply (3.3 V or 5 V) when it is an open drain, as the TLIN1029-Q1's |
| EN | the chip's supply, or a pin that the program takes high: low is asleep |
| LIN | the bus |
| VSUP | 12 V, through a diode |
| GND | the ground of both chips and of the 12 V supply |

- At the commander, and only there: 1 kOhm and a diode in series from 12 V to the bus.
- 12 V must reach no pin of the chip.
- A board with one serial port must not print while the bus runs, as above.

## How far they are proven

- **On .NET**, over a modelled line with the runtimes' buffer rules: 288,000 DMX512 frames (whole, short, empty, other
  start codes, gaps between slots) into buffers of 16 to 256 bytes, read at random times, by polling and as a handler.
  No level came out in a wrong slot and nothing was written past the buffer. LIN from 1000 to 20000 baud, 1 to 8 bytes,
  both checksums, by polling and as a handler, with damaged data, checksums, parity bits and sync bytes, frames too
  short and too long, a missing responder, a dead bus and noise. The identifiers and the checksum against LIN 2.2A's own
  tables.
- **Two simulated boards on one line** ([how](../hardware/simulator.md#two-serial-ports-on-one-line)): a Pico with a Pico,
  an RP2350-Zero or an Uno. DMX512 breaks of 176 to 177 us (from the Uno 181 to 182) and marks of 17 us (30); 512 slots
  back to back, 44.0 us each; every slot received by all three. LIN breaks of 13.0 bits and delimiters of 2.1; the Uno's
  responses 1 to 1.5 bits after the header, the RP2040's and RP2350's 0.3 from the loop, 1 to 4 from the timer event and
  32.3 from the port's event; bits pulled low in data, checksum and identifier, spikes, and a short to GND.
- **The ESP32, ESP32-S3, ESP32-C5, ESP8266 and CH32V003** in chipsim, sending only: DMX512 breaks of 176 to 179 us, on
  the S3 LIN ones of 681 us.
- **Built only**: the other chips, and receiving on every chip but the RP2040, the RP2350 and the ATmega328P. How late
  the ESP32s hear a byte was measured in chipsim (16.2 and 10.2 bits by the interrupt, 0.1 by polling), whose line has no
  breaks. Their breaks ran in a copy of it with a line of levels, at four guesses of when the chip says that one has come;
  there a responder in the loop gave its answer to the port 1.0 to 1.2 bits after the header.

No real lamp, desk, transceiver or LIN node has been on the other end.

Sources: LIN Specification Package 2.2A (LIN Consortium, December 31, 2010), read. ANSI E1.11, the DMX512-A standard, is
sold and was not read; its numbers are from [Microchip's AN1659](https://ww1.microchip.com/downloads/en/AppNotes/00001659A.pdf)
and [the Open Lighting project's DMX page](https://wiki.openlighting.org/index.php/DMX). ISO 17987, LIN's successor
document, was not read either.

Examples: [pico-dmx-sender](../../examples/pico-dmx-sender/README.md), [pico-lin](../../examples/pico-lin/README.md).
