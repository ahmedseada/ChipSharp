# The console's port (raw bytes)

```csharp
ConsolePort.Open();
Span<byte> frame = stackalloc byte[64];
while (true)
{
    var count = ConsolePort.Read(frame);   // what has arrived, at once (0 when nothing)
    ConsolePort.Write(frame[..count]);     // back as it came
}
```

`ConsolePort` is the console's own port as raw bytes, for a binary link with a PC (a programmer's protocol, say):

- Every byte value 0 to 255 goes out and comes in as it is. No UTF-8, no `"\r\n"` added, nothing taken out.
- The port is the one `Console.Write` writes to on the board: a UART through the board's USB bridge, the chip's own USB
  port, or the PC's standard output and input.
- A program that uses it owns the port: the runtime writes none of its own text there.

| Member | What it does |
|---|---|
| `ConsolePort.Open()` | Sets the port up for bytes. On a UART: its pins at 115200 baud, 8N1, receiving into a buffer from now on. On a USB port: nothing more, it is up from start-up. Again changes nothing. The other methods set the port up themselves when the program has not called `Open` |
| `ConsolePort.Write(ReadOnlySpan<byte>)`, `ConsolePort.WriteByte(byte)` | Send the bytes as they are. They wait while the port has no room: a UART until its send FIFO takes each byte; a USB port while a PC is there to take them (with none, the bytes are dropped) |
| `ConsolePort.Read(Span<byte>)` | Moves the bytes that have arrived into the span, as many as fit, and returns how many: 0 when none has arrived. It never waits |
| `ConsolePort.ReadByte()` | The next byte (0 to 255), or -1 when none has arrived. It never waits |
| `ConsolePort.Available()` | How many bytes have arrived and wait (up to the buffer's size) |
| `ConsolePort.Flush()` | Waits until what was written has left the chip: a UART's last stop bit; on USB, the last packet taken by the PC, the transfer ended. Without a PC it returns at once |
| `ConsolePort.Connected()` | True while a PC is at the other end (see the table below for what each port can tell) |

## The rules

**The runtime's own text goes nowhere.** In a program that uses `ConsolePort`, the runtime writes nothing of its own on
the console, from start-up on. Its failure messages (`Unhandled exception. System.IndexOutOfRangeException: ...`, a
peripheral's mistake, a C# `throw` nothing catches) are dropped, and the program stops without a word. Why nowhere:

- The program's stream stays exactly the program's bytes, whatever happens. A stray line of text in a binary protocol
  is worse than no line.
- A failure stops the program anyway; there is nothing to read it back with later.
- It is decided when the program is built: such a build has the runtime's sign `chipsharp_console_port.h`, and each
  chip's failure output writes nothing then. A program that does not use `ConsolePort` is built exactly as before, byte
  for byte.

To see why a program stopped, build a test version without `ConsolePort` (its failures then print on the console), or
use a debugger. On the PC the failure message goes to standard error, as always, so it never reaches standard output.

**Console and ConsolePort do not mix.** `chipsharp check` refuses `Console.Write`, `Console.WriteLine`, `Console.Read`
and `Console.ReadLine` in a program that uses `ConsolePort`, on every target:

```
Console cannot be used in a program that owns the console's port with ChipSharp.Hardware.ConsolePort: its text and the program's bytes would mix on the one port: 1 place in the top-level statements (IL_000a). Send everything through ConsolePort: text as its bytes ("ok\n"u8), numbers as bytes of your protocol; or write the text on another serial port with ChipSharp.Hardware.Uart.
```

Why refuse rather than allow both: text and bytes on one port would mix in ways the program cannot control (Console's
UTF-8 decoder would also eat bytes the program wanted). A rule at check time is simple and is caught before the
program runs.

**On a UART console, ConsolePort is Uart's port 0.** Where the console's UART is also `Uart` port 0 (the ESP32's UART0,
the Uno's USART0, the Blue Pill's USART1, ...), `ConsolePort.Open()` opens it as `Uart.Open(0, tx, rx, 115200)` does on
the console's pins, and both use the same buffer. A program that wants another speed calls `Uart.Open(0, tx, rx, baud)`
after `ConsolePort.Open()`. Bytes read through one are gone from the other.

**Native code only.** A build for the interpreter (`--engine interpreter`) refuses `ConsolePort`: only the native
build keeps the runtime's text off the port.

**Every chip with a console has it.** The capability is the console's own (`"console": true`): every chip ChipSharp
has, the Padauk chips' too, whose console only sends (bit by bit on PA7, with no `U` first for `ConsolePort`; `Read`
finds nothing, and its spans of more than a byte take about 170 bytes of RAM there: `WriteByte` fits). `chipsharp
check` refuses `ConsolePort` on a board file that turns the console off.

## Each board's port

| Board (target) | The port | Receive buffer | When the buffer is full | `Connected()` |
|---|---|---|---|---|
| ESP32-DevKitC (`esp32-devkitc`), ESP32-CAM (`esp32-cam`) | UART0 (GPIO 1 TX, GPIO 3 RX), the board's USB bridge | 256 bytes (+ the 128-byte FIFO) | new bytes are lost | always true |
| ESP32-S3-DevKitC (`esp32s3-devkitc`), ESP32-S3 N16R8 (`esp32s3-n16r8`) | both the USB Serial/JTAG port and UART0 (GPIO 43/44, the "UART" port), as the console: writes go to both, reads take from either | USB: 256 bytes + the 64-byte FIFO; UART0: 256 bytes | USB: the PC waits (NAK), nothing lost; UART0: lost | a PC runs the USB port |
| ESP32-C3 SuperMini (`esp32c3-supermini`) | the USB Serial/JTAG port; UART0 (GPIO 21/20) with `"consolePort": "uart0"` | as the S3's | as the S3's | a PC runs the USB port; always true on UART0 |
| ESP32-C5 (`esp32c5-devkitc`), ESP32-C6 (`esp32c6-supermini`) | the USB Serial/JTAG port | 256 bytes + the 64-byte FIFO | the PC waits (NAK), nothing lost | a PC runs the USB port |
| Pico (`pico-usb`), a bare RP2040 board (`rp2040-w25q128-usb`), RP2350-Zero (`rp2350-zero-usb`), Blue Pill (`bluepill-usb`), nRF52840 SuperMini (`nrf52840-supermini-usb`) | ChipSharp's USB CDC serial port | 256 bytes | the PC waits (NAK), nothing lost | a program on the PC has the port open (DTR or RTS) |
| Black Pill (`blackpill-f411-usb`), WeAct H743 (`weact-h743-usb`) | ChipSharp's USB CDC serial port, on the board's USB-C port | 256 bytes | the PC waits (NAK), nothing lost | a program on the PC has the port open (DTR or RTS) |
| Pro Micro (`promicro`) | ChipSharp's USB CDC serial port | 64 bytes + the endpoint's two 64-byte banks | the PC waits (NAK), nothing lost | a program on the PC has the port open (DTR or RTS) |
| Pico (`pico`), RP2350-Zero (`rp2350-zero`) | UART0 (GPIO 0 TX, GPIO 1 RX) | 256 bytes | lost | always true |
| Uno, Nano (`uno`, `nano`) | USART0 (D1 TX, D0 RX), the board's USB-serial chip | 64 bytes | lost | always true |
| ATtiny85 (`attiny85`, `digispark`) | the console's pin, sent bit by bit; nothing receives | none: `Read` finds nothing | - | always true |
| Blue Pill, Black Pill, WeAct H743 (`bluepill`, `blackpill-f411`, `weact-h743`) | USART1 (PA9 TX, PA10 RX) | 64 bytes | lost | always true |
| nRF52840 SuperMini (`nrf52840-supermini`) | UARTE0 (P0.06 TX, P0.08 RX) | 64 bytes | lost | always true |
| CH32V003 (`ch32v003-evt`, `ch32v003-core`) | USART1 (PD5 TX, PD6 RX) | 16 bytes | lost | always true |
| STM8S103 (`stm8s103-board`) | UART1 (PD5 TX, PD6 RX) | 32 bytes | lost | always true |
| D1 Mini (`d1-mini`, ESP8266) | UART0 (GPIO 1 TX, GPIO 3 RX), the board's CH340 | 256 bytes | lost | always true |
| The PC (`host`, `host-c`) | standard output and standard input | 4 KB taken from the pipe at a time | the pipe holds them | always true |

On a UART, nothing tells the PC to wait: read the bytes in time (at 115200 baud a byte comes every 87 microseconds).
On a USB port, the PC waits while the buffer is full, so no byte is lost however long the program takes.

**In a program that uses Wi-Fi on the ESP32 and ESP32-S3 boards** (an ESP-IDF app: [the ESP-IDF
build](../targets/esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program); Wi-Fi wave 2, piece
E3) the port is the same: UART0 as `Uart`'s port 0, and on the S3 its USB Serial/JTAG port too, with the same buffers,
waits and answers as in the table. The runtime's own text goes nowhere there too, from start-up on. ESP-IDF's own log (its
warnings and errors: a sound start prints none) is turned off at the port's first use, so it cannot mix with the
program's bytes either. Before the first use, and ESP-IDF's report of a crash in its own code, are not silenced (below).
Proven in Espressif's QEMU on both chips (`esp32s3-devkitc` and `esp32-devkitc`, with Wi-Fi joined over QEMU's
Ethernet): all 256 byte values and one more echoed back exactly, and a failure after them adding no byte.

**USB CDC (pico-usb, rp2040-w25q128-usb, rp2350-zero-usb, bluepill-usb, blackpill-f411-usb, weact-h743-usb, nrf52840-supermini-usb,
promicro).** A write waits for room for as long as the PC has the port open, and drops its bytes while it is closed.
So wait for `Connected()` before the first reply if it matters. The 1200-baud touch still reboots the chip into its
boot loader: a PC that opens the port at 1200 baud and closes it (on the three STM32 boards, which have no USB boot
loader, it restarts the program). Any other speed is
safe (easypdkprog uses 115200). On `nrf52840-supermini-usb` beside Bluetooth LE, the SoftDevice tells the console when
the cable comes and goes ([Bluetooth LE](ble.md#beside-the-softdevice-storage-the-temperature-and-the-usb-console)):
nothing changes for the program.

**ESP32 family USB Serial/JTAG (S3, C3, C5, C6).** The controller does not show the PC's DTR and RTS to the program.
`Connected()` says the board is plugged into a PC that runs its USB (its start-of-frame packets come every
millisecond), whether or not a program on the PC has the port open. A write waits for room while that is so. Each
`Write` ends its USB transfer (a short packet, or an empty one after a full one), so the PC's program gets the bytes at
once: send a reply as one `Write`, not byte by byte (each `Write` is a USB packet at least).

**The PC.** `Read` takes from standard input when it is a pipe (what is there now) or a file (the next bytes; none at
its end). A console window's keys are not read. Standard output gets the bytes as they are: no `"\r"` is added.

## What cannot be silenced

These are not the runtime's text, and `ConsolePort` cannot stop them:

- **ESP-IDF, in a program that uses Wi-Fi** (an ESP-IDF app): its second-stage bootloader's and start-up's warnings and
  errors (none on a sound start), its log before the program's first `ConsolePort` call, and the report of a crash in
  ESP-IDF's or the runtime's own code (a "Guru Meditation" panic, which stops the chip). Not a C# failure: those go
  nowhere, as above.
- **The ESP32's boot ROM** prints its messages on UART0 at 115200 baud at every reset. Only GPIO 15 (MTDO) held low as
  the chip comes out of reset silences them (a strapping pin: a 1 kohm resistor to GND on the DevKitC, if nothing else
  needs GPIO 15 at reset). There is no eFuse for it on the ESP32.
- **The ESP32-S3, C3, C5 and C6 boot ROMs** print on UART0 and on the USB Serial/JTAG port at reset. An eFuse and a
  strapping pin turn that off; do not burn eFuses for this. The text comes only at a reset; a PC program that opens the
  port after the board has started (easypdkprog drains what is waiting first) does not see it.
- **The ESP8266's boot ROM** prints at 74880 baud on UART0 at every reset.
- **Resets when the PC opens the port.** The Uno's and the Nano's USB-serial chip resets the ATmega328P through DTR, so
  opening the port restarts the program. The ESP32-DevKitC's auto-reset circuit resets the chip when RTS is set alone
  (DTR alone, or both, does not). The ESP32 family's USB Serial/JTAG port resets the chip when RTS is set without DTR.
  ChipSharp's own USB CDC ports (Pico, RP2350-Zero, Blue Pill, nRF52840 SuperMini, Pro Micro) never reset on DTR or
  RTS; only the 1200-baud touch does.

## In the simulators

Checked in ChipSharp's simulators and emulators (not yet tried on a real board):

- Every chip of the conformance suite with a console: an echo program round-trips every byte value (and "\r", "\n",
  0 and 255 again, 300 bytes in a burst at the line's full speed) byte for byte; a failure after `Open` (an index
  outside an array, and a peripheral's mistake) adds no byte to the stream.
- The USB CDC boards (rp2040js and rp2350js with ChipSharp's USB host, avr8js for the Pro Micro): the PC sends 600
  bytes while the program is busy, more than the buffer holds, and none is lost; the echo and the failure as above.
- The PC: the same through a pipe, the failure's message on standard error only.
