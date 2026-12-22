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
address, with no network to join and no router. Only the ESP32 family's radios speak it.

**What step 0 gives you today: the API and its check, on no target yet.** `EspNow` and `MacAddress` are in
`ChipSharp.Hardware`, documented, and `chipsharp check` refuses `EspNow` on every target and says why (`MacAddress`
alone is no problem anywhere). What comes next is in [What is coming](#what-is-coming).

## The members

| Member | What it does |
|---|---|
| `EspNow.Start(channel = 0)` | Brings the radio up for ESP-NOW on the channel (1 to 13; 0: the station's while it is joined, else 1): `true` once it is. Again changes the channel |
| `EspNow.Stop()` | Stops ESP-NOW: nothing more is sent or received, and the messages waiting are dropped; the station stays as it is |
| `EspNow.Send(peer, data, timeoutMilliseconds = 100)` | Sends 1 to 250 bytes to the peer and waits at most the timeout for its radio's acknowledgement: `true` once it came. To `MacAddress.Broadcast` (every ESP32 in reach on the channel) it is `true` when sent, as nobody acknowledges a broadcast |
| `EspNow.Receive(buffer, out from)` | The oldest message that came, cut to the buffer (the rest dropped), with its sender: its length; 0 when none waits. It does not wait |
| `EspNow.Available` | How many messages wait (a queue of 8; one that comes while it is full is dropped) |
| `EspNow.Address` | This chip's own MAC address, the station's, which a peer sends to |

A channel outside 0 to 13, a message of no bytes or more than 250, or a timeout of 0 or less stops the program with an
`ArgumentException`'s message. While the station is joined, ESP-NOW uses its channel: both boards must be on the same.
Not in it: encryption (every message is open to any ESP32 in reach), ESP-NOW version 2's longer messages, and the
radio's events as interrupts.

`MacAddress` is six bytes: `new MacAddress(36, 10, 196, 18, 52, 86)` is 24:0a:c4:12:34:56. `Console.WriteLine(mac)` and
`$"{mac}"` print it in lower case, as ESP-IDF prints one, with no heap; `MacAddress.TryParse` reads six pairs of hex
digits, either case, between colons or between hyphens; `MacAddress.Broadcast` is ff:ff:ff:ff:ff:ff; `==` and `!=`
compare two. It works on .NET too.

`Start`, `Stop` and `Send` wait for the radio, so `chipsharp check` refuses them in what an interrupt handler runs;
`Receive`, `Available` and `Address` do not wait, and a handler may call them.

## Where it runs

Nowhere yet: no target's file says `"espNow": true`.

```
ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target 'uno' has none: ...
ChipSharp.Hardware.EspNow needs the radio for ESP-NOW, and ChipSharp has Wifi on the target 'esp32s3-devkitc' but not ESP-NOW yet: ...
```

## What is coming

1. **The PC** (`-t host`): a stand-in whose peer a script plays (at a time, a message from a MAC; which sends it
   acknowledges), with a trace of what the program sent, as the Bluetooth LE stand-in has; `Address` is
   02:00:00:00:00:01, a locally administered address.
2. **The ESP32-S3 and ESP32 boards**, through ESP-IDF's ESP-NOW. QEMU cannot run the radio, so these are checked by
   building and on two boards.
