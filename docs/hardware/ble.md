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

**What step 1 gives you today: the API and its check, on no target yet.** The members below are in
`ChipSharp.Hardware`, documented, and `chipsharp check` knows them: it refuses them on every target, says why, and
checks the constants you give them. No chip runs them yet, and neither does the PC. What comes next is in
[What is coming](#what-is-coming).

## The members

| Member | What it does |
|---|---|
| `Ble.Advertise(name)` | Advertises the name every 100 ms as a beacon: phones in reach see it in a scan, none can connect. Again sends the new name |
| `Ble.Advertise(name, manufacturerData)` | The same with manufacturer-specific data: its first two bytes are the company's identifier, low byte first (0xFFFF, which the Bluetooth SIG keeps for tests, until you have one), then your own bytes. Name and data together at most 24 bytes |
| `Ble.Characteristic(service, uuid, access, maxLength = 20)` | Adds a characteristic before `Start`, in its service (made the first time a characteristic names it). Returns its number, 0 for the first, then 1, 2 ..., as `Uart` ports are numbers. `access` is `BleAccess.Read`, `Write` and `Notify`, combined with `\|` |
| `Ble.Start(name)` | Builds the GATT table and advertises the name, connectable. One phone at a time: while one is connected the chip does not advertise; when it goes the chip advertises again on its own |
| `Ble.Stop()` | Stops advertising, drops the phone, turns the radio off. `Start` brings it up again, with the same table |
| `Ble.IsConnected` | True while a phone is connected |
| `Ble.Write(characteristic, value)` | Sets the value the phone reads, and sends it as a notification when the phone subscribed. It waits only while the radio's queue is full, as `ConsolePort.Write` waits for room |
| `Ble.Read(characteristic, buffer)` | Moves the oldest value the phone wrote, of those not read yet, into the buffer and returns its length: 0 when none waits. A few wait for each characteristic; when its queue is full the oldest goes. It never waits |
| `Ble.IsSubscribed(characteristic)` | True while the phone has that characteristic's notifications on |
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
interpreter cannot use it.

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

**Not in it:** the central role (scanning for other devices and connecting to them); pairing, bonding and encryption
(every characteristic is open to any phone in reach); more than one phone at a time; values of more than 20 bytes;
extended or periodic advertising and the Coded PHY; iBeacon and Eddystone (the manufacturer data carries a beacon's own
bytes); L2CAP channels, HID, mesh, updates over the air; the radio's power and sleep; the radio's events as interrupts.

## What check says today

Every target file says `"ble": false`, the PC's too. For this program:

```csharp
Ble.Advertise("ChipSharp temperature sensor");
var level = Ble.Characteristic("180F", "2A1G", BleAccess.Read | BleAccess.Notify, 64);
Ble.Start("ChipSharp");
Ble.Write(level, [42]);
```

`chipsharp check -t uno` says (each line is one rule, with its places and a hint):

```
ChipSharp.Hardware.Ble needs Bluetooth LE, and the target 'uno' has no Bluetooth radio: 4 places in the top-level statements (IL_0005, IL_0017, IL_0021 and IL_0031). No target runs it yet. ChipSharp's Bluetooth LE is its API and these checks today: a stand-in on the PC with a scripted phone comes next (-t host), then the nRF52840 through Nordic's SoftDevice S140 already on the SuperMini, then the ESP32 family through ESP-IDF (docs/hardware/ble.md).
the Bluetooth LE name "ChipSharp temperature sensor" has 28 bytes of UTF-8, and an advertisement has room for 26: 1 place in the top-level statements (IL_0005). A name has 1 to 26 bytes of UTF-8: an advertisement holds 31, less 3 for its flags and 2 for the name's own header. A phone shows it in its scan; keep it short.
"2A1G" is not a Bluetooth LE UUID: 1 place in the top-level statements (IL_0017). Write a UUID as 4 hex digits for one the Bluetooth SIG assigns ("180F", the Battery Service), or as 32 in the form 8-4-4-4-12 for your own ("6E400001-B5A3-F393-E0A9-E50E24DCCA9E"; a new one from Guid.NewGuid() or uuidgen).
a characteristic's maxLength is 1 to 20 bytes, not 64: 1 place in the top-level statements (IL_0017). A value goes in one packet of the default MTU, 23 bytes, less the 3 of its header (a larger MTU comes later): split a longer value over several characteristics, or send it as bytes through BleSerial.
```

The name, UUID and maxLength rules hold on every target and in a check without one. The nRF52840, the ESP32,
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
a fake. `chipsharp check` refuses them where it refuses `Ble` and `BleSerial` (today: everywhere).

**Modules to come, behind the same interfaces** (none is written yet):

- The serial Bluetooth modules on a UART, as `ISerialPort`s: HM-10 and JDY-08 (Bluetooth LE) and HC-05 and HC-06
  (classic Bluetooth). They carry bytes and a name only; a module's own settings (its name, its PIN) are AT commands
  over the UART before the link is used.
- ESP-AT's Bluetooth LE commands (an ESP32 with Espressif's AT firmware on a serial port), as an `IBlePeripheral`.
- Cheap modules have one fixed service of their own, so they offer none of the program's characteristics: a part that
  cannot add them will say so, refused by check where the call is a constant, or not offered at all.

## What is coming

Each step small, with its own proof (from the Bluetooth LE study of 2026-12-20):

1. **The API and its check** (this step): the members above, `"ble"` in every target file, the check's rules, the
   hardware contract's entries for the runtime (native code only), the interfaces in `ChipSharp.Components`.
2. **A stand-in on the PC** (`-t host`, `"ble": true`): the runtime's shared core and a "phone" scripted by a file,
   every advertisement, notification and value change written to a trace that tests read.
3. **The nRF52840 beacon**, through Nordic's SoftDevice S140 6.1.1, which the SuperMini's bootloader already keeps at
   0x1000-0x26000 (ChipSharp's programs start at 0x26000 and never write below it); then its GATT peripheral, then
   `BleSerial`, checked with a phone (nRF Connect, Serial Bluetooth Terminal).
4. **The ESP32 family**, through ESP-IDF's NimBLE host, in the same ESP-IDF build as Wi-Fi: the ESP32-S3 first, then
   the ESP32, then the C3, C6 and C5.

### Step 2: the phone's script and the trace

Written before the stand-in, for the tests that hold it to them (`tests/ChipSharp.Tests/Library/BleHostTests.cs`; its
first comment has every step, event and rule):

- `CHIPSHARP_BLE_SCRIPT` names the phone's script, `CHIPSHARP_BLE_TRACE` the trace file the stand-in writes. Without a
  script there is no phone: `Ble.Start` advertises to nobody and `Ble.IsConnected` stays false.
- **The clock is the stand-in's own.** Each call that asks without waiting (`Ble.IsConnected`, `Read`, `IsSubscribed`;
  `BleSerial.Read`, `ReadByte`, `Available`, `Connected`) moves it 1 ms on, and nothing else does, so a program and its
  script give the same trace however busy the PC is.
- **The script** has one step a line, at its millisecond: `connect` (it waits until the chip advertises connectable),
  `disconnect`, `subscribe <uuid>`, `unsubscribe <uuid>`, `write <uuid> <bytes>`, `read <uuid>`, and `end`, which ends
  a program that loops forever. A step the phone cannot take (a write to a characteristic without `BleAccess.Write`, or
  longer than its maxLength) is refused, and the trace says why.
- **The trace** has one line for each event, at its millisecond: the GATT table, each advertisement with its bytes,
  the program's values and notifications, and the phone's steps.

The echo example above, with this script:

```
100 connect
150 subscribe 6E400003-B5A3-F393-E0A9-E50E24DCCA9E
200 write 6E400002-B5A3-F393-E0A9-E50E24DCCA9E 68 69 0D 0A
400 end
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

`chipsharp setup` needs nothing new for this step.
