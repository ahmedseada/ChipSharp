# esp32c6-web-get

The networking example on the ESP32-C6 SuperMini: it joins your Wi-Fi network, then fetches a web page with `Net`'s sockets. It resolves the server's name, connects to its port 80, sends an HTTP/1.1 GET written by hand, reads the answer until the server closes, and prints the status line, the time each step took and how many bytes came. The same program as [esp32s3-web-get](../esp32s3-web-get/README.md).

A program that uses `Wifi` or `Net` is built as an **ESP-IDF app** by itself: Espressif's own framework runs the chip, its Wi-Fi driver and its lwIP stack, and the program runs in one of its tasks ([ESP-IDF builds](../../docs/targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5), [Networking](../../docs/hardware/net.md)). `Net`'s members were proven in Espressif's QEMU on this chip (`EspIdfRiscvQemuTests`: TCP and UDP against servers on the PC); this program itself has **not yet been tried on a real board**, and this page is the checklist for its first real fetch.

## Wiring

| Board | To |
|---|---|
| the USB-C port | the PC: the console and the flash |

The console is the board's one USB-C port, the chip's own USB Serial/JTAG controller (no USB-to-UART bridge, no driver: Windows has the driver built in).

## The first real fetch: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once** (skip it if the Wi-Fi example built here already):

```
chipsharp setup -t esp32c6-supermini --with-wifi
chipsharp setup -t esp32c6-supermini --with-wifi --check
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
chipsharp build bin\Release\net10.0\Esp32c6WebGet.dll -t esp32c6-supermini
```

The first build of a program that uses `Net` compiles ESP-IDF with lwIP's options for it and takes a few minutes; after that a build takes seconds. Its last lines say ESP-IDF, `wifi and net`, and the size:

```
esp32c6-supermini: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)
ESP-IDF app 913.4 KB of its 1536 KB partition (59.5%): code 685.9 KB and constants 115.8 KB in flash, internal RAM 151.8 KB of 441.5 KB (34.4%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22).

**4. Plug in the board and flash**:

```
chipsharp flash bin\Release\net10.0\Esp32c6WebGet.dll -t esp32c6-supermini
```

If it cannot connect: hold **BOOT**, press and release **RESET**, release **BOOT**, and flash again.

**5. Open a serial monitor and press RESET.** After the ROM's lines, the program:

```
ChipSharp on an ESP32-C6: a web page over Wi-Fi
Wifi.Connect: True after 2345 ms, address 192.168.1.42
Net.Resolve("example.com"): 104.20.23.154 after 2038 ms
Net.Connect: socket 0 to 104.20.23.154:80 after 120 ms
Status: HTTP/1.1 200 OK
Read 930 bytes in 86 ms; the last Read: -1 (Closed)
```

(your times and addresses: the form only, from the same program on the PC). `-1 (Closed)` is the end: the server closed the connection and every byte it sent was read.

**6. Send the whole log back**, with the build's two lines.

## If something goes wrong

The S3's table ([esp32s3-web-get](../esp32s3-web-get/README.md#if-something-goes-wrong)) holds here too; for `Wifi.Connect: False`, see [esp32c6-wifi](../esp32c6-wifi/README.md#if-something-goes-wrong).
