# Serial and bus parts: MP3 player, stepper driver, CAN, LoRa, RS485 with Modbus

Six parts in `ChipSharp.Components`: three on a serial port, three on an SPI bus. Each is a struct with no heap, for
every chip with that bus, the Arduino Uno included.

| Part | What it is | Talks |
|---|---|---|
| [`DfPlayer`](#mp3-player-dfplayer-mini) | A DFPlayer Mini: MP3 files from its own SD card to a speaker | UART, 9600 baud |
| [`Tmc2209`](#stepper-driver-tmc2209) | A TMC2209 stepper driver's current, microsteps and load reading, beside `StepDir` | UART on one wire |
| [`Mcp2515`](#can-bus-over-spi-mcp2515) | A CAN bus for a chip that has no controller of its own | SPI |
| [`Sx1276`](#lora-radio-sx1276-rfm95w) | An SX1276 or RFM95W LoRa radio | SPI |
| [`Sx1262`](#lora-radio-sx1262) | An SX1262 LoRa radio, the chip of the newer modules | SPI and a BUSY pin |
| [`ModbusMaster`](#rs485-and-modbus-rtu-modbusmaster) | A Modbus RTU master on an RS485 bus | UART and a driver-enable pin |

**None of them has been tried on a real part yet.** Each runs on the simulated Pico against a model of its chip
(`tools/rp2040-sim/devices`). The models were written from the same datasheets as the drivers, and by the same author, so
they show that a driver does what its author read, not that the reading is right.

What they have in common:

- **Nothing stops the program.** A member that fails says `false`, 0 or -1, and an `Error`, `Status` or `State` says why. A
  value out of range is refused before anything is sent.
- **Every wait ends.** The members that wait do it with the program, so an interrupt handler cannot call them.
- **Lengths that come over the wire are checked** against the span the program gave.

What a small program of each takes (it opens the part, then loops: plays the next track, turns a motor until its load
grows, answers each CAN frame or LoRa packet, reads two registers and writes a coil). It is the whole program, as
`chipsharp build` prints it (the programs behind this page's sizes are in
[tools/size-tables](../../tools/size-tables/measure.cs)):

| Part | Uno (flash, RAM) | Pico (flash, RAM) | ESP32-S3 (code in RAM) | nRF52840 (flash) |
|---|---|---|---|---|
| `DfPlayer` | 4.1 KB, 86 bytes | 5.6 KB, 960 bytes | 8.6 KB | 6.3 KB |
| `Tmc2209` with `StepDir` | 7.1 KB, 86 bytes | 6.7 KB, 960 bytes | 10.2 KB | 7.7 KB |
| `Mcp2515` | 9.0 KB, 20 bytes | 7.1 KB, 20 bytes | 10.4 KB | 8.5 KB |
| `Sx1276` | 8.3 KB, 29 bytes | 8.2 KB, 20 bytes | 12.7 KB | 9.9 KB |
| `Sx1262` | 12.0 KB, 38 bytes | 7.7 KB, 20 bytes | 12.0 KB | 9.4 KB |
| `ModbusMaster` | 8.0 KB, 90 bytes | 8.6 KB, 960 bytes | 11.4 KB | 9.5 KB |

The program of the `Sx1262`'s line takes 8.0 KB, 7.4 KB, 12.3 KB and 9.2 KB with an `Sx1276` in its place.

On the Uno the one serial port is the console's and the USB cable's too: a program with a player, a stepper driver or a
Modbus bus there prints nothing, and the part must be off the port while the board is flashed.

Four examples, each with its wiring, wait for a button before they do anything:
[pico-music-box](../../examples/pico-music-box/README.md) (`DfPlayer` and `Tmc2209`),
[pico-modbus-can](../../examples/pico-modbus-can/README.md) (`ModbusMaster` and `Mcp2515`),
[pico-lora-button](../../examples/pico-lora-button/README.md) (`Sx1276`) and
[pico-lora-sx1262](../../examples/pico-lora-sx1262/README.md) (`Sx1262`).

## MP3 player (DFPlayer Mini)

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);
var player = new DfPlayer(port: 1);
if (player.Open())                               // waits until the module has read its card
{
    player.Volume(15);                           // 0 to 30
    player.PlayMp3(1);                           // the file 0001.mp3 of the card's folder MP3
}

if (player.Poll(out var track) == DfPlayerEvent.Finished) { /* the next one */ }
```

| Member | What it does |
|---|---|
| `Open(milliseconds = 2000)` | Listens for what the module says after power-up, then asks it. True when it has a card or a USB stick |
| `PlayMp3(track)` | File 0001 to 3000 of the folder `MP3`, by the four digits its name starts with |
| `PlayFolder(folder, track)` | File 001 to 255 of folder 01 to 99 |
| `PlayLargeFolder(folder, track)` | File 0001 to 3000 of folder 01 to 15 |
| `Play(track)` | A track of the card's top folder, in the order the files were copied there, not by name |
| `Next()`, `Previous()`, `Pause()`, `Resume()`, `Stop()` | As on any player |
| `Announce(track)`, `EndAnnouncement()` | A file of the folder `ADVERT` over what plays, which then goes on |
| `RepeatTrack(track)`, `RepeatFolder(folder)`, `RepeatAll(on)`, `RepeatCurrent(on)`, `Shuffle()` | Over and over, or in a random order |
| `Volume(level)`, `Equalizer(setting)` | 0 to 30; `DfPlayerEqualizer.Normal`, `Pop`, `Rock`, `Jazz`, `Classic`, `Bass` |
| `Use(source)`, `Sleep()`, `Reset()` | The card or the USB stick (which also wakes it); sleep; a fresh start |
| `State`, `CurrentVolume`, `CurrentTrack`, `Tracks`, `TracksIn(folder)`, `Folders` | Asked of the module at that moment |
| `Poll(out value)` | What the module said on its own: `Finished`, `Inserted`, `Removed`, `Failed`, `Restarted` |
| `Command(command, parameter)`, `Query(question, parameter)` | Any other message of the datasheet |

Each command is true once the module says it took it. A file that is not there may be told later: `Poll` then gives
`Failed` with `DfPlayerError.NotFound`.

**Wiring**: VCC 3.2 to 5 V; the board's TX to the module's RX, through 1 kOhm from a 5 V board such as the Uno (the module's
pins are 3.3 V logic; the resistor does no harm from a 3.3 V board); the module's TX to the board's RX; a speaker of 4 or 8 Ohm, 3 W at most, on SPK1 and
SPK2 and never to GND. The card: FAT16 or FAT32.

**Check on a real module**: boards sold as DFPlayer Mini carry several makers' chips, and some answer differently from the
datasheet, or not at all. When `Open` says `NoAnswer` with the wiring right, try another module. See too whether the end of a
track comes once.

Source: Flyron, "FN-M16P Embedded MP3 Audio Module Datasheet" V1.0, in
[DFRobot's library](https://github.com/DFRobot/DFRobotDFPlayerMini).

## Stepper driver (TMC2209)

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 115200);
var driver = new Tmc2209(port: 1);
if (driver.Open() && driver.Current(600) && driver.Microsteps(16))    // 600 mA RMS in each coil
{
    var axis = new StepDir(step: 2, dir: 3, enable: 6);               // StepDir moves it, as any step/direction driver
    axis.Step(3200, stepsPerSecond: 1600);
}
```

| Member | What it does |
|---|---|
| `new Tmc2209(port, address, senseMilliohms = 110)` | `address`: the pins that are high, `Tmc2209Address.Ms1` and `Ms2` (none unless said); the sense resistors on your module |
| `Open()` | Finds the driver and gives its settings to the serial port. It moves nothing |
| `Current(milliamperes, holdPercent = 50)` | RMS in each coil, never more than asked; and how much of it while the motor stands |
| `Microsteps(count)` | 1 to 256 steps of the STEP pin to a full step |
| `SpreadCycle(on)` | Louder, for high speeds, in place of the quiet StealthChop |
| `StallGuard`, `StallThreshold(threshold, slowestStep)` | The load: 510 is none, less is more. The threshold makes the DIAG pin go high |
| `Status`, `Restarted`, `StepTime` | Too hot, shorted, not connected, standing; whether it lost its settings; how fast it turns |
| `Write(register, value)`, `Read(register, out value)` | Any other register |

**Give the current before the outputs go on.** After power-up the driver is set to the most its resistors allow (1.77 A
with 110 milliohm). A pull-up of 10 kOhm from the module's EN to VIO keeps the outputs off until the program runs.

**Wiring**: the driver has one wire for both ways, PDN_UART. The board's TX goes to it through 1 kOhm, the board's RX
straight to it. The board then hears its own bytes, which the driver passes over. Up to four drivers share the wire, each with
its own MS1 and MS2. The motor supply must be on, or the driver does not answer. Never plug or unplug a motor while it is
on.

Each write is checked against the driver's own count of the writes it took, and sent again once when it was lost.

Source: Trinamic, "TMC2209 Datasheet" Rev. 1.08.

## CAN bus over SPI (MCP2515)

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var bus = new Mcp2515(bus: 0, cs: 17);
if (bus.Open(bitrate: 500_000, crystal: 8_000_000))                   // the crystal on the module: read its metal can
{
    bus.Send(291, 1, 2, 3);
    while (bus.Receive(out var frame)) Console.WriteLine($"{frame.Id}: {frame.Length} bytes");
}
```

`Mcp2515` is an `ICanBus`, with the `CanFrame`, `CanMode` and `CanState` of the chips' own controllers
([CAN bus](../hardware/can.md)). Code written over `TBus : struct, ICanBus` runs on either. The members are `Can`'s without
the bus number; `Open` is its own:

| Member | What it does |
|---|---|
| `Open(bitrate, crystal, mode = CanMode.Normal)` | 10_000 to 500_000 with a crystal of 8_000_000, to 1_000_000 with 16_000_000. False when no chip answers or it cannot make the bitrate |
| `Send(frame)`, `Send(id, bytes...)`, `SendExtended(id, bytes...)` | True once the frame waits in the chip |
| `Receive(out frame)`, `Available` | The oldest frame the chip holds; how many it holds |
| `Filter(filter, id, mask)`, `FilterExtended(...)`, `AcceptAll()` | Six filters, 0 to 5 |
| `State`, `TransmitErrors`, `ReceiveErrors`, `Lost`, `Recover()` | As `Can`'s |

Where the chip differs from the chips' own controllers:

| | `Can` | `Mcp2515` |
|---|---|---|
| Frames kept while the program is busy | 16 | 2, so call `Receive` often, or filter |
| Filters | 8 | 6. The chip has one mask for filters 0 and 1 and one for 2 to 5; the driver sorts out the rest in software |
| Setting a filter | at any time | takes the chip off the bus for a moment, and clears the error counters |
| `Lost` | counts frames | counts the times the chip said it lost some |
| After bus-off | off until `Recover` | comes back by itself once the bus is quiet; `Recover` drops the frames that wait |
| A frame with a wrong id or length | stops the program | is not sent: false |
| Sample point | 87.5% | the same, but 75% at 500 kbit/s and 85% at 100 and 20 kbit/s from 8 MHz |

**Wiring**: SCK, SI, SO and CS to the SPI bus; INT is low while a frame waits, for a pin to watch, or stays free. CANH and CANL
to the bus, with 120 Ohm at each of its two ends (the jumper J1 on most modules). The usual blue module has a TJA1050
transceiver, a 5 V part, and one VCC for both chips: at 5 V its SO gives 5 V, which a Pico or an ESP32 must not see, so put a
divider (10k over 20k) or a level shifter there.

**When nothing arrives**: the wrong crystal is the first thing to check (it makes every bitrate wrong by half or double),
then the bitrate, then the resistors. A node alone on the bus is never acknowledged: `TransmitErrors` stays at 128. `CanMode.Loopback`
tries the chip with nothing on the bus.

Source: Microchip, "MCP2515 Stand-Alone CAN Controller with SPI Interface", DS20001801J.

## LoRa radio (SX1276, RFM95W)

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var radio = new Sx1276(bus: 0, cs: 17, reset: 20);
if (radio.Open(frequency))                       // in hertz, and yours to choose: see below
{
    radio.Send("hello"u8);
    radio.StartListening();
    Span<byte> packet = stackalloc byte[64];
    var length = radio.Receive(packet);          // 0 when none has come
}
```

> **The frequency is yours to choose, and has no default.** Which bands may be used without a licence, how much power, and
> how much of the time a sender may be on the air (its duty cycle) are different in each country, and it is your duty to keep
> to your country's rules. Your radio authority publishes them. The module is made for one band too: an RFM95W for 868 and
> 915 MHz, others for 433 MHz. Never send without an antenna: it may damage the module.

| Member | What it does |
|---|---|
| `Open(frequency, spreadingFactor = 7, bandwidth = Khz125, codingRate = 5, power = 2)` | Starts the radio; it sends nothing. Spreading factor 7 to 12, `LoRaBandwidth.Khz8` to `Khz500`, coding rate 5 to 8 (4 bits sent as that many), 2 to 17 dBm |
| `Send(packet)` | 1 to 255 bytes; waits until they have gone |
| `StartListening()`, `StopListening()`, `Available`, `Receive(span)` | The radio receives by itself and keeps the last packet |
| `Rssi`, `Snr` | The last packet's strength in dBm, and how far it stood out of the noise in dB |
| `TimeOnAir(length)` | A packet's time in microseconds with these settings, for a duty cycle |
| `SyncWord(word)` | Tells your radios from others with the same settings (18 unless said; 52 is LoRaWAN's) |
| `Damaged`, `Sleep()` | The packets dropped for a wrong or missing CRC; almost no current |

**These are plain LoRa packets, not LoRaWAN**: there is no network, address, encryption or acknowledgement. Anyone near with
the same settings reads them and can send others. All radios need the same frequency, spreading factor, bandwidth and sync
word, and a CRC on their packets.

The power is the least the module has (2 dBm) unless the program asks for more. How slow the far-reaching settings are,
for 10 bytes at 125 kHz:

| Spreading factor | On the air | With a duty cycle of 1%, one packet each |
|---|---|---|
| 7 | 41 ms | 4 s |
| 10 | 289 ms | 29 s |
| 12 | 991 ms | 99 s |

**Wiring**: 3.3 V only, on VCC and on every pin: an Uno needs level shifters. SCK, MOSI, MISO, NSS (`cs`) and RESET; DIO0 is
not used. 87 mA while it sends at 17 dBm.

Not here: the chip's 20 dBm mode (allowed 1% of the time only), and Semtech's errata note, which could not be obtained; it
is about the sensitivity at 500 kHz and a spurious reception.

Source: Semtech, "SX1276/77/78/79" Rev. 4 (March 2015).

## LoRa radio (SX1262)

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var radio = new Sx1262(bus: 0, cs: 17, busy: 21, reset: 20, tcxo: Sx1262Tcxo.Millivolts1800);
if (radio.Open(frequency))                       // in hertz, and yours to choose: see below
{
    radio.Send("hello"u8);
    radio.StartListening();
    Span<byte> packet = stackalloc byte[64];
    var length = radio.Receive(packet);          // 0 when none has come
}
else
{
    Console.WriteLine(radio.Error);              // Busy, NoAnswer, Clock, Argument, ...
}
```

> **The frequency is yours to choose, and has no default.** Which bands may be used without a licence, how much power, and
> how much of the time a sender may be on the air (its duty cycle) are different in each country, and it is your duty to keep
> to your country's rules. The module is made for one band too. Never send without an antenna: it may damage the module.

It has the members of [`Sx1276`](#lora-radio-sx1276-rfm95w), with the same meaning: a program changes radio with the line
that makes it. The chip is another one inside, so these differ:

| | `Sx1276` | `Sx1262` |
|---|---|---|
| Pins | `cs`, `reset` | `cs`, `busy` (must be wired) and `reset` |
| Frequencies | 137 to 175, 410 to 525 and 779 to 1020 MHz | 400 to 960 MHz |
| `power` | 2 to 17 dBm, 2 unless said | -9 to 22 dBm, 2 unless said |
| What the module has | nothing to say | its TCXO's voltage and its antenna switch: below |
| Why `Open` or `Send` said false | not told | `Error` |
| `Sleep()` | keeps the settings | the driver sends them again when it wakes: some 15 ms |

### What your module needs

Many modules have a TCXO, an exact clock that the chip's DIO3 pin supplies, and the chip must be told its voltage. Without
that it has no clock: `Open` says false, and `Error` is `Clock`. A wrong voltage may do the same, or put the radio beside
its frequency. An antenna switch turns the antenna between the receiver and the sender. When nothing drives it, the radio
seems to work, and hears or is heard only from very near.

| Module | `tcxo` | Antenna switch |
|---|---|---|
| Waveshare Pico-LoRa-SX1262 | `Millivolts1700` | DIO2: nothing to say. Its pins: SPI1 on GPIO 10, 11 and 12, `cs: 3, busy: 2, reset: 15` |
| Waveshare Core1262 | `Millivolts1700` | DIO2, which the maker connects to the module's pin RXEN; its pin TXEN goes to a pin of the board: `receiveEnable` (on this module TXEN is high to receive, by its maker's page) |
| Ebyte E22-900M22S | `Millivolts1800` | Its pin TXEN wired to its pin DIO2; its pin RXEN to a pin of the board: `receiveEnable`. Or both to pins: `transmitEnable` as well |
| Heltec WiFi LoRa 32 V3, Wireless Stick Lite V3, Wireless Tracker; Mesh Node T114 (nRF52840) | `Millivolts1800` | DIO2: nothing to say |

These are from the makers' pages, manuals and example programs, and for the Heltec boards from Zephyr's board files. None
has been tried. For another module look for "TCXO", "DIO3" and "RXEN" in its manual; one that has only a crystal takes
`Sx1262Tcxo.None`, the default. `dcDc: true` is for modules with the coils of the chip's DC-DC converter: less current. Without it every module works.

A module with an amplifier of its own, such as Ebyte's E22-900M30S (1 W), sends far more than `power` says. Its manual says
how much goes in and comes out.

### Talking to an SX1276 or an RFM95W

The two chips understand each other with the same frequency, spreading factor (7 to 12), bandwidth and sync word, an explicit
header and a CRC. Both drivers send that, and with the defaults of `Open` they match. The coding rate and the power may
differ. With other libraries mind these:

- **The sync word has two forms.** An SX1276 has one byte, an SX1262 two registers with each half of it and a 4 behind.
  `SyncWord` takes the one byte on both. Libraries that show the two registers call 18 "0x1424" (private networks) and 52
  "0x3444" (LoRaWAN).
- **The low data rate setting** goes on when a symbol takes more than 16 ms (spreading factors 11 and 12 at 125 kHz), here as
  there. A library that does it by hand must do the same.
- Spreading factor 6 of the two chips is not the same, so neither driver has it.

In the simulators one program, with `Sx1276` and then with `Sx1262`, prints the same packets, strengths and counts. The two
together over the air have not been tried.

**What keeps it safe.** Nothing is sent before `Send`. The amplifier is set as the data sheet's table for 22 dBm has it,
never beyond its limits, with the chip's own current limit (140 mA). The chip has a time-out of its own for each packet, so it
does not go on sending when the program stops. A packet from the air is dropped and counted (`Damaged`) when its CRC is
wrong or missing, and never fills more than the program's span. Every wait for the BUSY pin ends.

**Wiring**: 3.3 V only, on VCC and on every pin: an Uno needs level shifters. SCK, MOSI, MISO, NSS (`cs`), BUSY (`busy`) and
NRESET (`reset`). DIO1 is high while a packet waits, for a pin that wakes the program, or stays free. 118 mA while it sends
at 22 dBm.

**When `Open` says false**, `Error` says why: `Busy` (the module has no power, or BUSY is on another pin), `NoAnswer` (a wire
of the SPI bus), `Clock` (the wrong `tcxo`), `Argument` (a value out of range).

**Check on a real module**: that `Damaged` stays 0 with a good neighbour. Whether a packet came with a CRC is read from a
register that only Semtech's own driver names, not the data sheet.

Sources: Semtech, "SX1261/2" DS.SX1261-2.W.APP Rev. 1.2 (June 2019,
[PDF](https://files.waveshare.com/upload/e/e1/DS_SX1261-2_V1.2.pdf)), with the remedies of its chapter 15; and
[Semtech's driver](https://github.com/Lora-net/sx126x_driver) for the sync word's two halves and that register.

## RS485 and Modbus RTU (`ModbusMaster`)

```csharp
var modbus = new ModbusMaster(port: 1, tx: 4, rx: 5, baud: 9600, driverEnable: 6);
Span<ushort> values = stackalloc ushort[2];
if (modbus.ReadRegisters(unit: 17, address: 107, values))
    Console.WriteLine($"{values[0]} {values[1]}");
else
    Console.WriteLine(modbus.Error);             // Timeout, Checksum, IllegalAddress, ...
modbus.WriteCoil(unit: 17, address: 172, on: true);
```

| Member | What it does | Function, at most |
|---|---|---|
| `ReadCoils(unit, address, span)` | Outputs that can be read back | 1, 2000 |
| `ReadInputs(unit, address, span)` | Inputs | 2, 2000 |
| `ReadRegisters(unit, address, span)`, `ReadRegister(unit, address)` | Holding registers: as many as the span has places, or one (-1: it failed) | 3, 125 |
| `ReadInputRegisters(unit, address, span)`, `ReadInputRegister(unit, address)` | Input registers, the same way | 4, 125 |
| `WriteCoil(unit, address, on)`, `WriteRegister(unit, address, value)` | One | 5 and 6 |
| `WriteCoils(unit, address, values...)`, `WriteRegisters(unit, address, values...)` | Several | 15, 1968; 16, 123 |
| `Error` | Why the last call failed: the unit's own reason, or `Timeout`, `Checksum`, `Answer`, `Noise`, `Argument` | |
| `Timeout(milliseconds)` | How long a unit has to answer: 1000 unless said | |

- **Addresses count from 0**, as on the wire. A manual that says 40108, or register 108 counted from 1, means 107 here.
- **The format is 8E1**, Modbus RTU's own, and 8N2 with `UartParity.None`. Many devices are set to 8N1. For that, open the
  port yourself:

  ```csharp
  Uart.Open(1, tx: 4, rx: 5, baud: 9600);        // 8N1
  Uart.DriverEnable(1, 6);
  var modbus = new ModbusMaster(port: 1, baud: 9600);
  ```

  `chipsharp check` also holds the pins to the board's that way. It does not see those given to `ModbusMaster` itself, and
  the program stops with a message when they are wrong.
- **Unit 0 is every unit.** A write to it is answered by none, so `true` says only that it was sent.
- **Give a slow unit more time than it ever takes.** An answer does not say which request it is to, so one that comes after
  its time is taken for the answer to the next request like it.
- The values read may be partly written when a call says `false`.

**Wiring**: a MAX485 (5 V) or MAX3485 (3.3 V) module: DI to TX, RO to RX, DE and /RE tied together to the driver-enable pin.
A MAX485's RO gives 5 V: use a MAX3485 on a 3.3 V board. A to A and B to B (makers do not agree on which is which: swap
them when nothing answers), a common ground, 120 Ohm at each end of a long bus. The port drives the pin itself, low as the
last stop bit ends ([RS485: the driver-enable pin](../hardware/uart.md#rs485-the-driver-enable-pin)); a protocol other than
Modbus on RS485 needs only that and `Uart`.

**Chips**: every one with a UART, with these limits:

| Chip | Limit |
|---|---|
| ESP8266 | No driver-enable pin (`chipsharp check` refuses it): open the port yourself and use a module that turns round by itself |
| nRF52840 | No odd parity. It holds the bus two characters longer than it sends, so a unit must not answer a single write sooner than 4.1 characters after it (Modbus allows 3.5) |
| ESP32 and ESP32-S3 with `Wifi` | Not yet: the ESP-IDF build has none of the UART functions it needs, and `chipsharp check` says so |

Sources: "MODBUS over Serial Line Specification and Implementation Guide" V1.02 and "MODBUS Application Protocol
Specification" V1.1b3, both at [modbus.org](https://www.modbus.org).

## Air sensors on a serial port

> **Hobby sensors, not a safety alarm.** Neither can warn of a fire, carbon monoxide or gas, and nothing that somebody's health
> depends on may be built on them.

Two more parts on a serial port, both at 9600 baud, structs with no heap as the ones above. They need time after a start before
their numbers mean something: `Read` says `false` until then (`WarmingUp`), or `true` with `early: true`. What each adds to a
program's flash, in bytes, over the same program's own calls of `Uart` and `Timing`:

| Part | `pico` | `uno` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Pms5003` | 1144 | 1769 | 1588 | 1144 |
| `MhZ19` | 396 | 880 | 652 | 380 |

**Neither has been tried on a real part yet.** Both ran on the simulated Pico against a model written from the maker's manual, by the
same author as the driver, and on the simulated Uno with the bytes such a sensor sends. On the Uno the one serial port is the
console's too: the program prints at 9600 baud then, and the sensor must be off it while the board is flashed.
[pico-air-quality](../../examples/pico-air-quality/README.md) has the wiring; the air sensors on I2C are in
[I2C sensors](i2c-sensors.md#air-light-and-motion).

### Dust sensor (PMS5003)

```csharp
Uart.Open(1, tx: 8, rx: 9, baud: 9600);
var dust = new Pms5003(port: 1);
dust.Open();                                     // true once a whole frame came, 5 s at most
if (dust.Read()) Console.WriteLine($"PM2.5 {dust.Pm25}, PM10 {dust.Pm10} ug/m3");
```

| Member | What it does |
|---|---|
| `Open(milliseconds = 5000)`, `Read(early = false)`, `WarmingUp` | `Read` takes in what has come, without waiting: `true` when a new measurement was in it. The fan needs 30 s after a start |
| `Pm1`, `Pm25`, `Pm10` | Micrograms in a cubic meter of the room's air |
| `StandardPm1`, `StandardPm25`, `StandardPm10` | The same, reckoned for the maker's test dust |
| `Particles(size)` | Grains in 0.1 l of air larger than `Pms5003Size.Above300Nanometers`, ..., `Above10Micrometers` |
| `Sleep()`, `Wake()` | The fan and the laser off and on: they last some 3 years of running |

The sensor sends by itself, every 0.2 to 2.3 s; every frame's length and sum are checked. **Wiring**: VCC 5 V (the fan), its TX to the
board's RX; the board's TX to its RX only for `Sleep` and `Wake`, with a level shifter from a 5 V board. SET and RESET stay open. Fog
and steam count as dust. There is nothing to calibrate.

### CO2 sensor (MH-Z19)

```csharp
Uart.Open(1, tx: 8, rx: 9, baud: 9600);
var air = new MhZ19(port: 1);
air.Open();                                      // true once it answered, 1.5 s at most
if (air.Read()) Console.WriteLine($"{air.Ppm} ppm");
```

| Member | What it does |
|---|---|
| `Open()`, `Read(early = false)`, `WarmingUp` | `Read` asks the sensor and waits for its answer, some 40 ms (0.5 s at most). It preheats for 3 minutes after a start |
| `Ppm` | The CO2, in parts per million |
| `SelfCalibration(on)` | The sensor's own calibration, which is on when it leaves the factory |
| `CalibrateZero()` | Takes what it measures now for 400 ppm, for good. Refused until it has run for 20 minutes |

**Its calibration.** By itself, the MH-Z19B and C set their zero every 24 hours, for a room that has had fresh air in that time. Where that
is not so (a greenhouse, a cellar), turn it off with `SelfCalibration(false)` at each start, or the readings drift low.
`CalibrateZero` belongs in the open air, after 20 minutes there: anywhere else it spoils every later reading. Only your program calls it.

**Wiring**: VIN 4.5 to 5.5 V, 150 mA; its pins are 3.3 V logic and take 5 V. HD stays open: held low for 7 s it sets the zero too.

Sources: Plantower, "PMS5003 series data manual" V2.3; Winsen, "MH-Z19B User's Manual" 1.2 and "MH-Z Series CO2 Sensor
Communication Protocol" 1.0.
