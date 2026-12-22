# Serial ports (UART)

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);    // UART1 on GPIO 4 and 5, 8N1
Uart.Write(1, "hello\r\n"u8);
Span<byte> buffer = stackalloc byte[32];
var count = Uart.Read(1, buffer);           // the bytes that have arrived, at most 32; 0 when none
var next = Uart.ReadByte(1);                // the next byte, or -1 when none has arrived
```

| Method | What it does |
|---|---|
| `Uart.Open(port, tx, rx, baud)` | Sets up UART0 or UART1. On the Pico UART0's TX is GPIO 0, 12, 16 or 28 and its RX GPIO 1, 13, 17 or 29; UART1's TX is GPIO 4, 8, 20 or 24 and its RX 5, 9, 21 or 25; 120 to 7,812,500 baud. The CH32V003's one port 0 is USART1 on PD5 (29) and PD6 (30), 733 to 3,000,000 baud, the ESP32-C5's UART0 on GPIO 11 and 12, 100 to 3,000,000 baud; the ESP32's UART0 on GPIO 1 and 3 and its UART1 and UART2 on any pins, 39 to 5,000,000 baud (see [The ESP32's peripherals](../targets/esp32.md#the-esp32s-peripherals)), the same in a program that uses `Wifi`, built with ESP-IDF ([ESP-IDF builds](../targets/esp-idf.md#on-the-esp32)); the ESP32-S3's UART0 on GPIO 43 and 44 (shared with the console) and its UART1 and UART2 on any of the board's pins, 100 to 2,500,000 baud (see [The ESP32-S3's peripherals](../targets/esp32s3.md#the-esp32-s3s-peripherals)), the same in a program that uses `Wifi`, built with ESP-IDF ([ESP-IDF builds](../targets/esp-idf.md#serial-ports-i2c-and-spi-in-a-wi-fi-program)); `chipsharp check` refuses a constant speed outside them |
| `Uart.Write(port, ReadOnlySpan<byte>)`, `Uart.WriteByte(port, byte)` | Sends, waiting while the 32-byte send FIFO is full |
| `Uart.Read(port, Span<byte>)`, `Uart.ReadByte(port)`, `Uart.Available(port)` | Take what has arrived; they never wait. See [How fast a program can receive](#how-fast-a-program-can-receive) and [How soon a byte is there](#how-soon-a-byte-is-there) |
| `Uart.Watch(port)`, `Uart.Unwatch(port)` | Run the `[Interrupt(Event.Uart)]` method each time bytes arrive on the port |
| `Uart.Close(port)` | Stops the port: the UART off, its pins inputs again; see [Closing a port](#closing-a-port) |
| `Uart.DetectBaud(port, timeoutMicroseconds)` | Finds the other end's speed from its next character and runs the port at it; see [Finding the other end's speed](#finding-the-other-ends-speed) |
| `Uart.Open(port, tx, rx, baud, parity, dataBits, stopBits)` | Opens the port with another frame format: `UartParity.None`, `Odd` or `Even`, 7 or 8 data bits, `UartStopBits.One` or `Two`; see [Frame formats](#frame-formats) |
| `Uart.WaitSent(port)`, `Uart.Sending(port)` | Wait until, or tell whether, the last stop bit has left the TX pin; see [When the last byte has gone](#when-the-last-byte-has-gone) |
| `Uart.SendBreak(port, breakMicroseconds, markMicroseconds)`, `Uart.BreakReceived(port)` | Send a break and the mark after it; take a break that arrived, in its place among the bytes; see [Breaks](#breaks) |
| `Uart.DriverEnable(port, pin)` | An RS485 transceiver's driver-enable pin, high while the port sends; see [RS485: the driver-enable pin](#rs485-the-driver-enable-pin) |
| `Console.Read()`, `Console.ReadLine()` | The console's input: UART0, GPIO 1 at 115200 baud (or where `Uart.Open(0, ...)` put it) |
| `Console.KeyAvailable` | True when the console's input waits, so `Console.Read` returns at once; it never waits (see [Is a key waiting?](#is-a-key-waiting-consolekeyavailable)) |

From `Open` on, the chip receives on its own: the UART's interrupt moves each byte into a buffer of 256 bytes per
port, so nothing is lost while the program is busy; once the buffer is full, the bytes that come after are dropped.
The runtime puts its receive handlers in a copy of the vector table in RAM, so a program that never opens a port has
neither them nor their buffers (one that does takes about 1 KB of RAM). `Console.ReadLine` waits for a line and returns
it without its end, which is `"\r"`, `"\n"` or `"\r\n"` as for .NET; `Console.Read` returns each char, `'\r'` and `'\n'`
too. The input is UTF-8, decoded as .NET decodes it (U+FFFD for a byte that is not part of a character). Nothing is
echoed: the other end shows what it sends itself (a terminal's local echo). A serial line has no end, so `ReadLine`
never returns `null` and `Read` never `-1`. `ReadLine` makes a string, so it needs a heap; on a chip without one, read
the line char by char with `Console.Read`. Both wait, so an interrupt handler cannot call them; it reads with
`Uart.Read`:

```csharp
Uart.Open(1, 4, 5, 9600);
Uart.Watch(1);

partial class Program
{
    static volatile int received;

    [Interrupt(Event.Uart)]
    static void Received()
    {
        while (Uart.ReadByte(1) >= 0)
        {
            received++;
        }
    }
}
```

## How fast a program can receive

`Open` takes speeds up to what the chip's UART can do. At the ESP32's top speeds the program cannot keep up with bytes
that come without a pause. The highest speed at which none was lost:

| Chip | No byte lost at | The UART's own limit |
|---|---|---|
| RP2040 | 7,812,500 baud | 7,812,500 |
| RP2350 | 9,375,000 baud | 9,375,000 |
| ESP32 | 3,000,000 baud | 5,000,000 |
| ESP32-S3 | 2,500,000 baud | 2,500,000 |
| ESP32-C3 | 2,500,000 baud | 2,500,000 |
| ESP32-C5, C6 | 3,000,000 baud | 3,000,000 |

**The ESP32 loses bytes at 4 and 5 Mbaud**: of 20,000 bytes back to back, 18,771 and 13,339 arrived. It lost them there
before `ReadByte` looked into the FIFO too (19,431 and 13,745 arrived), so about 3% fewer arrive now than before.

These are simulations, not a board: 20,000 bytes with no gap between them (rp2040js, rp2350js, chipsim), to a program that
does nothing but this until the line falls quiet, then says what it counted:

```csharp
Uart.Open(1, tx: 27, rx: 26, baud: 3_000_000);
byte next = 0;                              // the bytes come as 0, 1, 2, ... 255, 0, 1, ...
uint count = 0, wrong = 0;
while (true)
{
    var value = Uart.ReadByte(1);
    if (value >= 0)
    {
        if (value != next) wrong++;         // one or more are missing before it
        next = (byte)(value + 1);
        count++;
    }
}
```

A program that does more with each byte reaches less when the bytes never pause. One that is busy for a moment loses
nothing while the buffer holds what comes: 256 bytes are 22 ms at 115200 baud, 0.85 ms at 3 Mbaud.

## How soon a byte is there

```csharp
var value = Uart.ReadByte(1);               // a byte as soon as its last bit is in
```

The UARTs of the Pico, the RP2350 and the ESP32s have a receive FIFO, and tell the program's side of it only when many
bytes wait in it or the line has been quiet for a while. `Read`, `ReadByte`, `Available` and `BreakReceived` do not wait
for that: they take what is in the FIFO too. The event does.

| Chips | `Read`, `ReadByte`, `Available` | The event of a watched port |
|---|---|---|
| RP2040, RP2350 | in the middle of the byte's stop bit | 16 bytes, or 32 bits without a new one: 31.5 bits after a lone byte (1.6 ms at 19200 baud, 0.27 ms at 115200) |
| ESP32 | with the byte's stop bit | 17 bytes, or 16 bits of quiet (0.8 ms, 0.14 ms) |
| ESP32-S3, C3, C5, C6 | with the byte's stop bit | 16 bytes, or 10 bits of quiet (0.5 ms, 0.09 ms) |
| The others | with the byte's stop bit | with each byte |

- **So a program that must answer fast polls**, and does not watch the port: on a port that `Uart.Watch` watches, these
  chips give the bytes with the event, to `ReadByte` too.
- **To poll while `Main` does something else**, read the port in the timer event. Every 200 us costs the Pico under 1% of
  its time:

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 19200);    // and no Uart.Watch
Timing.EveryMicroseconds(200);

partial class Program
{
    [Interrupt(Event.Timer)]
    static void Poll()
    {
        while (Uart.ReadByte(1) is var value && value >= 0)
        {
            Uart.WriteByte(1, (byte)value);
        }
    }
}
```

- **Why the event is late.** Sooner would be an interrupt for every byte, 100,000 a second at 1 Mbaud. On the RP2040 and
  the RP2350 it would also cost the FIFO, whose lowest level is 4 bytes: without it, a byte that is not taken before the
  next one has come is lost.
- **Nothing else changes.** The interrupt still fills the buffer while the program is busy; the bytes keep their order
  and a break its place, in a handler and with the interrupts off too, and a full buffer drops what comes after, as
  before. Taking a byte from the FIFO keeps the interrupts off for 0.3 us on the Pico, 0.25 on the RP2350, about 1.2 on
  the ESP32 and the S3 and 0.7 on the C3, C5 and C6.
- **A program that calls `BreakReceived`, on an ESP32**: a break leaves a zero byte in the FIFO there, and the UART may
  say only a moment later that it was one. So a byte that is alone in the FIFO waits until the line is at rest: the last
  byte of a message comes with its stop bit, and one that others follow at once comes with the next.
- `Console.Read`, `Console.KeyAvailable` and [`ConsolePort`](console-port.md) take their bytes as the interrupt brings
  them, with the delay of the table's last column. So does a program that uses `Wifi`, built with ESP-IDF.

Measured in the simulators, from a lone byte's last bit to the program, at 19200 baud: the Pico and the RP2350 31.5 bits
before and half a bit before the stop bit's end now; the ESP32 16.2 bits before, the S3, C3, C5 and C6 10.1 to 10.2, and
all five under 0.1 now. Not yet on a real board.

## Is a key waiting? `Console.KeyAvailable`

```csharp
while (true)
{
    if (Console.KeyAvailable)          // never waits
    {
        var key = Console.Read();      // returns at once
        Console.WriteLine($"key {(char)key}");
    }

    Pin.Toggle(Led);                   // the program goes on between keys
    Timing.DelayMilliseconds(100);
}
```

`Console.KeyAvailable` is true when `Console.Read` has input waiting: a byte the console has received, or the rest of a
char `Read` has begun. It does not wait, makes no object and may be read in an interrupt handler; the first read sets
the console's input up as the first `Console.Read` does (UART0 receiving at 115200 baud). Two cases where it says true
and `Read` still waits a moment: the first byte of a char of several bytes (`é` is two) has come and the rest has not,
and the `'\n'` of a `"\r\n"` whose `'\r'` ended a `ReadLine` (the next `Read` skips it). .NET's `KeyAvailable` is for a
console with a keyboard, and throws when the input comes through a pipe or a serial line; this is what it would say there.

Every chip whose console reads has it, in the native code: the Uno and the Nano, the Pro Micro (its USB port), the
CH32V003, the ESP32, ESP32-S3, C3, C5 and C6 (UART0 and the USB Serial/JTAG port), the ESP8266, the nRF52840, the
Pico and the RP2350 (UART0 or the USB port), the STM32F103, STM32F411 and STM32H743 (USART1 or the USB port) and the
STM8S103; and a program that uses `Wifi`, built with ESP-IDF (UART0). A target whose console does not read (the PC, the
PFS154, the ATtiny85) refuses it: `Console.KeyAvailable needs a console that reads, and the target 'host' has none`.
Checked in the simulators of the Pico (UART0 and its USB port), the RP2350, the Uno and in Espressif's QEMU (the
ESP32, the S3, the S3's ESP-IDF build): before any input false, then true from a key on, the line read key by key.

## Finding the other end's speed

```csharp
Uart.Open(1, tx: 8, rx: 9, baud: 9600);        // any speed: DetectBaud sets the right one
var baud = Uart.DetectBaud(1, 2_000_000);      // waits up to 2 s for a character
if (baud == 0)
{
    // nothing came
}
```

`DetectBaud` is for a device that picks its own speed and sends a known character first, as a Padauk chip's program
does for its programmer ("U" in run mode). On an open port it waits for the RX line to go low (a start bit), times the
character's edges and returns its speed in baud:

- the standard speed when the one measured is within 3% of it: 300 to 76800 doubling (300, 600, 1200, 2400, 4800,
  9600, 19200, 38400, 76800), 14400 to 921600 doubling (14400, 28800, 57600, 115200, 230400, 460800, 921600), 31250 and
  250000, 500000, 1000000, 2000000, and 74880;
- else the speed measured (a sender on an RC oscillator a few percent off, a speed of its own);
- 0 when `timeoutMicroseconds` pass first, counted from the call (or it is 0 or less). The port then keeps its speed.

The port runs at the speed measured (not the rounded one) from the moment the character has ended, so the bytes the
sender sends after it go into the buffer. The character itself is dropped, and so are the bytes that were waiting.

- A 'U' (85, bits 01010101) is the best character: its ten bits alternate. Any character that has a lone bit (one
  between two bits of the other level, or the start bit when the character's lowest bit is 1) works, and most do. One
  without (0, or 240 and 204, bits 11110000 and 11001100) is measured too slow.
- The port must be open (`Open` at any speed): a port that is not stops the program, as for `Read`.
- It waits, so an interrupt handler does not call it.

How each chip does it:

- Raspberry Pi Pico (RP2040) and RP2350 boards: the runtime times the edges on SysTick (125 MHz and 150 MHz), which it
  does not use otherwise, with the interrupts off from the start bit to the character's end (about a millisecond at
  9600 baud), and resets the UART at the new speed right after the character's last edge. It finds 300 baud to about
  1 Mbaud, each edge to a few clock cycles: 115200 baud within 0.1%. While it waits for the start bit, the interrupts
  are off only for a few cycles at a time; a start bit that comes while an interrupt handler runs is not timed: it waits
  for the next character then.
- ESP32: the UART's own autobaud hardware times the line (TRM 19.3.4): it keeps the shortest low and high pulse in
  cycles of the APB's 40 MHz, and the port's divider is set from them: 39 baud to 5 Mbaud, 115200 within 0.3%. The
  interrupts stay on. On UART0 (the console's) the runtime waits up to 12 bits for the receiver to be idle at the new
  speed; UART1 and UART2 are reset at it. In a program that uses `Wifi` (built with ESP-IDF, whose APB is 80 MHz) the
  same, a cycle of 12.5 ns a pulse: 115200 within 0.15%.
- The switch to the new speed takes about 22 us after the character's last edge on the RP2040, 4 us on the RP2350 and
  19 us on the ESP32 (as the simulators time the runtime's code). A character the sender sends right after the 'U', with
  no gap, is received when the 'U''s stop bit is longer than that: up to 38400 baud on the RP2040 and the ESP32, 115200
  on the RP2350. A sender that waits a character's time after its 'U' loses nothing at any speed.
- The other chips do not have it yet: `chipsharp check` refuses `Uart.DetectBaud` and `Uart.Close` there. A target
  that has them says `"uartControl": true` among its capabilities.

## Closing a port

```csharp
Uart.Close(1);                                 // the UART off, GPIO 8 and 9 inputs with no pull
Uart.Open(1, 8, 9, 115200);                    // and open again later, at any speed
```

`Close` waits until what the port was sending has gone out, then stops it: its interrupt off, the bytes waiting in its
buffer dropped, no longer watched, the UART off, its TX and RX pins inputs with no pull, as `Pin.Input` leaves a pin, so
the chip drives neither line. `Read`, `Write` and the others then stop the program as on a port never opened, until a
later `Open`. A port that is not open is left as it is.

- Pico and RP2350: the UART is held in reset, as at start-up. Closing UART0, the console's, gives it back to the
  console: its next text starts it again on GPIO 0 and 1 at 115200 baud.
- ESP32: UART1 and UART2 are held in reset with their clocks off and their pins taken back from the GPIO matrix.
  UART0 is the console's: `Close(0)` gives it back to the console as the ROM left it (115200 baud on GPIO 1 and 3,
  which stay UART0's pins), and `Console.Read` reads it again. In a program that uses `Wifi` (built with ESP-IDF) the
  same, but UART1 and UART2 only have their clocks off (`Open` takes them through a reset again), and `Close(0)` gives
  UART0 back as ESP-IDF set it up for its console, 115200 baud.

## Frame formats

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 19200, UartParity.Even, dataBits: 8, UartStopBits.One);   // Modbus RTU's 8E1
Uart.Open(1, tx: 4, rx: 5, baud: 250000, UartParity.None, dataBits: 8, UartStopBits.Two);  // DMX512's 8N2
```

The four-argument `Open` sends 8N1: 8 data bits, no parity bit, one stop bit. The longer one takes the frame format
in the order of .NET's `SerialPort`: the parity (`UartParity.None`, `Odd` or `Even`, whose number of 1 bits the parity
bit makes odd or even), 7 or 8 data bits, and one or two stop bits (`UartStopBits.One`, `Two`). The enums have .NET's
`System.IO.Ports` values. The format stays the port's until the next `Open`, which is 8N1 again unless it gives one.

What each chip sends (its target's `"uart.formats"`):

| Chips | Formats |
|---|---|
| ATmega328P (Uno, Nano, the bare boards), ATmega32U4 (Pro Micro), RP2040, RP2350, STM32H743, ESP32, ESP32-S3, C3, C5, C6, ESP8266 | All twelve: 7N1, 7N2, 7E1, 7E2, 7O1, 7O2, 8N1, 8N2, 8E1, 8E2, 8O1, 8O2 |
| STM32F103, STM32F411, CH32V003, STM8S103 | 7 data bits only with a parity bit (their frame is 8 or 9 bits with the parity bit in it): 7E1, 7E2, 7O1, 7O2, 8N1, 8N2, 8E1, 8E2, 8O1, 8O2 |
| nRF52840 | 8 data bits only, and even parity or none: 8N1, 8N2, 8E1, 8E2 |

- `chipsharp check` refuses a format the target does not send, given as constants: `a frame format of 7 data bits, no
  parity and 1 stop bit (7N1) (Uart.Open's parity, dataBits and stopBits) is not one the target 'bluepill' sends`, with
  the formats it does; and data bits other than 7 or 8. A format that is not a constant the runtime stops the program
  at, with a message that says so.
- 9 data bits are not ChipSharp's: the RP2040's, the RP2350's, the ESP32s' and the nRF52840's UARTs have none.
- With 7 data bits the byte's highest bit is not sent, and the bytes received have it 0 (on the chips that put the
  parity bit there, the runtime clears it).
- A byte received with a wrong parity bit, or without its stop bit, is kept as it came, as with 8N1: the port does not
  say which bytes were wrong.
- The classic ESP32's two stop bits are one stop bit and a bit's delay after it, as ESP-IDF sets them (its own two are
  too short: ESP-IDF's `uart_ll_set_stop_bits`, "workaround for hardware bug").
- A port that is also the console's (UART0 on the Pico, the Uno's port) sends the console's text in the same format.

## When the last byte has gone

```csharp
Uart.Write(1, request);
Uart.WaitSent(1);                       // the request's last stop bit has left the TX pin
var deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 10;   // the answer's 100 ms start now
```

`Write` returns once its bytes are in the send FIFO, before they have gone out. `WaitSent` waits until they have: the
FIFO empty and the last byte's stop bit gone from the pin. `Sending` says, without waiting, whether that time has come.
They are for a reply's timeout that starts when the request has gone, and before `Close`, a change of speed, or sleep.
`WaitSent` waits at most for what the FIFO holds, so an interrupt handler may call it.

How each chip knows: the RP2040's and RP2350's UARTs say `BUSY` until the last stop bit has gone; the AVRs' `TXC`, the
STM32s', CH32V003's and STM8S103's `TC`, the ESP32s' transmitter state (its FIFO empty and `ST_UTX_OUT` idle) do the
same. Two chips cannot say: the ESP8266's UART tells only when its FIFO is empty, so the runtime waits a character's
time more; the nRF52840's tells when its DMA has read the last byte (`ENDTX`), and the runtime waits two characters'
time more, as it does before the program stops.

## Breaks

```csharp
// a DMX512 frame: a break of at least 92 us, a mark of at least 12, the start code 0 and up to 512 slots
Uart.Open(1, tx: 4, rx: 5, baud: 250000, UartParity.None, dataBits: 8, UartStopBits.Two);
Uart.SendBreak(1, breakMicroseconds: 176, markMicroseconds: 12);
Uart.WriteByte(1, 0);
Uart.Write(1, slots);

// a LIN header at 19200 baud: a break of 13 bits, a delimiter of 1, the sync byte 0x55, the identifier
Uart.SendBreak(2, breakMicroseconds: 677, markMicroseconds: 52);
Uart.WriteByte(2, 85);
Uart.WriteByte(2, identifier);
```

`SendBreak` waits until everything before it has gone, holds the TX line low for `breakMicroseconds`, then high (the
mark after the break) for `markMicroseconds`, and returns: the next byte starts at once after. The times are at least
those given, a few microseconds more at most; 0 or less is none. It waits with the interrupts on, timing itself by
polling, so the program's other events still run, and an interrupt handler may call it too (a DMX512 sender on the
timer event, say).

How each chip holds the line low: the RP2040's and RP2350's UART has a break bit (`LCR_H`'s `BRK`); the ESP32s and the
ESP8266 invert their TX output while it is idle (`CONF0`'s `TXD_INV`); the AVRs, the STM32s, the CH32V003, the STM8S103
and the nRF52840 give the TX pin back to the pin's own output, low, then high, then to the UART again. On the STM8S103
the UART sends an idle frame when it takes the pin back, so the mark is 11 bits longer than asked; on the nRF52840 the
UARTE is off for the break, and a byte that arrives meanwhile is lost.

```csharp
// a DMX512 receiver: slot 1 is the first byte after the start code
Span<byte> universe = stackalloc byte[513];
var slot = -1;
while (true)
{
    if (Uart.BreakReceived(1))
    {
        slot = 0;                       // a new frame: its start code comes next
    }

    var value = Uart.ReadByte(1);
    if (value < 0)
    {
        continue;
    }

    if (slot >= 0 && slot < universe.Length)
    {
        universe[slot++] = (byte)value;
    }
}
```

A break arrives as the RX line low for longer than a whole character. `BreakReceived` returns true once for each, when
the program has read every byte that came before it: from a break on, `Read`, `ReadByte` and `Available` stop at it
(they give the bytes before it, then nothing) until `BreakReceived` has returned true, and then go on with the bytes
after it. So a loop that asks `BreakReceived` before each `ReadByte`, as above, never mixes up two frames. The break's
own zero byte is not in the buffer. The port keeps one break waiting: a second one that comes before the first has
been taken drops the bytes between the two. A watched port (`Uart.Watch`) runs the `[Interrupt(Event.Uart)]` method for
a break too.

DMX512 and LIN whole, with their timing, checksums and what goes wrong, are `ChipSharp.Components`' `DmxSender`,
`DmxReceiver`, `LinCommander` and `LinResponder` ([DMX512 and LIN](../components/dmx-lin.md)).

Only the build of a program that calls `BreakReceived` watches for breaks: in any other program a break arrives as a
zero byte, as before. How each chip sees one: the RP2040's and RP2350's UART marks the zero byte `BE`, the ESP32s and
the ESP8266 raise `BRK_DET`, the nRF52840's `ERRORSRC` says `BREAK`, and on the AVRs, the STM32s, the CH32V003 and the
STM8S103 a zero byte without its stop bit (`FE`) is a break.

## RS485: the driver-enable pin

```csharp
// Modbus RTU on a MAX485: DE and /RE tied together on GPIO 6
Uart.Open(1, tx: 4, rx: 5, baud: 19200, UartParity.Even, dataBits: 8, UartStopBits.One);
Uart.DriverEnable(1, 6);
Uart.Write(1, request);                 // GPIO 6 high from before the first start bit...
Uart.WaitSent(1);                       // ...and low once the last stop bit has gone: the slave may answer
```

An RS485 transceiver drives the bus only while its driver-enable input (DE) is high; with DE and /RE tied together, the
same pin low makes it receive. `DriverEnable` gives the port such a pin: it goes low at once, high before each byte
the port sends (from `Write`, `WriteByte` or `SendBreak`), and low once the last stop bit has gone, the bus free for
the other end's answer. The runtime does it by itself: the program need not call `WaitSent` for the pin to go low
(though it will want to, to time the answer).

| Chips | How the pin goes low |
|---|---|
| ATmega328P, ATmega32U4 | The USART's TX complete interrupt (`TXC`), a few microseconds after the last stop bit |
| RP2040, RP2350 | The PL011 has no transmit-complete interrupt: a timer alarm (alarm 3) looks at `BUSY` a character's time after the first byte, then a bit's time apart; low at most a bit's time after the last stop bit |
| STM32F103, F411, H743, CH32V003, STM8S103 | The USART's `TC` interrupt. On the STM32H743, PA12 is USART1's own DE pin (its AF7): there the USART switches it itself (`DEM`), with no delay (PA12 is the WeAct board's USB D+ too, so not with the USB port in use) |
| ESP32, ESP32-S3, C3, C5, C6 | The UART's `TX_DONE` interrupt, once the transmitter is idle, as ESP-IDF's RS485 half-duplex mode does it (the ESP32s' "RS485 mode" switches the pin in software too) |
| nRF52840 | The UARTE has no transmit-complete event: `TIMER2` runs two characters' time from the last byte's `ENDTX` |
| ESP8266 | None: its UART cannot tell when its last byte has gone, and its one spare timer is the PWM's. `chipsharp check` refuses `DriverEnable` there (`"uartDriverEnable": false`); switch the pin with `Pin.Write(pin, true)` before `Uart.Write`, then `Uart.WaitSent` and `Pin.Write(pin, false)` |

- The pin stays high after `SendBreak`, through the mark: the bytes after the break take it low after their last stop
  bit (or `WaitSent` does).
- The console's own text on the same port does not switch the pin.
- With /RE tied low (always receiving), the port receives its own bytes too.
- A later `Open` of the port leaves the pin low and forgets it; `Close` leaves it low. The pin is any the program could
  use with `Pin.Output`, but the port's TX and RX: `chipsharp check` checks a constant one as such a pin.

## Which chips have it

The frame formats, `WaitSent`, `Sending`, `SendBreak`, `BreakReceived` and `DriverEnable` are on every chip with serial
ports: the ATmega328P and ATmega32U4 boards, the RP2040 and RP2350, the STM32F103, F411 and H743, the ESP32, ESP32-S3,
C3, C5, C6 and ESP8266 (not `DriverEnable`), the nRF52840, the CH32V003 and the STM8S103. A target that has them says
`"uartLine": true`; `chipsharp check` refuses them on one that does not: `Uart.WaitSent is not in the runtime of the
target '...' yet (no "uartLine": true in its file)`. Not yet in a program that uses `Wifi` (built with ESP-IDF, whose
runtime has none of them yet: `chipsharp check` says so), nor on the PC, which has no serial ports. They are the
native code's: the interpreter keeps the hardware functions it had.

Only the build of a program that uses them has their code: every other program is built as before, to the byte. What
they add, measured on the Uno and the Pico with this program, which opens a port, sends and echoes (the Uno's port is 0),
and the same program with each of them:

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 19200);
Uart.Write(1, "hello"u8);
while (true)
{
    var value = Uart.ReadByte(1);
    if (value >= 0) Uart.WriteByte(1, (byte)value);
}
```

| What the program adds | Uno (flash, RAM) | Pico (flash, RAM) |
|---|---|---|
| Nothing: `Open`, `Write`, `ReadByte` and `WriteByte` | 2,515 bytes, 86 bytes | 4,632 bytes, 960 bytes |
| A frame format (`Open` with 8E1) | +669, +0 | +612, +0 |
| `WaitSent` | +56, +0 | +124, +0 |
| `SendBreak` | +390, +0 | +220, +0 |
| `BreakReceived` | +170, +2 | +424, +0 |
| `DriverEnable` | +842, +4 | +1,152, +0 |
| All of them | +2,249, +6 | +2,556, +0 |

Most of a frame format's share is its runtime's messages for a format the chip does not send; `DriverEnable`'s brings
in `Pin.Output` and `Pin.Write` and the interrupt that takes the pin low (on the Pico, the timer alarm's). The Pico's
RAM does not grow: the port's new words fit in the space the vector table's alignment leaves.

In the simulators: `tools/rp2040-sim/run.mjs` and `tools/rp2350-sim/run.mjs` print a frame format other than 8N1
(`UART1 format 8E1`) and each break (`UART1 break`, `UART1 break ended, 176.352 us low`); with `--uart-timing` they time
the bytes as the chip's UART does and print each run once its last stop bit has gone (`UART1 sent 8 bytes: 01 03 00 00
00 02 c4 0b, the last stop bit at 4.625 ms`), next to the driver-enable pin's own lines; `--break 1@10ms` puts a break
in UART1's receiver. `tools/avr-sim/run.mjs` does the same (its breaks are D1's own lines), and so do chipsim's
ATmega328P and ATmega32U4, with the same options and lines (`chipsim atmega328p --help`); chipsim's ESP32s, ESP8266,
CH32V003 and STM8S103 print the formats, the ESP32s the breaks, all the pins' lines. None checks a parity bit; see
[Hardware in the simulators](simulator.md#serial-line-control-in-the-simulators).
