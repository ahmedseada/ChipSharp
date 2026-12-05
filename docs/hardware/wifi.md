# Wi-Fi

```csharp
if (Wifi.Connect("MyNetwork", "password"))   // joins, and waits for an address: at most 30 seconds
{
    Console.WriteLine(Wifi.Address);          // 192.168.1.42
}
```

| Member | What it does |
|---|---|
| `Wifi.Connect(network, password, timeoutMilliseconds = 30_000)` | Joins the network (`""` for an open one's password) and waits until it has an address from it, at most the timeout: `true` then; `false` when the time ran out first (no such network in reach, a wrong password, no address given), and then it is not connected and does not go on trying. A name of more than 32 bytes of UTF-8, a password of more than 64, null, or a timeout of 0 or less stops the program with an `ArgumentException`'s message |
| `Wifi.IsConnected` | `true` from a `Connect` that returned `true` until `Disconnect`, or until the connection is lost (it is not joined again on its own) |
| `Wifi.Address` | The address the network gave, an `IpAddress`; `0.0.0.0` (`IpAddress.None`) while not connected |
| `Wifi.Disconnect()` | Leaves the network |

Connect and address only: nothing sends or receives data over Wi-Fi yet. `IpAddress` is a struct of 4 bytes
(`new IpAddress(192, 168, 1, 42)`, whose `Value` is `0xC0A8012A`): `Console.WriteLine(address)` and `$"{address}"`
print its dotted form with no heap, `ToString()` makes it a string, `TryFormat` writes it into a span (an LCD's line).
A program that never uses `Wifi` links none of it.

**Where it runs: the PC only, today** (`"wifi": true` in `host.json`). There `Wifi` is the PC's own network
connection, so a program that uses it runs and is tested on the PC. `Connect` joins nothing and ignores the name and
password (it checks them as a chip would): it is `true` as soon as the PC has a working connection, a network adapter
that is up with an IPv4 address and a default gateway, looked for every quarter of a second until the timeout.
`Address` is the PC's primary IPv4 address, that of such an adapter with the lowest metric (the one Windows routes
through), from Windows' `GetAdaptersAddresses` (iphlpapi.dll, which only a program that uses `Wifi` imports).
`IsConnected` and `Address` look at the PC's connection again each time; `Disconnect` makes the program forget it and
leaves the PC's network as it is.

**Nothing joins a real Wi-Fi network from a chip yet.** Every chip's target file says `"wifi": false`, and
`chipsharp check` refuses `Wifi` there: `ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'uno' has none`. The
ESP32, the ESP32-S3, the ESP32-C5 and the Pico W have a radio (their files' `"wifi": { "radio": ... }`), which ChipSharp
does not drive yet, and check says so: `ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'esp32-devkitc' has a radio
(the chip's own 2.4 GHz radio, 802.11 b/g/n), but its radio is not supported yet`. Planned, behind the same four members:
the ESP32, the ESP32-S3 and the ESP32-C5 through ESP-IDF's Wi-Fi driver, the Pico W through the CYW43 driver of the
Pico SDK (its CYW43439 sits beside the RP2040, on SPI). Today a chip joins Wi-Fi through an ESP-AT module on a serial
port instead: [`EspAt`](../components/radio-parts.md#wi-fi-modem-esp-at) in `ChipSharp.Components` has the same `Connect`, `IsConnected`, `Address`
and `Disconnect`, so a program moves between a chip's own radio and the module with `using Wifi =
ChipSharp.Components.EspAt;`, the rest of it as it is.
