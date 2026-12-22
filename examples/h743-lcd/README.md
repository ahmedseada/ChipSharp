# h743-lcd

Text and shapes on the WeAct H743's own 0.96-inch LCD (the H743-LCD variant): an ST7735 of 80x160 on SPI4, drawn through `Tft` (`TftPanel.St7735MiniPlugin`, turned to landscape: 160x80), with a count that goes up once a second.

## Wiring

Nothing: the LCD is the board's. SCK on PE12, MOSI on PE14, CS on PE11, D/C on PE13; its backlight on PE10, lit while PE10 is low (a P-MOSFET). It has no reset pin of its own: the chip's reset resets it.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Lcd.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Lcd.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Lcd.elf` and says what it takes: **10.3 KB** of the 2 MB of flash and **68 bytes** of the DTCM's 128 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): the backlight is on (PE10 low), and the bytes SPI4 sends are read back by the D/C pin into the panel's commands and memory: the ST7735's set-up (SWRESET, 150 ms, SLPOUT, 500 ms, the rest), MADCTL for landscape and INVON, the screen filled black, then `ChipSharp`, the blue bar, `STM32H743 400 MHz`, the red line and `up 0 s`, the count's digit drawn again a second later. Renode's SPI takes no time of its own, so the bytes come as fast as the core writes them.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
