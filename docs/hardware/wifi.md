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
(`new IpAddress(192, 168, 1, 42)`, whose `Value` is `0xC0A8012A`): `Console.WriteLine(address)`, `$"{address}"` and
`Console.WriteLine("{0,16}", address)` print its dotted form with no heap, in an interrupt handler too, `ToString()`
makes it a string, `TryFormat` writes it into a span (an LCD's line).
A program that never uses `Wifi` links none of it.

## Where it runs

**The PC** (`"wifi": true` in `host.json`). There `Wifi` is the PC's own network
connection, so a program that uses it runs and is tested on the PC. `Connect` joins nothing and ignores the name and
password (it checks them as a chip would): it is `true` as soon as the PC has a working connection, a network adapter
that is up with an IPv4 address and a default gateway, looked for every quarter of a second until the timeout.
`Address` is the PC's primary IPv4 address, that of such an adapter with the lowest metric (the one Windows routes
through), from Windows' `GetAdaptersAddresses` (iphlpapi.dll, which only a program that uses `Wifi` imports).
`IsConnected` and `Address` look at the PC's connection again each time; `Disconnect` makes the program forget it and
leaves the PC's network as it is.

**The ESP32-S3 boards** (`esp32s3-devkitc`, `esp32s3-n16r8` and every board of that chip). There is no board of its
own: `chipsharp build -t esp32s3-devkitc` builds a program that uses `Wifi` as an ESP-IDF app (ESP-IDF v6.1.1's Wi-Fi
driver, its lwIP and its DHCP client, with the chip's 2.4 GHz radio), and every other program as before, byte for byte.
The chip file's `"espIdf"` block says what such a build is (`targets/chip/esp32s3.json`;
[ESP-IDF builds](../targets/esp-idf.md)). What `Wifi` does there (`src/ChipSharp.Runtime.EspIdf/espidf_wifi.c`):

- `Connect` joins as a station and waits for the address from the network's DHCP server, at most the timeout (the
  first `Connect` starts the radio, inside that time). While it waits, a join that fails (a wrong password, a network
  not in reach yet) is tried again until the time runs out; then it is `false`, and the radio stops trying. A network
  with a password is joined with WPA2 or WPA3 (WPA2-PSK as the weakest it accepts); `""` joins an open network. The
  S3 joins 2.4 GHz networks only.
- The name and password stay in RAM: nothing of them is written to the flash. (ESP-IDF keeps the radio's calibration
  data in the flash's NVS partition, as it does by default.)
- `Disconnect` leaves and waits until the network says so; a connection lost is not joined again on its own.
- Why a join failed (ESP-IDF's reason code) is kept in the runtime for a later member; it is never printed.
- ESP-IDF's log on the console is at warnings and errors only, so the program's own text stands alone.

Such a program has the pins (and open drain, PulseIn), delays, the clock and `Stopwatch`, the timer and pin events,
`Interrupts.Off`, the console both ways (on UART0, the DevKitC-1's UART port), the heap and try/catch (wave 1), and the
serial ports with the uart event, `I2c` and `Spi`, as the freestanding build has them (wave 2, piece E1: [ESP-IDF
builds](../targets/esp-idf.md#serial-ports-i2c-and-spi-in-a-wi-fi-program)), `Pwm`, `Adc` with `Adc.Temperature`
(wave 2, piece E2a: [ESP-IDF builds](../targets/esp-idf.md#pwm-the-adc-and-the-dac-in-a-wi-fi-program)),
`PulseCounter`, `Bitstream` and `Ws2812Pin` (piece E2b: [ESP-IDF builds](../targets/esp-idf.md#pulse-counters-and-bit-streams-in-a-wi-fi-program)),
and `Storage` with the parts that keep data there (`Settings`, `StorageBlocks`: a partition of its own, which ends where
the freestanding build's area ends, so settings stay when `Wifi` comes into a program or goes), `ConsolePort`, and on the
boards with a PSRAM (`esp32s3-n16r8`, `esp32-cam`) the managed heap in the PSRAM, 8 MB or 4 MB less what ESP-IDF keeps
there (piece E3: [ESP-IDF builds](../targets/esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)).
`ExternalFlash` it does not have, as without `Wifi`: no ESP32 board has one (`Uart.Close` and `DetectBaud` the S3 has in
no build; `Dac` the S3 has in no build either). `chipsharp check` refuses each of these in the target's own words, as for
a program without `Wifi`.

ADC2's pins (GPIO 11 to 20 on the S3) are the radio's while Wi-Fi is on (the ESP32-S3 datasheet, 4.2.2.1 "SAR ADC":
ADC2's channels "cannot be used with Wi-Fi simultaneously"; ESP-IDF's ADC driver: "ADC2 is also used by Wi-Fi"), so a
program that uses `Wifi` reads ADC1's GPIO 1 to 10 only: `chipsharp check` refuses a constant pin of ADC2 at each
`Adc.Input` and `Adc.Read`,

```
Adc cannot read GPIO 12 in a program that uses Wifi on 'esp32s3-devkitc': GPIO 12 is one of ADC2's, and ADC2 is the
Wi-Fi radio's while Wi-Fi is on: 2 places in the top-level statements (IL_000c and IL_0013). The chip's datasheet says
ADC2's channels cannot be used while Wi-Fi is on, and ESP-IDF's ADC driver that "ADC2 is also used by Wi-Fi". Use one
of ADC1's pins instead: GPIO 1, 2, 3, 4, 5, 6, 7, 8, 9, 10.
```

and the runtime stops at a pin of ADC2 that is not a constant: `Unhandled exception. System.ArgumentException: GPIO 11
is one of ADC2's, which the Wi-Fi radio has while Wi-Fi is on: in a program that uses Wifi the ESP32-S3's analog inputs
are ADC1's, GPIO1 to GPIO10. (Parameter 'pin')`.

**The ESP32 boards** (`esp32-devkitc`, `esp32-cam` and every board of that chip; Wi-Fi wave 2, piece D1): the same,
through the ESP32's own `"espIdf"` block (`targets/chip/esp32.json`): the same runtime and Wi-Fi glue, ESP-IDF's target
`esp32`, its bootloader at `0x1000`, the program's task on the APP CPU (core 1), the serial ports (with `Uart.Close`
and `DetectBaud`, as its freestanding build), `I2c`, `Spi`, `PulseCounter`, `Bitstream` and `Ws2812Pin` (piece E2b:
[On the ESP32](../targets/esp-idf.md#on-the-esp32); the slowest I2C and SPI clocks there are 2442 and 153 Hz), `Pwm`,
`Adc` and the ESP32's `Dac` (GPIO 25 and 26; piece E2a), and the same things refused in such a program. ADC2's pins
(GPIO 0, 2, 4, 12-15 and 25-27) are refused while Wi-Fi is on, by `chipsharp check` as constants and by the runtime
otherwise; ADC1's GPIO 32-39 stay. What differs from the S3 is in
[ESP32](../targets/esp32.md#a-program-that-uses-wi-fi-the-esp-idf-build).

**The ESP32-C3, C6 and C5 boards** (`esp32c3-supermini`, `esp32c6-supermini`, `esp32c5-devkitc`, `esp32c5-mini`; Wi-Fi
wave 2, piece D2): the same, through each chip's own `"espIdf"` block, with the RISC-V chips' runtime (`espidf-riscv`)
and the same Wi-Fi glue: the program's task on the one core beside Wi-Fi, the CPU at 160 MHz, the C5's bootloader at
`0x2000`. The C3 and the C6 join 2.4 GHz networks; the C5 joins 2.4 and 5 GHz networks, both bands on. Such a program
has the serial port (UART0) with the uart event, `I2c`, `Spi`, `Pwm`, `Adc` with `Adc.Temperature`, `Bitstream` and
`Ws2812Pin`, the C6's `PulseCounter`, `Storage` and `ConsolePort`, as the freestanding builds have them; not `Uart`'s line
control or `Can`, which `chipsharp check` refuses there. None of the three has ADC2 in its freestanding build, so no pin
is the radio's. What differs from the S3 (the timer event on SYSTIMER's alarm 1, `Interrupts.Off` holding off Wi-Fi too
on one core, the C5 at 160 MHz) is in [ESP-IDF builds](../targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5);
the examples are [esp32c3-wifi](../../examples/esp32c3-wifi/README.md), [esp32c6-wifi](../../examples/esp32c6-wifi/README.md)
and [esp32c5-wifi](../../examples/esp32c5-wifi/README.md). Proven in QEMU's esp32c3, esp32c6 and esp32c5 machines over
their Ethernet card; the radio's own join is the owner's boards'.

How it is proven so far: without a board, in Espressif's QEMU, whose ESP32-S3 has no radio (its calibration never
ends) but an Ethernet MAC: the same file with QEMU's OpenCores MAC under it (a test board's `"network": "openeth"`)
joins QEMU's network and gets 10.0.2.15 from its DHCP server; `Disconnect` leaves it; a `Connect` while connected
leaves and joins again; a `Connect` whose time runs out is `false` after its time and the next one joins; with no
network card it is `false` at once. The radio's own join (WPA2, WPA3, a wrong password, an open network) comes with
the owner's board. The ESP32's runs the same in QEMU's esp32 machine (the same programs, the same 10.0.2.15), on both
boards.

**Not yet:** the Pico W's CYW43439 (on SPI beside the RP2040, through the CYW43 driver of the Pico SDK). Its file says
`"wifi": false` with the radio it has (`"wifi": { "radio": ... }`), and `chipsharp check` refuses `Wifi` there, saying
so: `ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'pico-w' has a radio (the board's CYW43439, 802.11n at 2.4
GHz), which ChipSharp does not drive yet`, then what is planned, the ESP32 boards that have it now, and the modem
below. A chip with no radio gets `ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'uno' has none`.

**The ESP8266** (`d1-mini`) has a radio too, which ChipSharp does not drive, and whether it will is not decided. Its file
says so (`"wifi": { "radio": ..., "planned": false }`), and check says `the target 'd1-mini' has a radio (the chip's own
2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive`, then where `Wifi` runs and what the modem below means on
that board, whose one full serial port is the console's ([its limits](../targets/esp8266.md#the-esp8266-limits)).

`Connect` and `Disconnect` wait, so an interrupt handler calls neither (check refuses it); `IsConnected` and `Address` it
may read, and print (`Console.WriteLine(Wifi.Address)` makes no object).

## Any Wi-Fi part: IWifi

Today a chip without a radio joins Wi-Fi through an ESP-AT module on a serial port:
[`EspAt`](../components/radio-parts.md#wi-fi-modem-esp-at) in `ChipSharp.Components` has the same `Connect`,
`IsConnected`, `Address` and `Disconnect`, so a program moves between a chip's own radio and the module with
`using Wifi = ChipSharp.Components.EspAt;`, the rest of it as it is.

For code written once for any Wi-Fi part, `ChipSharp.Components` has `IWifi`: these four members, signature for
signature, as instance members. Any Wi-Fi part can implement it: the chip's own radio today (`WifiRadio`, a struct with
nothing in it whose members are `Wifi`'s), an ESP-AT modem on any chip's UART (`EspAtCore<TPort>`, the modem's logic
over any `ISerialPort`), and later the Pico W's radio. Code that takes it as a type argument (`where TWifi : struct,
IWifi`) is compiled for the struct it gets, with no heap and no boxing, as the Bluetooth parts' `IBlePeripheral` and
`BleRadio` are ([radio parts](../components/radio-parts.md#wi-fi-one-interface-for-any-part-iwifi)):

```csharp
static bool Join<TWifi>(ref TWifi wifi) where TWifi : struct, IWifi
{
    if (!wifi.Connect("MyNetwork", "password"))
    {
        return false;
    }

    Console.WriteLine(wifi.Address);
    return true;
}

var radio = new WifiRadio();                                  // the chip's own radio (the PC, an ESP32-S3)
Join(ref radio);

Uart.Open(1, tx: 4, rx: 5, baud: 115200);
var modem = new EspAtCore<UartPort>(new UartPort(1));         // an ESP-AT modem on UART1, on any chip
if (modem.Open()) Join(ref modem);
```
