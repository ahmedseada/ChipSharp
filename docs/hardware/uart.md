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
| `Uart.Read(port, Span<byte>)`, `Uart.ReadByte(port)`, `Uart.Available(port)` | Take what has arrived; they never wait |
| `Uart.Watch(port)`, `Uart.Unwatch(port)` | Run the `[Interrupt(Event.Uart)]` method each time bytes arrive on the port |
| `Uart.Close(port)` | Stops the port: the UART off, its pins inputs again; see [Closing a port](#closing-a-port) |
| `Uart.DetectBaud(port, timeoutMicroseconds)` | Finds the other end's speed from its next character and runs the port at it; see [Finding the other end's speed](#finding-the-other-ends-speed) |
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