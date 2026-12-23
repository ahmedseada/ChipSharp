# Radio parts

## Radio parts: what they share

The RFID reader, the 2.4 GHz radio and the Wi-Fi modem below are each written in two layers. The protocol is a generic
struct, its **core** (`Rc522Core<TDevice>`, `Nrf24Core<TDevice>`, `EspAtCore<TPort>`), over the chip reached through an
interface: `ISpiDevice` (a transfer with chip select low around it, the chip's one pin of its own, a wait) or
`ISerialPort` (a byte in, a byte out). The part the program uses is a thin layer over the core with the board's
device: `SpiDevice` (`Spi.Transfer`, `Pin.Write`, `Timing.DelayMicroseconds`) or `UartPort` (`Uart.ReadByte`,
`Uart.WriteByte`). ChipSharp compiles the core for that device as a template (`where TDevice : struct`), with no
heap and no boxing, so all three run on the Uno and the CH32V003 too.

**How they are proven:** on .NET the same cores run over models of the chips in the test project
(`tests/ChipSharp.Tests/Components`: `Rc522Model`, an MFRC522 that decodes each SPI frame as its data sheet has it, with
cards of 4-, 7- and 10-byte UIDs and MIFARE Classic blocks; `Nrf24Model`, the nRF24L01+'s commands, registers and FIFOs,
with a radio on the other side that acknowledges or does not; `EspAtModem`, an ESP-AT modem answering each command
line), and a PC test checks and lowers all three in one program as `chipsharp check` and `chipsharp build` do for the
Uno and the CH32V003 (no heap, no floating-point code). Each is built for every chip with its bus, its sizes below
(`*DriverSizeTests`). The ESP-AT modem runs end to end on the simulated Pico (rp2040js, `EspAtSimulatorTests`), its
replies sent to UART1 on a schedule (`--send`), each a little after the command it answers, and the commands read from
the simulator's UART1 lines: a first `AT` with no answer (the modem starting), `ready`, then the `OK` to the second 200
ms later; `ATE0`, `AT+CWMODE=1`, `AT+CWQAP`; `AT+CWJAP="lab","se\"cret"` (the quote escaped), `WIFI CONNECTED`, `WIFI
GOT IP`, `OK`, then `AT+CIFSR` and its `+CIFSR:STAIP`: connected, 192.168.1.42; a `WIFI DISCONNECT` from the modem ends
it (and `Disconnect` then sends nothing); a join of a network that is not there says `+CWJAP:3` and `FAIL`: false,
`Reason` 3. With no modem, `Open` says false after its timeout, having sent `AT` every 200 ms. The RC522 and the
nRF24L01+ have no simulator model (no simulated SPI device answers as they do), so they are proven by their PC models
only; a real module on a board will be their first run, and the ESP-AT modem's.

What each takes, over the program's own calls of `Spi` or `Uart`:

| Part | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Rc522` | 4556 | 5986 | 4244 | 4368 | 5708 (316) | 5656 (304) | does not fit |
| `Nrf24` | 3528 | 3346 | 3448 | 3480 | 4448 (132) | 4456 (120) | does not fit |
| `EspAt`, joining only | 3496 | 7564 (91) | 4156 (48) | 4608 (48) | 4780 (500) | 4780 (500) | does not fit |

Bytes of flash (of IRAM on the ESP32 and the ESP32-S3, of the SRAM the ESP32-C5 runs its code from), and in parentheses
of RAM where the part adds any (on the ESP32 its constants, which sit in DRAM; on the ESP32-S3 what its DRAM grows by
beyond the code), built as `chipsharp build -t` does on the board's own pins, over the same program's calls without the
part; the tests hold each within about a tenth more. None of the three fits the STM8S103 (12.6 to 17.8 KB with the
program's other calls), which the build says in its own words. The programs behind this page's sizes are in
[tools/size-tables](../../tools/size-tables/measure.cs) (the HC-12's was written again, as the first one was not kept).

## RFID reader (RC522)

`Rc522`, a struct of 5 bytes: an RC522 module (NXP's MFRC522) on SPI (mode 0, up to 10 MHz), its SDA pin the chip
select; ISO/IEC 14443 A cards and tags at 13.56 MHz, their UID (4, 7 or 10 bytes), and the blocks of MIFARE Classic
cards (1K, 4K, Mini).

```csharp
var reader = new Rc522(bus: 0, cs: 17, reset: 20);   // reset: -1 when RST is tied high
Span<byte> uid = stackalloc byte[10];
if (reader.Open() && reader.Present() && reader.ReadUid(uid, out var length))
{
    ReadOnlySpan<byte> key = [255, 255, 255, 255, 255, 255];        // a new card's key A, in flash
    Span<byte> block = stackalloc byte[16];
    if (reader.Authenticate(4, key, uid[..length]) && reader.Read(4, block)) { /* block 4's 16 bytes */ }
    reader.Halt(); reader.StopCrypto();
}
```

| Member | What it does |
|---|---|
| `Open()`, `Version` | Resets the chip and sets it up as the Arduino MFRC522 library's `PCD_Init` (25 ms timer, 100 % ASK, CRC preset 0x6363, the antenna on); `false` when nothing answered. `Version`: 145 or 146 for NXP's chips (versions 1 and 2), 136, 18 or 178 for clones |
| `Present(wake = false)` | A card answered REQA (WUPA with `wake`, which a halted card answers too) |
| `ReadUid(uid, out length)`, `Sak` | The cascade levels (ANTICOLLISION and SELECT, 0x93, 0x95, 0x97) for a 4-, 7- or 10-byte UID; `false` for two cards at once or a wrong BCC or CRC_A. `Sak`: 8 a MIFARE Classic 1K, 24 a 4K, 0 an Ultralight |
| `Authenticate(block, key, uid, keyB = false)` | MIFARE Classic's MFAuthent with key A or B; then `Read` and `Write` reach that sector |
| `Read(block, data)`, `Write(block, data, trailer = false)` | 16 bytes, with their CRC_A; a sector trailer (3, 7, ...) is written only with `trailer: true` (wrong access bits lock it for good) |
| `Halt()`, `StopCrypto()` | HLTA; MFCrypto1On off, for the next card |
| `Rc522.CrcA(data)`, `Rc522.Bcc(bytes)`, `Rc522.IsTrailer(block)` | ISO/IEC 14443-3 annex B's CRC (a byte at a time, no table); the XOR of four UID bytes; a sector's last block |

Every frame's CRC_A is computed in C# and every answer's checked. A card that does not answer costs the chip's 25 ms
timer; `Open` waits about 100 ms. A 3.3 V chip: on the Uno the module needs a level shifter on SCK, MOSI, SDA and RST.
Chips: every board with SPI; its size on each in the table above.

## NFC reader (PN532)

> **An id is no key.** Any reader can read a card's id, and cards that show an id of one's choosing are cheap: an id must never be the
> only thing that opens a door, starts a machine or spends money.

`Pn532` (on I2C, at address 36) and `Pn532Spi` (on SPI, up to 5 MHz), structs of 4 and 5 bytes with no heap: NXP's PN532, on modules with
two small switches for the bus. They read the id of a card or tag of ISO/IEC 14443 A, and the pages and the NDEF message (what a phone
shows: a link, a text) of a MIFARE Ultralight or NTAG tag.

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
var reader = new Pn532(bus: 0);                      // or new Pn532Spi(bus: 0, cs: 17)
Bytes16 id = default;
Bytes256 message = default;
if (reader.Open() && reader.ReadUid(id, out var length) && reader.ReadNdef(message, out var size))
{
    var at = 0;
    while (Ndef.Next(message[..size], ref at, out var record)) { /* record.Kind, Start and Length: where it is in message */ }
}
```

| Member | What it does |
|---|---|
| `Open()`, `Firmware` | Wakes the chip and sets it up; `false` when no PN532 answered. 16 is version 1.6 |
| `ReadUid(uid, out length)`, `Sak` | Finds and selects a card: its id, 4, 7 or 10 bytes. `Sak`: 0 an Ultralight or NTAG, 8 a MIFARE Classic 1K, 24 a 4K, 32 a bank card or a phone. About 10 ms with a card, 17 without |
| `Read(page, data)` | 16 bytes, four pages from `page` on. A tag that refuses one must be selected again |
| `ReadNdef(message, out length)` | The tag's message; `false`, and how much it needs, when the span is too short |
| `Release()` | Lets the card go and turns the field off |
| `Ndef.Next(message, ref at, out record)` | One record after another: `NdefKind.Uri` (with `Ndef.UriPrefix(record.UriCode)` before the rest), `Text` or `Other` |

Every frame's length and checksum are checked, and every length a tag gives, against the tag and the span: anybody may have written the
tag. Show what it says; do not follow it. Left out on purpose: writing, the keys of MIFARE Classic cards (the RC522 above takes a key
you know), and answering as a card.

| Part, over the program's own calls | `pico` | `uno` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Pn532`, the id | 1724 | 3719 | 2076 | 2048 |
| `Pn532`, `ReadNdef` and `Ndef` | 4260 | 9091 | 5860 | 3796 |
| `Pn532Spi`, the id | 2176 | 4369 | 2708 | 2424 |

**Not yet tried on a real module.** Both ran on the simulated Pico and Uno against a model written from NXP's user manual (UM0701-02), with
tags whose lengths and checksums are right and wrong. [pico-nfc-reader](../../examples/pico-nfc-reader/README.md) has the wiring. The
serial port of the chip is not supported.

## 2.4 GHz radio (nRF24L01+)

`Nrf24`, a struct of 5 bytes: an nRF24L01+ (or the older nRF24L01) on SPI with its CSN and CE pins; packets of 1 to 32
bytes, acknowledged and sent again by the radios themselves (Enhanced ShockBurst), with the Arduino RF24 library's
defaults, so a node running RF24's `begin()` hears it.

```csharp
var radio = new Nrf24(bus: 0, cs: 17, ce: 20);
radio.Open();                               // channel 76, 1 Mbps, 32-byte payloads, CRC16, 15 retries of 1500 us
radio.Address("1Node"u8);                   // TX_ADDR and pipe 0 (for the acknowledgements), as openWritingPipe
var acked = radio.Send("hello"u8);          // true: the other radio acknowledged it
radio.Listen(1, "2Node"u8); radio.StartListening();
Span<byte> packet = stackalloc byte[32];
if (radio.Available(out var pipe)) { var n = radio.Receive(packet); }
```

| Member | What it does |
|---|---|
| `Open(channel = 76, rate = 1000, dynamic = false)`, `Plus` | RF24's settings, register by register; 2400 + channel MHz; 250, 1000 or 2000 kbps (250 on the + only); dynamic payloads (ACTIVATE on an nRF24L01); `false` when no radio answered. `Plus`: an nRF24L01+ |
| `Address(five)`, `Listen(pipe, five)` | Where it sends (TX_ADDR and RX_ADDR_P0); pipes 1 to 5 to receive on (2 to 5 take the first byte, sharing pipe 1's other four) |
| `Send(payload)` | W_TX_PAYLOAD (a static payload padded to 32), a 15 us pulse of CE, then TX_DS (`true`) or MAX_RT (`false`, the packet flushed); listening stops for it and starts again |
| `StartListening()`, `StopListening()` | Receive mode with CE high (pipe 0 closed, as RF24 does); standby |
| `Available(out pipe)`, `Receive(payload)`, `Status` | A packet waits, and on which pipe; takes it (its bytes; 0 for none, or a width over 32: the FIFO flushed); STATUS |

1.9 to 3.6 V (the 3.3 V pin), its inputs 5 V tolerant, so the Uno drives it directly; most modules want a 10 uF
capacitor across VCC and GND. Chips: every board with SPI; its size on each in the table above.

## 433 MHz serial radio (HC-12)

`Hc12`: an HC-12 module on a serial port, a 433 MHz transceiver (433.4 to 473.0 MHz, 400 kHz a channel) that sends what
the program writes to its UART through the air to another HC-12, and gives the program what that one sent, as a serial
cable would, up to some hundreds of metres. With its SET pin wired the driver also sets the module's channel, power,
mode and speed in its command mode. It is an `ISerialPort`, so code written for a serial port runs over it.

**The channel is yours and the law's.** Which of the module's frequencies may be used without a licence, and at what
power, is each country's rule, and most of its channels are outside the bands such modules may use. The driver sends no
channel or power of its own: a module keeps what it was set to (channel 1, 433.4 MHz, and 20 dBm from the factory), and
the example stops until you have set a channel you may use.

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);              // the module's RXD on GPIO 4, its TXD on 5: the factory's 9600
var radio = new Hc12(port: 1, set: 6);               // its SET pin on GPIO 6 (-1: not wired)
if (radio.Open() && radio.Channel(channel) && radio.Power(Hc12Power.Minus1Dbm))
{
    radio.WriteByte((byte)'A');                      // to the other module
}

var c = radio.ReadByte();                            // what it sent; -1 when nothing came
```

| Member | What it does |
|---|---|
| `new Hc12(port, set = -1)` | The module on a UART opened at its speed, its SET pin let go (high: the transparent mode) |
| `Open(timeoutMilliseconds = 1_000)` | With SET: `AT` until it answers `OK`; without: `true`, nothing sent (the module is used as it was set) |
| `Channel(channel)`, `Power(power)`, `Mode(mode)`, `Baud(baud)` | `AT+C021`, `AT+P1` to `AT+P8` (`Hc12Power`: -1 to 20 dBm), `AT+FU1` to `AT+FU4` (`Hc12Mode`), `AT+B9600`: `true` when the module gave the reply that confirms it. After `Mode` or `Baud`, open the UART at the module's new speed |
| `ReadChannel()`, `Sleep()`, `Wake()`, `FactoryDefaults()` | `AT+RC` (the channel, or -1); `AT+SLEEP` (about 22 uA until woken); command mode and back; `AT+DEFAULT` |
| `ReadByte()`, `WriteByte(value)` | The data, both ways |
| `Hc12.Kilohertz(channel)`, `Megahertz(channel)` | A channel's frequency: 433400 + 400 × (channel - 1) kHz |

The module, as HC Tech's "HC-12 Wireless RF UART Communication Module V2.4 User Manual" (2016-12-02) has it: SET (pin 5,
low active, its own 10 kOhm pull-up) low puts it in command mode at the speed it has; the manual asks for 40 ms before
the first command and 80 ms after SET rises before data, and 200 ms after leaving command mode before entering it again.
The commands go with no line end; each reply (`OK+C021`) ends in CR LF. So each command is SET pulled low (`Pin.Low`;
let go with `Pin.Release`, never driven high, so a 5 V board leaves the module's 3.3 V pin alone), 40 ms, the command,
its reply within 500 ms, SET let go and 200 ms: a quarter of a second each, for the program's start. Two modules talk
when their channel, mode (FU3, full speed, from the factory; FU1 and FU2 save power, FU4 reaches furthest at 1200 baud)
and speed are the same; half duplex. Bytes may be lost in the air: a protocol of the program's own (an answer, a retry)
makes sure. The module takes 3.2 to 5.5 V and at least 200 mA while it sends; its RXD and TXD are 3.3 V logic with 1
kOhm inside. On the Pico UART1; on the Uno and the CH32V003 the one UART, which the console shares. Never send without
its antenna. Flash, what each adds to a program's flash, in bytes, over the same program's own `Uart`, `Pin` and
`Timing` calls (llvm-size of the .elf, text and data), with no RAM of its own:

| Program | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Open`, `Channel`, `Power`, `WriteByte`, `ReadByte` | 3,311 | 2,032 | 2,712 | 2,208 |

Like the Bluetooth modules', its logic is a core over any `ISerialPort` and `IModulePins` (`Hc12Core<TPort, TPins>`, on
`ModuleLink`'s readers), which runs on .NET against a model of the module. The simulated Pico runs the driver against one
written from the manual (`--serial 1=hc12@6`, tools/rp2040-sim/devices/hc12.mjs), which answers the commands only 40 ms
after SET falls, takes the settings when it rises, and has a second module in the air that sends back what it hears on its
channel; `examples/pico-hc12-radio` runs there. Real modules will be its first real run.

## Wi-Fi modem (ESP-AT)

`EspAt`: an ESP-01, or any ESP8266 or ESP32 with Espressif's AT firmware, on a serial port, with
[Wi-Fi](../hardware/wifi.md)'s four members, signature for signature (`Connect`, `IsConnected`, `Address` as an
`IpAddress`, `Disconnect`), so a program moves between a chip's own radio and the modem with one line, and the module's
serial setup. And with [`Net`](../hardware/net.md)'s: TCP connections both ways, UDP and names over the modem's own IP
stack, on a chip that has none. The example is [`pico-espat-web`](../../examples/pico-espat-web/README.md).

```csharp
using Wifi = ChipSharp.Components.EspAt;   // the line that chooses the modem

Uart.Open(1, tx: 4, rx: 5, baud: 115200);  // the Pico's UART1: the module's RX on GPIO 4, its TX on 5
EspAt.Open(1);                             // AT until it answers, ATE0, AT+CWMODE=1, AT+CWQAP
if (Wifi.Connect("MyNetwork", "password")) Console.WriteLine(Wifi.Address);   // AT+CWJAP, then AT+CIFSR
```

| Member | What it does |
|---|---|
| `EspAt.Open(port, timeoutMilliseconds = 3_000)` | Finds the modem on that UART (open at 115200 unless it was set otherwise); echo off, a station, on no network |
| `Connect(network, password, timeoutMilliseconds = 30_000)` | `AT+CWJAP="<network>","<password>"` (UTF-8; `"`, `,` and `\` escaped), then `AT+CIFSR` until it has an address: as `Wifi.Connect`. Where `Wifi` stops the program (a name over 32 bytes, a password over 64, null, a timeout of 0 or less), `false` at once: a throw needs a heap. So it is for a control character in either: a line end would end the command, and the rest would be the next one |
| `IsConnected`, `Address`, `Disconnect()` | As `Wifi`'s: a `WIFI DISCONNECT` from the modem ends the connection; `AT+CWQAP` |
| `EspAt.Reason` | Why the last join failed (`+CWJAP:<n>`): 1 a timeout, 2 a wrong password, 3 no such network, 4 another |

The replies are parsed byte by byte as they come, with no line buffer (`EspAtParser`, a table of the reply words); each
command waits for its own `OK`, `ERROR` or `FAIL` with a `Stopwatch` deadline, and one the modem drops as `busy p...` is
sent again when the command before has ended. A join whose time ran out is not connected; the modem goes on with it (it
takes no command until then, about 15 s), and the next `Connect` or `Disconnect` leaves the network first. The module:
3.3 V with peaks of about 300 mA (a regulator of its own), CH_PD high. On the Pico UART1; on the CH32V003 and the Uno the
one UART, which the console shares ([below](#on-the-uno-one-port-for-the-console-and-the-modem)). Its size on each chip is
in the table above, and with networking [below](#what-networking-takes).

### Networking over the modem

```csharp
var Net = new EspAtNet();                                 // once EspAt.Connect joined a network
var socket = Net.Connect("example.com", 80);
Net.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\n\r\n"u8);
Span<byte> piece = stackalloc byte[64];
int count;
while ((count = Net.Read(socket, piece, 5_000)) > 0) { /* a piece of the page; -1 ends it */ }
Net.Close(socket);

var http = new HttpClient<EspAtNet>(new EspAtNet(), "example.com");   // HTTP, MQTT and SNTP run over it as they are
```

`EspAtNet` is the modem's network as an [`INetwork`](../hardware/net.md#any-network-part-inetwork): a struct with no fields,
which a client keeps by value. In a variable named `Net`, as above, it takes the place of `Net` in a program written for a
chip with a network of its own. The static `EspAt` has the same members, but for `IsConnected(socket)`: C# allows no method
of that name beside the property `IsConnected`, which is the network's, so there it is `EspAt.IsSocketConnected(socket)`.
`EspAtCore<TPort>` has them for a second modem, or a fake one on .NET.

Each member does what [`Net`'s](../hardware/net.md#the-members) does, by these commands:

| Member | The modem's commands |
|---|---|
| the first call | `ATE0`; what a program before a reset left there closed (`AT+CIPSERVER=0,1`, `AT+CIPCLOSE=5`); `AT+CIPMUX=1`; `AT+CIPDINFO=0`; `AT+CIPRECVTYPE=5,1`, or `AT+CIPRECVMODE=1` when it does not know that |
| `Resolve(host)` | `AT+CIPDOMAIN`; a dotted address is read with no command |
| `Connect(host or address, port)` | `Resolve`, then `AT+CIPSTART` on the highest link that is free |
| `Write`, `Read` | `AT+CIPSEND` and `AT+CIPRECVDATA`, up to 2048 bytes each. The bytes that come go from the port straight into the program's span |
| `Available`, `IsConnected` | What the modem said last (`+IPD`, `CLOSED`); `AT+CIPRECVLEN?` when that may not be all, and once a second |
| `Remote` | `AT+CIPSTATE?`, or `AT+CIPSTATUS` |
| `Listen`, `Accept` | `AT+CIPSERVER=1,<port>`; the clients the modem tells of |
| `OpenUdp`, `Send`, `Receive` | `AT+CIPDINFO=1` and `AT+CIPSTART` with the first `Send` or `Receive`; `AT+CIPSEND` with the address; `AT+CIPRECVDATA` |
| `Close` | `AT+CIPCLOSE`; the listener: `AT+CIPSERVER=0` |

**The modem keeps what it receives until the program asks for it** (passive receiving). That is what lets a chip with 2 KB of
RAM read a page of any size: neither the program nor the port's 256 bytes has to hold more than one `Read`, and the
sender waits when the modem's 5,760 bytes for a link are full.

What is different from a chip's own stack:

- **Five links in all**, sockets 0 to 4, for connections, the server's clients and UDP, and **one server**, socket 5:
  `MaxSockets` is 6, and a second `Listen` is `NotSupported`. The modem closes a client that says nothing for three minutes.
- **It does not say why a connection failed**: `Failed`, not `Refused` or `Unreachable`. A name that is not there and a name
  server that does not answer are both `NotFound`. A host has plain ASCII, at most 239 characters.
- **Nothing stops the program.** Where `Net` does (a socket that is not open, a port of 0, a datagram that is too long), the
  call fails: `Closed` for a wrong socket, `Failed` for a wrong argument.
- **A call can take up to two seconds longer than its timeout**: a piece the modem has begun to take is seen through, and a
  modem still on a command whose time ran out is waited for. Each command that needs an answer from the modem itself ends
  after two seconds when none comes.
- **Datagrams that wait together come as one** (ESP-AT 2.1 to 4.1 keep no boundary between them), and an empty one cannot be
  sent. `Remote` of a UDP socket is known until another UDP socket receives.
- **Bytes lost on the wire end a connection** (`Closed`) where they are noticed, rather than leave a gap: the modem says how
  many bytes come. A serial port has no checksum, so a byte that arrives wrong is not noticed: keep the wires short.
- **A modem that starts again** in the middle (a weak supply) ends every socket, the server and the join. `EspAt.IsConnected`
  says so; join again.
- No TLS: what goes over it can be read on the network ([more](network-protocols.md#not-encrypted-not-authenticated)).

### Which firmware

Send `AT+GMR` with a terminal to see the version. ChipSharp needs one that can keep what it receives:

| Firmware | Networking | What it says, by its documents |
|---|---|---|
| ESP-AT 3.3 and later (ESP32, ESP32-C3, ...) | Yes | `AT+CIPRECVTYPE`; `+CIPRECVDATA:<length>,<data>`; `AT+CIPSTATUS` until 4.0 |
| ESP-AT 2.1 to 3.2 (ESP8266: 2.1 to 2.3) | Yes | `AT+CIPRECVMODE`; the same shape; `AT+CIPSTATE?` since 2.2 on the ESP8266 |
| The ESP8266's AT 1.7 (NonOS SDK 3) | Yes; UDP not kept | `AT+CIPRECVMODE`, for TCP only; `+CIPRECVDATA,<length>:<data>`, although its document has the two signs the other way round; 2,920 bytes kept |
| Older (many ESP-01s as they are sold) | `NotSupported`; joining works | `AT+CIPRECVMODE` is not there |

On AT 1.7 a datagram is sent on at once: one that comes while another command runs is lost, and so is part of one that is
longer than the port's 256 bytes, unless the program waits for it in `Receive`. For `Sntp` that is enough.

**None of this has been tried on a module yet.** The shapes are from Espressif's documents
([ESP-AT](https://docs.espressif.com/projects/esp-at/en/latest/esp32/AT_Command_Set/TCP-IP_AT_Commands.html), its releases
2.1.0.0 to 4.1.0.0, and the ESP8266 Non-OS AT Instruction Set 3.0.5), that of 1.7's `+CIPRECVDATA` from the source of the
Arduino library WiFiEspAT, as is `"0.0.0.0"` for a UDP socket that receives before it sent anything.

### On the Uno: one port for the console and the modem

The Uno and the CH32V003 have one serial port, and the D1 Mini one that also receives, so there **the modem gets what the
program prints**. It takes each line for a command and answers it, `ERROR` mostly ("any serial port input is considered a
command input", Espressif's AT FAQ). On port 0 a join and every networking call therefore end the line, send `AT`
and wait for its `OK` first, so that no such answer is taken for their own. Two things to mind:

- **Never print there what came from the network.** A line that begins with `AT` is a command to the modem: whoever wrote the
  page could make it join another network or send something.
- Print little: each line costs its answer's time. A serial monitor on the same wires sees the commands too, and must not
  send while the program runs.

It works all the same: a GET, MQTT with a subscription and SNTP each fit the Uno with the driver.

### What networking takes

More than joining only, in the table [above](#radio-parts-what-they-share):

| A program that also has | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | nRF52840 |
|---|---|---|---|---|---|---|---|
| A TCP connection by name, one `Write` and one `Read` | 5340 | 7390 (80) | 6204 (104) | 6060 (100) | 6348 (456) | 6344 (440) | 5624 (96) |
| And a server, UDP and `Remote` | 10492 | 10888 (83) | does not fit | 11372 (100) | 12956 (616) | 12972 (604) | 11320 (104) |

With the clients, printing what they do, on the Uno (31.5 KB of flash, 2 KB of RAM): `Sntp.Sync` 23.9 KB, `HttpClient`
with three GETs and a POST 29.7 KB, `MqttClient` with a subscription 31.0 KB, each with under 300 bytes of static RAM
and at most 770 bytes of stack. Printing the whole date (`Console.WriteLine(DateTime.UtcNow)`) after `Sntp.Sync` does
not fit: 34.7 KB. So one of them fits an Uno, with little beside it; a Pico has room for all.

Only what a program calls is compiled: one that only joins has nothing of networking, and one with connections of its own
alone nothing of UDP or a server.

**How it is proven:** on .NET, `EspAtCore` against a model of the modem in three firmware shapes: data that looks like the
modem's own lines, one byte lost at every place of a session, garbage, late answers, a restart, silence. In the simulators,
the Pico and the Uno against another model
([`--serial 1=espat`](../hardware/simulator.md#devices-on-a-serial-port-a-can-bus-and-in-the-air)) whose connections are the
PC's own sockets: `HttpClient`, `MqttClient` and `Sntp` against servers on the PC, a server in the program, UDP both ways.

## Wi-Fi: one interface for any part (IWifi)

`IWifi` is [Wi-Fi](../hardware/wifi.md)'s four members (`Connect(network, password, timeoutMilliseconds = 30_000)`,
`IsConnected`, `Address`, `Disconnect`), signature for signature, as instance members, so that code runs over any Wi-Fi
part, as the cores above run over any `ISpiDevice` or `ISerialPort`. Any Wi-Fi part can implement it:

- `WifiRadio`: the chip's own radio, each member `ChipSharp.Hardware.Wifi`'s. A readonly struct with no fields. It runs
  where `Wifi` runs (the PC; the ESP32-S3 boards, whose program is then built with ESP-IDF), and `chipsharp check`
  refuses it where it refuses `Wifi`.
- `EspAtCore<TPort>`: the ESP-AT modem's logic above, over any `ISerialPort`: a module on any chip's UART
  (`UartPort`), or one reached over Bluetooth (`BleSerialPort`). The static `EspAt` stays as it is (a static class has
  no interfaces); `EspAtCore` keeps the modem's state, so code takes it by `ref`.
- Later: the Pico W's CYW43439, and the chip's own radio on the chips whose Wi-Fi comes after the S3's.

```csharp
static bool Join<TWifi>(ref TWifi wifi) where TWifi : struct, IWifi
{
    if (!wifi.Connect("MyNetwork", "password"))
    {
        return false;
    }

    Console.WriteLine(wifi.Address);   // 192.168.1.42
    return true;
}

var radio = new WifiRadio();                                    // the chip's own radio
Join(ref radio);

Uart.Open(1, tx: 4, rx: 5, baud: 115200);
var modem = new EspAtCore<UartPort>(new UartPort(1));           // an ESP-AT modem on UART1
if (modem.Open()) Join(ref modem);
```

ChipSharp compiles the code that takes them for the struct it gets, with no heap and no boxing: the same generic
program passes `chipsharp check` over the modem on the Uno and the CH32V003, which have no heap, and over `WifiRadio`
on the PC and the ESP32-S3; on .NET it runs over `EspAtCore` with a scripted modem, and on the PC it behaves over
`WifiRadio` as over `Wifi` itself (`WifiInterfaceTests`).

## Bluetooth: one interface for any part (BleRadio, BleSerialPort)

Two general interfaces, so that code runs over any Bluetooth part, not only the chip's own radio, as the cores above
run over any `ISpiDevice` or `ISerialPort`:

- `IBlePeripheral`: [Bluetooth LE](../hardware/ble.md)'s members (`Advertise`, `Characteristic`, `Start`, `Stop`,
  `IsConnected`, `Write`, `Read`, `IsSubscribed`), signature for signature. `BleRadio` is the chip's own radio, each
  member `ChipSharp.Hardware.Ble`'s.
- `BleSerialPort`: `ChipSharp.Hardware.BleSerial` (the Nordic UART Service) as an `ISerialPort`, as `UartPort` is a
  UART. Any code over a `TPort : struct, ISerialPort` (`EspAtCore<TPort>`, a protocol of your own) runs over a phone's
  link as it runs over a wire.

```csharp
static void Serve<TRadio>(TRadio radio) where TRadio : struct, IBlePeripheral
{
    var led = radio.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001",
        BleAccess.Write, maxLength: 1);
    radio.Start("ChipSharp LED");
    // ... radio.Read(led, value) ...
}

Serve(new BleRadio());                                            // the chip's own radio

BleSerial.Open("ChipSharp");
var modem = new EspAtCore<BleSerialPort>(new BleSerialPort());    // ISerialPort code over Bluetooth
```

Both are readonly structs with no fields; ChipSharp compiles the code that takes them for the struct, with no heap and
no boxing. They run where `Ble` and `BleSerial` run, and `chipsharp check` refuses them where it refuses those: today
on every target, as no target drives its radio yet (step 1 is the API and its check; see
[Bluetooth LE](../hardware/ble.md#what-is-coming)).

**To come, behind the same interfaces** (none is written yet): the serial Bluetooth modules on a UART as
`ISerialPort`s, HM-10 and JDY-08 (Bluetooth LE) and HC-05 and HC-06 (classic Bluetooth), their own settings (name,
PIN) set by AT commands over the UART first; and ESP-AT's Bluetooth LE commands (an ESP32 with Espressif's AT firmware)
as an `IBlePeripheral`. The cheap modules only carry bytes and a name, with one fixed service of their own, so they
offer none of the program's characteristics: a part that cannot add them says so (check refuses the call where it can
see it), or does not offer it.
