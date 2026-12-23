# esp32cam-i2s-probe

Checks that the AI-Thinker ESP32-CAM's I2S clock runs, and at the right speed. It needs no parts and no wires. Run it on a new board before I2S audio or the camera: both take their clock from the chip's 160 MHz PLL, which ChipSharp starts itself, and which **no ChipSharp program has started on a real board yet**.

The program opens the I2S bus as for a microphone and counts the samples that arrive in a second, at 16000 and then at 48000 samples a second. The bus delivers a sample each time its clock says so, whether a microphone is there or not, so the count says whether the clock runs and how fast. The second is measured by the chip's own clock, which runs from the board's 40 MHz crystal and not from the PLL.

## Wiring

Nothing to wire. **Take a card out of the microSD slot first**: two of its lines carry the I2S clocks while the program runs.

| Board | To |
|---|---|
| `IO14` (GPIO 14) | nothing: the I2S bit clock goes out here (the slot's CLK) |
| `IO13` (GPIO 13) | nothing: the I2S word select goes out here (the slot's D3) |
| `33` (GPIO 33, on no header) | nothing: read as the I2S data, the red LED's pin |

These pins are no strapping pins, and the camera, the PSRAM, the flash and the flash LED are not on them. `chipsharp build` warns that GPIO 13 and 14 are the microSD slot's; with no card in the slot that does no harm.

## Build, flash, read the result

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32CamI2sProbe.dll -t esp32-cam
chipsharp flash bin\Release\net10.0\Esp32CamI2sProbe.dll -t esp32-cam
```

It takes **12.1 KB** of IRAM, where the code runs, and **23.6 KB** of DRAM, most of it the I2S buses' buffers (`build` says `iram 12.1 KB of 128 KB (9.5%), dram 23.6 KB of 192 KB (stack 16 KB reserved)`). Flashing the board through its ESP32-CAM-MB, and what to do when `flash` cannot connect, is in [esp32cam-blink](../esp32cam-blink/README.md#build-flash-simulate).

Then open the MB's serial port in any terminal at **115200 baud**, 8 data bits, no parity, 1 stop bit. The result comes again every five seconds or so. This is what a good board prints (the counts may be off by a few):

```
I2S clock probe
  16000 a second: 16000 came, right
  48000 a second: 48000 came, right
PASSED: the I2S clock runs at the right speed
```

| What it prints | What it means | What to do |
|---|---|---|
| `PASSED` | The PLL started, and the I2S bus gets 160 MHz from it | Go on to a microphone, an amplifier or the camera |
| `FAILED check 1: no sample came in 500 ms` | The I2S clock does not run: the PLL did not start, or the bus does not get its clock | ChipSharp's start of the PLL does not work on this chip (`esp32_pll.h`): report it with the ROM's lines above. Audio and the camera cannot work until that is mended |
| `FAILED check 2: ... then none for 500 ms` | The clock ran and stopped | Run it again on another supply: a weak USB port or cable is the first thing to rule out. If it stays, report it |
| `FAILED check 3: 24000 came`, `about 240 MHz instead of 160` | The clock runs at another speed than ChipSharp set | Report the number of MHz: it says what the PLL does instead |
| nothing at all | The program does not run, or the terminal is on another port or speed | Try `esp32cam-blink` first |

## What it does not prove

- **The crystal's own speed.** The I2S clock and the clock that counts the second both come from the same crystal. A crystal that is off would make both wrong alike, and the probe would still say `PASSED`.
- **The pins.** It counts samples inside the chip. That the clocks leave the chip on GPIO 14 and 13, with clean edges, only a logic analyser or a part on them shows.
- **Sound, or a picture.** No microphone, amplifier or camera takes part. It only shows that the clock they need is there.

It takes a count within 1% as right.

## How far it is proven

**Not yet tried on a real board.** In Espressif's QEMU, which boots the image with the chip's own ROM but has no I2S, it prints `FAILED check 1` for both rates and goes on, which is what it should do on a chip whose I2S clock does not run. Its other lines were seen only on the PC, where the same program ran over a made-up I2S bus: one at the right speed, one 0.5% and one 2% fast, one at 1.5 times the speed, one at a quarter of it, one that stopped, and one that never ran.
