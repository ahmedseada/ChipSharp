# Wi-Fi access point

```csharp
if (WifiAccessPoint.Start("ChipSharp", "password123"))   // a network of the board's own; choose your own password
{
    Console.WriteLine(WifiAccessPoint.Address);          // 192.168.4.1 on an ESP32, 127.0.0.1 on the PC
    var listener = Net.Listen(80);                      // a phone that joined opens http://192.168.4.1/
}
```

**Where it runs**: the ESP32-S3 and ESP32 boards, `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam`,
through ESP-IDF ([On the ESP32-S3 and ESP32](#on-the-esp32-s3-and-esp32)): **built, not yet tried on a real board**, so no
phone has joined a ChipSharp board yet. On the PC (`-t host`, `host-c` and `host-vm`, built on Windows) it is a stand-in:
the arguments are checked and the program's servers run, but there is no network, and nobody can join ([On the
PC](#on-the-pc)). The example is [`examples/esp32s3-access-point`](../../examples/esp32s3-access-point/README.md).

**With an empty password the network is open to everyone.** `Start(name, "")` lets anyone in reach join and reach every
server the program runs, and what goes over it is not encrypted. Give it a password of 8 or more characters that is hard
to guess, unless an open network is what you want. The password in the examples is a placeholder: do not use it, and do
not commit your own. Whoever has the password can still use every page the program serves, over plain HTTP.

## The members

| Member | What it does | In an interrupt handler |
|---|---|---|
| `WifiAccessPoint.Start(network, password, channel = 1, maxStations = 4)` | Starts the access point: a network of that name, open with `""` or with a password (WPA2, and WPA3 on the ESP32s), on the channel, for at most that many stations at a time. `true` once it is up. Again stops it and starts it with the new settings, the stations dropped; `false` leaves it stopped | no: it waits for the radio |
| `WifiAccessPoint.Stop()` | Stops it: the stations that joined are dropped; the station of `Wifi` stays as it is. Nothing when it is not started | no: it waits for the radio |
| `WifiAccessPoint.IsStarted` | `true` from a `Start` that returned `true` until `Stop` | yes |
| `WifiAccessPoint.Address` | Its own address while started: 192.168.4.1 on an ESP32 (ESP-IDF's, which gives the stations the addresses after it), 127.0.0.1 on the PC's stand-in; `IpAddress.None` when not started | yes |
| `WifiAccessPoint.Stations` | How many stations (phones, laptops) have joined it now | yes |

**Mistakes that stop the program**, with the message .NET's exception would have:

| Argument | What it may be | Else |
|---|---|---|
| `network` | 1 to 32 bytes of UTF-8 | `ArgumentNullException` for null, `ArgumentException` |
| `password` | `""`, or 8 to 63 characters (WPA2's passphrase, ASCII) | `ArgumentNullException` for null, `ArgumentException` |
| `channel` | 1 to 13; on the ESP32s use 1 to 11 ([below](#on-the-esp32-s3-and-esp32)) | `ArgumentOutOfRangeException` |
| `maxStations` | 1 to 15 (ESP-IDF's most) | `ArgumentOutOfRangeException` |

`Net` works over the access point as over a network the station joined ([Networking](net.md)).

**With the station too.** `Wifi` (the station, which joins a network) and `WifiAccessPoint` are two sides of one radio,
and a program may use both: each starts and stops on its own, and each has its own address. The radio has one channel,
so once the station has joined, the access point is on that network's channel, whatever `Start` asked for: ESP-IDF's
guide says that the channel of the network the station is connected to "has higher priority over the ESP AP channel".
While the station looks for its network it listens on every channel in turn, so phones on the access point may lose it for
a moment. [ESP-NOW](esp-now.md) can run beside both, on their channel.

`chipsharp check` refuses the members that wait in what an interrupt handler runs:

```
an interrupt handler cannot wait for the Wi-Fi access point (WifiAccessPoint.Start, WifiAccessPoint.Stop): 2 places in Handlers.Tick() (IL_0043 and IL_0049). Start waits for the radio to come up as an access point and Stop until it is down, and the radio's events cannot come while a handler runs: set a static volatile field in the handler and call them in Main. WifiAccessPoint.IsStarted, Address and Stations do not wait, and a handler may read them.
```

Not in it: a hidden network, a list of the stations' addresses, and the radio's events as interrupts.

## Any Wi-Fi part: IWifiAccessPoint

`ChipSharp.Components.IWifiAccessPoint` has the five members as instance members, for code written once for any Wi-Fi
part (`where TRadio : struct, IWifiAccessPoint`); `WifiRadio`, the chip's own radio, is one (its members written as the
interface's own, so that `WifiRadio.Address` stays the station's).

## On the ESP32-S3 and ESP32

On `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam` a program that uses `WifiAccessPoint` is built as
an ESP-IDF app, as one that uses `Wifi` or `Net` is ([ESP-IDF builds](../targets/esp-idf.md#the-access-point-and-esp-now));
`chipsharp setup -t esp32s3-devkitc --with-wifi` installs what it needs once. It is ESP-IDF's SoftAP with its DHCP
server: the board is at 192.168.4.1, and the stations get the addresses after it.

- **Security**: a password of 8 to 63 characters makes a WPA2 and WPA3 network (each phone takes the better one it
  knows), never WPA or TKIP. Only `""` makes an open one. A password with a zero byte in it is refused (`Start` is
  `false`), as ESP-IDF would read only what stands before it.
- **Channels 12 and 13 do not start** (`false`): ESP-IDF's default country is its "world safe mode", which has 1 to 11.
  ChipSharp does not change the country.
- **`Start` takes a while** the first time, as the radio calibrates itself, and waits at most about 10 seconds for it. When
  a step fails, a warning in ESP-IDF's log names it (never the network's name or password), everything `Start` had done is
  taken back, and the station and ESP-NOW go on.
- **`Stop` gives the radio's memory back** when neither `Wifi` nor `EspNow` uses it. ESP-IDF's event task and its IP stack
  stay, some kilobytes.
- **`Interrupts.Off`** holds off what `Start` and `Stop` wait for, so a call between `Interrupts.Off` and
  `Interrupts.Restore` stops the program:

  ```
  Unhandled exception. System.InvalidOperationException: WifiAccessPoint.Start waits for the radio, which it cannot do while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.
  ```

- **`Net`** listens on every network the chip is on, so a server started before or after `WifiAccessPoint.Start` answers
  there. With the access point alone there is no DNS server: `Net.Resolve` of a name is `Failed`.
- **ADC2's pins** are the radio's in such a program, as with `Wifi`: `chipsharp check` names them.
- **With Bluetooth LE** in the same program, the two share the radio in time (ESP-IDF's coexistence). Its guide calls
  stations joining and staying on the access point then supported, but unstable.
- **Size**: see [ESP-IDF builds](../targets/esp-idf.md#the-access-point-and-esp-now).

**In QEMU** there is no radio. On its ESP32-S3 ESP-IDF's start never ends: `Start` is `false` after 10 seconds, with this
warning, and the program goes on. On its ESP32 ESP-IDF itself stops the chip at once, as for `Wifi` (`assert failed:
esp_phy_enable phy_init.c:294`).

```
W (12089) chipsharp_radio: esp_wifi_start has not ended in 10 s: the radio stays off until the chip restarts (QEMU has no radio, and never ends it)
```

**Not yet tried on a real board**: a phone joining, the page, the station beside it, the channel following the station's,
`Stop` and `Start` again. The example's README is the checklist.

## On the PC

`-t host` (and `host-c`, `host-vm`), built on Windows, has `WifiAccessPoint` as a stand-in (`"wifiAccessPoint": true` in
`host.json`; `src/ChipSharp.Runtime.Windows/chipsharp_access_point_windows.c`), so that a program that serves a page to
its own network runs and is tested on the PC. It makes no network and changes no setting of Windows:

- `Start` checks its arguments as a chip does, then is `true` at once; what they ask for is not used.
- `Address` is 127.0.0.1 while started, where the program's own servers are on the PC (`Net.Listen`: [On the
  PC](net.md#on-the-pc)): open `http://127.0.0.1:8080/` in the PC's browser for a program that listens on port 8080.
- `Stations` is 0: nobody can join.
- `Stop`, and `Start` again, work. The station does not notice: `Wifi` is the PC's own connection, `Wifi.Address` stays
  its address, and `Wifi.Disconnect` leaves the access point started.

This program serves one page on the PC, and is the same on a board (port 80 there):

```csharp
WifiAccessPoint.Start("ChipSharp", "password123");
var listener = Net.Listen(8080);
Console.WriteLine($"open http://{WifiAccessPoint.Address}:8080/");
Span<byte> request = stackalloc byte[512];
while (true)
{
    var client = Net.Accept(listener, timeoutMilliseconds: 1_000);
    if (client < 0)
    {
        continue;                                        // nobody yet
    }

    Net.Read(client, request, timeoutMilliseconds: 1_000);
    Net.Write(client, "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>ChipSharp</h1>"u8);
    Net.Close(client);
}
```

**On Linux** (`chipsharp` running there, whose `host` is a Linux program: [On Linux](../tools/setup.md#on-linux)) the
stand-in is not there yet, as `Net` is not, and `chipsharp check` says so:

```
ChipSharp.Hardware.WifiAccessPoint runs on the PC under Windows so far, and this build of the target 'host' is a Linux program: ...
```

## Where it does not run yet

`chipsharp check` refuses `WifiAccessPoint` on every target without `"wifiAccessPoint"` whose ESP-IDF build has none
either, with what it lacks:

```
ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target 'uno' has none: 2 places in the top-level statements (IL_000c and IL_0035). The access point runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32s3-n16r8, -t esp32-devkitc, -t esp32-cam), where a program that uses WifiAccessPoint is built with ESP-IDF, beside Wifi's station. The PC (-t host) has a stand-in of it, which checks the arguments, with the program's servers on the PC itself (docs/hardware/wifi-access-point.md).
ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target 'esp32c3-supermini' has a radio (the chip's own 2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive yet: ... Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's radios; the Pico W's CYW43439 later. ...
ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target 'd1-mini' has a radio (the chip's own 2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive: ... The access point runs on the ESP32-S3 and ESP32 boards ...
```

## What is coming

1. The first phone on a real board.
2. Later: the ESP32-C3, C5 and C6 with their Wi-Fi; an ESP-AT modem's access point (`AT+CWSAP`) behind
   `IWifiAccessPoint`.
3. The stand-in in a Linux build, with `Net`'s.

ESP-IDF's guide to the radio's modes is "Wi-Fi Driver" in its v6.1.1 API guides
(`docs/en/api-guides/wifi-driver/overview.rst`, "Wi-Fi Mode"; `WIFI_MODE_APSTA`'s row).
