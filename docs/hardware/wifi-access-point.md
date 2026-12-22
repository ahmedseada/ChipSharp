# Wi-Fi access point

```csharp
if (WifiAccessPoint.Start("ChipSharp", "password123"))   // a network of the board's own
{
    Console.WriteLine(WifiAccessPoint.Address);          // 192.168.4.1
    var listener = Net.Listen(80);                      // a phone that joined opens http://192.168.4.1/
}
```

**What step 0 gives you today: the API and its check, on no target yet.** `WifiAccessPoint` is in
`ChipSharp.Hardware`, documented, and `chipsharp check` refuses it on every target and says why. What comes next is in
[What is coming](#what-is-coming).

## The members

| Member | What it does |
|---|---|
| `WifiAccessPoint.Start(network, password, channel = 1, maxStations = 4)` | Starts the access point: a network of that name, open with `""` or with a password (WPA2), on the channel, for at most that many stations at a time. `true` once it is up. Again starts it with the new settings |
| `WifiAccessPoint.Stop()` | Stops it: the stations that joined are dropped; the station of `Wifi` stays as it is |
| `WifiAccessPoint.IsStarted` | `true` from a `Start` that returned `true` until `Stop` |
| `WifiAccessPoint.Address` | Its own address while started: 192.168.4.1 on an ESP32 (ESP-IDF's, which gives the stations the addresses after it), 127.0.0.1 on the PC's stand-in; `IpAddress.None` when not started |
| `WifiAccessPoint.Stations` | How many stations (phones, laptops) have joined it now |

A network's name has 1 to 32 bytes of UTF-8; a password is `""` or 8 to 63 characters (WPA2's passphrase); a channel
is 1 to 13; stations are 1 to 15 (ESP-IDF's most). Anything else, or null, stops the program with an
`ArgumentException`'s message. `Net` works over the access point as over a network the station joined. With the
station joined too, the radio has one channel, and the access point's follows the station's network.

`Start` and `Stop` wait for the radio, so `chipsharp check` refuses them in what an interrupt handler runs;
`IsStarted`, `Address` and `Stations` do not wait, and a handler may read them.

`ChipSharp.Components.IWifiAccessPoint` has the five members as instance members, for code written once for any Wi-Fi
part (`where TRadio : struct, IWifiAccessPoint`); `WifiRadio`, the chip's own radio, is one (its members written as the
interface's own, so that `WifiRadio.Address` stays the station's).

## Where it runs

Nowhere yet: no target's file says `"wifiAccessPoint": true`.

```
ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target 'uno' has none: ...
ChipSharp.Hardware.WifiAccessPoint needs the radio as an access point, and ChipSharp has Wifi on the target 'esp32s3-devkitc' as a station only, not yet as an access point: ...
```

## What is coming

1. **The PC** (`-t host`): a stand-in that checks the arguments as a chip does; `Address` is 127.0.0.1, so the
   program's servers are reached on the PC itself, and `Stations` is 0.
2. **The ESP32-S3 and ESP32 boards**, through ESP-IDF, beside `Wifi`'s station (ESP-IDF's `WIFI_MODE_APSTA` when both
   are in use). QEMU cannot run the radio, so these are checked by building and on the board.
3. Later: an ESP-AT modem's access point (`AT+CWSAP`) behind `IWifiAccessPoint`.
