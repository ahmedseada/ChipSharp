# Bluetooth LE

```csharp
// a beacon: nRF Connect's scan lists "ChipSharp"; nothing connects
Ble.Advertise("ChipSharp");
```

```csharp
// a peripheral: the phone switches the LED (pin 15), and gets the button's state (pin 22) as a notification
const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";
var led = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, maxLength: 1);
var button = Ble.Characteristic(Service, "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Read | BleAccess.Notify, 1);
Ble.Start("ChipSharp LED");                  // advertises; again on its own after each disconnect

Span<byte> value = stackalloc byte[1];
var was = false;
while (true)
{
    if (Ble.Read(led, value) == 1)           // the next value the phone wrote; 0 when none waits
    {
        Pin.Write(15, value[0] != 0);
    }

    var pressed = !Pin.Read(22);
    if (pressed != was)
    {
        was = pressed;
        value[0] = (byte)(pressed ? 1 : 0);
        Ble.Write(button, value);            // what the phone reads; a notification when it subscribed
    }
}
```

```csharp
// the Nordic UART Service: Serial Bluetooth Terminal (Android) or nRF Toolbox's UART talk to it
BleSerial.Open("ChipSharp");
Span<byte> bytes = stackalloc byte[64];
while (true)
{
    var count = BleSerial.Read(bytes);       // what the phone sent, at once
    BleSerial.Write(bytes[..count]);         // back as it came
}
```

**What runs today: the PC (step 2), on the nRF52840 SuperMini the beacon (step 3), the GATT peripheral (step 4),
the rest of ChipSharp.Hardware beside them (step 5) and `BleSerial` (step 6), and on the ESP32-S3 and the ESP32 (step
7) and the ESP32-C3, C6 and C5 (step 8) all of it through ESP-IDF's NimBLE.** The
members below are in `ChipSharp.Hardware`, documented, and run on the PC (`-t host`, and `host-c`) on a stand-in: the PC
has no radio of its own, so a phone that a script plays connects, reads, writes and subscribes, and a trace file says
what the radio and the phone did ([On the PC](#step-2-the-phones-script-and-the-trace)). On the nRF52840 SuperMini
(`-t nrf52840-supermini`, and `nrf52840-supermini-usb`) every member of `Ble` and `BleSerial` runs on the chip's own
radio, through Nordic's SoftDevice S140 6.1.1 that the board's bootloader keeps ([The nRF52840
beacon](#the-nrf52840-beacon), [The nRF52840 peripheral](#the-nrf52840-peripheral), [BleSerial on the
nRF52840](#bleserial-on-the-nrf52840)), with Storage, `Adc.Temperature` and the USB console beside it ([Beside the
SoftDevice](#beside-the-softdevice-storage-the-temperature-and-the-usb-console)). On the ESP32-S3 and the ESP32
(`-t esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc`, `esp32-cam`) and the ESP32-C3, C6 and C5 (`esp32c3-supermini`,
`esp32c6-supermini`, `esp32c5-devkitc`, `esp32c5-mini`: [below](#the-esp32-c3-c6-and-c5-step-8)) every member runs on the chip's own radio through
ESP-IDF's NimBLE host, in the ESP-IDF build a program that uses Ble is built with, as one that uses Wifi is, and beside
Wi-Fi in one program ([The ESP32-S3 and the ESP32](#the-esp32-s3-and-the-esp32-esp-idfs-nimble)). Not yet tried on a
real board. On every other chip `chipsharp check` refuses them and says why, and it checks the constants you give them
everywhere. What comes next is in [What is coming](#what-is-coming).

## The members

| Member | What it does |
|---|---|
| `Ble.Advertise(name)` | Advertises the name every 100 ms as a beacon: phones in reach see it in a scan, none can connect. Again sends the new name |
| `Ble.Advertise(name, manufacturerData)` | The same with manufacturer-specific data: its first two bytes are the company's identifier, low byte first (0xFFFF, which the Bluetooth SIG keeps for tests, until you have one), then your own bytes. Name and data together at most 24 bytes |
| `Ble.Advertise(name, company, data)` | The same, the company by name: `Ble.Advertise("ChipSharp", BleCompany.Testing, count)` puts the identifier's two bytes in front of your own (`BleCompany`: [Bluetooth's assigned numbers](names.md#bluetooths-assigned-numbers)). Name and data together at most 22 bytes |
| `Ble.Characteristic(service, uuid, access, maxLength = 20)` | Adds a characteristic before `Start`, in its service (made the first time a characteristic names it). Returns its number, 0 for the first, then 1, 2 ..., as `Uart` ports are numbers. `access` is `BleAccess.Read`, `Write` and `Notify`, combined with `\|` |
| `Ble.Characteristic(BleService, BleCharacteristic, access, maxLength = 20)`, `Ble.Characteristic(service, BleCharacteristic, ...)` | The same for the services and characteristics the Bluetooth SIG defines, by name: `Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read \| BleAccess.Notify, 1)`; the second in a service of your own (its UUID as text) |
| `Ble.Start(name)` | Builds the GATT table and advertises the name, connectable. One phone at a time: while one is connected the chip does not advertise; when it goes the chip advertises again on its own. Again: nothing |
| `Ble.Stop()` | Stops advertising, drops the phone, turns the radio off. The call that started it (`Start`, `BleSerial.Open` or `Advertise`) brings it up again, with the same table |
| `Ble.IsConnected` | True while a phone is connected |
| `Ble.Write(characteristic, value)` | Sets the value the phone reads, and sends it as a notification when the phone subscribed. It waits only while the radio's queue is full, as `ConsolePort.Write` waits for room |
| `Ble.Read(characteristic, buffer)` | Moves the oldest value the phone wrote, of those not read yet, into the buffer and returns how many bytes it put there: 0 when none waits. Four wait for each characteristic; when its queue is full the oldest goes. It never waits |
| `Ble.IsSubscribed(characteristic)` | True while the phone has that characteristic's notifications on; always false for one without `Notify` |
| `BleSerial.Open(name)` | Adds the Nordic UART Service to the table and starts, as `Ble.Start` does (characteristics added before with `Ble.Characteristic` are in the table too). A program calls `Open` or `Ble.Start`, not both |
| `BleSerial.Write(bytes)`, `BleSerial.WriteByte(value)` | Send bytes to the phone as notifications of 20 bytes at most, waiting while the radio's queue is full. With no phone subscribed (its app has not opened the port) they are dropped, as the USB console's are without a PC |
| `BleSerial.Read(buffer)`, `BleSerial.ReadByte()`, `BleSerial.Available()` | As `ConsolePort`'s: what the phone sent, at once (0, or -1 for `ReadByte`, when nothing came); how many bytes wait. Bytes that come while the buffer is full are lost |
| `BleSerial.Flush()` | Waits until every byte written has gone to the phone's link; at once with no phone |
| `BleSerial.Connected()` | True while a phone is connected and subscribed to the service's TX: what the program writes reaches it |

The Nordic UART Service is Nordic's (service 6E400001-B5A3-F393-E0A9-E50E24DCCA9E; the phone writes RX, 6E400002-...;
the chip notifies TX, 6E400003-...). `BleSerial` is not the console: `Console.Write`'s text and the runtime's failure
messages stay on the console's port.

**How it fits ChipSharp.** Every member is static and takes text, numbers and spans: nothing allocates, so a chip
without a heap has it all. Names and UUIDs are fixed text, as `Wifi.Connect`'s network is. Nothing comes as an event:
the program asks (`Read`, `IsConnected`), as `Uart.Read` is polled. Native code only: a program built for the
interpreter (`-t host-vm`, or `--engine interpreter`) cannot use it, and check says so ("ChipSharp.Hardware.Ble is the
native code's only, and this build of the target 'host-vm' is for the interpreter ... Build the program to native code
(--engine native)"); the interpreter keeps the hardware functions it had.

**What a name, a UUID and a value may be.**

- A name has 1 to 26 bytes of UTF-8: an advertisement holds 31 bytes, less 3 for its flags and 2 for the name's own
  header.
- A UUID is written as text: 4 hex digits for one the Bluetooth SIG assigns (`"180F"`, the Battery Service), or 32 in
  the form 8-4-4-4-12 for your own (`"6E400001-B5A3-F393-E0A9-E50E24DCCA9E"`; make a new one with `Guid.NewGuid()` or
  `uuidgen`). Any case.
- A value has at most its characteristic's `maxLength` bytes, 1 to 20: one packet of the default MTU (23 bytes) less
  the 3 of its header.
- `chipsharp check` refuses a constant name, UUID or maxLength outside these, before the program runs. Any other value
  stops the program with an `ArgumentException`'s message. Characteristic after `Start`, `Advertise` beside `Start`, or
  more characteristics than the radio's table holds, stop it with an `InvalidOperationException`'s message.

**Three things step 2 decided**, which the API did not say before:

- **`Ble.Start` after `BleSerial.Open` is refused**, as `BleSerial.Open` after `Ble.Start` is: both start the radio,
  so a program calls one of them (`BleSerial.Open` keeps the characteristics added before it). The program stops with
  "InvalidOperationException: Ble.Start starts the radio as BleSerial.Open does, and BleSerial.Open came first ...".
  After `Ble.Stop`, `BleSerial.Open` is what starts such a program again.
- **A characteristic number that is none of the program's stops the program, in `IsSubscribed` too**, as in `Read`
  and `Write`: "ArgumentOutOfRangeException: The program's characteristics are numbered 0 to 1, as Ble.Characteristic
  returned them. (Parameter 'characteristic')", or "The program has no characteristics ..." when it added none. A
  number that is wrong is a bug in the program, and .NET's way is to say so where it happens.
- **`Ble.Read` into a buffer shorter than the value** copies as many bytes as the buffer holds and returns that count,
  as .NET's `Stream.Read` returns the bytes it put in a span. A write is one value, so the bytes that did not fit go
  with it: give `Read` a buffer of the characteristic's maxLength. A buffer of no bytes takes nothing (the value still
  waits) and gets 0.

A program can catch these exceptions as it catches .NET's (`catch (InvalidOperationException e)`, on a target with a
heap).

**Not in it:** the central role (scanning for other devices and connecting to them); pairing, bonding and encryption
(every characteristic is open to any phone in reach); more than one phone at a time; values of more than 20 bytes;
extended or periodic advertising and the Coded PHY; iBeacon and Eddystone (the manufacturer data carries a beacon's own
bytes); L2CAP channels, HID, mesh, updates over the air; the radio's power and sleep; the radio's events as interrupts.

## What check says today

Every chip's file says `"ble": false`; the PC's says `"ble": true`; the nRF52840's runs beacons and the GATT peripheral
in a build of its own ([The nRF52840 beacon](#the-nrf52840-beacon)), the ESP32-S3's and the ESP32's in their ESP-IDF
build ([The ESP32-S3 and the ESP32](#the-esp32-s3-and-the-esp32-esp-idfs-nimble)). For this program:

```csharp
Ble.Advertise("ChipSharp temperature sensor");
var level = Ble.Characteristic("180F", "2A1G", BleAccess.Read | BleAccess.Notify, 64);
Ble.Start("ChipSharp");
Ble.Write(level, [42]);
```

`chipsharp check -t uno` says (each line is one rule, with its places and a hint):

```
ChipSharp.Hardware.Ble needs Bluetooth LE, and the target 'uno' has no Bluetooth radio: 4 places in the top-level statements (IL_0005, IL_0017, IL_0021 and IL_0031). ChipSharp's Bluetooth LE runs on the PC, a stand-in with a scripted phone (-t host), on the nRF52840 SuperMini through Nordic's SoftDevice S140 in its flash (-t nrf52840-supermini), and on the ESP32-S3, ESP32, ESP32-C3, C6 and C5 through ESP-IDF's NimBLE, in the ESP-IDF build a program that uses Ble is built with (-t esp32s3-devkitc, -t esp32-devkitc, -t esp32c3-supermini, -t esp32c6-supermini, -t esp32c5-devkitc) (docs/hardware/ble.md).
the Bluetooth LE name "ChipSharp temperature sensor" has 28 bytes of UTF-8, and an advertisement has room for 26: 1 place in the top-level statements (IL_0005). A name has 1 to 26 bytes of UTF-8: an advertisement holds 31, less 3 for its flags and 2 for the name's own header. A phone shows it in its scan; keep it short.
"2A1G" is not a Bluetooth LE UUID: 1 place in the top-level statements (IL_0017). Write a UUID as 4 hex digits for one the Bluetooth SIG assigns ("180F", the Battery Service), or as 32 in the form 8-4-4-4-12 for your own ("6E400001-B5A3-F393-E0A9-E50E24DCCA9E"; a new one from Guid.NewGuid() or uuidgen).
a characteristic's maxLength is 1 to 20 bytes, not 64: 1 place in the top-level statements (IL_0017). A value goes in one packet of the default MTU, 23 bytes, less the 3 of its header (a larger MTU comes later): split a longer value over several characteristics, or send it as bytes through BleSerial.
```

The name, UUID and maxLength rules hold on every target and in a check without one: `-t host` gives the last three
lines alone, and so do the ESP32 boards, whose ESP-IDF build drives the radio (`-t esp32s3-devkitc`, `-t esp32-devkitc`:
step 7; `-t esp32c3-supermini`, `-t esp32c6-supermini`, `-t esp32c5-devkitc`: step 8). The Pico W's CYW43439 has a
Bluetooth LE radio too; its file names it (`"ble": { "radio": ... }`), so check says ChipSharp does not drive it yet
(`-t pico-w`):

```
ChipSharp.Hardware.Ble needs Bluetooth LE, and the target 'pico-w' has a radio (the board's CYW43439, Bluetooth 5.2), but ChipSharp does not drive it yet: 4 places in the top-level statements (IL_0005, IL_0017, IL_0021 and IL_0031). ...
```

| Target | Its radio, as its file names it | Driven | Source |
|---|---|---|---|
| `esp32-devkitc`, `esp32-cam` | the chip's own 2.4 GHz radio, Bluetooth 4.2 LE and Classic | its Bluetooth LE, through ESP-IDF's NimBLE (step 7) | ESP32 datasheet; ESP-IDF v6.1.1 `soc_caps.h`: `SOC_BLE_SUPPORTED`, `SOC_BT_CLASSIC_SUPPORTED` |
| `esp32s3-devkitc`, `esp32s3-n16r8` | the chip's own 2.4 GHz radio, Bluetooth 5 LE | through ESP-IDF's NimBLE (step 7) | the ESP32-S3 datasheet ("Bluetooth 5 (LE)"); `soc_caps.h`: `SOC_BLE_SUPPORTED`, `SOC_BLE_50_SUPPORTED` |
| `esp32c3-supermini`, `esp32c5-devkitc`, `esp32c5-mini`, `esp32c6-supermini` | the chip's own 2.4 GHz radio, Bluetooth 5 LE | not yet (step 8: the ESP-IDF build of the RISC-V chips first) | each chip's datasheet ("Bluetooth 5 (LE)"); `soc_caps.h`: `SOC_BLE_SUPPORTED`, `SOC_BLE_50_SUPPORTED` |
| `pico-w` | the board's CYW43439, Bluetooth 5.2 | not yet | Raspberry Pi's Pico W datasheet |

On `-t nrf52840-supermini` every member of `Ble` and `BleSerial` passes (the nRF52840's own radio is the chip's
2.4 GHz radio, Bluetooth 5 LE: nRF52840 Product Specification v1.11), and the program gets the last three lines alone.
(It is still wrong when it runs: a program is a beacon or a peripheral, and its `Start` after `Advertise` stops it with
an `InvalidOperationException`'s message.) A target whose file drives a beacon and a peripheral but not `BleSerial`
(`"ble": { "roles": ["beacon", "peripheral"] }`, the SuperMini until step 6) gets one line for all of `BleSerial`'s
members (here a program of the one line `BleSerial.Open("ChipSharp");`):

```
ChipSharp runs Bluetooth LE beacons and the GATT peripheral on the target 'my-nrf52840' so far (every member of Ble), not yet BleSerial: 1 place in the top-level statements (IL_0005). BleSerial, the Nordic UART Service, comes in a later step (docs/hardware/ble.md); meanwhile a characteristic of your own with BleAccess.Write | BleAccess.Notify carries bytes both ways, up to 20 at a time (Ble.Read and Ble.Write).
```

The other lines the nRF52840 gives are in [The nRF52840 beacon](#what-check-says-on-the-nrf52840).

In an interrupt handler, the members that wait for the radio are refused:

```
an interrupt handler cannot wait for the Bluetooth LE radio (Ble.Advertise, Ble.Start, Ble.Stop, Ble.Write, BleSerial.Open, BleSerial.Write, BleSerial.WriteByte, BleSerial.Flush): ...
```

Check sees the constants a program gives `Ble` and `BleSerial` themselves; a value that comes through a variable or a
parameter is the runtime's to check. `Ble.Read`, `IsConnected` and `IsSubscribed`, and `BleSerial`'s `Read`,
`ReadByte`, `Available` and `Connected` do not wait, and a handler may call them.

## Any Bluetooth part: the interfaces in ChipSharp.Components

Code written over an interface runs over the chip's own radio today (once a target has it) and over a module on a
serial port later, as `EspAt` stands in for `Wifi`:

- `IBlePeripheral` has `Ble`'s members, signature for signature. `BleRadio` is the chip's own radio: each member is
  `Ble`'s.
- `BleSerialPort` is `BleSerial` as an `ISerialPort`, as `UartPort` is a UART. Any code that takes a
  `TPort : struct, ISerialPort` (`EspAtCore`, a protocol of your own) runs over a phone's link as it runs over a wire.

```csharp
static void Serve<TRadio>(TRadio radio) where TRadio : struct, IBlePeripheral
{
    var led = radio.Characteristic(Service, Led, BleAccess.Write, maxLength: 1);
    radio.Start("ChipSharp LED");
    ...
}

Serve(new BleRadio());                       // the chip's own radio

BleSerial.Open("ChipSharp");
var modem = new EspAtCore<BleSerialPort>(new BleSerialPort());   // ISerialPort code over Bluetooth
```

Both are readonly structs with no fields. Code that takes them as type arguments (`where TRadio : struct`) is compiled
for the struct it gets, which ChipSharp calls directly, with no heap and no boxing; a test on .NET gives the same code
a fake. `chipsharp check` refuses them where it refuses `Ble` and `BleSerial` (today: every chip but the nRF52840
SuperMini, the ESP32-S3 and the ESP32); on the PC they run over its stand-in.

**Modules to come, behind the same interfaces** (none is written yet):

- The serial Bluetooth modules on a UART, as `ISerialPort`s: HM-10 and JDY-08 (Bluetooth LE) and HC-05 and HC-06
  (classic Bluetooth). They carry bytes and a name only; a module's own settings (its name, its PIN) are AT commands
  over the UART before the link is used.
- ESP-AT's Bluetooth LE commands (an ESP32 with Espressif's AT firmware on a serial port), as an `IBlePeripheral`.
- Cheap modules have one fixed service of their own, so they offer none of the program's characteristics: a part that
  cannot add them will say so, refused by check where the call is a constant, or not offered at all.

## What is coming

Each step small, with its own proof (from the Bluetooth LE study of 2026-12-20):

1. **The API and its check** (done): the members above, `"ble"` in every target file, the check's rules, the
   hardware contract's entries for the runtime (native code only), the interfaces in `ChipSharp.Components`.
2. **A stand-in on the PC** (done; `-t host`, `"ble": true`): the runtime's shared core and a "phone" scripted by a
   file, every advertisement, notification and value change written to a trace that tests read (below).
3. **The nRF52840 beacon** (done; not yet tried on a real board), through Nordic's SoftDevice S140 6.1.1, which the
   SuperMini's bootloader already keeps at 0x1000-0x26000 ([below](#the-nrf52840-beacon)); its GATT peripheral (done,
   step 4: the SoftDevice's GATT server and events, [below](#the-nrf52840-peripheral); not yet tried on a real board);
   the existing features beside the SoftDevice (done, step 5: Storage's writes, the temperature, the USB console,
   [below](#beside-the-softdevice-storage-the-temperature-and-the-usb-console)); and `BleSerial` (done, step 6,
   [below](#bleserial-on-the-nrf52840)), each to be checked with a phone (nRF Connect, Serial Bluetooth Terminal).
4. **The ESP32 family**, through ESP-IDF's NimBLE host, in the same ESP-IDF build as Wi-Fi: the ESP32-S3 and the
   ESP32 (done, step 7, [below](#the-esp32-s3-and-the-esp32-esp-idfs-nimble): every member of `Ble` and `BleSerial`,
   beside Wi-Fi in one program; built, not yet tried on a real board), then the C3, C6 and C5 (done, step 8,
   [below](#the-esp32-c3-c6-and-c5-step-8): the same, on their one core; built, not yet tried on a real board).

## Step 2: the phone's script and the trace

On the PC, `Ble` and `BleSerial` run on a stand-in: the radio layer of the PC's runtime, under the same core the chips
will run (see [Inside](#inside-one-core-small-radio-layers)). A phone that a script plays connects, reads, writes and
subscribes, and a trace file says what the radio and the phone did. Tests run a program with a script and compare its
trace (`tests/ChipSharp.Tests/Library/BleHostTests.cs`; its first comment has every step, event and rule).

- **Two environment variables**, read at the program's first call of a member of `Ble` or `BleSerial`:
  `CHIPSHARP_BLE_SCRIPT` names the phone's script, `CHIPSHARP_BLE_TRACE` the trace file, made anew each run. Without a
  script there is no phone: `Ble.Start` advertises to nobody and `Ble.IsConnected` stays false, as `Wifi` on the PC
  joins nothing. Without a trace nothing is written anywhere.
- **The clock is the stand-in's own**, in milliseconds from 0. Each call that asks without waiting (`Ble.IsConnected`,
  `Read`, `IsSubscribed`; `BleSerial.Read`, `ReadByte`, `Available`, `Connected`) moves it 1 ms on, then lets the phone
  take the steps whose time has come, then answers; nothing else moves it. So the 100th such call is at 100 ms, and a
  program and its script give the same trace however busy the PC is.
- **The script** has one step a line, `<ms> <step> [arguments]`, the times from 1, each at least the one before; an
  empty line, or one that starts with `#`, is skipped. UUIDs are written as `Ble.Characteristic` takes them, bytes as two
  hex digits, any case:

  | Step | What the phone does |
  |---|---|
  | `connect` | connects once the chip advertises connectable (after `Ble.Start` or `BleSerial.Open`, and again after each disconnect; never to a beacon); until then it waits, and so do the steps after it |
  | `disconnect` | goes; the chip advertises again on its own, and the phone's subscriptions end |
  | `subscribe <uuid>`, `unsubscribe <uuid>` | turns the characteristic's notifications on or off (`BleSerial.Connected` is TX's) |
  | `write <uuid> [bytes]` | writes the bytes: the value the phone reads from then on, and one more for `Ble.Read` (a write of no bytes is not queued); to BleSerial's RX, bytes for `BleSerial.Read` |
  | `read <uuid>` | reads the value |
  | `end` | the program ends there, exit code 0, as when its `Main` returns (the examples loop forever) |

  The phone refuses what a real phone's stack would, and the trace says why: `refused (not connected)`,
  `(not in the table)`, `(not readable)`, `(not writable)`, `(no notifications)`, `(too long, max <m>)`.
- **The trace** has one line for each event, `<ms> <event>`, written as it happens (a program that stops leaves what it
  did): `service` and `characteristic` for the GATT table each time the radio starts with it, `advertise beacon` and
  `advertise connectable` with the name and the advertising data's bytes, `value` and `notify` for what the program
  wrote, `stop`, `end`, and `phone ...` for each step of the phone, with the value it read and why it refused one.
- **Sizes on the PC:** 8 characteristics of the program's own (BleSerial's RX and TX are besides them), 4 of the phone's
  writes waiting in each, 256 bytes waiting for `BleSerial.Read`; a script of at most a megabyte.
- **When the script is wrong**, the program stops at its first call, before it does anything: a line that is not a
  step gives "FormatException: Line 3 of the Bluetooth LE phone's script (CHIPSHARP_BLE_SCRIPT), "150 subscrbe 2A19", is
  not a step: there is no step "subscrbe" (the steps are connect, ...)", and the other reasons say what is wrong just as
  plainly; a script or trace file that cannot be opened gives an IOException that names it.

The echo example above, with this script:

```
100 connect
150 subscribe 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
200 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 68 69 0D 0A
400 end
```

run as

```
set CHIPSHARP_BLE_SCRIPT=phone.txt
set CHIPSHARP_BLE_TRACE=trace.txt
chipsharp build bin\Release\net10.0\BleEcho.dll -t host
chipsharp-output\host\BleEcho.exe
```

gives this trace:

```
0 service 6E400001-B5A3-F393-E0A9-E50E24DCCA9E
0 characteristic rx 6E400002-B5A3-F393-E0A9-E50E24DCCA9E write max 20
0 characteristic tx 6E400003-B5A3-F393-E0A9-E50E24DCCA9E notify max 20
0 advertise connectable "ChipSharp" 02 01 06 0A 09 43 68 69 70 53 68 61 72 70
100 phone connect
150 phone subscribe 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
200 phone write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 68 69 0D 0A
200 notify 6E400003-B5A3-F393-E0A9-E50E24DCCA9E 68 69 0D 0A
400 end
```

The advertising data is what a radio sends (Bluetooth Core Specification v5.4, Vol 3, Part C, 11: each piece is its
length, its type, its bytes; the types from the Core Specification Supplement, Part A): `02 01 06` are the Flags (type
0x01: LE General Discoverable, no classic Bluetooth), `0A 09 ...` the Complete Local Name (type 0x09, the name's
UTF-8), and a beacon's manufacturer data follows as type 0xFF, the company's identifier first. Legacy advertising holds
31 bytes of it (Vol 6, Part B, 2.3.1), hence 26 bytes for a name, and 24 for a name and its data together.

`chipsharp setup` needs nothing new for the PC: the stand-in is part of the PC's runtime, built by the LLVM that
`chipsharp setup -t host` already installs.

## The nRF52840 beacon

Step 3, done: on the nRF52840 SuperMini (`-t nrf52840-supermini`) a beacon runs on the chip's own radio, through
Nordic's SoftDevice S140 6.1.1, the Bluetooth LE stack that the board's Adafruit UF2 bootloader keeps in the flash at
0x1000-0x26000, below the program. ChipSharp ships no part of it: it calls it, as Nordic's API headers say. Not yet
tried on a real board: it has run in Renode on ChipSharp's own stand-in for the SoftDevice
([below](#in-renode-the-softdevice-stand-in)). The example is
[`examples/nrf52840-ble-beacon`](../../examples/nrf52840-ble-beacon/README.md):

```csharp
Span<byte> count = stackalloc byte[1];
while (true)
{
    Ble.Advertise("ChipSharp", BleCompany.Testing, count);   // nRF Connect's scan lists "ChipSharp": FF FF and the count
    Timing.DelayMilliseconds(1000);
    count[0]++;
}
```

**First, the board's SoftDevice.** Double-tap the reset button and open `INFO_UF2.TXT` on the `NICENANO` drive: the line
`SoftDevice: S140 6.1.1` is the one ChipSharp needs (the SuperMini ships `nice_nano_bootloader-0.6.0_s140_6.1.1.hex`).
`SoftDevice: not found`, or another version (Adafruit's builds name it in the file name,
`<board>_bootloader-<version>_s140_<version>.hex`; S140 7.x ends at 0x27000, over the program), and the board needs
S140 6.1.1 put back: write Adafruit's `nice_nano_bootloader-<version>_s140_6.1.1.hex` (bootloader and SoftDevice in one
file, from github.com/adafruit/Adafruit_nRF52_Bootloader/releases) through the SWD pads with a probe:
`probe-rs erase --chip nRF52840_xxAA`, then
`probe-rs download --chip nRF52840_xxAA --binary-format hex nice_nano_bootloader-..._s140_6.1.1.hex`
([Through SWD](../targets/nrf52840.md#build-simulate-and-flash)); or build the program without `Ble`.

**What the program does** (a program that calls `Ble` is linked for the SoftDevice; every other program is built byte
for byte as before):

- **At its start**, before `Main` and before any interrupt is on, it reads the SoftDevice's information structure at
  0x3000 (Nordic's `nrf_sdm.h`: 0x2000 into the SoftDevice, past the MBR's 0x1000): the magic number 0x51B1E5DB that
  Adafruit's bootloader looks for, the id 140, the version 6001001 (6.1.1), the firmware id 0xB6, the end 0x26000. Any
  of them different, the console says what the board has, in one line, and the program stops before any call of the
  SoftDevice's:

  ```
  Bluetooth LE needs Nordic's SoftDevice S140 6.1.1 in the flash at 0x1000-0x26000, and this board has none there. Its bootloader's drive says which one it has (INFO_UF2.TXT's "SoftDevice:" line); docs/hardware/ble.md says how to put S140 6.1.1 on it, or build the program without Ble.
  ```

  (or "... this board has S140 7.3.0 at 0x1000-0x27000. ..."). With no SoftDevice, the MBR would forward every
  interrupt into erased flash, which is why the check comes first.
- **At the first `Advertise`** it enables the SoftDevice with the board's 32.768 kHz crystal as the low-frequency clock
  (250 ppm, as TinyGo has it; a board whose crystal does not start stays in that call), asks it to keep the 32 MHz
  crystal on (so that the delays and the console's speed stay exact), gives the BLE stack one advertising set and one
  peripheral link (no central), and enables it with the program's RAM start. When the SoftDevice wants more RAM than
  that leaves it, the console says so and the program stops:

  ```
  Bluetooth LE: Nordic's SoftDevice S140 6.1.1 needs the RAM below 0x20003A10 for ChipSharp's settings, and the program's RAM starts at 0x20003000. Make the "ramStart" of "ble" in targets/chip/nrf52840.json 0x20003A10 and build again.
  ```
- **Each `Advertise`** sets the GAP Device Name (no phone may change it) and advertises the bytes every 100 ms,
  non-connectable; again while advertising, it hands the SoftDevice the new bytes in the other of two buffers (the
  SoftDevice reads the one it advertises from until it is given another). `Ble.Stop` stops advertising; `Advertise`
  after it starts the same set again (the SoftDevice stays enabled). The program's end turns every interrupt off, the
  SoftDevice's too: the radio stops with it.

**The build for the SoftDevice** (`src/ChipSharp.Abstractions/SoftDeviceBuild.cs`), switched by the program's use of
`Ble`, as a program's use of `Wifi` switches the ESP32-S3 to ESP-IDF; `chipsharp build` says so:
`nrf52840-supermini: linked for Nordic's SoftDevice S140 6.1.1, as the program uses Bluetooth LE (its RAM from
0x20003000, below it the SoftDevice's)`.

| | A program without `Ble` (as before) | A program that uses `Ble` |
|---|---|---|
| The program's flash | 0x26000-0xEA000, its vector table at 0x26000 | the same |
| VTOR | the start-up points it at 0x26000, so the program's handlers run directly | left at 0, the MBR's table: the MBR forwards each interrupt to the SoftDevice, which forwards the program's to its table at 0x26000 |
| SVCall's priority | the runtime's lowest, 7 | 4, the SoftDevice's ("Level 4 is used by higher-level deferrable tasks and the API functions executed as SVC interrupts"; "The priorities of the interrupts reserved by the SoftDevice cannot be changed. This includes the SVC interrupt": S140 SoftDevice Specification, "Interrupt priority levels") |
| The RAM | 0x20000008-0x20040000, a heap of 224 KB | from the chip file's `"ble": { "ramStart" }`, 0x20003000 (12 KB for the SoftDevice), to 0x20040000; the heap 12 KB smaller, the stack still at the top |
| The runtime | as before | besides, the shared core (`chipsharp_ble.c`) over its SoftDevice port and the start-up's check (`src/ChipSharp.Runtime.Nrf52840/nrf52840_ble.c`) |

**12 KB is a guess with room**, not a measurement: Nordic's own S132 examples need 0x20002128 (`ble_app_uart`) to
0x20002C38 (`ble_app_hrs`), TinyGo gives S140 6.1.1 with its defaults (three central links too) 0x20004180. The first run
on the board says: the RAM message above names the address the SoftDevice wants.

**The target files**: the chip's `"ble"` says `"roles": ["beacon", "peripheral", "serial"]` (what ChipSharp drives:
"beacon" since step 3, "peripheral" since step 4, "serial" since step 6), `"softDeviceNeeded": "S140 6.1.1"` and
`"ramStart": "0x20003000"`; the SuperMini's
file says `"ble": { "softDevice": "S140 6.1.1" }`, as its `INFO_UF2.TXT` does. The capability stays `"ble": false` in
the files; the build's copy of the target has it.

### What check says on the nRF52840

| Program, target | `chipsharp check` |
|---|---|
| every member of `Ble` (`Advertise`, `Characteristic` in each of its forms, `Start`, `Stop`, `IsConnected`, `Write`, `Read`, `IsSubscribed`), on `nrf52840-supermini` | passes |
| every member of `BleSerial` (`Open`, `Write`, `WriteByte`, `Read`, `ReadByte`, `Available`, `Flush`, `Connected`), on `nrf52840-supermini` and `nrf52840-supermini-usb` | passes (since step 6, the role "serial"; a target whose roles are "beacon" and "peripheral" alone gets `ChipSharp runs Bluetooth LE beacons and the GATT peripheral on the target '...' so far (every member of Ble), not yet BleSerial`, all of its members in one line) |
| `Ble` or `BleSerial` on a board whose file names no SoftDevice (`"ble": { "softDevice": null }`, a bare nRF52840 through SWD), or another one | `ChipSharp.Hardware.Ble needs Nordic's SoftDevice S140 6.1.1 in the nRF52840's flash, and the target '...' does not have one` (or `has S140 7.3.0`), saying where the SuperMini keeps it |
| `Ble` on `nrf52840-supermini-usb`, the console on the chip's USB port | passes (since step 5: the SoftDevice tells the USB console when VBUS comes and goes) |
| Every other part of `ChipSharp.Hardware` beside `Ble`: `Storage.Write`, `Storage.Erase` and `Adc.Temperature` too (and `Settings`, `StorageBlocks` over Storage) | passes (since step 5: through the SoftDevice's own calls, [below](#beside-the-softdevice-storage-the-temperature-and-the-usb-console)). None of the runtime's other peripherals (TIMER1, GPIOTE, UARTE0, TWIM0, SPIM2, the SAADC, PWM0-PWM3, USBD) is one the SoftDevice keeps (RADIO, TIMER0, RTC0, CCM, AAR, ECB, RNG, EGU/SWI, the PPI's channels 17 and up) |

**On the board, with a phone** (the owner's first run): `INFO_UF2.TXT` first (S140 6.1.1); then build and flash the
beacon example; the console (a USB-UART adapter on P0.06 and P0.08, 115200 baud) says
`ChipSharp beacon: look for "ChipSharp" in nRF Connect's scan`, and nothing more; Nordic's nRF Connect for Mobile's
scanner lists `ChipSharp`, its manufacturer data `0xFFFF` and a byte after it that counts up each second; the LED on
P0.15 toggles each second. A RAM message instead: put its address in the chip file's `"ramStart"` and build again.

### In Renode: the SoftDevice stand-in

Renode cannot run Nordic's SoftDevice (Nordic doubts it simulates it, and S140's licence says it "must only be used
with a Nordic Semiconductor ASA integrated circuit"), so the tests run the nRF52840's BLE build on ChipSharp's own
stand-in (`tests/ChipSharp.Tests/Renode/SoftDeviceStandIn.cs`; `Nrf52840BleRenodeTests`, whose first comment has its
whole specification): no byte of Nordic's anywhere.

- **An MBR** of a few Thumb instructions at 0x0, assembled by the LLVM the build has: the core starts with its table
  (VTOR 0, as on the board), its reset takes the program's stack and reset handler from 0x26000, as the bootloader's
  jump does, and every exception goes on to the program's handler in its table at 0x26000 (into the erased flash at
  0x1000 when the test gives no SoftDevice, as Nordic's MBR forwards to the SoftDevice's table); SVCall is its own.
- **The SoftDevice's information structure** at 0x3000, the bytes the test chooses (S140 6.1.1's, another one's, none).
- **The SVC handler**, in the run's Python: at each SVC it reads the caller's registers from the exception's frame and
  the SVC's number, answers as S140 6.1.1's headers say (the result into the frame's r0, the handle and the RAM base
  through their pointers), enforces the API's rules (no BLE call before `sd_softdevice_enable`, no GAP call before
  `sd_ble_enable`, none of the SoftDevice's interrupts on or at its priority levels at enable, the advertising buffer in
  the program's RAM and never the one being advertised from, at most 31 bytes, parameters only while not advertising)
  and writes one line into the run's events, e.g.
  `sd 114 sd_ble_gap_adv_set_configure handle new non-connectable every 100 ms data 02 01 06 0A 09 43 68 69 70 53 68 61 72 70 at 0x2000304C -> NRF_SUCCESS, handle 0`.
  It also notices the advertised bytes changing under the SoftDevice, and the failure stop.

The tests run the beacon example (each call in order with its bytes, a second apart, the LED's toggles through the MBR's
forwarding of TIMER1's interrupt), `Stop` and `Advertise` after it, updates from the two buffers in turn, a board with no
SoftDevice or another one (the one line, no SVC), and a SoftDevice that wants more RAM. What the stand-in is not: a
radio. Nothing is sent over the air; since step 4 it plays a phone too ([below](#in-renode-the-gatt-server-and-a-scripted-phone)).

`chipsharp setup` needs nothing new for the beacon: `-t nrf52840-supermini` already installs LLVM, and Renode with
`--with-emulators`; the SoftDevice is the board's.

## The nRF52840 peripheral

Step 4, done: on the nRF52840 SuperMini the whole of `Ble` runs, the GATT peripheral too: `Characteristic`, `Start`,
`Stop`, `IsConnected`, `Write`, `Read` and `IsSubscribed`, over the SoftDevice's own GATT server, as the beacon runs
over its advertising. One phone at a time, open characteristics (no pairing), polled. Not yet tried on a real board: it
has run in Renode on the stand-in, with a phone a script plays ([below](#in-renode-the-gatt-server-and-a-scripted-phone)).
The example is [`examples/nrf52840-ble-led`](../../examples/nrf52840-ble-led/README.md), Nordic's LED Button Service:

```csharp
const string Service = "00001523-1212-EFDE-1523-785FEABCD123";       // Nordic's LED Button Service
const string ButtonState = "00001524-1212-EFDE-1523-785FEABCD123";   // its button: 1 pressed, 0 released
const string LedState = "00001525-1212-EFDE-1523-785FEABCD123";      // its LED: 1 on, 0 off

var button = Ble.Characteristic(Service, ButtonState, BleAccess.Read | BleAccess.Notify, maxLength: 1);
var led = Ble.Characteristic(Service, LedState, BleAccess.Read | BleAccess.Write, maxLength: 1);
Ble.Start("ChipSharp LED");
Span<byte> value = stackalloc byte[1];
while (true)
{
    if (Ble.Read(led, value) == 1) Pin.Write(Led, value[0] != 0);   // what the phone wrote
    ...
    Ble.Write(button, value);                                       // a notification when the phone subscribed
}
```

**What the program does** (in the same build for the SoftDevice as the beacon's: [above](#the-nrf52840-beacon)):

- **At `Ble.Start`**, the first time, it enables the SoftDevice as a beacon does (the crystal, one advertising set, one
  peripheral link) and gives it the GATT table, service by service: each service primary
  (`sd_ble_gatts_service_add`), each characteristic in its service (`sd_ble_gatts_characteristic_add`): read, write
  (with a response or without) and notify as its `BleAccess` says, open to any phone, its value in the SoftDevice's
  memory, of any length up to its `maxLength`, its first value what the program wrote before `Start` (or none), and a
  CCCD (the switch a phone turns notifications on with) when it notifies. Then it advertises the name, connectable, every
  100 ms. `Start` after `Stop` advertises again with the same table: the SoftDevice keeps it while it is enabled.
- **A UUID of your own** is a base the SoftDevice holds plus a 16-bit part: the base is the UUID but its 5th to 8th hex
  digits (`6E7C0001-2B5E-...` and `6E7C0002-2B5E-...` share one, as Nordic's own services do). The SoftDevice holds 10
  bases with ChipSharp's settings (its default); an 11th stops the program with one line that says so. The Bluetooth
  SIG's UUIDs (`"180F"`, `BleService.Battery`) take no base.
- **The SoftDevice's events** come in SWI2, its interrupt for the program, at the runtime's priority: the phone connected
  (`Ble.IsConnected` true) or went (false, every subscription off, and the chip advertises again by itself unless
  `Ble.Stop` came), wrote a value (one more for `Ble.Read`) or turned notifications on or off (`Ble.IsSubscribed`). And
  what the SoftDevice asks the program, answered at once, so that no phone waits: the system attributes (none kept:
  nothing is bonded), the phone's ATT MTU (23: a value has 20 bytes), its PHY (2 Mbps when it asks, the SoftDevice
  choosing) and data length (the SoftDevice's choice), pairing ("not supported": every characteristic is open), memory
  for a long write (none: a value fits one write), and an ATT timeout (the phone is dropped).
- **`Ble.Write`** sets the value a phone reads and, when it subscribed, sends a notification. The SoftDevice queues one
  at a time: `Write` waits while it is full, until one has gone out (a connection interval, a few milliseconds), as
  `ConsolePort.Write` waits for room; with no phone, or one that did not subscribe, it only sets the value.
- **`Ble.Stop`** stops advertising, drops the phone and waits until it has gone, so that `Start` finds the link free.
  The program's end turns every interrupt off, the SoftDevice's too: the radio stops with it.

**What `chipsharp check` says** (the table [above](#what-check-says-on-the-nrf52840)): every member of `Ble` passes
on `nrf52840-supermini` and `nrf52840-supermini-usb`, and so does `BleSerial` since step 6; a board's file with no
SoftDevice is refused as for the beacon.

**What it takes**: the example 20.3 KB of flash and 1.9 KB of RAM (the core's table of 8 characteristics and
BleSerial's buffer among it). The SoftDevice's RAM is the same as the beacon's (its settings do not grow with the
table: the characteristics' values share its attribute table's 1408 bytes, its default; a table that is more than that
stops the program with a line that says so). A beacon carries the event pump too, unused (its entry is in the vector
table): 12.1 KB of flash and 260 bytes of RAM for the beacon example (step 5's pump takes the SoC's events too), where
step 3's took 11.0 KB and 140 bytes.

**On the board, with a phone** (the owner's run): `INFO_UF2.TXT` first (S140 6.1.1); build and flash the LED example,
with a push button from P0.22 to GND; nRF Connect for Mobile's scanner lists `ChipSharp LED`; connect (the console:
`a phone connected`); write `01` and `00` to the LED's characteristic (`00001525-...`: the LED follows, the console says
`LED on`, `LED off`); turn on the button's notifications (`00001524-...`) and press the button (`01`, then `00` when let
go); disconnect (`the phone went: advertising again`, and the board is in the scan again); connect again. The example's
README has the steps one by one.

### In Renode: the GATT server and a scripted phone

The stand-in of step 3 ([above](#in-renode-the-softdevice-stand-in)) answers the GATT server's calls too, and plays a
phone from a script (`RenodeMachine.WithSoftDeviceStandIn(info, ramBase, phone)`; the specification is the comment on
`SoftDeviceStandIn.SvcScript`):

- **The table**: the handles it gives from 12 on, the bases of 128-bit UUIDs (10 at most), the characteristics as the
  program describes them, each written into the log with its properties, permissions and first value.
- **The phone's script** is the PC stand-in's (one step a line, `<ms> <step> [arguments]`: `connect`, `disconnect`,
  `subscribe <uuid>`, `unsubscribe <uuid>`, `write <uuid> [bytes]`, `read <uuid>`, `end`), so that one script runs on
  both, with the SoftDevice's own requests besides: `mtu <n>`, `phy <1m|2m|coded>`, `datalength <octets>`, `pair`,
  `prepare <uuid>` (a long write), `timeout` (an ATT timeout). Its times are virtual milliseconds.
- **Events** as the SoftDevice raises them: each queued, SWI2 made pending, the program taking it with
  `sd_ble_evt_get`. A subscribe before the system attributes are set asks for them first
  (`BLE_GATTS_EVT_SYS_ATTR_MISSING`) and waits for `sd_ble_gatts_sys_attr_set`; a notification goes out 7.5 ms after
  `sd_ble_gatts_hvx`, one at a time; a disconnect resets every CCCD.
- **The log** has a line for each SVC, as step 3's, and one for each step of the phone, the PC trace's line with "0 "
  after "phone" (`phone 0 write 00001525-1212-EFDE-1523-785FEABCD123 01`), refused for the PC's reasons
  (`refused (not writable)`), and `phone 0 notified <uuid> <bytes>` when a notification arrives.

The LED example with this script, the button pressed at 350 ms and let go at 450 ms:

```
100 connect
150 mtu 247
160 datalength 251
170 phy 2m
200 subscribe 00001524-1212-EFDE-1523-785FEABCD123
250 write 00001525-1212-EFDE-1523-785FEABCD123 01
300 read 00001525-1212-EFDE-1523-785FEABCD123
400 write 00001525-1212-EFDE-1523-785FEABCD123 00
500 disconnect
600 connect
```

logs (the SoftDevice's enable and the table first; the empty `sd_ble_evt_get` and `sd_evt_get` lines left out):

```
0.112 sd 115 sd_ble_gap_adv_start handle 0 -> NRF_SUCCESS
100.000 phone 0 connect
100.000 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_CONNECTED conn 0 role periph
150.000 phone 0 mtu 247
150.000 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_EXCHANGE_MTU_REQUEST conn 0 client_rx_mtu 247
150.000 sd 181 sd_ble_gatts_exchange_mtu_reply conn 0 mtu 23 -> NRF_SUCCESS, att mtu 23
...
200.000 phone 0 subscribe 00001524-1212-EFDE-1523-785FEABCD123
200.000 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_SYS_ATTR_MISSING conn 0 hint 0
200.000 sd 177 sd_ble_gatts_sys_attr_set conn 0 null flags 0 -> NRF_SUCCESS
200.001 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 15 write_req 01 00
250.000 phone 0 write 00001525-1212-EFDE-1523-785FEABCD123 01
250.000 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 17 write_req 01
300.000 phone 0 read 00001525-1212-EFDE-1523-785FEABCD123 01
350.152 sd 172 sd_ble_gatts_value_set conn none handle 14 01 -> NRF_SUCCESS
350.153 sd 174 sd_ble_gatts_hvx conn 0 handle 14 notify 01 -> NRF_SUCCESS
357.153 phone 0 notified 00001524-1212-EFDE-1523-785FEABCD123 01
357.154 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_HVN_TX_COMPLETE conn 0 count 1
...
500.000 phone 0 disconnect
500.000 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GAP_EVT_DISCONNECTED conn 0 reason 0x13
500.001 sd 115 sd_ble_gap_adv_start handle 0 -> NRF_SUCCESS
600.000 phone 0 connect
```

and the LED (P0.15) goes high at 250 ms and low at 400 ms. Still no radio and no Nordic binary: the phone is the
script, and the SoftDevice's side is what its headers say it does.

`chipsharp setup` needs nothing new for the peripheral: the SoftDevice is the board's, and Renode comes with
`--with-emulators` as before.

## Beside the SoftDevice: Storage, the temperature and the USB console

Step 5, done: a program that uses `Ble` on the nRF52840 has the rest of `ChipSharp.Hardware` as a program without it
does. Not yet tried on a real board: it has run in Renode on the stand-in ([below](#in-renode-the-flash-the-temperature-and-vbus)).
Once enabled, the SoftDevice keeps three of the chip's peripherals for itself, the flash controller (NVMC), the
temperature sensor (TEMP) and POWER (S140 SoftDevice Specification, "Hardware peripherals": "restricted", used through
its API), so in a program that uses `Ble` the runtime goes through the SoftDevice's own calls for them
(`src/ChipSharp.Runtime.Nrf52840/nrf52840_ble.c`, with the Storage, ADC and USB files):

| | Without `Ble` (as before) | With `Ble` |
|---|---|---|
| `Storage.Write`, `Storage.Erase` (and `Settings`, `StorageBlocks` over them) | the NVMC, a word at a time | `sd_flash_write` (256 bytes at a time, copied into a buffer in RAM, as it reads whole words) and `sd_flash_page_erase`. Before the SoftDevice is enabled (before the first `Advertise` or `Start`) each call does the work and returns. After, the SoftDevice fits each operation between the radio's events and says when it is done (a SoC event, which the event pump takes): the program sleeps meanwhile, or, with interrupts off, takes the events itself. An operation the SoftDevice gives up on (no time for it between the radio's events) is tried again, 8 times in all. The same checks as before: the place erased first, the bytes read back after |
| `Storage.Read` | the flash, where it is | the same |
| `Adc.Temperature` | TEMP | TEMP until the SoftDevice is enabled, then `sd_temp_get` (the same steps of 0.25 degrees Celsius) |
| The console on the USB port (`nrf52840-supermini-usb`) | POWER's USB events (USBDETECTED, USBREMOVED, USBPWRRDY: IRQ 0) | the same until the SoftDevice is enabled. Then POWER's interrupt is the SoftDevice's: the runtime hands POWER over first (IRQ 0 and its USB events off: `sd_softdevice_enable` refuses an interrupt of its own that is on), asks the SoftDevice for its USB events (`sd_power_usbdetected_enable`, `sd_power_usbremoved_enable`, `sd_power_usbpwrrdy_enable`) and keeps USB in step with each (`sd_power_usbregstatus_get`), and looks once (VBUS may have come before), as Adafruit's nRF52 Arduino core does around `sd_softdevice_enable`. The 1200-baud touch writes GPREGRET through `sd_power_gpregret_clr` and `sd_power_gpregret_set`. After the program's end, when nothing of the SoftDevice's can run, the console drives POWER itself again, so the PC can always reboot the board into its bootloader |

**What it takes.** A page's erase is up to 85 ms, a word's write 41 microseconds (the Product Specification's
tERASEPAGE and tWRITE), and the CPU halts while the flash works, as before; with a phone connected the SoftDevice waits
for a gap between the connection's events for it, so `Storage.Erase` and `Settings.Set` (which erases now and then) take
longer while a phone is there. Storage's buffer is 256 bytes of RAM, in a program that uses both.

**What check says**: nothing. `Storage`, `Adc.Temperature` and `Ble` together pass on `nrf52840-supermini`, and `Ble`
passes on `nrf52840-supermini-usb`. `chipsharp setup` needs nothing new.

**On the board** (the owner's run, with step 6's example, [`examples/nrf52840-ble-serial`](../../examples/nrf52840-ble-serial/README.md),
whose line count is kept with `Settings`): the count goes on after a reset (Storage beside the radio); built with
`-t nrf52840-supermini-usb`, its console is the board's USB port while a phone is connected (the USB console beside the
radio), unplugged and plugged in again, and the 1200-baud touch (`chipsharp flash`) still reboots it into its drive.

### In Renode: the flash, the temperature and VBUS

The stand-in ([above](#in-renode-the-softdevice-stand-in)) answers these calls too, as S140 6.1.1's `nrf_soc.h` says:

- `sd_flash_write` and `sd_flash_page_erase`: refused past the flash (`NRF_ERROR_INVALID_ADDR`), below the program
  (`NRF_ERROR_FORBIDDEN`), while one is not done (`NRF_ERROR_BUSY`), unaligned or of no words; before
  `sd_softdevice_enable` done at once with no event (they are of the calls "available when the SoftDevice is disabled");
  after, done later, a flash's way (a write only clears bits), an erase 85 ms and a write 41 microseconds a word (1 ms
  at the least), then `NRF_EVT_FLASH_OPERATION_SUCCESS`. It notices the program changing the words before the event.
- `sd_temp_get`: 25.00 degrees Celsius, or the script's.
- `sd_power_usbdetected_enable`, `sd_power_usbremoved_enable`, `sd_power_usbpwrrdy_enable`, `sd_power_usbregstatus_get`,
  `sd_power_gpregret_set` and `sd_power_gpregret_clr`, with VBUS as the script says.
- Three more steps in the script, besides the phone's: `vbus on` (VBUS detected, the USB regulator ready 1 ms later,
  each a SoC event when the program asked for it) and `vbus off`; `flash error` (the next flash operation ends with
  `NRF_EVT_FLASH_OPERATION_ERROR`, nothing done); `temperature <celsius>`.
- Plain memory where USBD is (Renode's nRF52840 has none), so the log shows the USB console's driver turning it on and
  connecting to the PC (`usb 0 usbd enable 1`, `usb 0 usbd pullup 1`).

A program that writes Storage before and after `Ble.Start`, with `flash error` in its script, logs:

```
0.020 sd 40 sd_flash_page_erase page 46 (0x0002E000) -> NRF_SUCCESS, erased
0.281 sd 41 sd_flash_write 0x0002E000 words 1 01 02 03 04 -> NRF_SUCCESS, written
0.328 sd 16 sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS
...
0.336 sd 40 sd_flash_page_erase page 47 (0x0002F000) -> NRF_SUCCESS
85.336 sd 0 flash error, nothing done
85.336 sd 75 sd_evt_get -> NRF_SUCCESS, NRF_EVT_FLASH_OPERATION_ERROR
85.337 sd 40 sd_flash_page_erase page 47 (0x0002F000) -> NRF_SUCCESS
170.337 sd 0 flash erased page 47
170.337 sd 75 sd_evt_get -> NRF_SUCCESS, NRF_EVT_FLASH_OPERATION_SUCCESS
170.599 sd 41 sd_flash_write 0x0002F000 words 2 01 02 03 04 05 06 07 08 -> NRF_SUCCESS
171.599 sd 0 flash written 0x0002F000 words 2
...
258.912 sd 76 sd_temp_get -> NRF_SUCCESS, 125 (31.25 C)
```

and a program on `nrf52840-supermini-usb` with `vbus on` at 0 ms, `vbus off` at 300 and `vbus on` at 400:

```
0.074 sd 16 sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS
...
0.074 sd 78 sd_power_usbdetected_enable 1 -> NRF_SUCCESS
0.074 sd 79 sd_power_usbremoved_enable 1 -> NRF_SUCCESS
0.074 sd 77 sd_power_usbpwrrdy_enable 1 -> NRF_SUCCESS
0.075 sd 80 sd_power_usbregstatus_get -> NRF_SUCCESS, vbusdetect
...
300.000 usb 0 vbus off
300.000 sd 75 sd_evt_get -> NRF_SUCCESS, NRF_EVT_POWER_USB_REMOVED
300.001 sd 80 sd_power_usbregstatus_get -> NRF_SUCCESS, none
300.001 usb 0 usbd pullup 0
300.001 usb 0 usbd enable 0
400.000 usb 0 vbus on
400.000 sd 75 sd_evt_get -> NRF_SUCCESS, NRF_EVT_POWER_USB_DETECTED
400.001 sd 80 sd_power_usbregstatus_get -> NRF_SUCCESS, vbusdetect
400.001 usb 0 usbd enable 1
401.000 usb 0 vbus ready
401.000 sd 75 sd_evt_get -> NRF_SUCCESS, NRF_EVT_POWER_USB_POWER_READY
401.001 sd 80 sd_power_usbregstatus_get -> NRF_SUCCESS, vbusdetect outputrdy
401.001 usb 0 usbd pullup 1
```

## BleSerial on the nRF52840

Step 6, done: `BleSerial` runs on the nRF52840 SuperMini (`-t nrf52840-supermini`, and `nrf52840-supermini-usb`), the
Nordic UART Service in the SoftDevice's GATT table, after the program's own characteristics. Not yet tried on a real
board: it has run in Renode on the stand-in, and the same program with the same phone script gives the same phone
lines on the PC's stand-in ([below](#in-renode-and-on-the-pc-the-nordic-uart-service)). The example is
[`examples/nrf52840-ble-serial`](../../examples/nrf52840-ble-serial/README.md): each line a phone's serial terminal sends
comes back with its number (`1: hello`), the count kept with `Settings` so that it goes on after a reset:

```csharp
var count = Settings.GetInt(Count);                  // 0 the first time
BleSerial.Open("ChipSharp serial");
...
var next = BleSerial.ReadByte();                     // -1: nothing came
...                                                  // a whole line: its number, ": ", the line, CR LF
Settings.SetInt(Count, ++count);
BleSerial.Write(reply[..n]);                         // 20 bytes a notification
```

**What the program does** (in the same build for the SoftDevice as `Ble`'s: [above](#the-nrf52840-beacon)):

- **At `BleSerial.Open`** it starts as `Ble.Start` does (the SoftDevice enabled the first time, the table given to it,
  the name advertised, connectable), with Nordic's UART Service last in the table: the service 6E400001-B5A3-F393-E0A9-
  E50E24DCCA9E, primary; RX, 6E400002-..., which the phone writes, with a response or without, at most 20 bytes, and
  cannot read; TX, 6E400003-..., which the chip notifies, with its CCCD. The three share one base of 128-bit UUIDs, one
  of the SoftDevice's 10 (characteristics of the program's own, added before `Open`, are in the table too).
- **What the phone writes to RX** goes into the core's buffer of 256 bytes as it comes (the event pump, SWI2), for
  `BleSerial.Read`, `ReadByte` and `Available`; bytes that come while it is full are lost, as on a UART.
- **`BleSerial.Write`** sends the bytes as notifications of TX, 20 at a time, while the phone has TX's notifications on
  (its terminal has the port open: `BleSerial.Connected()`); with none, they are dropped. The SoftDevice queues one
  notification at a time (its default), so `Write` waits for each to go out, a connection interval each (7.5 ms or
  more, the phone's choice): some 20 bytes an interval, a few KB a second at best. `Flush` waits until the last has
  gone.
- `Ble.IsConnected` and `Ble.Stop` work as after `Ble.Start`; a program calls `BleSerial.Open` or `Ble.Start`, not
  both. The MTU stays 23, so a phone's write has at most 20 bytes: Serial Bluetooth Terminal and nRF Toolbox send a
  longer line in several.

**What check says**: every member of `BleSerial` passes on `nrf52840-supermini` and `nrf52840-supermini-usb` (the
chip file's `"roles"` name "serial"). `chipsharp setup` needs nothing new.

**What it takes**: the example 23.2 KB of flash and 2.2 KB of RAM (28.8 KB and 2.8 KB built for
`nrf52840-supermini-usb`, its USB console among them); the SoftDevice's RAM as before.

**On the board** (the owner's run): build and flash the example; Serial Bluetooth Terminal on an Android phone
(Devices, Bluetooth LE, scan) lists `ChipSharp serial`; connect, send `hello`: `1: hello` comes back; reset the board,
connect again, send a line: its number goes on. The example's README has the steps one by one, with the USB console
board too.

### In Renode and on the PC: the Nordic UART Service

The stand-in needs nothing new for it: the phone's script names RX and TX by their UUIDs, as it names any
characteristic. With the example in Renode and this script (`hi`, then a line of 27 bytes in two writes, the PC's
refusals, the port closed and a line dropped, a new connection and an empty line):

```
100 connect
150 subscribe 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
200 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 68 69 0D 0A
300 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 43 68 69 70 53 68 61 72 70 20 6F 76 65 72 20 42 6C 75 65 74
310 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 6F 6F 74 68 20 4C 45 0D 0A
400 read 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
410 write 6E400003-B5A3-F393-E0A9-E50E24DCCA9E 00
420 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14
450 unsubscribe 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
500 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 6F 6B 0A
600 disconnect
700 connect
750 subscribe 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
800 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 0A
```

the log has the table (the base added once, the same type for all three), the count kept between the lines (Settings'
first write erases its unit, 85 ms, while the phone waits), and each reply's notifications, the second line's in two:

```
0.044 sd 98 sd_ble_uuid_vs_add 6E400000-B5A3-F393-E0A9-E50E24DCCA9E -> NRF_SUCCESS, type 2
0.044 sd 168 sd_ble_gatts_service_add primary 6E400001-B5A3-F393-E0A9-E50E24DCCA9E -> NRF_SUCCESS, handle 12
0.046 sd 170 sd_ble_gatts_characteristic_add service 12 6E400002-B5A3-F393-E0A9-E50E24DCCA9E write_wo_resp,write read none write open stack max 20 vlen value none -> NRF_SUCCESS, handles 14 -
0.048 sd 170 sd_ble_gatts_characteristic_add service 12 6E400003-B5A3-F393-E0A9-E50E24DCCA9E notify read none write none stack max 20 vlen value none cccd open -> NRF_SUCCESS, handles 16 17
...
200.000 sd 97 sd_ble_evt_get -> NRF_SUCCESS, BLE_GATTS_EVT_WRITE conn 0 handle 14 write_req 68 69 0D 0A
200.082 sd 40 sd_flash_page_erase page 242 (0x000F2000) -> NRF_SUCCESS
...
287.359 sd 174 sd_ble_gatts_hvx conn 0 handle 16 notify 31 3A 20 68 69 0D 0A -> NRF_SUCCESS
294.359 phone 0 notified 6E400003-B5A3-F393-E0A9-E50E24DCCA9E 31 3A 20 68 69 0D 0A
...
318.406 sd 174 sd_ble_gatts_hvx conn 0 handle 16 notify 32 3A 20 43 68 69 70 53 68 61 72 70 20 6F 76 65 72 20 42 6C -> NRF_SUCCESS
318.408 sd 174 sd_ble_gatts_hvx conn 0 handle 16 notify 75 65 74 6F 6F 74 68 20 4C 45 0D 0A -> NRF_ERROR_RESOURCES
325.406 phone 0 notified 6E400003-B5A3-F393-E0A9-E50E24DCCA9E 32 3A 20 43 68 69 70 53 68 61 72 70 20 6F 76 65 72 20 42 6C
325.407 sd 174 sd_ble_gatts_hvx conn 0 handle 16 notify 75 65 74 6F 6F 74 68 20 4C 45 0D 0A -> NRF_SUCCESS
332.407 phone 0 notified 6E400003-B5A3-F393-E0A9-E50E24DCCA9E 75 65 74 6F 6F 74 68 20 4C 45 0D 0A
400.000 phone 0 read 6E400003-B5A3-F393-E0A9-E50E24DCCA9E refused (not readable)
...
814.540 phone 0 notified 6E400003-B5A3-F393-E0A9-E50E24DCCA9E 34 3A 20 0D 0A
```

and the console `lines so far: 0`, `a phone opened the port`, `line 1: 2 bytes`, `line 2: 27 bytes`, `the port
closed`, `line 3: 2 bytes`, `a phone opened the port`, `line 4: 0 bytes`. The example's loop without `Settings` (the PC
has no Storage) and without its delay, built for `-t host` and `host-c` and run with the same script, writes the same
phone lines into its trace (`phone write ...`, `notify 6E400003-... 31 3A 20 68 69 0D 0A`, the same refusals) and the
same console as in Renode.

## The ESP32-S3 and the ESP32: ESP-IDF's NimBLE

Step 7, done: on the ESP32-S3 (`-t esp32s3-devkitc`, `esp32s3-n16r8`) and the ESP32 (`-t esp32-devkitc`, `esp32-cam`)
every member of `Ble` and `BleSerial` runs on the chip's own radio, through ESP-IDF v6.1.1's NimBLE host. Not yet tried
on a real board: Espressif's QEMU has no Bluetooth, so this step is built, not run (below: [On the board, with a
phone](#on-the-board-with-a-phone)). The example is
[`examples/esp32s3-ble-serial`](../../examples/esp32s3-ble-serial/README.md): `BleSerial`'s echo and a characteristic of
its own that counts the lines, which nRF Connect reads and subscribes to:

```csharp
var lines = Ble.Characteristic(Service, LinesSoFar, BleAccess.Read | BleAccess.Notify, maxLength: 1);
BleSerial.Open("ChipSharp S3");                  // the table (the program's characteristic and the UART service), then advertising
...
var n = BleSerial.Read(bytes);                   // what the phone sent, at once
BleSerial.Write(bytes[..n]);                     // back as it came
...
Ble.Write(lines, count);                         // a notification when the phone subscribed
```

**The build.** A program that calls `Ble` or `BleSerial` on these boards is built as an ESP-IDF app, as one that calls
`Wifi` is ([the ESP-IDF build](../targets/esp-idf.md)), and a program that calls both has Wi-Fi and Bluetooth LE side by
side; `chipsharp build` says which: `esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses ble (the CPU at 160
MHz)`, or `... uses wifi and ble ...`. Every other program, a Wi-Fi program too, is built byte for byte as before. The
chip file's `"espIdf"` block names what that build drives, on a line of its own:

```
"ble": { "roles": ["beacon", "peripheral", "serial"], "stackServices": { "1800": "Generic Access", "1801": "Generic Attribute" } }
```

(the ESP32's has `"heapWithWifi": "32K"` too: "What differs from the nRF52840", below)

and the build's copy of the target has the capability `"ble"` for such a program alone
(`src/ChipSharp.Abstractions/EspIdfBuild.cs`, the feature `ble`): the core every radio shares (`chipsharp_ble.c`) among
the files esp-clang compiles with the program, its radio layer on NimBLE (`src/ChipSharp.Runtime.EspIdf/espidf_ble.c`) in
the glue ESP-IDF's GCC builds, ESP-IDF's `bt` and `nvs_flash` components, and these sdkconfig lines
(`src/ChipSharp.Runtime.EspIdf/sdkconfig.ble`, names and defaults from ESP-IDF v6.1.1's Kconfig files):

| Line | Why |
|---|---|
| `CONFIG_BT_ENABLED=y`, `CONFIG_BT_BLUEDROID_ENABLED=n`, `CONFIG_BT_NIMBLE_ENABLED=y` | Bluetooth on, its host NimBLE: the NimBLE examples' own lines |
| `CONFIG_BT_NIMBLE_ROLE_CENTRAL=n`, `CONFIG_BT_NIMBLE_ROLE_OBSERVER=n`, `CONFIG_BT_NIMBLE_MAX_CONNECTIONS=1` | a beacon and a peripheral, one phone at a time: no central role, no scanning |
| `CONFIG_BT_NIMBLE_SECURITY_ENABLE=n` | no pairing: every characteristic is open, and a phone's pairing request is refused, as on the nRF52840 |
| `CONFIG_BT_NIMBLE_ATT_PREFERRED_MTU=23` | the ATT MTU stays 23 (NimBLE's default is 256): a value has at most 20 bytes, as the API says |
| `CONFIG_BT_NIMBLE_EXT_ADV=n` | legacy advertising, whose calls the port makes (31 bytes of advertising data) |
| `CONFIG_BT_NIMBLE_LOG_LEVEL_WARNING=y` | NimBLE's log at warnings and errors, so the console has the program's text |
| on the ESP32 alone (`sdkconfig.ble.esp32`): `CONFIG_BTDM_CTRL_MODE_BLE_ONLY=y`, `CONFIG_BTDM_CTRL_BLE_MAX_CONN=1` | the controller in Bluetooth LE mode alone (classic Bluetooth's memory released), one connection |
| `CONFIG_ESP_COEX_SW_COEXIST_ENABLE=y` with Wi-Fi (`sdkconfig.ble.wifi`), `=n` without (`sdkconfig.ble.alone`) | ESP-IDF's software coexistence shares the one 2.4 GHz radio between Wi-Fi and Bluetooth LE in time; without Wi-Fi it is left out, as ESP-IDF's Kconfig recommends |

**What the program does**, after ESP-IDF v6.1.1's own NimBLE examples (`examples/bluetooth/nimble/bleprph`, `ble_spp`,
`bleprph_wifi_coex`) and NimBLE's headers (`host/ble_gap.h`, `ble_gatt.h`, `ble_hs.h`, `ble_hs_hci.h`), each named in
the port's first comment:

- **At the first `Advertise`, `Start` or `Open`** it starts the radio: NVS (where the PHY keeps its calibration data, as
  for Wi-Fi), the controller and NimBLE (`nimble_port_init`), the GAP and GATT services NimBLE makes itself, the
  program's GATT table (`ble_gatts_count_cfg`, `ble_gatts_add_svcs`: each service primary, each characteristic's flags
  from its access, read, write with a response and without, notify with the CCCD NimBLE adds, open to any phone), then
  NimBLE's own task (on core 0, beside Wi-Fi's; the program's task is on core 1; on the C3, C6 and C5 all on the one
  core), and waits until NimBLE and the
  controller are in step (5 seconds at most; then a line says so and the program stops). A table is NimBLE's for good:
  `Start` after `Stop` advertises the same.
- **Advertising**: the GAP Device Name a phone reads (no phone may write it), the core's bytes
  (`ble_gap_adv_set_data`) every 100 ms (`ble_gap_adv_start`): a beacon non-connectable, a peripheral connectable; a
  beacon's next `Advertise` hands NimBLE the new bytes while it advertises. After a disconnect the chip advertises again
  by itself, unless `Ble.Stop` came.
- **NimBLE's events**, in its own task: a phone connected, went, or turned a characteristic's notifications on or off,
  told to the core under a spinlock; a phone's read answered from the core's value, a write given to the core (longer
  than the characteristic's maxLength, refused with an ATT error, as the SoftDevice does).
- **`Ble.Write` and `BleSerial.Write`** notify with `ble_gatts_notify_custom` once the controller has a free buffer
  (`ble_hs_hci_get_avail_pkts`), waiting a millisecond at a time meanwhile; **`BleSerial.Flush`** waits until the
  controller has every buffer back (each notification sent), or the phone went.
- **`Ble.Stop`** stops advertising and drops the phone, waiting until it has gone. NimBLE and the controller stay up,
  quiet, as the nRF52840's SoftDevice stays enabled. The program's end leaves the radio as it was (ESP-IDF's tasks run
  on, as Wi-Fi does).

**What differs from the nRF52840**: NimBLE holds any number of 128-bit UUIDs (no 10 bases); the table's memory is ESP-IDF's
heap (a table more than it holds stops the program with a line that says so); the program's end does not stop the
radio; `Flush` waits for the controller's buffers, not for each notification's event. On the ESP32 the controller keeps
54.8 KB of the static DRAM, so a program that uses Wi-Fi and Bluetooth LE and makes objects has a 32 KB managed heap
there, not 64 (the chip file's `"ble": { "heapWithWifi": "32K" }`; the ESP32-CAM's heap is in its PSRAM and stays as
it is).

**What `chipsharp check` says**: every member of `Ble` and `BleSerial` passes on the four boards (their block's
`"roles"`). A characteristic in a service NimBLE makes itself, given as a constant (its block's `"stackServices"`), is
refused:

```
the service "1800" (Generic Access) is one the radio's stack makes itself on the target 'esp32s3-devkitc', and a characteristic of the program's cannot be in it: 1 place in the top-level statements (IL_000d). ESP-IDF's NimBLE adds the Generic Access (1800) and Generic Attribute (1801) services itself, with the name Ble.Start advertises, and a GATT server has one of each (Bluetooth Core v5.4, Vol 3, Part C, 12 and Part G, 7): give the characteristic a service of your own (a 128-bit UUID as text, made with Guid.NewGuid() or uuidgen), or one of BleService's.
```

(the 32-digit form of either, `00001801-0000-1000-8000-00805F9B34FB`, too). What the ESP-IDF build lacks of the rest of
`ChipSharp.Hardware` is refused as for a Wi-Fi program, in a program that uses Ble: `ChipSharp.Hardware.I2s is not in a
program that uses Ble on 'esp32s3-devkitc' yet: such a program is built with ESP-IDF, and ChipSharp's runtime there has
no I2S buses yet. ...`. Nothing else of NimBLE's is short of what the API offers: the core's 8 characteristics, 20-byte
values, the 26-byte name and the 31 bytes of advertising data fit NimBLE as they are, and its MTU is held at 23 above.
The freestanding build keeps `"ble": false` on every ESP32: Bluetooth LE is the ESP-IDF build's.

**What it takes** (ESP-IDF v6.1.1, the app's share of its 1536 KB partition; the internal RAM has the program's 16 KB
stack, and the managed heap's 64 KB in a program that makes objects):

| Program | `esp32s3-devkitc` | `esp32-devkitc` |
|---|---|---|
| The example, `esp32s3-ble-serial` (a characteristic and `BleSerial`) | 416.4 KB; 119.1 KB of 349.8 KB | 391.7 KB; 128.6 KB of 249.7 KB |
| A beacon (`Advertise` in each form, `Stop`) | 411.6 KB; 118.3 KB | 386.3 KB; 127.8 KB |
| Every member of `Ble` (a peripheral: four characteristics, in the three forms of `Characteristic`) | 414.5 KB; 119.1 KB | 389.3 KB; 128.6 KB |
| Every member of `BleSerial` | 412.1 KB; 119.1 KB | 386.8 KB; 128.6 KB |
| `BleSerial` in a program that makes objects | 417.8 KB; 183.3 KB (the heap 64 KB) | 392.5 KB; 192.7 KB (the heap 64 KB) |
| `BleSerial` and `Wifi` | 943.2 KB; 159.6 KB | 939.2 KB; 181.4 KB |
| The same, making objects | 948.7 KB; 223.7 KB (the heap 64 KB) | 944.6 KB; 213.5 KB (the heap 32 KB: above) |
| On the PSRAM boards (`esp32s3-n16r8`, `esp32-cam`): the example; `BleSerial` and `Wifi` making objects | 422.9 KB, 122.4 KB; 957.7 KB, 164.7 KB, the heap in the PSRAM | 437.5 KB, 139.9 KB; 999.2 KB, 168.5 KB, the heap in the PSRAM |

For comparison, the Wi-Fi example (`esp32s3-wifi`) is 764.4 KB and 131.8 KB on the S3: Bluetooth LE alone is about 410
KB, beside Wi-Fi about 175 KB more, all well inside the 1.5 MB partition.

`chipsharp setup` needs nothing new: the program builds with the ESP-IDF that `chipsharp setup -t esp32s3-devkitc
--with-wifi` (or `-t esp32-devkitc --with-wifi`) installs for Wi-Fi. The first build of each configuration (Bluetooth
LE alone, Bluetooth LE with Wi-Fi) builds ESP-IDF's Bluetooth component, a few minutes; the next programs of it only link.

### The ESP32-C3, C6 and C5 (step 8)

Step 8, done: on `esp32c3-supermini`, `esp32c6-supermini`, `esp32c5-devkitc` and `esp32c5-mini` every member of `Ble` and
`BleSerial` runs the same way, alone or beside Wi-Fi, in the RISC-V chips' ESP-IDF build ([ESP-IDF
builds](../targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5)): the same block line (`"roles"`,
`"stackServices"`) in `targets/chip/esp32c3.json`, `esp32c6.json` and `esp32c5.json`, the same core, NimBLE layer and
sdkconfig lines. None of the three needs a sdkconfig line of its own: their controllers take NimBLE's one connection
(ESP-IDF v6.1.1's `components/bt/controller/esp32c6/Kconfig.in`, `BT_LE_MAX_CONNECTIONS` "depends on
!BT_NIMBLE_ENABLED"; the C3's controller is the S3's). The examples are
[`esp32c3-ble-serial`](../../examples/esp32c3-ble-serial/README.md),
[`esp32c6-ble-serial`](../../examples/esp32c6-ble-serial/README.md) and
[`esp32c5-ble-serial`](../../examples/esp32c5-ble-serial/README.md): the S3's, with each board's LED, and two lines of
ESP-IDF's free memory, before and after the radio starts, which a board's run turns into what Bluetooth LE takes there.

**One core.** NimBLE's host task and the controller's run on the program's own core, above it (NimBLE's at priority
`configMAX_PRIORITIES - 4`, the program's at 5), as Wi-Fi's tasks do: a wait of the port lets them run. With that core's
interrupts held off nothing else runs, so a call that would wait for them (advertising, a notification, a flush,
`Ble.Stop`) stops the program instead of waiting for ever, as `Net`'s members do:

```
Unhandled exception. System.InvalidOperationException: Ble and BleSerial wait for ESP-IDF's Bluetooth task, which runs on this chip's one core and cannot while Interrupts.Off holds the interrupts off: call them after Interrupts.Restore.
```

(`espidf_ble.c`, only where `CONFIG_FREERTOS_UNICORE`; the S3 and the ESP32 wait as in step 7, NimBLE running on core 0
meanwhile).

**What it takes** (ESP-IDF v6.1.1, measured 2026-12-22; the app's share of its 1536 KB partition, and the internal RAM
with the program's 16 KB stack and, where the program makes objects, the 64 KB heap):

| Program | `esp32c3-supermini` | `esp32c6-supermini` | `esp32c5-devkitc` |
|---|---|---|---|
| The example (a characteristic and `BleSerial`, making objects) | 428.2 KB; 170.1 KB of 313.8 KB | 557.7 KB; 172.0 KB of 441.5 KB | 585.9 KB; 183.1 KB of 313.4 KB |
| The same with no object made | 427.3 KB; 105.9 KB | 556.9 KB; 107.8 KB | 585.0 KB; 118.9 KB |
| `BleSerial` and `Wifi` | 1014.6 KB; 148.4 KB | 1225.9 KB; 182.5 KB | 1232.8 KB; 172.3 KB |
| The same, making objects | 1022.4 KB; 213.5 KB (the heap 64 KB) | 1233.7 KB; 247.6 KB (the heap 64 KB) | 1240.5 KB; 237.3 KB (the heap 64 KB) |

Beside the Wi-Fi examples (807.8, 890.1 and 892.9 KB; 118.2, 150.5 and 142.4 KB), Bluetooth LE adds about 207 KB of flash
on the C3 and 336-340 KB on the C6 and C5 (their controller is in the app, the C3's partly in its ROM), and 30-32 KB of
static RAM; everything fits the 1.5 MB partition, and the 64 KB heap stays 64 KB beside Wi-Fi on all three (the
ESP32's `"heapWithWifi"` is not needed: the link leaves ESP-IDF's heap 100 KB on the C3, 194 KB on the C6, 76 KB on the
C5 of the static region, and more beyond it). ESP-IDF's free memory before the radio starts, in QEMU (a program that
uses Bluetooth LE alone and makes objects): 207,860 bytes on the C3, 344,192 on the C6, 204,984 on the C5; what the
controller and NimBLE take of it is the board's to say (the examples print it).

**In QEMU** the three machines boot such a program and run it up to the radio's start, then stop there: the C3's in the
ROM's controller code (a store to memory QEMU does not model), the C6's and the C5's at ESP-IDF's check of the radio's
clocks (`esp_phy_enable`, which QEMU's modem does not have). So this step is built, not run, as step 7 was.

### On the board, with a phone

The owner's run, the S3 first, then the ESP32, then Wi-Fi and Bluetooth LE together; the example's README has each step:

1. **The ESP32-S3.** Build and flash [`examples/esp32s3-ble-serial`](../../examples/esp32s3-ble-serial/README.md) for
   `esp32s3-devkitc`; open the console (the port marked UART, 115200 baud): `ChipSharp on an ESP32-S3: Bluetooth LE`.
   In **nRF Connect for Mobile**, scan: `ChipSharp S3` is there; connect (the console: `a phone connected`, the LED on
   GPIO 4 on); the service `6E7C0101-...` has the characteristic `6E7C0102-...`: read it (`00`), turn on its
   notifications. In **Serial Bluetooth Terminal** (Devices, Bluetooth LE), connect to `ChipSharp S3` and send `hello`:
   it comes back as sent; nRF Connect (if still connected, else read it after) has the count go up by one per line.
   Disconnect: the console says `the phone went: advertising again`, the board is in the scan again.
2. **The ESP32.** The same program built for `esp32-devkitc`, the same steps (the LED on GPIO 4 too).
3. **Wi-Fi and Bluetooth LE together.** The example with `Wifi.Connect` added (the README says where, with your network
   filled in on your PC only): it joins the network and prints its address, and the phone's serial terminal echoes as
   before, while Wi-Fi stays connected.
4. **The ESP32-C3, C6 and C5.** Their examples, the same steps on each board's own port and LED, and the two lines of
   free memory written down, alone and with Wi-Fi: what Bluetooth LE takes on each chip.

## Inside: one core, small radio layers

For contributors. `src/ChipSharp.Runtime.Shared/chipsharp_ble.c` is the core every target with a radio will run: the
GATT table, the values and the phone's writes, the subscriptions, BleSerial's buffer, the advertising data and the
runtime's messages, in static memory (no heap). Under it each runtime has a small radio layer, its "port": on the PC
`src/ChipSharp.Runtime.Windows/chipsharp_ble_windows.c`, the stand-in above; on the nRF52840
`src/ChipSharp.Runtime.Nrf52840/nrf52840_ble.c`, over the SoftDevice S140 6.1.1 (every function of the port since
step 4; [The nRF52840 peripheral](#the-nrf52840-peripheral) says how each maps); on the ESP32-S3 and the ESP32
`src/ChipSharp.Runtime.EspIdf/espidf_ble.c`, over ESP-IDF's NimBLE (step 7; [The ESP32-S3 and the
ESP32](#the-esp32-s3-and-the-esp32-esp-idfs-nimble)), built by ESP-IDF's GCC while esp-clang compiles the core with the
program. The core's first comment describes the port, and how the SoftDevice and ESP-IDF's NimBLE map to it:

| The port gives the core | What it does |
|---|---|
| `begin`, `poll` | gets ready at the program's first call; takes in what happened at each call that asks without waiting |
| `service`, `characteristic` | receives the GATT table when the radio starts as a peripheral |
| `advertise` | advertises the bytes the core built, connectable or as a beacon (again by itself after a disconnect) |
| `value`, `notify`, `flush` | the value a phone reads; a notification; waits until the notifications are out |
| `stop` | radio off |
| `lock`, `unlock` | a critical section around the core's state, which the radio's events change from their own context |

| The core gives the port | When |
|---|---|
| `connected`, `disconnected` | a phone came, went |
| `subscribed(index, on)` | it turned a characteristic's notifications on or off |
| `written(index, bytes)` | it wrote a value (to RX: bytes for `BleSerial.Read`) |
| `value(index)`, `uuid(index)` | what a phone reads now; a characteristic's UUID |

The Nordic UART Service is Nordic's own: service 6E400001-B5A3-F393-E0A9-E50E24DCCA9E, RX 6E400002-... (the phone
writes it, with or without a response), TX 6E400003-... (the chip notifies it) (nRF Connect SDK, "Nordic UART Service
(NUS)").
