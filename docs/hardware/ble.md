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

**What runs today: the PC (step 2).** The members below are in `ChipSharp.Hardware`, documented, and run on the PC
(`-t host`, and `host-c`) on a stand-in: the PC has no radio of its own, so a phone that a script plays connects,
reads, writes and subscribes, and a trace file says what the radio and the phone did
([On the PC](#step-2-the-phones-script-and-the-trace)). No chip runs them yet: `chipsharp check` refuses them on each
and says why, and it checks the constants you give them everywhere. What comes next is in
[What is coming](#what-is-coming).

## The members

| Member | What it does |
|---|---|
| `Ble.Advertise(name)` | Advertises the name every 100 ms as a beacon: phones in reach see it in a scan, none can connect. Again sends the new name |
| `Ble.Advertise(name, manufacturerData)` | The same with manufacturer-specific data: its first two bytes are the company's identifier, low byte first (0xFFFF, which the Bluetooth SIG keeps for tests, until you have one), then your own bytes. Name and data together at most 24 bytes |
| `Ble.Characteristic(service, uuid, access, maxLength = 20)` | Adds a characteristic before `Start`, in its service (made the first time a characteristic names it). Returns its number, 0 for the first, then 1, 2 ..., as `Uart` ports are numbers. `access` is `BleAccess.Read`, `Write` and `Notify`, combined with `\|` |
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

Every chip's file says `"ble": false`; the PC's says `"ble": true`. For this program:

```csharp
Ble.Advertise("ChipSharp temperature sensor");
var level = Ble.Characteristic("180F", "2A1G", BleAccess.Read | BleAccess.Notify, 64);
Ble.Start("ChipSharp");
Ble.Write(level, [42]);
```

`chipsharp check -t uno` says (each line is one rule, with its places and a hint):

```
ChipSharp.Hardware.Ble needs Bluetooth LE, and the target 'uno' has no Bluetooth radio: 4 places in the top-level statements (IL_0005, IL_0017, IL_0021 and IL_0031). No chip runs it yet. ChipSharp's Bluetooth LE runs on the PC today, a stand-in with a scripted phone (-t host); the nRF52840 through Nordic's SoftDevice S140 already on the SuperMini comes next, then the ESP32 family through ESP-IDF (docs/hardware/ble.md).
the Bluetooth LE name "ChipSharp temperature sensor" has 28 bytes of UTF-8, and an advertisement has room for 26: 1 place in the top-level statements (IL_0005). A name has 1 to 26 bytes of UTF-8: an advertisement holds 31, less 3 for its flags and 2 for the name's own header. A phone shows it in its scan; keep it short.
"2A1G" is not a Bluetooth LE UUID: 1 place in the top-level statements (IL_0017). Write a UUID as 4 hex digits for one the Bluetooth SIG assigns ("180F", the Battery Service), or as 32 in the form 8-4-4-4-12 for your own ("6E400001-B5A3-F393-E0A9-E50E24DCCA9E"; a new one from Guid.NewGuid() or uuidgen).
a characteristic's maxLength is 1 to 20 bytes, not 64: 1 place in the top-level statements (IL_0017). A value goes in one packet of the default MTU, 23 bytes, less the 3 of its header (a larger MTU comes later): split a longer value over several characteristics, or send it as bytes through BleSerial.
```

The name, UUID and maxLength rules hold on every target and in a check without one: `-t host` gives the last three
lines alone. The nRF52840, the ESP32,
ESP32-S3, ESP32-C3, ESP32-C5 and ESP32-C6 have a Bluetooth LE radio, and so does the Pico W's CYW43439; their files
name it (`"ble": { "radio": ... }`), so check says ChipSharp does not drive it yet (`-t esp32s3-devkitc`):

```
ChipSharp.Hardware.Ble needs Bluetooth LE, and the target 'esp32s3-devkitc' has a radio (the chip's own 2.4 GHz radio, Bluetooth 5 LE), but ChipSharp does not drive it yet: 4 places in the top-level statements (IL_0005, IL_0017, IL_0021 and IL_0031). ...
```

| Target | Its radio, as its file names it | Source |
|---|---|---|
| `nrf52840-supermini`, `nrf52840-supermini-usb` | the chip's own 2.4 GHz radio, Bluetooth 5 LE | nRF52840 Product Specification v1.11 ("Bluetooth 5, IEEE 802.15.4-2006, 2.4 GHz transceiver") |
| `esp32-devkitc`, `esp32-cam` | the chip's own 2.4 GHz radio, Bluetooth 4.2 LE and Classic | ESP32 datasheet; ESP-IDF v6.1.1 `soc_caps.h`: `SOC_BLE_SUPPORTED`, `SOC_BT_CLASSIC_SUPPORTED` |
| `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32c3-supermini`, `esp32c5-devkitc`, `esp32c5-mini`, `esp32c6-supermini` | the chip's own 2.4 GHz radio, Bluetooth 5 LE | each chip's datasheet ("Bluetooth 5 (LE)"); `soc_caps.h`: `SOC_BLE_SUPPORTED`, `SOC_BLE_50_SUPPORTED` |
| `pico-w` | the board's CYW43439, Bluetooth 5.2 | Raspberry Pi's Pico W datasheet |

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
a fake. `chipsharp check` refuses them where it refuses `Ble` and `BleSerial` (today: on every chip); on the PC
they run over its stand-in.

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
3. **The nRF52840 beacon**, through Nordic's SoftDevice S140 6.1.1, which the SuperMini's bootloader already keeps at
   0x1000-0x26000 (ChipSharp's programs start at 0x26000 and never write below it); then its GATT peripheral, then
   `BleSerial`, checked with a phone (nRF Connect, Serial Bluetooth Terminal).
4. **The ESP32 family**, through ESP-IDF's NimBLE host, in the same ESP-IDF build as Wi-Fi: the ESP32-S3 first, then
   the ESP32, then the C3, C6 and C5.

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

## Step 3: the nRF52840 beacon and its SoftDevice stand-in (planned)

Written before the code; the tests hold it to this (`tests/ChipSharp.Tests/Analysis/BleNrf52840CheckTests.cs`,
`Nrf52840/Nrf52840BleBuildTests.cs`, and `Renode/Nrf52840BleRenodeTests.cs`, whose first comment has the stand-in's
whole log format).

- **The target files.** The chip's `"ble"` gains `"roles": ["beacon"]` (what ChipSharp drives so far; "peripheral" and
  "serial" come in steps 4 and 6), `"softDeviceNeeded": "S140 6.1.1"` and `"ramStart"`, where a program that uses `Ble`
  has its RAM (below it is the SoftDevice's). The SuperMini's file says what its bootloader keeps,
  `"ble": { "softDevice": "S140 6.1.1" }`, as its `INFO_UF2.TXT` says `SoftDevice: S140 6.1.1`.
- **Check.** On `nrf52840-supermini`, `Ble.Advertise` and `Ble.Stop` pass; the rest of `Ble`, and `BleSerial`, get one
  line ("ChipSharp runs Bluetooth LE beacons on the target 'nrf52840-supermini' so far ..."). A target whose file has no
  SoftDevice, or another one, refuses them, naming S140 6.1.1. `nrf52840-supermini-usb` refuses them until its USB
  console runs beside the SoftDevice, pointing at `nrf52840-supermini`. Beside `Ble`, `Storage.Write`, `Storage.Erase`
  and `Adc.Temperature` are refused (the SoftDevice keeps the NVMC and TEMP; through its own calls later).
- **The BLE build**, switched by the program's use of `Ble`, as Wi-Fi switches to ESP-IDF: VTOR left at the MBR's table,
  the RAM from `"ramStart"`, the 32.768 kHz crystal as the low-frequency clock. A program without `Ble` is built byte
  for byte as before.
- **The start-up checks the SoftDevice** at 0x3000 (its information structure: magic 0x51B1E5DB, id 140, version
  6001001, end 0x26000) and, when it is not S140 6.1.1, says so in one line and stops before any SoftDevice call:
  "Bluetooth LE needs Nordic's SoftDevice S140 6.1.1 in the flash at 0x1000-0x26000, and this board has none there. ...".
  When `sd_ble_enable` wants more RAM, the console says the address it wants and which setting to change.
- **In Renode**, ChipSharp's own stand-in (no Nordic binary) sits below the program: an MBR that forwards the interrupts
  to the program's table, the information structure the test chooses, and an SVC handler that answers a beacon's calls
  as S140 6.1.1's headers say and writes one line for each into the run's events, e.g.
  `sd_ble_gap_adv_set_configure handle new non-connectable every 100 ms data 02 01 06 0A 09 43 68 69 70 53 68 61 72 70 at 0x20003124 -> NRF_SUCCESS, handle 0`.

## Inside: one core, small radio layers

For contributors. `src/ChipSharp.Runtime.Shared/chipsharp_ble.c` is the core every target with a radio will run: the
GATT table, the values and the phone's writes, the subscriptions, BleSerial's buffer, the advertising data and the
runtime's messages, in static memory (no heap). Under it each runtime has a small radio layer, its "port": on the PC
`src/ChipSharp.Runtime.Windows/chipsharp_ble_windows.c`, the stand-in above. The core's first comment describes the
port, and how the nRF52840's SoftDevice S140 (step 3) and ESP-IDF's NimBLE (step 7) map to it:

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
