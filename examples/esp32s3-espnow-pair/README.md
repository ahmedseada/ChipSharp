# esp32s3-espnow-pair

Two ESP32 boards, **the same program on both**: each calls out until it hears the other, then sends it a count every
second over **ESP-NOW** and says whether the other's radio acknowledged it. No router, no network, no addresses to type:
each learns the other's from its first message.

A program that uses `EspNow` is built as an **ESP-IDF app** by itself ([ESP-IDF builds](../../docs/targets/esp-idf.md),
[ESP-NOW](../../docs/hardware/esp-now.md)). Espressif's QEMU has no radio, so this program has been built, not heard: this
page is the checklist for its **first two boards**. Any two of the four boards do: `-t esp32s3-devkitc`,
`-t esp32s3-n16r8`, `-t esp32-devkitc`, `-t esp32-cam`.

**The messages are neither encrypted nor authenticated**: anyone in reach can read them, and send one that says it is from
the other board. This program only prints, so a forged message does no harm. Keep it that way in yours: no message may
move a motor, open a door or switch a heater.

## Wiring

| Board | To |
|---|---|
| each board's port marked **UART** (the N16R8's **COM**) | the PC: the console, UART0 at 115200 baud |

## The first two boards: the checklist

**1. Install ESP-IDF, once** (skip it if the Wi-Fi example built here already):

```
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

**2. Build, and flash both**, in this folder, after `dotnet build -c Release` of the repository. The board's own name and
its COM port each time:

```
dotnet build -c Release
chipsharp flash bin\Release\net10.0\Esp32s3EspNowPair.dll -t esp32s3-devkitc --port COM7
chipsharp flash bin\Release\net10.0\Esp32s3EspNowPair.dll -t esp32-devkitc --port COM8
```

The first build for each chip configures and compiles ESP-IDF for ESP-NOW, a few minutes; the next ones take seconds. The
build's lines for the S3 (measured 2026-12-22):

```
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses espnow (the CPU at 160 MHz)
ESP-IDF app 657.9 KB of its 1536 KB partition (42.8%): code 472.7 KB and constants 86.3 KB in flash, internal RAM 131.2 KB of 349.8 KB (37.5%) (the program's stack of 16 KB in it); stack buffers up to 316 bytes (252 bytes in Program.<Main>$)
```

**3. Open a serial monitor on each at 115200 baud**, the boards a metre or two apart, and press RST on both. Each prints
its own address, then hears the other within a second or two:

```
This board is 24:0a:c4:12:34:56
Heard 24:0a:c4:12:34:57
24:0a:c4:12:34:57 counts 3
Sent 4: acknowledged
24:0a:c4:12:34:57 counts 4
Sent 5: acknowledged
```

(your addresses and counts; the first count each hears is not 1 when it started later). `acknowledged` is the other
board's radio, not its program.

**4. Then try these, one at a time:**

| Try | What it should print |
|---|---|
| Hold **RST** down on one board | `Sent ...: not acknowledged` on the other, one a second; `acknowledged` again a second or two after you let go |
| Carry one board into another room | some `not acknowledged` between the others: note how far |
| `Channel = 6` on one board only | neither hears the other: both must be on one channel |

**5. Send both logs back**, from the ROM's first line on.

## If something goes wrong

| What you see | What to check |
|---|---|
| `The radio did not start.` after 10 seconds, with a line `esp_wifi_start has not ended in 10 s` | In QEMU it never does; on a board, send the log |
| `This board is ...`, and nothing after it on both | The same `Channel` in both programs, 1 to 11; the boards in reach; the external antenna on a module that has a socket for one |
| One says `Heard ...` and the other nothing | Send both logs: that is a bug |

## On the PC

`-t host` runs the same program with the PC's stand-in, where a script plays the other board
([ESP-NOW on the PC](../../docs/hardware/esp-now.md#on-the-pc)). Its messages here are two bytes, `43` (`C`) and the count:

```
# peer.txt
1 acknowledge 24:0a:c4:12:34:57
50 message 24:0a:c4:12:34:57 43 01
150 message 24:0a:c4:12:34:57 43 02
400 end
```
