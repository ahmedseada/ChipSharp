# esp32c5-web-get

The networking example on the ESP32-C5-DevKitC-1: it joins your Wi-Fi network, then fetches a web page with `Net`'s sockets. It resolves the server's name, connects to its port 80, sends an HTTP/1.1 GET written by hand, reads the answer until the server closes, and prints the status line, the time each step took and how many bytes came. The same program as [esp32s3-web-get](../esp32s3-web-get/README.md).

A program that uses `Wifi` or `Net` is built as an **ESP-IDF app** by itself: Espressif's own framework runs the chip, its Wi-Fi driver and its lwIP stack, and the program runs in one of its tasks ([ESP-IDF builds](../../docs/targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5), [Networking](../../docs/hardware/net.md)). `Net`'s members were proven in Espressif's QEMU on this chip (`EspIdfRiscvQemuTests`: TCP and UDP against servers on the PC); this program itself has **not yet been tried on a real board**, and this page is the checklist for its first real fetch.

## Wiring

| Board | To |
|---|---|
| a USB-C port | the PC: the console and the flash |

The console is either USB-C port: **USB Type-C to UART Port** (the board's bridge on UART0, at 115200 baud) or **ESP32-C5 USB Type-C Port** (the chip's own USB Serial/JTAG).

## The first real fetch: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once** (skip it if the Wi-Fi example built here already):

```
chipsharp setup -t esp32c5-devkitc --with-wifi
chipsharp setup -t esp32c5-devkitc --with-wifi --check
```

**2. Put your network into the program.** Open `Program.cs` and fill in the two constants at the top:

```csharp
const string Network = "your-network-name";   // the network's name (SSID): 2.4 or 5 GHz, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network
```

**Fill them in on your own PC only and never commit them**: whatever is committed ends up on GitHub for anyone to read.
`git diff` shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the placeholders back.

**3. Build.** In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5WebGet.dll -t esp32c5-devkitc
```

The first build of a program that uses `Net` compiles ESP-IDF with lwIP's options for it and takes a few minutes; after that a build takes seconds. Its last lines say ESP-IDF, `wifi and net`, and the size:

```
esp32c5-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)
ESP-IDF app 916.3 KB of its 1536 KB partition (59.7%): code 699.8 KB and constants 115.6 KB in flash, internal RAM 143.7 KB of 313.4 KB (45.9%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22).

**4. Plug in the board and flash**:

```
chipsharp flash bin\Release\net10.0\Esp32c5WebGet.dll -t esp32c5-devkitc
```

If it cannot connect: hold **BOOT**, press and release **RESET**, release **BOOT**, and flash again.

**5. Open a serial monitor and press RESET.** After the ROM's lines, the program:

```
ChipSharp on an ESP32-C5: a web page over Wi-Fi
Wifi.Connect: True after 2345 ms, address 192.168.1.42
Net.Resolve("example.com"): 104.20.23.154 after 2038 ms
Net.Connect: socket 0 to 104.20.23.154:80 after 120 ms
Status: HTTP/1.1 200 OK
Read 930 bytes in 86 ms; the last Read: -1 (Closed)
```

(your times and addresses: the form only, from the same program on the PC). `-1 (Closed)` is the end: the server closed the connection and every byte it sent was read.

**6. Send the whole log back**, with the build's two lines.

## If something goes wrong

The S3's table ([esp32s3-web-get](../esp32s3-web-get/README.md#if-something-goes-wrong)) holds here too; for `Wifi.Connect: False`, see [esp32c5-wifi](../esp32c5-wifi/README.md#if-something-goes-wrong).

## On the ESP32-C5 Mini

The same program runs on the ESP32-C5 Mini (`esp32c5-mini`, [its section](../../docs/targets/esp32c5.md#the-esp32-c5-mini-esp32c5-mini)): nothing to wire; the console is its one USB-C port, the chip's USB Serial/JTAG. The checklist above holds, with `-t esp32c5-mini` in its commands:

```
chipsharp setup -t esp32c5-mini --with-wifi
chipsharp setup -t esp32c5-mini --with-wifi --check
chipsharp build bin\Release\net10.0\Esp32c5WebGet.dll -t esp32c5-mini
chipsharp flash bin\Release\net10.0\Esp32c5WebGet.dll -t esp32c5-mini
```

`build` must say `esp32c5-mini: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)`. The Mini's size line is **to be measured**: this build has not been run yet, so send its two lines back with the log (it should be within a few KB of the DevKitC-1's above; the app's partition is the same 1.5 MB in the Mini's 4 MB). `flash` writes the same three files with ChipSharp's own flasher through the Mini's one USB-C port; if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again (then press **RST** to run).
