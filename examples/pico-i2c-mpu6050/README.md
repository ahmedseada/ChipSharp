# pico-i2c-mpu6050

Reads an MPU-6050 accelerometer and gyroscope over I2C0, and prints what it measures over the console (UART0, GPIO 0, 115200 baud) twice a second, with no heap: its acceleration in mg, its rotation in degrees a second and its temperature. The program reads the chip's registers itself (`I2c.ReadByte`, `I2c.ReadRegisters`, `I2c.WriteByte`), as its register map numbers them.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP4` (pin 6, I2C0 SDA) | the MPU-6050's SDA |
| `GP5` (pin 7, I2C0 SCL) | its SCL |
| `3V3(OUT)` (pin 36) | its VCC |
| `GND` (pin 3) | its GND, and AD0 (or AD0 open) |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

With AD0 low the MPU-6050 answers at address 104. `I2c.Open` turns the Pico's pull-ups on, which is enough for short wires; longer ones want 4.7 kohm resistors from SDA and SCL to 3V3.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoI2cMpu6050.dll -t pico
chipsharp flash bin\Release\net10.0\PicoI2cMpu6050.dll -t pico
```

It takes **8.5 KB** of the Pico's 2 MB of flash and **40 bytes** of its 264 KB of RAM (`build` says `flash 8.5 KB of 2048 KB (0.4%), RAM 40 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoI2cMpu6050.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The terminal shows `MPU-6050 at address 104, WHO_AM_I 104`, then a line twice a second. Lying flat, the acceleration's z is about 1000 mg (gravity) and x and y near 0; tilting the board moves them.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). With a simulated MPU-6050 on I2C0:

```
chipsim rp2040 chipsharp-output\pico\PicoI2cMpu6050.uf2 --ms 1200 --i2c 0:104=mpu6050
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoI2cMpu6050.uf2 --ms 1200 --i2c 0:104=mpu6050
```

It prints `UART0: MPU-6050 at address 104, WHO_AM_I 104`, then the simulated part's readings twice a second: `acceleration (mg): x 500, y -250, z 1000; rotation (degrees/s): x 10.0, y -5.0, z 0.0; temperature 24.00 C`.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit: a `wokwi-mpu6050` on `GP4`, `GP5`, 3V3 and `GND.1`, UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoI2cMpu6050.uf2`.
