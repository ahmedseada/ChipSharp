# pico-nfc-reader

An NFC reader on the Raspberry Pi Pico: a PN532 prints the id of each card or tag held to it, and what a tag says to phones (a link, a text): `Pn532` and `Ndef` of `ChipSharp.Components`. The LED is lit while a card is there.

> **An id is no key.** Any reader can read it, and cards that show an id of one's choosing are cheap. It must never be the only thing that opens a door, starts a machine or spends money. And what a tag says, anybody may have written: the program shows it, and follows nothing.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
04A1B2C3D4E5F6
  link https://chipsharp.dev/a
  text Hello
```

It reads the id of any card of ISO/IEC 14443 A (4, 7 or 10 bytes; phones and passports show another one each time) and the message of a MIFARE Ultralight or NTAG tag, up to 256 bytes. It writes nothing.

## Wiring

The common red module (PN532 NFC RFID Module V3) has two switches for its bus: for I2C the first is on, the second off.

| Pico | The module |
|---|---|
| `VBUS` (pin 40), 5 V | VCC (the red module has a regulator; see what yours takes) |
| `GND` | GND |
| `GP4` (pin 6), I2C0's SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

On SPI it is the same program with `Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0)` and `new Pn532Spi(bus: 0, cs: 17)`, and the switches the other way round.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoNfcReader.dll -t pico
chipsharp flash bin\Release\net10.0\PicoNfcReader.dll -t pico
```

It takes 11.4 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoNfcReader.uf2 --ms 1000 --i2c 0:36=pn532
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoNfcReader.uf2 --ms 1000 --i2c 0:36=pn532
```

It prints the lines above. `pn532@none` is a reader with no card, `pn532@classic` and `pn532@bank` other cards, `pn532@evil` a tag that says its message is longer than the tag.

More: [PN532](../../docs/components/radio-parts.md#nfc-reader-pn532).
