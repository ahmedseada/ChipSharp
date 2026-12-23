# Bluetooth modules (HM-10, HC-05, HC-06)

A Bluetooth module on a serial port turns any chip with a UART (the Uno, the Blue Pill, the Pico, an ESP32...) into
something a phone talks to. The module does the radio; the chip sees a plain serial link. ChipSharp has a driver for
each of the cheap ones:

| Module | Bluetooth | Phones | Driver |
|---|---|---|---|
| HM-10 and its clones: CC41-A, BT05, MLT-BT05, AT-09, JDY-08 | 4.0 LE (BLE) | Android and iPhone, through a BLE app | `Hm10` |
| HC-05 | 2.0 classic, Serial Port Profile | Android, PCs; **not iPhones** | `Hc05` |
| HC-06 | 2.0 classic, Serial Port Profile, slave only | Android, PCs; **not iPhones** | `Hc06` |

Each driver is an `ISerialPort` (the same two members as `UartPort`: `ReadByte`, `WriteByte`), so code written for a
serial port works over Bluetooth unchanged. Each also sets the module up with the module's own AT commands (its name,
its speed, a pairing password) while no phone is connected, and tells whether one is (`IsConnected`).

These modules cannot add Bluetooth services of the program's own: the HM-10 has one service with one characteristic
for the data both ways, the HC-05/06 only the serial port. For custom BLE services use a chip with its own BLE radio.

## Wiring

All of these modules are 3.3 V parts. The usual breakout boards have a regulator, so their VCC takes 3.6 to 6 V
(5 V from the Uno is fine), **but their RXD pin stays a 3.3 V input**
([Martyn Currey, HM-10](https://www.martyncurrey.com/hm-10-bluetooth-4ble-modules/);
[HC-05](https://www.martyncurrey.com/arduino-with-hc-05-bluetooth-module-at-mode/);
[HC-06](https://www.martyncurrey.com/arduino-and-hc-06-zs-040/)):

| Module pin | 3.3 V board (Pico, Blue Pill, ESP32) | 5 V board (Uno) |
|---|---|---|
| VCC | 5 V or 3.3 V (per the board's markings) | 5 V |
| GND | GND | GND |
| TXD | the board's RX pin | the board's RX pin, straight |
| RXD | the board's TX pin | the board's TX pin **through a divider**: 1 kΩ from the TX pin to RXD, 2 kΩ from RXD to GND (5 V becomes 3.3 V) |
| STATE (optional) | any input pin | any input pin, straight |
| EN / KEY (HC-05 only, optional) | any output pin | any output pin, through a divider like RXD's |

TX goes to RX and RX to TX. On the Pico use UART1 (UART0 carries the console). On the Uno and the CH32V003 there is
only one serial port, and the console shares it: what `Console` prints goes to the phone too, and the module's TXD must
be unplugged while the Uno is flashed (the USB chip uses the same pins).

## BLE: the HM-10 and its clones

```csharp
using ChipSharp.Components;
using ChipSharp.Hardware;

Uart.Open(1, tx: 4, rx: 5, baud: 9600);   // Pico UART1: the module's RXD on GPIO 4, its TXD on GPIO 5
var ble = new Hm10(port: 1, state: 6);    // STATE on GPIO 6; -1 when not wired
if (ble.Open())                           // finds the module and which kind it is (ble.Variant)
    ble.Name("ChipSharp");                // the name phones see (some modules show it after a Restart())
while (true)
{
    var c = ble.ReadByte();               // a byte from the phone; -1 when none came
    if (c >= 0) ble.WriteByte((byte)c);   // echo it back
}
```

| Member | What it does |
|---|---|
| `new Hm10(port, state = -1)` | The module on UART `port` (already opened at the module's speed); its STATE pin, or -1 |
| `Open(variant = Auto, timeoutMilliseconds = 3_000)`, `Variant` | Finds the module, while no phone is connected. `Auto` tells the kinds apart by how they answer `AT` (below). On an HM-10 it then turns its connection notices on (`AT+NOTI1`) and, with STATE wired, makes the STATE pin steady (`AT+PIO11`) |
| `IsConnected` | A phone is connected: the STATE pin; without it, on an HM-10, its `OK+CONN` / `OK+LOST` notices; else always false |
| `Name(name)` | 1 to 12 printable ASCII characters, kept by the module; a module may show it only after `Restart()` |
| `Address(span)` | The module's Bluetooth address, 6 bytes, most significant first |
| `Baud(baud)` | Sets the module's speed and restarts it at that speed. Then open the UART at the new speed and call `Open()` again |
| `Restart()` | Restarts the module and waits until it answers again |
| `Sleep()`, `Wake()` | HM-10 only: sleep (`AT+SLEEP`, 50 to 200 µA instead of 8.5 mA, data sheet section 1), and wake by bytes on its RX until it says `OK+WAKE` (3 bytes from firmware V607/V702 on, more than 1024 before: about a second at 9600 baud) |
| `ReadByte()`, `WriteByte(b)` | The data, both ways, once a phone is connected (`ISerialPort`) |

Every command returns `false` (and sends nothing) before `Open`, while a phone is connected, or for a value the module
does not take; `false` also when the module did not answer within about a second.

### The kinds and their commands

The clones differ in their AT commands ("dialects"). `Open()` finds which kind it has; `Open(Hm10Variant.X)` names it.

| | `Hm10Variant.Hm10` | `Hm10Variant.Cc41` | `Hm10Variant.Jdy08` |
|---|---|---|---|
| Modules | Jinan Huamao's HM-10 / HM-11 (firmware "HMSoft" V5xx-V7xx) | CC41-A (Bolutek firmware), BT05, MLT-BT05, AT-09 | JDY-08 |
| Line end on commands | none | CR LF | none |
| `AT` answer | `OK` | `OK` | `+OK` |
| Name | `AT+NAME<name>` → `OK+Set:<name>` | `AT+NAME<name>` → `+NAME=<name>`, `OK` | `AT+NAME<name>` → `+OK` |
| Address | `AT+ADDR?` → `OK+ADDR:606405D138A3` | `AT+LADDR` → `+LADDR=...`, `OK` | `AT+MAC` |
| Speed | `AT+BAUD<n>`: 0 9600, 1 19200, 2 38400, 3 57600, 4 115200, 5 4800, 6 2400, 8 230400 | `AT+BAUD<n>`: 1 1200, 2 2400, 3 4800, 4 9600, 5 19200, 6 38400, 7 57600, 8 115200, 9 230400 | `AT+BOUD<n>` (sic): 0 115200, 1 57600, 2 38400, 3 19200, 4 9600 |
| Restart | `AT+RESET` → `OK+RESET` | `AT+RESET` → `OK` | `AT+RST` → `+OK` |
| Connection notices | `OK+CONN`, `OK+LOST` (with `AT+NOTI1`) | none | none |
| Speed from the factory | 9600 (115200 on firmware V700-V709) | 9600 | 115200 |

Sources: the HM-10 data sheet by Jinan Huamao, version V609/V705 of 2019-08, section 8 "AT Commands"
([copy](https://www.rhydolabz.com/documents/37/datasheet%20HM-10.pdf)); Bolutek's "BLE-CC41-A Bluetooth Module AT
Commands" ([copy](https://ampermarket.kz/files/Bluetooth_module_CC41-A.pdf)); a CC2541 command list with `AT+LADDR`
([gist](https://gist.github.com/Landrash/11f27005510f2b38e13b7144470c23de)); the JDY-08 user manual by Shenzhen Hong
Teng Yu Da, FCC ID 2AM2YJDY-08 ([copy](https://voltiq.ru/datasheets/User-Manual-3511895.pdf)); Martyn Currey's HM-10
pages (the V700-V709 speed, BT05 boards "generally have a Bolutek firmware", an MLT-BT05 wants CR LF).

How `Auto` decides: it sends `AT` with no line end. `OK` means an HM-10, `+OK` a JDY-08. When nothing answers, it sends
CR LF after it, and `OK` then means a CC41-A. No source says what a JDY-08 answers to a bare `AT`; if a JDY-08 answers
`OK`, `Auto` takes it for an HM-10 and `Open` fails on the HM-10's next command, so open a JDY-08 with
`Open(Hm10Variant.Jdy08)`. The JDY-08's address reply is not in its manual either: the driver takes the 12 hex digits
after the first `:` or `=`.

Things to know:

- **A bare `AT` ends an HM-10's connection.** The HM-10 takes `AT` while a phone is connected as an order to
  disconnect (data sheet, section 8.1). The driver sends no command while it knows a phone is connected, but a program
  should not send the two letters `AT` on their own to a phone through an HM-10.
- **The notices come in the data.** With `AT+NOTI1` (on from the factory on V6xx and V7xx) the HM-10 writes `OK+CONN`
  and `OK+LOST` (with `AT+NOTP1`, `OK+CONN:<address>`) into the same serial line as the phone's data. `ReadByte` takes
  them out: when an `O` comes, it holds it back until the rest of a notice has come or not, waiting at most 20 ms for
  each next byte. Bytes that only look like a notice (`OK`, `OKAY`, `OK+COOL`) come through as they were.
- **Without a STATE pin, the end of a connection is seen by `ReadByte`.** While no phone is connected, `IsConnected`
  reads the line itself (only the module's own words come then). Once one is, the `OK+LOST` sits among the data, so a
  program that only sends should wire STATE.
- **The STATE pin.** On an HM-10 breakout it follows the module's PIO1, the LED pin (Martyn Currey: an LED on STATE
  blinks with the board's own), which blinks (500 ms high, 500 ms low) while no phone is connected unless set with
  `AT+PIO11` (data sheet, command 64); `Open` sets that when STATE is wired. The JDY-08's
  P16 is high while connected (its manual, pin 6, default `AT+REVERSE1`). Bolutek's sheet does not describe the CC41-A's.
- **While no phone is connected, what the program writes is a command** to the module, not data. Check `IsConnected`
  before sending.
- `Baud(1200)` is refused on an HM-10: the data sheet warns that after a start at 1200 it takes no more commands.

Phone apps: "Serial Bluetooth Terminal" (Android; its "Bluetooth LE" device list), nRF Connect (Android and iPhone:
the data are in service `FFE0`, characteristic `FFE1`), LightBlue (iPhone). A BLE module does not show in the phone's
Bluetooth settings list; the app finds it.

## HC-05 (classic Bluetooth)

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);
var bt = new Hc05(port: 1, key: 7, state: 6);   // KEY (EN) on GPIO 7, STATE on GPIO 6; -1 when not wired
if (bt.Open()) { bt.Name("ChipSharp"); bt.Password("4321"); }
```

| Member | What it does |
|---|---|
| `new Hc05(port, key = -1, state = -1)` | The module on UART `port` (opened at its data speed, 9600 from the factory), its KEY pin (made an output, low) and STATE pin |
| `Open(timeoutMilliseconds = 3_000)` | With KEY: command mode, `AT` until it answers, the role made slave if it was not (a phone connects to a slave), data mode again. Without KEY: `true`, nothing sent |
| `IsConnected` | The STATE pin (high once a phone has connected); false without it |
| `Name(name)` | 1 to 20 printable ASCII characters (`AT+NAME=`) |
| `Password(digits)` | The pairing password, 4 digits (`AT+PSWD=`; in quotes for firmware 3.0, tried when the plain form fails) |
| `Baud(baud)` | `AT+UART=<baud>,0,0` (4800 to 1382400), then a restart at it. Open the UART at the new speed and call `Open()` again |
| `Address(span)` | `AT+ADDR?`, e.g. `+ADDR:98d3:31:fd1234` (NAP:UAP:LAP, leading zeros left out) → 98 D3 31 FD 12 34 |
| `Restart()` | `AT+RESET` |
| `ReadByte()`, `WriteByte(b)` | The data, both ways (`ISerialPort`) |

How KEY works ([HC's user manual](https://www.epfl.ch/campus/associations/robopoly/wp-content/uploads/2018/09/hc-05-user_instructional_manual.pdf),
section 5): KEY is the module's pin 34. High puts the module in command mode, even while connected; low puts it back
in data mode. High **at power-up** gives command mode at 38400 baud; raised **after** power-up, command mode at the
data speed, and as long as it is held high every command works. The driver uses the second way: it raises KEY for each
command and lowers it after, so the UART never changes speed. Commands end in CR LF. Pin 32 is low until a phone has
connected and high after: that is the breakout board's STATE pin. From the factory: slave, password 1234, 9600 baud
(ITead's 2010 data sheet says 38400; if 9600 gets nothing, try 38400). Replies, from
[ITead's HC-05 data sheet](https://components101.com/sites/default/files/component_datasheet/HC-05%20Datasheet.pdf)
(2010-06-18): `OK`, `+ROLE:0`, `+ADDR:1234:56:abcdef`; a failure `ERROR:(<code>)` or `FAIL`.

On the ZS-040 boards the KEY pin is labelled **EN**, and the small button next to it ties pin 34 to 3.3 V. On some
boards EN is not wired to pin 34 ([Martyn Currey](https://www.martyncurrey.com/arduino-with-hc-05-bluetooth-module-at-mode/)).

A module whose speed you do not know: hold its button (or KEY high) while powering it, open the UART at 38400, and call
`Open()` and `Baud(9600)`.

The driver refuses commands while STATE says a phone is connected, so set the module up at the program's start.

## HC-06 (classic Bluetooth, slave only)

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600);
var bt = new Hc06(port: 1);                // STATE: -1 on most HC-06 boards
if (bt.Open()) bt.Name("ChipSharp");       // before a phone connects
```

| Member | What it does |
|---|---|
| `new Hc06(port, state = -1)` | The module on UART `port` (9600 from the factory), its STATE pin or -1 |
| `Open(variant = Auto, timeoutMilliseconds = 4_000)`, `Variant` | Finds the module and its firmware, while no phone is connected |
| `IsConnected` | The STATE pin high for 120 ms (it reads the pin that long); false without it |
| `Name(name)` | 1 to 20 printable ASCII characters |
| `Password(digits)` | 4 digits; in use once the module has been without power for a while |
| `Baud(baud)` | 1200 to 1382400; the module takes it at once. Open the UART at the new speed and call `Open()` again |
| `Address(span)` | Firmware 3 only; the old firmware has no such command |
| `ReadByte()`, `WriteByte(b)` | The data, both ways (`ISerialPort`) |

The HC-06 takes commands only while no phone is connected, on the same wires as the data. Two firmwares:

| | `Hc06Variant.Linvor` (linvor V1.x, hc01.comV2.0) | `Hc06Variant.Version3` (3.x, 2017 on) |
|---|---|---|
| Line end | none: a command ends with a pause | CR LF |
| Name | `AT+NAME<name>` → `OKsetname` | `AT+NAME=<name>` → `OK` |
| Password | `AT+PIN<digits>` → `OKsetPIN` | `AT+PSWD=<digits>` or `AT+PSWD="<digits>"` → `OK` |
| Speed | `AT+BAUD<c>` → `OK<baud>`: 1 1200, 2 2400, 3 4800, 4 9600, 5 19200, 6 38400, 7 57600, 8 115200, 9 230400, A 460800, B 921600, C 1382400 | `AT+UART=<baud>,0,0` → `OK` |

Sources: HC's user manual, section 4: "the command of HC-04/HC-06 doesn't have terminator"; "Do not let the sending
frequency of AT command of HC-06 exceed 1Hz, because the command of HC-06 end or not is determined by the time
interval"; a name of at most 20 characters; a new password in use only after the module has lost all power; pin 24
(the LED) a square wave of 102 ms until a phone has connected, then high. Martyn Currey's
[HC-06](https://www.martyncurrey.com/arduino-and-hc-06-zs-040/) and
[hc01.comV2.0](https://www.martyncurrey.com/hc-06-hc01-comv2-0/) pages: the replies and speed codes above. Firmware 3:
users report on those pages that it wants CR LF and answers `AT+NAME=test` with `OK`, as an HC-05 does; the driver
gives it the HC-05's commands. That firmware's commands are from those reports only.

So the driver waits a second between two commands on the old firmware, and `Auto` tries `AT` with no line end first
(waiting up to 1.5 s for the answer), then CR LF. Most HC-06 boards leave STATE unwired or tie it to the LED, which
blinks until a phone connects; that is why `IsConnected` wants the pin high for 120 ms.

## Code written for any serial port

Because every driver is an `ISerialPort`, a method written for a serial port takes one as it is:

```csharp
static void Echo<TPort>(ref TPort port) where TPort : struct, ISerialPort
{
    var c = port.ReadByte();
    if (c >= 0) port.WriteByte((byte)c);
}

var ble = new Hm10(port: 1);
ble.Open();
while (true) Echo(ref ble);              // the same method takes a UartPort, an Hc05, an Hc06
```

Each driver is a struct with a little state (the module's kind, a notice half read): keep it in one variable and pass
it by `ref`, as above; a copy has its own state.

## Trying one

What to buy (any of them, a few euros each): an **HM-10** breakout (often a CC41-A or another clone; any works, and
the only one an iPhone can use), an **HC-05** on a ZS-040 board (six pins: STATE, RXD, TXD, GND, VCC, EN), or an
**HC-06** (four pins). For a 5 V board, two resistors per divider: 1 kΩ and 2 kΩ (or 2.2 kΩ).

1. Wire it as in the table above (on the Pico: module TXD to GPIO 5, RXD to GPIO 4, VCC to VSYS or 3V3, GND).
2. Flash the echo program above with the right driver, 9600 baud (115200 for a JDY-08).
3. On an Android phone install "Serial Bluetooth Terminal". For an HM-10: in the app, Devices, Bluetooth LE, scan, and
   pick the module. For an HC-05/06: pair it in the phone's Bluetooth settings first (password 1234), then pick it in
   the app's "Bluetooth Classic" list.
4. Type in the app: what you send comes back.

If `Open()` says false: check TX to RX and RX to TX, the speed (try 9600, 38400 and 115200), and that no phone is
connected. Every driver's commands work only before a phone connects.

## What they take

Flash over a plain UART echo program (`UartPort` in place of the driver), for a program that opens the module, names
it (and, for the HC-05/06, sets a password) and echoes, built with `chipsharp build -t` (the programs are in
[tools/size-tables](../../tools/size-tables/measure.cs); they were written again, as the first ones were not kept):

| Driver | Uno | Pico |
|---|---|---|
| `Hm10` | 8.3 KB | 3.9 KB |
| `Hc05` | 6.7 KB | 3.2 KB |
| `Hc06` | 8.9 KB (it carries the HC-05's commands for firmware 3) | 4.4 KB |

RAM: the driver is a struct of about 50 to 120 bytes (the `Hc06` the most) wherever the program keeps it; nothing else
but, on the Uno, `string`'s type information (46 bytes), for the names.

## How they are proven

On the PC only, so far. The logic of each driver is a generic core (`Hm10Core`, `Hc05Core`, `Hc06Core`) over two
interfaces: `ISerialPort` for the UART and `IModulePins` for the STATE and KEY pins and the waits. Every time-out is
counted in the driver's own waits, so the tests (`tests/ChipSharp.Tests/Components`: `Hm10LogicTests`,
`Hc05LogicTests`, `Hc06LogicTests`) run each core against a model of the module (`SerialModuleModel`: an HM-10, a
JDY-08, a CC41-A, an HC-05, an HC-06 with each firmware) on a clock that moves only when the driver waits, with no
real time involved: the AT exchanges, a module that starts late or never answers, the time-outs, connections made and
lost, notices among the data, the STATE pin steady and blinking, KEY going up and down, the data both ways.
`BluetoothModulesProgramTests` checks a program of all three drivers for the Uno and the CH32V003 as `chipsharp check`
does (no heap, no floating point), and each builds for the Uno and the Pico (the sizes above).

On the simulated Pico (rp2040js, `Hm10SimulatorTests`), the `Hm10` driver runs as the chip runs it, with a CC41-A's
replies sent to UART1 on a schedule and the commands read from the simulator's UART1 lines: the bare `AT` at 10 ms with
no answer, its CR LF 300 ms later, the `OK` (kind: CC41-A); `AT+NAMEChipSharp` and its `+NAME=ChipSharp`, `OK`;
`AT+LADDR` and its address; then a line from the "phone" echoed back. With no module, `Open` says false after its
timeout and the commands send nothing. (The simulator prints a UART line at each LF, so the HM-10's and HC-06's
commands, which have no line end, are proven by the PC models only, as are the HC-05's.) None has run with a real
module yet.

`chipsharp setup` needs nothing new for these drivers.
