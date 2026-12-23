# esp32s3-web-get

The first networking example: the ESP32-S3-DevKitC-1 joins your Wi-Fi network, then fetches a web page with `Net`'s
sockets. It resolves the server's name, connects to its port 80, sends an HTTP/1.1 GET written by hand, reads the answer
until the server closes, and prints the status line, the time each step took and how many bytes came.

A program that uses `Wifi` or `Net` is built as an **ESP-IDF app** by itself: Espressif's own framework runs the chip,
its Wi-Fi driver and its lwIP stack, and the program runs in one of its tasks ([ESP-IDF builds](../../docs/targets/esp-idf.md),
[Networking](../../docs/hardware/net.md)). Nothing in the program or the command says so: `chipsharp build` sees the
calls and picks the build. The same program runs on the PC (`-t host`: Windows' own sockets, `Wifi` the PC's own
connection) and on an ESP32 board (`-t esp32-devkitc`). It was proven in Espressif's QEMU over its Ethernet card (below);
this page is the checklist for its **first real fetch**.

## Wiring

| Board | To |
|---|---|
| the Micro-USB port marked **UART** | the PC: the console, UART0 at 115200 baud (the board's CP2102N bridge) |

## The first real fetch: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once** (skip it if the Wi-Fi example built here already):

```
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

**2. Put your network into the program.** Open `Program.cs` and fill in the two constants at the top:

```csharp
const string Network = "your-network-name";   // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network
```

**Fill them in on your own PC only and never commit them**: whatever is committed ends up on GitHub for anyone to read.
`git diff` shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the placeholders back.

**3. Build.** In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-devkitc
```

The first build of a program that uses `Net` compiles ESP-IDF with lwIP's options for it and takes a minute or two;
after that a build takes seconds. Its last lines say ESP-IDF, `wifi and net`, and the size:

```
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)
ESP-IDF app 784.8 KB of its 1536 KB partition (51.1%): code 580.0 KB and constants 105.9 KB in flash, internal RAM 133.2 KB of 349.8 KB (38.1%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22; the Wi-Fi example alone is 764.4 KB). The ESP32-S3 N16R8 board builds it with `-t esp32s3-n16r8`.

**4. Plug in the UART port and flash**, with your board's COM port (Device Manager, "Ports (COM & LPT)"):

```
chipsharp flash bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-devkitc --port COM7
```

If it cannot connect: hold **BOOT**, press and release **RST**, release **BOOT**, and flash again.

**5. Open a serial monitor at 115200 baud and press RST.** After the ROM's lines, the program:

```
ChipSharp on an ESP32-S3: a web page over Wi-Fi
Wifi.Connect: True after 2345 ms, address 192.168.1.42
Net.Resolve("example.com"): 104.20.23.154 after 2038 ms
Net.Connect: socket 0 to 104.20.23.154:80 after 120 ms
Status: HTTP/1.1 200 OK
Read 930 bytes in 86 ms; the last Read: -1 (Closed)
```

(your times and addresses: the join's line shows the form, and the four after it are what the same program printed on
the PC, `-t host`, on 2026-12-22). `-1 (Closed)` is the end: the server closed the connection and every byte it sent
was read.

**6. Send the whole log back**, from the ROM's first line on, with the build's two lines.

## If something goes wrong

| What you see | What to check |
|---|---|
| `Wifi.Connect: False` | The Wi-Fi example's list ([esp32s3-wifi](../esp32s3-wifi/README.md#if-something-goes-wrong)): the name, the password, a 2.4 GHz network |
| `No address: NotFound` | The name (`Host`), and that the network gives a DNS server (a router does, by DHCP) |
| `No address: Timeout` | The router's DNS server did not answer in 10 s: a captive portal, a network without the internet |
| `Net.Connect: Timeout` or `Refused` | The server and its port; a network that lets no traffic out but its own |
| `Status:` with something other than `200 OK` | The server answered: a `301` or `302` sends you elsewhere, which this example does not follow |

## Without a board: QEMU

Espressif's QEMU has no radio, but it has an Ethernet card that ESP-IDF drives the same way; its network gives the
program `10.0.2.15`, and the PC is `10.0.2.2` from the program. A board file of that card's
(`{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "openeth" } }`) builds a program for it; there `Net` asks the
gateway's DNS server, the PC's own 127.0.0.1:53, where a test's stand-in answers. A run of `Net`'s members of
2026-12-22 against servers on the PC (a TCP echo, a UDP echo, a DNS stand-in, and the PC as a client of the program's
listener through QEMU's `hostfwd`), ESP-IDF's own lines left out:

```
before 0.0.0.0 NoNetwork
join True 10.0.2.15
name 10.0.2.2 None
missing 0.0.0.0 NotFound
connect 0 None 10.0.2.2:63182 True
read 5 ho None
read -1 Closed connected False
udp got 4 pg from 10.0.2.2 port True
accept 1 None 10.0.2.2
sockets 0 7 ninth -1 NoSocket
```

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) build the same program with their own target, which knows their 16 MB of flash and their 8 MB of PSRAM; the steps above are the same, with `-t esp32s3-n16r8` (the setup too: `chipsharp setup -t esp32s3-n16r8 --with-wifi`):

```
chipsharp build bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-n16r8 --port COM7
```

`build` says `esp32s3-n16r8: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)` and `ESP-IDF app 793.5 KB of its 1536 KB partition (51.7%): code 582.6 KB and constants 107.1 KB in flash, internal RAM 138.1 KB of 349.8 KB (39.5%) (the program's stack of 16 KB in it)` (measured 2026-12-23). The app's partition is the same 1536 KB, and the 16 MB leave Storage 14784 KB after it; ESP-IDF brings the PSRAM up as it starts. The console of an ESP-IDF build is UART0: on this board the USB-C port marked **COM** (a CH343P bridge, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there), where the DevKitC-1 has its port marked **UART**; `flash` writes the board through either port. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
