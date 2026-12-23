# esp32cam-sd-card

Reads the card in the AI-Thinker ESP32-CAM's own microSD slot over the chip's 4-bit SD bus: it says how fast the bus's clock really runs, what card is in the slot, and which files are in its top folder. **It only reads until you type `w`.** Then it adds one line to `CAM.TXT` on the card, making the file when it is not there, and prints the file.

**Not yet tried on a real board.** The bus's clock comes from the chip's 160 MHz PLL, which no ChipSharp program has started on a real board. Run [esp32cam-i2s-probe](../esp32cam-i2s-probe/README.md) first, with no card in: if it does not print `PASSED`, this example cannot work, and it is the PLL to look at and not the card.

## Wiring

Nothing to wire: the slot is on the board. Push a card in with the power off.

| Board | To |
|---|---|
| the microSD slot | a card of up to 32 GB, formatted FAT16 or FAT32, as they come from the shop |

- **The bright flash LED** shares a line with the slot. It glows while the program looks at the card and flickers with the data. That is no fault. It is off while the program waits for you.
- **Leave `IO12` on the header alone.** A resistor from it to 3.3 V keeps the board from starting.
- A card of 64 GB or more comes formatted exFAT: the program says `No FAT16 or FAT32 volume on it: Unsupported`. The card itself is fine.

## Build, flash, read the result

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32CamSdCard.dll -t esp32-cam
chipsharp flash bin\Release\net10.0\Esp32CamSdCard.dll -t esp32-cam
```

It takes **34.2 KB** of IRAM, where the code runs, and **5.2 KB** of DRAM (`build` says `iram 34.2 KB of 128 KB (26.7%), dram 5.2 KB of 192 KB (stack 16 KB reserved)`), and no heap, so it does not need the board's PSRAM. `build` warns of GPIO 2, 4, 12 and 15: what it says is what the points above and the table below are about. Flashing the board through its ESP32-CAM-MB, and what to do when `flash` cannot connect, is in [esp32cam-blink](../esp32cam-blink/README.md#build-flash-simulate).

Then open the MB's serial port in any terminal at **115200 baud**, 8 data bits, no parity, 1 stop bit. This is what it should print, with your card's size and files:

```
The card's clock: 40 kHz asked for, 40 kHz measured, right
The card: Sdhc, 15193 MB
Its files:
  PHOTO1.JPG 48213 bytes
Type w and Enter to add a line to CAM.TXT on the card, or only Enter to look again.
```

The first line needs no card. The program times one command at the bus's slowest clock, which takes 3.2 ms with a card or without. The clock it measures with comes from the crystal, not from the PLL. The count may be a few kHz low.

| What it prints | What it means | What to do |
|---|---|---|
| `40 kHz measured, right` | The bus gets its clock from the PLL, as it should | Go on |
| `The card's clock does not run (Controller)` | The PLL did not start | Run `esp32cam-i2s-probe`, and report what both print |
| `10 kHz measured, wrong` | The bus runs from another clock than ChipSharp thinks | The card should work, at a quarter of the speed. Report it: it settles what Espressif's papers leave open |
| `No card: NoCard (the bus says NoResponse)` | Nothing answers | Push the card in until it clicks or stops. Then try another card |
| `No card: Timeout` or `Crc` | A card answers, but not cleanly | Another supply first: a weak USB port is the usual reason. Then another card |
| `No FAT16 or FAT32 volume on it` | The card works; its format is not one this program reads | Format it FAT32 on a PC, or read it with `ExFat` |
| `The list stops here: Device (the card: Crc)` | The card is found, and its blocks come damaged | A slower clock, `frequency: 5_000_000` in `new SdCardSdio(...)`: if that helps, it is the signal and not the program |
| nothing at all, with a card in | The board did not start: the card may hold `IO12` high, from a reset in the middle of a block | Take the power off and on. Pressing **RST** is not enough: the card keeps its power |
| `flash` cannot connect, with a card in | The card may hold `IO2` high | Take the card out to flash |

## How far it is proven

**Not yet tried on a real board or with a real card.** In Espressif's QEMU, which boots the image with the chip's own ROM and has the card's controller and a card, it listed a FAT16 volume's files, left the card as it was until `w` was typed, then added the line and read it back. With no card it said so. QEMU has no clocks: the first line says `wrong` there with some big number, and nothing it shows says that the PLL runs.

`diagram.json` is the board alone, on Wokwi's `board-esp32-cam`: not tried there.
