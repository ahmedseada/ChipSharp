# ESP-NOW

```csharp
EspNow.Start();                                          // the radio up for ESP-NOW, on the station's channel (1 when not joined)
Console.WriteLine(EspNow.Address);                       // this chip's MAC, e.g. 24:0a:c4:12:34:56, to give the other board

MacAddress.TryParse("24:0a:c4:12:34:57", out var peer);
EspNow.Send(peer, "hello"u8);                            // true once the peer's radio acknowledged it

Span<byte> message = stackalloc byte[250];
var count = EspNow.Receive(message, out var from);       // the oldest message that came; 0 when none waits
```

ESP-NOW is Espressif's own protocol: short messages, up to 250 bytes, straight from one ESP32 to another by MAC
address, with no network to join and no router.

**Where it runs**: the ESP32-S3 and ESP32 boards, `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam`,
through ESP-IDF ([On the ESP32-S3 and ESP32](#on-the-esp32-s3-and-esp32)): **built, not yet tried on a real board**, so no
message has gone between two boards with ChipSharp yet. On the PC (`-t host`, `host-c` and `host-vm`, built on Windows) it
is a stand-in: nothing is on the air, a script plays the other boards, and a trace says what the program sent ([On the
PC](#on-the-pc)). The example is [`examples/esp32s3-espnow-pair`](../../examples/esp32s3-espnow-pair/README.md).

## Not encrypted, not authenticated

**Anyone in reach can read every message, send some, and send them with another device's address.** ChipSharp's messages
are open: they are not encrypted, and nothing proves who sent one. `from` is what the message says, so a list of allowed
addresses keeps nobody out, and an acknowledgement proves no more. Therefore:

- Do not let a message control anything that can do harm: a door, a lock, a heater, a motor, a pump.
- Send nothing that must stay private.
- Check a message before you use it: its length first, then its contents. Any bytes may come.
- Someone can fill the queue, or make a program that answers everybody use up its 20 addresses.

ESP-NOW itself can encrypt what goes to a peer (ESP-IDF's guide, "Security"); that is a later step here.

## The members

| Member | What it does | In an interrupt handler |
|---|---|---|
| `EspNow.Start(channel = 0)` | Brings the radio up for ESP-NOW on the channel (1 to 13; 0: the station's while it is joined, else 1): `true` once it is. Again changes the channel; the messages waiting stay | no: it waits for the radio |
| `EspNow.Stop()` | Stops ESP-NOW: nothing more is sent or received, the messages waiting are dropped and the addresses sent to forgotten; the station stays as it is. Nothing when it is not started | no: it waits for the radio |
| `EspNow.Send(peer, data, timeoutMilliseconds = 100)` | Sends 1 to 250 bytes to the peer and waits at most the timeout for its radio's acknowledgement: `true` once it came. To `MacAddress.Broadcast` (every ESP32 in reach on the channel) it is `true` when sent, as nobody acknowledges a broadcast | no: it waits for the acknowledgement |
| `EspNow.Receive(buffer, out from)` | The oldest message that came, cut to the buffer (the rest dropped), with its sender: its length; 0 when none waits. It does not wait | yes |
| `EspNow.Available` | How many messages wait, at most 8 | yes |
| `EspNow.Address` | This chip's own MAC address, the station's, which a peer sends to. It needs no `Start` | yes |

- **The queue holds 8 messages.** One that comes while it is full is dropped, and nothing says so: read often, and let
  the other side send again what matters.
- **A buffer smaller than the message** gets its first bytes, and the rest is gone. An empty buffer drops the message
  and gives 0. A buffer of 250 bytes takes any message.
- **Main and a handler may both read.** Each message goes to one of them, with its own `from`: the ESP32s keep the sender of
  `Main`'s last message and of the handlers' apart. (The PC has no interrupt handlers.)
- **Acknowledged is not read.** The peer's radio took the message; its program may still drop it (a full queue). If that
  matters, have the peer send an answer, as ESP-IDF's guide says too ("Send ESP-NOW Data").
- **20 addresses.** From `Start` to `Stop` a program sends to at most 20 different addresses, the broadcast address
  among them (ESP-IDF's `ESP_NOW_MAX_TOTAL_PEER_NUM`). A `Send` to one more is `false` and sends nothing; `Stop` and
  `Start` begin again with none. Receiving has no such limit.
- **The channel.** The radio has one at a time, and both boards must be on the same one. While the station is joined
  (`Wifi.Connect`), ESP-NOW uses its channel; else, while the [access point](wifi-access-point.md) is started, the access
  point's; else the one `Start` asked for. After a `Wifi.Connect`, joined or not, and after the
  access point has stopped, call `Start` again to choose.

**Mistakes that stop the program**, with the message .NET's exception would have: a channel outside 0 to 13 and a
timeout of 0 or less (`ArgumentOutOfRangeException`), a message of no bytes or more than 250 (`ArgumentException`), and
a `Send` before `Start`:

```
Unhandled exception. System.InvalidOperationException: EspNow.Send needs ESP-NOW started: call EspNow.Start first.
```

`chipsharp check` refuses the members that wait in what an interrupt handler runs:

```
an interrupt handler cannot wait for ESP-NOW (EspNow.Start, EspNow.Stop, EspNow.Send): 3 places in Handlers.Tick() (IL_0014, IL_002c and IL_0032). Start and Stop wait for the radio, and Send for the peer's acknowledgement, up to its timeout, and the radio's events cannot come while a handler runs: set a static volatile field in the handler and call them in Main. EspNow.Receive, Available and Address do not wait, and a handler may call them.
```

Not in it: encryption, ESP-NOW version 2's longer messages, and the radio's events as interrupts.

## MacAddress

`MacAddress` is six bytes: `new MacAddress(36, 10, 196, 18, 52, 86)` is 24:0a:c4:12:34:56. `Console.WriteLine(mac)` and
`$"{mac}"` print it in lower case, as ESP-IDF prints one, with no heap; `MacAddress.TryParse` reads six pairs of hex
digits, either case, between colons or between hyphens; `MacAddress.Broadcast` is ff:ff:ff:ff:ff:ff; `==` and `!=`
compare two. It works on .NET too, and on any chip: `chipsharp check` refuses it nowhere.

## On the ESP32-S3 and ESP32

On `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam` a program that uses `EspNow` is built as an ESP-IDF
app, as one that uses `Wifi` is ([ESP-IDF builds](../targets/esp-idf.md#the-access-point-and-esp-now));
`chipsharp setup -t esp32s3-devkitc --with-wifi` installs what it needs once. It is ESP-IDF's ESP-NOW on the station's
interface, beside `Wifi` and `WifiAccessPoint` in any order, and it needs no network and no IP stack: a program with `EspNow`
alone has neither.

- **`Send` waits for its own answer.** The radio says what became of each message, and a message goes out only after the
  one before it was answered for. So when a `Send` gave up early (a timeout of a few milliseconds), the next one first
  waits for that answer, inside its own timeout, and is `false` without sending when it does not come. An answer that never
  comes is taken for lost after 2 seconds: ESP-NOW is started again by itself, and the next message goes.
- **`false` may come before the timeout**: the radio itself says that nobody took the message, after its own tries (ESP-IDF's
  guide, "Send ESP-NOW Data").
- **Longer messages are dropped.** An ESP-NOW version 2 device may send up to 1,470 bytes: one above 250 does not come.
- **Channels 12 and 13 do not start** (`false`): ESP-IDF's default country has 1 to 11.
- **`Start` takes a while** the first time, as the radio calibrates itself, and waits at most about 10 seconds for it. A
  `Start` that fails says the step in ESP-IDF's log and takes back what it did. `Stop` gives the radio's memory back when
  nothing else uses it.
- **`Address`** is the chip's own, from its eFuse. It works before `Start`.
- **`Interrupts.Off`** holds off what `Start`, `Stop` and `Send` wait for, so a call between `Interrupts.Off` and
  `Interrupts.Restore` stops the program: `EspNow.Send waits for the radio, which it cannot do while Interrupts.Off holds
  the interrupts off: call it after Interrupts.Restore.`
- **ADC2's pins** are the radio's in such a program, as with `Wifi`: `chipsharp check` names them.
- **With Bluetooth LE** in the same program, the two share the radio in time (ESP-IDF's coexistence). Its guide supports
  receiving ESP-NOW then only in station mode, so not while the access point is started.

**In QEMU** there is no radio: on its ESP32-S3 `Start` is `false` after 10 seconds, with a warning that says so, and the
program goes on; on its ESP32 ESP-IDF itself stops the chip at once, as for `Wifi` (`assert failed: esp_phy_enable`).

**Not yet tried on a real board**: two boards hearing each other, their reach, the station or the access point beside it.
The example's README is the checklist.

## On the PC

`-t host` (and `host-c`, `host-vm`), built on Windows, has `EspNow` as a stand-in (`"espNow": true` in `host.json`;
`src/ChipSharp.Runtime.Windows/chipsharp_espnow_windows.c`), made as the [Bluetooth LE
one](ble.md#step-2-the-phones-script-and-the-trace): the other boards are peers that a script plays, and a trace file
says what the program sent and what they did. It shows that a program's own logic works. It shows nothing of a radio: no
range, no lost messages, no other traffic.

- **Two environment variables**, read at the program's first call of a member of `EspNow`: `CHIPSHARP_ESPNOW_SCRIPT`
  names the peers' script, `CHIPSHARP_ESPNOW_TRACE` the trace file, made anew each run (what was in that file is gone).
  Without a script there are no peers: no message comes, a broadcast is sent, and every other `Send` is `false`. Without
  a trace nothing is written anywhere. The trace cannot be the script: the program stops before it touches the file.
- **The clock is the stand-in's own**, in milliseconds from 0. Each call of `Receive`, `Available` and `Send` moves it 1
  ms on, then lets the peers take the steps whose time has come, then does its work. A `Send` that nobody acknowledges
  waits its whole timeout, so it moves the clock that much further, and what the script has in that time happens.
  Nothing else moves it, not `Timing`'s delays either, and no real time passes. So a program and its script give the
  same trace however busy the PC is.
- **The script** has one step a line, `<ms> <step> [arguments]`, the times from 1, each at least the one before; an
  empty line, or one that starts with `#`, is skipped. Addresses are written as `MacAddress.TryParse` reads them, bytes
  as two hex digits, any case:

  | Step | What happens |
  |---|---|
  | `acknowledge <mac>` | that peer acknowledges what the program sends it from then on (at most 64 peers at a time) |
  | `ignore <mac>` | it does not any more: switched off, out of reach, or on another channel. So is every peer the script has not named |
  | `message <mac> <bytes>` | a message of 1 to 250 bytes comes from it, whether it acknowledges or not |
  | `end` | the program ends there, exit code 0, as when its `Main` returns (programs that listen loop forever) |

- **The trace** has one line for each event, `<ms> <event>`, written as it happens: `start channel <n>` (0: the
  station's), `stop`, `send <mac> <bytes>`, `end`, and `peer ...` for each step of a peer. A `send` that was not
  acknowledged says `not acknowledged` at its end, one to a 21st address `refused (20 peers)`; a peer's message that was
  lost says `dropped (queue full)` or `dropped (not started)`.
- **`EspNow.Address`** is 02:00:00:00:00:01, a locally administered address, no real device's.
- **When the script is wrong**, the program stops at its first call, before it does anything and before the trace is
  made: a line that is not a step gives a `FormatException` with its number, the line and the reason; a script or trace
  file that cannot be opened, or a script of more than a megabyte, an `IOException` that names it.

  ```
  Unhandled exception. System.FormatException: Line 3 of the ESP-NOW peers' script (CHIPSHARP_ESPNOW_SCRIPT), "7 stop", is not a step: there is no step "stop" (the steps are acknowledge, ignore, message and end).
  Unhandled exception. System.IO.IOException: The ESP-NOW trace (CHIPSHARP_ESPNOW_TRACE), 'same.txt', cannot be written (its folder must be there, and it cannot be the script).
  ```

This program answers each message:

```csharp
EspNow.Start(channel: 6);
Span<byte> message = stackalloc byte[250];
while (true)
{
    var count = EspNow.Receive(message, out var from);
    if (count > 0)
    {
        Console.WriteLine($"{count} bytes from {from}");
        Console.WriteLine(EspNow.Send(from, "pong"u8) ? "acknowledged" : "nobody there");
    }
}
```

With this script, `peers.txt`:

```
# one peer answers, the other has gone
10 acknowledge 24:0a:c4:12:34:57
20 message 24:0a:c4:12:34:57 70 69 6E 67
30 message 24:0a:c4:12:34:58 70 69 6E 67
200 end
```

run as

```
set CHIPSHARP_ESPNOW_SCRIPT=peers.txt
set CHIPSHARP_ESPNOW_TRACE=trace.txt
chipsharp build bin\Release\net10.0\Pong.dll -t host
chipsharp-output\host\Pong.exe
```

it prints

```
4 bytes from 24:0a:c4:12:34:57
acknowledged
4 bytes from 24:0a:c4:12:34:58
nobody there
```

and leaves this trace:

```
0 start channel 6
10 peer acknowledge 24:0a:c4:12:34:57
20 peer message 24:0a:c4:12:34:57 70 69 6E 67
21 send 24:0a:c4:12:34:57 70 6F 6E 67
30 peer message 24:0a:c4:12:34:58 70 69 6E 67
31 send 24:0a:c4:12:34:58 70 6F 6E 67 not acknowledged
200 end
```

**On Linux** (`chipsharp` running there, whose `host` is a Linux program: [On Linux](../tools/setup.md#on-linux)) the
stand-in is not there yet, and `chipsharp check` says so:

```
ChipSharp.Hardware.EspNow runs on the PC under Windows so far, and this build of the target 'host' is a Linux program: ...
```

## Where it does not run yet

`chipsharp check` refuses `EspNow` on every target without `"espNow"` whose ESP-IDF build has none either, with what it
lacks (`MacAddress` alone is no problem anywhere):

```
ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target 'uno' has none: 3 places in the top-level statements (IL_0001, IL_0030 and IL_0062). ESP-NOW is Espressif's own protocol, for its own chips' radios, and an ESP-AT modem does not offer it. ESP-NOW runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32s3-n16r8, -t esp32-devkitc, -t esp32-cam), where a program that uses EspNow is built with ESP-IDF. The PC (-t host) has a stand-in of it, whose peers a script plays (docs/hardware/esp-now.md).
ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target 'esp32c3-supermini' has one (the chip's own 2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive yet: ... Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's radios. ...
```

## What is coming

1. The first messages between two real boards.
2. Later: encryption, and the ESP32-C3, C5 and C6 with their Wi-Fi.
3. The stand-in in a Linux build.

ESP-IDF's guide is "ESP-NOW" in its v6.1.1 API reference
(<https://docs.espressif.com/projects/esp-idf/en/v6.1.1/esp32s3/api-reference/network/esp_now.html>); its limits are in
`components/esp_wifi/include/esp_now.h`.
