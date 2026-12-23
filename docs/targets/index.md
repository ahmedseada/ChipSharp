# Targets: what a chip has

A target file says what a chip or board is and has. Files inherit from each other, board → chip → architecture, so a
new board is a few lines of JSON:

| Target | What it is |
|---|---|
| `host` | Your PC: a Windows x64 console program, with no C runtime (inherits `x86_64`) |
| `host-c` | Your PC again, its programs written in C by the `c` code generator and compiled by clang: the C backend checked against .NET (inherits `host`) |
| `host-vm` | Your PC again, its programs run by ChipSharp's VM (the engine `interpreter`: the bytecode and the VM in C, `src/ChipSharp.Runtime.Vm`, linked with the windows-x64 runtime): the interpreter checked against .NET (inherits `host`) |
| `pico` | Raspberry Pi Pico: RP2040, 2 MB flash, LED on GPIO 25 (see [Raspberry Pi Pico and Pico W](pico.md); inherits `rp2040`, which inherits `armv6m`) |
| `pico-w` | Pico W: like the Pico, but its LED is wired to the Wi-Fi chip, and the chip's GPIO 23, 24, 25 and 29 are refused (see [Raspberry Pi Pico and Pico W](pico.md); inherits `pico`) |
| `pico-usb` | The Pico with its console on its own USB port, a CDC serial port instead of UART0 (`"consolePort": "usb"`; [below](#the-console-on-the-picos-own-usb-port)); not yet tried on a real board (inherits `pico`) |
| `rp2040-w25q128` | A bare RP2040 board on Raspberry Pi's reference design: the RP2040, its 12 MHz crystal, 16 MB of flash (a W25Q128JV, the Pico's boot2), the USB port, BOOTSEL; no LED and no board pins of its own (GPIO 0-29 all free, `chipsharp check` refuses a constant pin above 29); the console on UART0 (GPIO 0, 1); not yet tried on a real board (see [RP2040 + W25Q128](rp2040-w25q128.md); inherits `rp2040`) |
| `rp2040-w25q128-usb` | That board with its console on its USB port, a CDC serial port as on `pico-usb`; not yet tried on a real board (inherits `rp2040-w25q128`) |
| `uno` | Arduino Uno: ATmega328P at 16 MHz, 32 KB flash, 2 KB RAM, LED on D13 (see [Arduino Uno](uno.md); inherits `atmega328p`, which inherits `avr`) |
| `nano` | Arduino Nano: the Uno's ATmega328P (in its TQFP) at 16 MHz, 30 KB of flash for the program, 2 KB RAM, LED on D13, and two more analog inputs, A6 and A7; `chipsharp flash` uploads at 115200 baud, to optiboot (see [Arduino Nano](nano.md); inherits `atmega328p`) |
| `nano-old-bootloader` | A Nano with the old bootloader (ATmegaBOOT), as many clones have: the same, but `chipsharp flash` uploads at 57600 baud (inherits `nano`) |
| `atmega328p-bare` | The Uno's ATmega328P on its own (an ATmega328P-PU, DIP-28, on a breadboard): 8 MHz from its internal RC oscillator with the factory fuses (the start-up sets the clock prescaler to 1), the whole 32 KB of flash (no bootloader), 2 KB RAM, the Uno's pin numbers; flashed through ISP (a USBASP, or an Uno as ISP); the console on USART0 through a USB-UART adapter; not yet tried on a real chip (see [ATmega328P on its own](atmega328p.md); inherits `atmega328p`) |
| `atmega328p-bare-16mhz` | `atmega328p-bare` with a 16 MHz crystal on pins 9 and 10, once `chipsharp fuses -t atmega328p-bare-16mhz` has written its fuses (the crystal, CKDIV8 off; see [ATmega328P on its own](atmega328p.md#the-fuses); inherits `atmega328p-bare`) |
| `stm8s103-board` | The blue STM8S103F3P6 board: STM8 at 16 MHz, 8 KB flash, 1 KB RAM, LED on PB5, through C and SDCC (see [The STM8S103 board](stm8s103.md#the-stm8s103-board); inherits `stm8s103f3`, which inherits `stm8`) |
| `pfs154-bare` | A Padauk PFS154 on its own at 2 MHz (IHRC / 8), through C and SDCC: 2K words of program memory, 128 bytes of RAM, LED on PA4; it runs in ChipSharp's simulator (chipsim); the owner's Easy PDK-compatible programmer, PdkSharp, is written, but the chip is not yet tried on a real board (see [The PFS154's runtime](pfs154.md#the-pfs154s-runtime); inherits `pfs154`, which inherits `pdk14`) |
| `pfs154-bare-8mhz`, `pfs172-bare-8mhz`, `pfs122-bare-8mhz`, `pms154c-bare-8mhz`, `pms171b-bare-8mhz`, `pms152-bare-8mhz`, `pms150c-bare-8mhz`, `pfs173-bare-8mhz` | Each Padauk chip as its `-bare` board, but at 8 MHz (IHRC / 2), which easypdkprog calibrates; the console at 115200 baud instead of 57600, as easypdkprog's run mode and free-pdk's examples use; PWM in 256 steps; runs in chipsim, not yet tried on a real board (see [At 8 MHz](pfs154.md#at-8-mhz); each inherits its `-bare` board) |
| `pfs172-bare` | A Padauk PFS172 on its own, as `pfs154-bare`: 2K words of flash (2016 for a program), 128 bytes of RAM, LED on PA4; its own register map and package pinouts; discontinued by Padauk; runs in chipsim, not yet tried on a real board (see [PFS172](pfs172.md); inherits `pfs172`, which inherits `pdk14`) |
| `pfs122-bare` | A Padauk PFS122, the PFS172's replacement, on its own: the PFS172's registers and pins, a 12-bit ADC (not used yet), 2016 words of flash for a program, 128 bytes of RAM, LED on PA4; easypdkprog 1.3 writes it as `PFS172`; runs in chipsim, not yet tried on a real board (see [PFS122](pfs122.md); inherits `pfs122`, which inherits `pdk14`) |
| `pms154c-bare` | A Padauk PMS154C on its own, the PFS154's one-time programmable twin: 2K words of OTP program memory (2024 for a program), 128 bytes of RAM, LED on PA4; each flash writes a new, blank chip; runs in chipsim, not yet tried on a real board (see [PMS154C](pms154c.md); inherits `pms154c`, which inherits `pdk14`) |
| `pms171b-bare` | A Padauk PMS171B on its own, one-time programmable: 1.5K words of OTP (1512 for a program), 96 bytes of RAM, LED on PA4; PB0 open drain; runs in chipsim, not yet tried on a real board (see [PMS171B](pms171b.md); inherits `pms171b`, which inherits `pdk14`) |
| `pms152-bare` | A Padauk PMS152 on its own, one-time programmable: 1.25K words of OTP (1254 for a program), 80 bytes of RAM, no TM3 (one PWM output), LED on PA4; runs in chipsim, not yet tried on a real board (see [PMS152](pms152.md); inherits `pms152`, which inherits `pdk14`) |
| `pms150c-bare` | A Padauk PMS150C on its own, one-time programmable, on the PDK13 core: 1K words of OTP (1008 for a program), 64 bytes of RAM (36 kept for the stack), 6 pins (no port B), LED on PA4; runs in chipsim, not yet tried on a real board (see [PMS150C](pms150c.md); inherits `pms150c`, which inherits `pdk13`, which inherits `pdk14`) |
| `pfs173-bare` | A Padauk PFS173 on its own, on the PDK15 core: 3K words of flash (3008 for a program), 256 bytes of RAM, the PFS154's pins and 16-pin pinout, its own register map, LED on PA4; discontinued by Padauk; runs in chipsim, not yet tried on a real board (see [PFS173](pfs173.md); inherits `pfs173`, which inherits `pdk15`, which inherits `pdk14`) |
| `esp32c5-devkitc` | Espressif ESP32-C5-DevKitC-1: ESP32-C5 (RISC-V, RV32IMAC, up to 240 MHz), 384 KB of SRAM, an RGB LED on GPIO 27; builds to a flashable `.bin` (see [ESP32-C5](esp32c5.md); inherits `esp32c5`, which inherits `riscv32`) |
| `esp32c5-mini` | The small ESP32-C5 Mini (NiceMCU's, sold by MakerGO): an ESP32-C5HF4 with 4 MB of flash inside, one USB-C port (the chip's USB Serial/JTAG), a red LED on GPIO 23 (lit when low), BOOT on GPIO 28; GPIO 0-12 and 15 on its headers; not yet tried on a real board (see [The ESP32-C5 Mini](esp32c5.md#the-esp32-c5-mini-esp32c5-mini); inherits `esp32c5`) |
| `ch32v003-evt` | WCH's CH32V003 evaluation board (CH32V003F4P6-R0-1v1): CH32V003 (RISC-V, RV32EC, 48 MHz), 16 KB flash, 2 KB SRAM, no heap; builds to a `.bin` of its flash, which wlink writes through a WCH-LinkE (see [CH32V003](ch32v003.md); inherits `ch32v003`, which inherits `riscv32e`, which inherits `riscv32`) |
| `ch32v003-core` | The black CH32V003F4P6 core board with a USB-C port (no maker's name; AliExpress and others): the same chip and flashing as `ch32v003-evt` (wlink through a WCH-LinkE on its SWD, V, G header), all 18 pins on its headers, no crystal (PA1 and PA2 are a program's), a button from PC0 to VDD, no LED a program can switch (the red one is on PD1, SWIO), USB-C for power only; from its silkscreen, Zephyr's file and Tod Kurt's notes, not yet tried on a real board (see [The CH32V003 core board](ch32v003.md#the-ch32v003-core-board-ch32v003-core); inherits `ch32v003`) |
| `esp32-devkitc` | Espressif ESP32-DevKitC V4: ESP32 (two Xtensa LX6 cores, the program on core 0, 40 MHz as the ROM leaves it), 128 KB of IRAM and 320 KB of DRAM for the program (a 256 KB heap, and a WROVER module's 4 MB of PSRAM when it answers, on revision 3), 4 MB flash, no LED a program can switch; pins, events, timers, the clock, the console on UART0, three serial ports, two I2C and two SPI buses, 18 analog inputs and 16 PWM outputs; builds to two ESP images, which esptool flashes (see [ESP32 and ESP32-S3](esp32-esp32s3.md); inherits `esp32`, which inherits `xtensa`) |
| `esp32-cam` | AI-Thinker ESP32-CAM, on its ESP32-CAM-MB USB board: the ESP32 of `esp32-devkitc` (an ESP32-S module, 4 MB flash) with an OV2640 camera (`Ov2640`, JPEG) and a microSD slot (`SdCardSdio`, or on an SPI bus) and 4 MB of PSRAM (the heap: all 4 MB, and SRAM1's 128 KB), a red LED on GPIO 33 (lit when low) and a flash LED on GPIO 4; GPIO 0-4, 12-15 and 33 for a program; the console on UART0 through the MB's CH340, which esptool flashes through; not yet tried on a real board (see [AI-Thinker ESP32-CAM](esp32-cam.md); inherits `esp32`) |
| `esp32s3-devkitc` | Espressif ESP32-S3-DevKitC-1: ESP32-S3 (two Xtensa LX7 cores, the program on core 0, 40 MHz as the ROM leaves it), 389.75 KB of SRAM for the program and 53 KB more for the heap (309 KB in all, and an R8 or R16 module's octal PSRAM when it answers), 8 MB flash, an RGB LED on GPIO 38 (48 on a v1.0 board and on the N16R8 clones); pins, events, timers, the clock, the console on both Micro-USB ports, three serial ports, two I2C and two SPI buses, 20 analog inputs, the temperature sensor and 8 PWM outputs; builds to two ESP images, which esptool flashes (see [ESP32 and ESP32-S3](esp32-esp32s3.md); inherits `esp32s3`, which inherits `xtensa`) |
| `esp32s3-n16r8` | A USB-C ESP32-S3 N16R8 board (the DevKitC-1 clones with 2 x 22 pins, such as VCC-GND's YD-ESP32-S3): the ESP32-S3 of `esp32s3-devkitc` and its pins, with an ESP32-S3-WROOM-1 N16R8: 16 MB of flash (the images say so) and 8 MB of octal PSRAM, the heap (all 8 MB, brought up before the first object), so SRAM1 keeps 373.75 KB for the code and the variables; the ports COM (a CH343P on UART0) and USB, the RGB LED on GPIO 48; not yet tried on a real board (see [The ESP32-S3 N16R8](esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram); inherits `esp32s3-devkitc`) |
| `promicro` | Pro Micro, 5 V / 16 MHz: ATmega32U4 at 16 MHz, 28 KB of flash for the program (the Caterina bootloader keeps the last 4 KB), 2.5 KB RAM, no heap, no LED on D13 (the RX LED on 17 and the TX LED on 30, lit when low); the console is the chip's own USB, a CDC serial port; `chipsharp flash` uploads to Caterina at 57600 baud (AVR109), after the 1200-baud reset into it (see [ATmega32U4](atmega32u4.md); inherits `atmega32u4`, which inherits `avr`) |
| `attiny85` | The ATtiny85 on its own (a DIP-8 on a breadboard): AVR (avr25) at 8 MHz from its internal RC oscillator, 8 KB flash, 512 bytes RAM, no heap, no LED (the examples put one on PB4); the console sent bit by bit on PB3 at 115200 baud, no input; `chipsharp flash` writes it through an Arduino Uno running ArduinoISP, or a USBASP (see [ATtiny85](attiny85.md); the chip's own file is this target, and it inherits `avr`) |
| `digispark` | Digispark: the ATtiny85 on a board with a USB plug and the micronucleus bootloader, at 16.5 MHz (the PLL, as micronucleus tuned it to USB), 6012 bytes of flash for the program, 512 bytes RAM, no heap, LED on P1 (the Model A's, lit when high); the console sent bit by bit on P0 at 115200 baud, no input; micronucleus writes the program through the USB plug (see [ATtiny85](attiny85.md); inherits `attiny85`, which inherits `avr`) |
| `bluepill` | The "Blue Pill", an STM32F103C8T6 board (the USB-C ones too): STM32F103C8 (one Cortex-M3, ARMv7-M, no FPU) at 72 MHz from the 8 MHz crystal, 64 KB flash, 20 KB SRAM (a 12 KB heap), LED on PC13 (lit while low); the console on USART1 (PA9, PA10) through a USB-UART adapter; builds to the linked `.elf`, which probe-rs writes through an ST-LINK on the SWD header (see [Blue Pill](bluepill.md); inherits `stm32f103c8`, which inherits `armv7m`) |
| `bluepill-usb` | The Blue Pill with its console on its own USB port, a CDC serial port instead of USART1 (`"consolePort": "usb"`; [Blue Pill](bluepill.md#the-console-on-the-usb-port-bluepill-usb)); PA11 and PA12 are the USB port's; R10 must be 1.5 kohm; not yet tried on a real board (inherits `bluepill`) |
| `blackpill-f411` | WeAct Studio's "Black Pill" with an STM32F411CEU6: STM32F411CE (one Cortex-M4 with FPU, ARMv7E-M) at 96 MHz from the 25 MHz crystal, 512 KB flash, 128 KB SRAM (a 96 KB heap), LED on PC13 (lit while low), the KEY button on PA0; the console on USART1 (PA9, PA10) through a USB-UART adapter; builds to the linked `.elf`, which probe-rs writes through an ST-LINK on the SWD header (see [Black Pill](blackpill.md); inherits `stm32f411ce`, which inherits `armv7m`) |
| `blackpill-f411-usb` | `blackpill-f411` with its console on its own USB-C port (OTG_FS, PA11/PA12), a CDC serial port ("USB Serial Device", no driver), USB 1209:0001; USART1 left to Uart; the 1200-baud touch restarts the program; flashed through the ST-LINK; not yet tried on a real board (see [Black Pill](blackpill.md#the-console-on-the-usb-port-blackpill-f411-usb); inherits `blackpill-f411`) |
| `nrf52840-supermini` | nRF52840 SuperMini, with the nice!nano v2's pinout and Adafruit's UF2 bootloader: nRF52840 (one Cortex-M4F) at 64 MHz, 784 KB of flash for the program (from 0x26000, above Nordic's MBR and SoftDevice S140), 256 KB RAM (a 224 KB heap), LED on P0.15 (lit while high); the console on UARTE0 (P0.06 TX, P0.08 RX) through a USB-UART adapter; builds to a `.uf2`, which `chipsharp flash` copies to the bootloader's drive `NICENANO` (see [nRF52840](nrf52840.md); inherits `nrf52840`, which inherits `armv7m`) |
| `nrf52840-supermini-usb` | The SuperMini with its console on its own USB-C port, a CDC serial port instead of UARTE0 (`"consolePort": "usb"`; [The console on USB](nrf52840.md#the-console-on-usb)); USB starts once VBUS is there; a 1200-baud touch restarts it into its UF2 bootloader for the next copy; not yet tried on a real board (inherits `nrf52840-supermini`) |
| `rp2350-zero` | Waveshare RP2350-Zero: RP2350A, its Arm cores (Cortex-M33, ARMv8-M Mainline; the program on core 0) at 150 MHz, 4 MB flash, 520 KB SRAM (a 480 KB heap); no plain LED: a WS2812 RGB LED on GPIO 16; the console on UART0 (GPIO 0, 1) through a USB-UART adapter; builds to a `.uf2`, which `chipsharp flash` copies to the bootrom's drive `RP2350` (see [RP2350](rp2350.md); inherits `rp2350`, which inherits `armv7m`) |
| `rp2350-zero-usb` | The RP2350-Zero with its console on its own USB-C port, a CDC serial port instead of UART0 (`"consolePort": "usb"`); not yet tried on a real board (inherits `rp2350-zero`) |
| `pico-plus2` | Pimoroni Pico Plus 2: an RP2350B (the runtime's GPIO 0-29 for a program) at 150 MHz, 16 MB flash, 8 MB of PSRAM on the QMI's chip select 1 (GPIO 47): the heap, with 480 KB of SRAM (8672 KB), brought up before the first object; no analog inputs yet (the B's are GPIO 40-47); LED on GPIO 25 (lit while high); the console on UART0 (GPIO 0, 1) through a USB-UART adapter; builds to a `.uf2` for the drive `RP2350`; not yet tried on a real board (see [Pimoroni Pico Plus 2](pico-plus2.md); inherits `rp2350`) |
| `weact-h743` | WeAct Studio's MiniSTM32H743 (the H743-LCD): STM32H743VI (one Cortex-M7 with a double-precision FPU) at 400 MHz from the 25 MHz crystal, 2 MB flash, 128 KB of DTCM for the variables and the stack, an 864 KB heap in the AXI SRAM, SRAM1-SRAM3 and SRAM4, LED on PE3 (lit while high), the key K1 on PC13, an ST7735 LCD on SPI4 and a W25Q64 on SPI1; the console on USART1 (PA9, PA10) through a USB-UART adapter; builds to the linked `.elf`, which probe-rs writes through an ST-LINK on the SWD header (see [WeAct H743](h743.md); inherits `stm32h743vi`, which inherits `armv7m`) |
| `weact-h743-usb` | `weact-h743` with its console on its own USB-C port (OTG_HS2 at full speed on PA11/PA12, 48 MHz from PLL3), a CDC serial port ("USB Serial Device", no driver), USB 1209:0001; USART1 left to Uart; the 1200-baud touch restarts the program; flashed through the ST-LINK; not yet tried on a real board (see [WeAct H743](h743.md#the-console-on-the-usb-port-weact-h743-usb); inherits `weact-h743`) |
| `esp32c6-supermini` | ESP32-C6 SuperMini: ESP32-C6FH4 (RISC-V, RV32IMAC, the HP core; 40 MHz, the crystal, as the ROM leaves it), 4 MB flash in the package, 508.5 KB of SRAM for the program (a 331 KB heap), LED on GPIO 15 (probably lit when high), a WS2812 RGB LED on GPIO 8 (`RGB_LED`, lit by `Ws2812Pin`: `esp32c6-rgb-led`); the console on the chip's own USB Serial/JTAG; builds to two ESP images, which esptool flashes through that port (see [ESP32-C6](esp32c6.md); inherits `esp32c6`, which inherits `riscv32`) |
| `esp32c3-supermini` | ESP32-C3 SuperMini: ESP32-C3 (RISC-V, RV32IMC; 40 MHz, the crystal, undivided), 4 MB flash, 379.77 KB of SRAM for the program (a 266 KB heap), a blue LED on GPIO 8 (lit when low); the console on the chip's own USB Serial/JTAG (or UART0: `"consolePort"`); builds to two ESP images, which esptool flashes through that port (see [ESP32-C3](esp32c3.md); inherits `esp32c3`, which inherits `riscv32`) |
| `d1-mini` | WEMOS (LOLIN) D1 Mini, the USB-C board with a CH340: ESP8266EX (one Xtensa LX106, the call0 ABI; 52 MHz, twice the 26 MHz crystal, as the ROM leaves it), 4 MB flash, 96 KB of DRAM (a 56 KB heap), LED on GPIO2 (D4, lit when low), no analog input; the console on UART0, through the CH340; builds to a flash image from offset 0, which esptool flashes through the CH340 (see [ESP8266](esp8266.md); inherits `esp8266`, which inherits `xtensa`) |
| `rp2040`, `atmega328p`, `pfs154`, `pfs172`, `pfs122`, `pms154c`, `pms171b`, `pms152`, `pms150c`, `pfs173`, `stm8s103f3`, `esp32c5`, `ch32v003`, `esp32`, `esp32s3`, `atmega32u4`, `stm32f103c8`, `stm32f411ce`, `nrf52840`, `rp2350`, `stm32h743vi`, `esp32c6`, `esp32c3`, `esp8266`, `armv6m`, `armv7m`, `avr`, `pdk13`, `pdk14`, `pdk15`, `stm8`, `riscv32`, `riscv32e`, `xtensa`, `x86_64` | Chips and architectures, for target files to inherit; not built for directly |

```
> chipsharp targets show pico
Target pico   (pico -> rp2040 -> armv6m)
  backend      llvm
  toolchain    clang
  runtime      rp2040
  triple       thumbv6m-none-eabi
  cpu          cortex-m0plus
  pointer size 4 bytes, little endian
  image        uf2
  flasher      uf2-copy
  memory
    flash      0x10000000  2 MB
    ram        0x20000000  264 KB
  capabilities hwMultiply=true, hwDivide=false, fpu=false, atomics=none, unalignedAccess=false, stackCheck=true, heap=224K, console=true, clock=true, romFloat=true, pullDown=true, consoleInput=true, uart=2, adc=4, pwm=16, i2c=true, spi=true
  pins         LED=25
  interrupts   timer=IRQ 1, pin=IRQ 13, uart=IRQ 26
```

The `"capabilities"` decide what a program may use on the chip:

| Capability | Meaning | `pico` | `esp32c5-devkitc` | `uno` | `nano` | `pfs154-bare` | `stm8s103-board` | `ch32v003-evt` | `esp32-devkitc` | `esp32s3-devkitc` | `promicro` | `attiny85` | `digispark` | `bluepill` | `blackpill-f411` | `nrf52840-supermini` | `rp2350-zero` | `weact-h743` | `esp32c6-supermini` | `esp32c3-supermini` | `d1-mini` | `esp32-cam` | `host` | `armv6m` (a new chip, until its file says) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `heap` | The most RAM the heap may take, or `false` for none. Objects, kept strings, boxes, delegates and collections need one (see [Memory](../language/memory.md)) | 224 KB | 224 KB | none | none | none | none | none | 256 KB (4352 KB with a WROVER's PSRAM) | 309 KB in three regions (16693 KB with an R8 or R16 module's PSRAM: up to 16 MB) | none | none | none | 12 KB | 96 KB | 224 KB | 480 KB | 864 KB (the AXI SRAM, SRAM1-SRAM3, SRAM4) | 331 KB | 266 KB | 56 KB | 4224 KB (the PSRAM and SRAM1) | 256 MB | none |
| `console` | Whether `Console.Write` has somewhere to go | UART0 (`pico-usb`: its USB port) | USB Serial/JTAG | USART0 | USART0 | PA7, sent bit by bit (57600 baud; 115200 at 8 MHz) | UART1 | USART1 | UART0 | USB Serial/JTAG and UART0 | the chip's own USB (a CDC serial port) | PB3, sent bit by bit | P0, sent bit by bit | USART1 (`bluepill-usb`: its USB port) | USART1 (`blackpill-f411-usb`: its USB port) | UARTE0 (`nrf52840-supermini-usb`: its USB port) | UART0 (`rp2350-zero-usb`: its USB port) | USART1 (`weact-h743-usb`: its USB port) | USB Serial/JTAG | USB Serial/JTAG (or UART0) | UART0 | UART0 (the MB's CH340) | standard output | none |
| `consoleInput` | Whether `Console.Read` and `Console.ReadLine` have something to read | UART0 (`pico-usb`: its USB port) | USB Serial/JTAG | USART0 | USART0 | none | UART1 | USART1 | UART0 | USB Serial/JTAG and UART0 | the chip's own USB | none | none | USART1 (`bluepill-usb`: its USB port) | USART1 (`blackpill-f411-usb`: its USB port) | UARTE0 (`nrf52840-supermini-usb`: its USB port) | UART0 (`rp2350-zero-usb`: its USB port) | USART1 (`weact-h743-usb`: its USB port) | USB Serial/JTAG | USB Serial/JTAG (or UART0) | UART0 | UART0 | not yet | none |
| `clock` | Whether a timer counts time for `DateTime.Now`, `Stopwatch`, `Environment.TickCount` and `Clock.Start` (see [Date and time](../language/date-and-time.md)) | the timer's microseconds | SYSTIMER's microseconds | Timer1's half microseconds | Timer1's half microseconds | T16's microseconds | TIM1's microseconds | SysTick's sixths of a microsecond | TIMG0's microseconds | SYSTIMER's microseconds | Timer1's half microseconds | Timer0's counts of 8 microseconds | Timer0's counts of 128/33 microseconds | SysTick's 72nds of a microsecond | SysTick's 96ths of a microsecond | TIMER1's microseconds | TIMER0's microseconds | SysTick's 400ths of a microsecond | SYSTIMER's microseconds | SYSTIMER's microseconds | CCOUNT's 52nds of a microsecond | TIMG0's microseconds | Windows' clock | none |
| `uart`, `adc`, `pwm` | How many serial ports, analog inputs and PWM outputs `ChipSharp.Hardware` can use (see [Hardware](../hardware/index.md)); `"pinFunctions"` lists their pins (and `"pinNames"`, the names check's messages give them: the Uno's D13, the STM8's and the CH32V003's PD1) | 2, 4, 16 | 1, 6, 6 | 1, 6, 5 | 1, 8, 5 (A6 and A7: analog inputs only) | 0, 0, 2 | 1, 5, 3 | 1, 8, 7 (the board's pins: 6 and 6) | 3, 18, 16 (the board's analog inputs: 12) | 3, 20, 8 (the board's analog inputs: 18) | 1, 9, 3 (the headers'; the chip has 12 and 4) | 0, 3, 2 | 0, 3, 2 | 1, 10, 12 | 1, 10, 16 | 1, 8, 16 (the serial port and PWM on any pins) | 2, 4, 16 | 1, 14, 16 | 1, 7, 6 | 1, 5, 6 | 1, 0, 8 (`Adc` refused; PWM in software) | 3, 18, 16 (the board's analog inputs: 2) | none | none |
| `unalignedAccess` | Whether a word may be read at any address; without it `MemoryMarshal.Read` reads byte by byte and `MemoryMarshal.Cast` checks alignment | no | no | yes | yes | yes | yes | no | yes | yes | yes | yes | yes | no | no | no | no | no | no | no | no | yes | yes | no |
| `stackCheck` | The functions that can recurse check the stack, so a stack overflow says `Stack overflow.` instead of locking the core up | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | (Windows' guard page) | yes |
| `narrowing` | Arithmetic in 8 or 16 bits where the values provably fit and the result is C#'s (see [Narrowing](../contributing/how-it-works.md#narrowing)); when not given, on for a chip with 2-byte pointers (the AVR) only | no | no | yes | yes | yes | yes | no | no | no | yes | yes | yes | no | no | no | no | no | no | no | no | no | no | no |
| `i2c`, `spi` | Whether `I2c` and `Spi` have buses (see [Hardware](../hardware/index.md)); the file's `"i2c"` and `"spi"` give each bus's pins and clocks | 2 each | 1 each | 1 each | 1 each | none | 1 each | 1 each | 2 each | 2 each | 1 each | 1 each (the USI: one at a time) | 1 each (the USI: one at a time) | 1 each | 1 each | 1 each (on any pins) | 2 each | 1 I2C, 2 SPI | 1 each | 1 each | 1 each (in software) | 2 each | none | none |
| `adcTemperature` | `false` where the chip has no temperature sensor: `chipsharp check` refuses `Adc.Temperature`. Not given: it has one (with `"adc"`) | yes | yes | yes | yes |  |  | no | no | yes | no | yes | yes | yes | yes | yes | yes | yes | yes | yes | no | no |  |  |
| `dac` | How many DAC outputs `Dac` can use (see [Analog outputs](../hardware/dac.md)); `"pinFunctions"` lists their pins and `"dac.value"` their steps. Not given: none |  |  |  |  |  |  |  | 2 (GPIO 25, 26) |  |  |  |  |  |  |  |  | 2 (PA4, PA5) |  |  |  | 2 (no pin: the camera's) |  |  |
| `pullDown` | Whether the chip has pull-down resistors: `Pin.Input(pin, Pull.Down)` (see [Pins](../hardware/pins.md)); every chip has pull-ups, and `chipsharp check` refuses a constant `Pull.Down` where this is false | yes | yes | no | no | no | no | yes | yes (not GPIO 34-39) | yes | no | no | no | yes | yes | yes | yes (unreliable on an A2: erratum RP2350-E9) | yes | yes | yes | no | yes | no | no |
| `double64` | Whether the C a code generator writes has a 64-bit `double`; `false` where it is SDCC's (see [Limits of the two chips](pfs154-stm8s103.md#limits-of-the-two-chips)). Not given: true | yes | yes | yes | yes | no | no | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes | yes |
| `vm` (not a capability: the engine `interpreter`'s settings) | The VM's stack (`"stack"`) for the program's frames, of the [interpreter mode](../tools/interpreter-mode.md) (`--engine interpreter`, experimental); whether `--live-loader` builds a firmware for live upload (`chipsharp run --live`), and its heap (`"liveHeap"`) | 16 KB; live upload | 48 KB; live upload (in chipsim), a 96 KB heap | 1 KB; no live upload | 1 KB; no live upload | no interpreter | 512 bytes; the loader, but a VM for any program does not fit | 1 KB; the loader, but a VM for any program does not fit | not tried | not tried | no interpreter | no interpreter | no interpreter | not tried | not tried | not tried | no interpreter | not tried | no interpreter | no interpreter | no interpreter | not tried | 4 MB (`host-vm`) | none |
| `hwMultiply`, `hwDivide`, `fpu`, `atomics`, `romFloat` | Describe the chip; the code itself follows the file's `triple`, `cpu` and `clang` flags (soft float on `armv6m` and `avr`; the AVR's `mul` is 8 x 8 bits, so `hwMultiply` is false) |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |

The file also gives the memory regions, the link layout (`"link.stack"`, the RAM reserved for the stack: 8 KB on the Pico; `check`
warns of an array on the stack that is bigger), the interrupts each
event uses (`"interrupts"` in `rp2040.json`), the clocks and speeds the chip makes (`"pwm.frequency"`, `"uart.baud"`,
the buses' `"frequency"`) and the pins that share a line of the pin event or a PWM timer (`"pinEvent.lines"`,
`"pwm.timers"`: the CH32V003's), which `check` holds the program's constants to. `chipsharp check -t <target>` and
`chipsharp build -t <target>` judge the program for that chip: on one without a heap or without a console, they name
each place that needs it (see [below](../language/what-compiles.md#when-chipsharp-check-says-no)). A new chip of a known architecture is a JSON
file plus its runtime; a CPU no code generator supported yet also needed a runtime for its architecture, as RISC-V did
(`riscv32`, for the ESP32-C5, and its E variant `riscv32e`, for the CH32V003) and Xtensa did (`xtensa`, for the ESP32
and the ESP32-S3, built with Espressif's LLVM, which the target's `"clang.llvm"` names).

## A board's pins: labels, uses and warnings

Besides `"pinFunctions"` (the pins each function may use), three keys say how `chipsharp check` talks about a board's
pins:

- `"pinNames"`: the labels the board prints, a list by pin number (`["D0", "D1", ..., "A5"]` on the Uno). A message
  names a pin by its number and its label: `pin 18 (A4)`. Without it, a pin is `GPIO 18`.
- `"pinUses"`: what a pin is on the board, where that is why `check` refuses it. An object of texts by pin number,
  each text completing "GPIO 26 is ...":

  ```json
  "pinUses": {
    "16": "the PSRAM's CS (IO16 on the header): the runtime's, for the heap",
    "26": "the camera's SIOD"
  }
  ```

  A refusal of the pin, by `"pinFunctions"` or by a bus's pins, gives it as its reason, before the pins that can:

  ```
  GPIO 26 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 26 is the camera's SIOD. A pin a program uses can be GPIO 0 to 4, 12 to 15 or 33.
  ```

  A board that inherits the file keeps its uses, adds its own, and takes one back with `null`. The ESP32-CAM, the
  ESP32-S3 N16R8, the ESP32-C6 SuperMini (its USB pins) and the Pico W have them.
- `"pinWarnings"`: the pins a program may use, but with a caveat: a strapping pin, a microSD slot's line, a BOOT
  button. The same shape as `"pinUses"`, each text completing "GPIO 2 is ...". Where a program gives such a pin to
  `ChipSharp.Hardware` as a constant (`Pin`, `Adc`, `Pwm`, `Dac`, `PulseCounter`, `Bitstream`, or the pins of
  `Uart.Open`, `I2c.Open` and `Spi.Open`, or the pin of ChipSharp.Components' `new Ws2812Pin(...)`), `chipsharp check` and `chipsharp build` print a warning on standard error,
  one line a pin, after the notes. A warning does not fail: the program builds as it would without it.

  A pin the board has a use for (its LED, its BOOT button, its SDA and SCL labels) gets no warning when the program uses
  it that way. Its entry is an object, `"except"` naming those uses:

  ```json
  "9": { "text": "the BOOT button (to GND) and a strapping pin: ...", "except": ["input", "i2c"] }
  ```

  The uses: `"output"` (`Pin.Output`, `Write`, `Toggle`, `Low`, `Release`), `"input"` (`Pin.Input`, the `Watch` calls,
  `Unwatch`, `PulseIn`; `Pin.Read` counts as either), `"pwm"`, `"adc"`, `"dac"`, `"pulseCounter"`, `"bitstream"`,
  `"uart"`, `"i2c"` and `"spi"`. Any other use of the pin is still warned of: `Pwm.Output(9, ...)` on the BOOT button.

  ```
  warning: GPIO 2 has a caveat on the target 'esp32-devkitc': 2 places in the top-level statements (IL_0001 and IL_0012). GPIO 2 is a strapping pin: held high at reset, it keeps the ROM from its download mode, so esptool cannot flash the board.
  ```

  - `--details` (with `check`) lists every place.
  - `--quiet-warnings` leaves them all out.
  - To drop one pin's warning for good, write a board file of your own that inherits the board and sets it to `null`:
    `{ "inherits": "esp32-devkitc", "pinWarnings": { "2": null } }`.

  The boards with warnings, and the uses that get none:

  | Board | Warned pins | No warning for |
  |---|---|---|
  | `esp32-devkitc` | The ESP32's strapping pins 0, 2, 5, 12 and 15 | GPIO 0 (the Boot button) as an input |
  | `esp32-cam` | The strapping pins and the microSD slot's 2, 4 and 12-15 | GPIO 0 (the MB's IO0 button) as an input; GPIO 4 (the flash LED) as an output or PWM |
  | `esp32c3-supermini` | 2, 8 and 9 | GPIO 2 as an input (a button to 3V3 leaves it as the board holds it at reset; an LED to GND can hold it low); GPIO 8 (the LED) as an output or PWM; GPIO 9 (BOOT) as an input; 8 and 9 as I2C (the board's SDA and SCL labels, whose pull-ups hold them high at reset) |
  | `esp32c6-supermini` | 4, 5, 8, 9 and 15 | GPIO 8 (the RGB LED's data) as an output or a bit stream; GPIO 9 (BOOT) as an input; GPIO 15 (the status LED) as an output or PWM |

  The shipped examples of these boards build without a warning, but the two that use the ESP32-CAM's slot's pins,
  `esp32cam-i2s-probe` and `esp32cam-sd-card`.
- `"sdBus": { "pinWarnings": { "12": "..." } }`: the same for the pins a program gives to the SD bus (`SdBus.Open`,
  `new SdCardSdio(...)`), in place of `"pinWarnings"`: what matters to a card on the pin is not what matters to a button.
  Texts only, no `"except"`. `esp32-cam` has them for GPIO 2, 4, 12 and 15, `esp32-devkitc` for 2, 12 and 15.

## Flashing an ESP board: its ports and buttons

`chipsharp flash` finds an ESP board's serial port by its USB ids, and its messages say what to plug in and how to
start the ROM's download mode by hand. Each board file names its own in its `"esptool"` settings, beside the chip's
`"chip"`, `"offset"` and `"baud"`:

```json
"esptool": {
  "board": "ESP32-S3 N16R8 board",
  "connector": "USB-C",
  "ports": [
    { "kind": "usb", "label": "USB" },
    { "kind": "bridge", "label": "COM", "bridge": "WCH's CH343P, whose driver Windows Update installs" }
  ],
  "buttons": { "boot": "BOOT", "reset": "RST" }
}
```

- `"ports"`: the board's USB ports, the one to take first first. `"usb"` is the chip's own USB Serial/JTAG, `"bridge"`
  a USB-to-UART bridge on UART0 (`"bridge"` says which, and its driver). `"label"` is what the board prints by the port;
  each needs one when there are several. A port of another kind is not the board's.
- `"board"` (else `"boardName"`) and `"connector"` go into what to plug in: `Plug the ESP32-S3 N16R8 board in by USB:
  either USB-C port works, the one marked "USB" (...) or the one marked "COM" (...)`.
- `"buttons"`: the boot and reset buttons, as the board prints them. When esptool cannot connect: `hold the IO0 button,
  press and release RST, then release IO0` (the ESP32-CAM-MB's). A board without a boot button says `"boot": null`:
  then `wire GPIO 0 (D3) to GND, press and release RST, then take the wire off` (the D1 Mini's, the label from its
  `"pinNames"`).
- `chipsharp run` finds the console's port the same way.

What a file leaves out is the chip's devkit's: the ESP32-DevKitC's, the ESP32-S3-DevKitC-1's, the ESP32-C5-DevKitC-1's,
the C3 and C6 SuperMinis', the D1 Mini's. Every shipped ESP board but the two DevKitC-1s names its own.

## A program that uses Wi-Fi: the ESP-IDF build

On `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc` and `esp32-cam` a program that calls `Wifi` is built as an ESP-IDF
v6.1.1 app by itself (Wi-Fi wave 1; the classic ESP32 in wave 2's D1, [its section](esp32.md#a-program-that-uses-wi-fi-the-esp-idf-build));
every other program is built as before. What it needs, its images and the flash of three files:
[ESP-IDF build](esp-idf.md); how the program runs there (Main in a task on core 1, the console, the clock, the events,
the heap and try/catch as in the freestanding build; since wave 2 E1 the serial ports, I2C and SPI too; since E2a PWM, the ADC and the ESP32's DAC; since E2b the pulse counters and bit streams, and on the ESP32 the serial ports, I2C and SPI; since E3 Storage, ConsolePort and the heap in the PSRAM): [the ESP-IDF build's runtime](esp32-esp32s3.md#a-program-that-uses-wi-fi-the-esp-idf-builds-runtime).

## Status by chip

One row per chip: its boards (the targets), the backend and engine, the heap, what runs and how far it has been tried.
The README's [chip tree](../../README.md#chips-and-boards) has the same in short.

| Chip | Board (target) | Backend and engine | Heap | What runs | Status | Page |
|---|---|---|---|---|---|---|
| RP2040 | Raspberry Pi Pico (`pico`, `pico-usb`), Pico W (`pico-w`); a bare RP2040 board with 16 MB of flash (`rp2040-w25q128`, `rp2040-w25q128-usb`) | `llvm`; the interpreter, with live upload | 224 KB | The whole language, with the heap and the garbage collector; the console on UART0, or the chip's own USB with `pico-usb` (a CDC serial port with the 1200-baud reset into BOOTSEL; not yet tried on a board), 2 serial ports, 4 analog inputs, 16 PWM outputs, 2 I2C and 2 SPI buses, bit streams on PIO (WS2812 strips on any pin) | M1 to M3 (done; M1 in the simulator) | [Pico and Pico W](pico.md), [Quick start](../../README.md#the-same-program-on-a-pico) |
| RP2350 (Arm) | Waveshare RP2350-Zero (`rp2350-zero`, `rp2350-zero-usb`) | `llvm`; no interpreter | 480 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, UART0 as the console, or the board's USB-C port with `rp2350-zero-usb`, 2 serial ports, 2 I2C and 2 SPI buses, 4 analog inputs and the temperature sensor, 16 PWM outputs, and bit streams on PIO (the board's own WS2812 LED); on the ARMv7-M base (Cortex-M33; its time on TIMER0) | Done in code and in rp2350js (through the chip's own bootrom; all 20 conformance cases), not yet tried on a real board | [RP2350](rp2350.md) |
| ATmega328P | Arduino Uno (`uno`) | `llvm`, with the clang and ld.lld inside Zig; the interpreter, no live upload | none | What needs no heap: numbers, floats, structs, enums, arrays and spans, generics over values, text, `Math`, `TimeSpan`, `DateTime`, interrupts, all of `ChipSharp.Hardware` and the parts of `ChipSharp.Components` | M7 (done). Tested on a real board: all seven examples ran on a real Arduino Uno (December 2026). | [Arduino Uno](uno.md) |
| ATmega328P | Arduino Nano (`nano`, `nano-old-bootloader`) | As the Uno | none | What runs on the Uno; 30 KB of flash for the program, and A6 and A7 | M7 (done). Partly tested on a real board: most of its first eight examples ran on a real Nano, none failed; the rest, and nano-pwm-fade and nano-storage, not yet run (December 2026). | [Arduino Nano](nano.md) |
| ATmega328P | the chip on its own, 8 MHz (`atmega328p-bare`) or 16 MHz crystal (`atmega328p-bare-16mhz`) | As the Uno | none | What runs on the Uno, in 32 KB; console on USART0 through a USB-UART adapter; flashed through ISP (USBASP or Uno as ISP) | Done in code and in the simulators (chipsim and avr-sim, --clock 8000000 for the 8 MHz board); not yet tried on a real chip | [ATmega328P on its own](atmega328p.md) |
| ATmega32U4 | Pro Micro, 5 V / 16 MHz (`promicro`) | `llvm`, with the clang and ld.lld inside Zig; no interpreter | none | What needs no heap, as on the Uno; the console on the chip's own USB (a CDC serial port, with the 1200-baud reset into Caterina), USART1 as a serial port, 9 analog inputs, 3 PWM outputs, I2C, SPI | Done in code and in the simulators (chipsim and avr-sim, with a USB model); not yet tried on a real board | [ATmega32U4](atmega32u4.md) |
| ATtiny85 | Digispark (`digispark`) | `llvm`, with the clang and ld.lld inside Zig; no interpreter | none | What needs no heap, as on the Uno, in 6012 bytes; the console sent bit by bit on P0 (115200 baud, no input), I2C and SPI over the USI, 3 analog inputs and the temperature sensor, 2 PWM outputs (Timer1); flashed with micronucleus | Done in code and in the simulators (chipsim and avr-sim); not yet tried on a real board | [ATtiny85](attiny85.md) |
| ATtiny85 | the chip on its own, 8 MHz (`attiny85`) | As the Digispark | none | As the Digispark, in 8 KB, the console on PB3; flashed through an Arduino Uno as ISP or a USBASP | Done in code and in the simulators (chipsim and avr-sim); not yet tried on a real chip | [ATtiny85](attiny85.md) |
| Padauk PFS154 | The chip on its own (`pfs154-bare`) | `c`, through SDCC; no interpreter | none | C# without a heap and without `double`: pins, the timer and pin events, the clock, 2 PWM outputs; the console on PA7 (no `Console.Read`), 8 MHz with `pfs154-bare-8mhz`; the six Padauk examples | M6 (done): in ChipSharp's simulator (chipsim); not yet tried on a real board | [PFS154](pfs154.md) |
| Padauk PFS172 | The chip on its own (`pfs172-bare`) | `c`, through SDCC; no interpreter | none | What runs on the PFS154, on the same runtime; no ADC yet; the console; the six Padauk examples | In chipsim; not yet tried on a real board | [PFS172](pfs172.md) |
| Padauk PFS122 | The chip on its own (`pfs122-bare`) | `c`, through SDCC; no interpreter | none | What runs on the PFS154, on the same runtime; no ADC yet; the console; the six Padauk examples | In chipsim; not yet tried on a real board | [PFS122](pfs122.md) |
| Padauk PMS154C (OTP) | The chip on its own (`pms154c-bare`) | `c`, through SDCC; no interpreter | none | What runs on the PFS154, on the same runtime; the console; the six Padauk examples | In chipsim; not yet tried on a real board | [PMS154C](pms154c.md) |
| Padauk PMS171B (OTP) | The chip on its own (`pms171b-bare`) | `c`, through SDCC; no interpreter | none | What runs on the PFS154, on the same runtime, in 96 bytes of RAM; no ADC yet; the console; five of the Padauk examples (not the traffic light) | In chipsim; not yet tried on a real board | [PMS171B](pms171b.md) |
| Padauk PMS152 (OTP) | The chip on its own (`pms152-bare`) | `c`, through SDCC; no interpreter | none | What runs on the PFS154, on the same runtime, in 80 bytes of RAM; 1 PWM output (no TM3); the console; four of the Padauk examples (not the fade or the traffic light) | In chipsim; not yet tried on a real board | [PMS152](pms152.md) |
| Padauk PMS150C (OTP) | The chip on its own (`pms150c-bare`) | `c`, through SDCC (PDK13); no interpreter | none | What runs on the PFS154 but port B, TM3 and the clock (DateTime, Stopwatch), in 64 bytes of RAM; 1 PWM output, the pin event on PA0; the console; four of the Padauk examples (not the fade or the traffic light) | In chipsim; not yet tried on a real board | [PMS150C](pms150c.md) |
| Padauk PFS173 | The chip on its own (`pfs173-bare`) | `c`, through SDCC (PDK15); no interpreter | none | What runs on the PFS154, on the same runtime, in 256 bytes of RAM; no ADC yet; the console; the six Padauk examples | In chipsim; not yet tried on a real board | [PFS173](pfs173.md) |
| STM8S103F3 | The blue STM8S103F3P6 board (`stm8s103-board`) | `c`, through SDCC; the interpreter's loader, but a VM for any program does not fit | none | C# without a heap and without `double`: pins, events, the clock, the console on UART1, a serial port, I2C, SPI, 5 analog inputs, 3 PWM outputs | M6 (done) | [STM8S103](stm8s103.md) |
| ESP32-C5 | ESP32-C5-DevKitC-1 (`esp32c5-devkitc`), ESP32-C5 Mini (`esp32c5-mini`) | `llvm`; the interpreter, with live upload (in chipsim) | 224 KB | The whole language, with the heap and the garbage collector; pins with pulls, events, timers, the clock, the console, a serial port, I2C, SPI, the ADC and PWM | M4 (done): simulated, not yet tried on a board | [ESP32-C5](esp32c5.md) |
| ESP32-C6 | ESP32-C6 SuperMini (`esp32c6-supermini`) | `llvm`; no interpreter | 320 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: the console on USB, a serial port, I2C, SPI, 7 analog inputs, the temperature sensor, 6 PWM outputs, bit streams for WS2812 LEDs (2 pins, the RMT) | ESP32-C6 (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32-C6](esp32c6.md) |
| ESP32-C3 | ESP32-C3 SuperMini (`esp32c3-supermini`) | `llvm`; no interpreter | 256 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: the console on USB (or UART0), a serial port, I2C, SPI, 5 analog inputs, the temperature sensor, 6 PWM outputs | ESP32-C3 (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32-C3](esp32c3.md) |
| CH32V003 | WCH's evaluation board CH32V003F4P6-R0-1v1 (`ch32v003-evt`), the black CH32V003F4P6 core board (`ch32v003-core`) | `llvm`; the interpreter's loader, but a VM for any program does not fit | none | The language without a heap and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1, ADC1's eight inputs, PWM; `ChipSharp.Components`' drivers | M5 (done): simulated, not yet tried on a board | [CH32V003](ch32v003.md) |
| ESP32 | ESP32-DevKitC V4 (`esp32-devkitc`), AI-Thinker ESP32-CAM (`esp32-cam`) | `llvm`, through Espressif's LLVM; the interpreter not tried | 128 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: 3 serial ports, 2 I2C and 2 SPI buses, 18 analog inputs, 16 PWM outputs | Xtensa (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32](esp32.md), [ESP32-CAM](esp32-cam.md) |
| ESP32-S3 | ESP32-S3-DevKitC-1 (`esp32s3-devkitc`), a USB-C N16R8 board (`esp32s3-n16r8`) | `llvm`, through Espressif's LLVM; the interpreter not tried | 256 KB (`esp32s3-n16r8`: 8 MB, its octal PSRAM) | The whole language, with the heap and the garbage collector, and the whole hardware contract: the console on both USB ports, 3 serial ports, 2 I2C and 2 SPI buses, 20 analog inputs, the temperature sensor, 8 PWM outputs | Xtensa (done): in chipsim and Espressif's QEMU, not yet tried on a board | [ESP32-S3](esp32s3.md) |
| ESP8266 | WEMOS D1 Mini (`d1-mini`) | `llvm`, through Espressif's LLVM (`-mcpu=esp8266`, the call0 ABI); no interpreter | 56 KB | The whole language, with the heap and the garbage collector; pins, the timer, pin and uart events, the clock, the console on UART0 (both ways), a serial port, I2C, SPI and 8 PWM outputs in software; no analog input (read only through Espressif's closed PHY library); the chip's Wi-Fi radio is not driven | Done in code, in QEMU's LX106 (the corpus) and in chipsim (the peripherals); not yet tried on a real board | [ESP8266](esp8266.md) |
| STM32F103C8 | Blue Pill, the USB-C ones too (`bluepill`, `bluepill-usb`) | `llvm`; the interpreter not tried | 12 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, or the board's USB port with `bluepill-usb`, a serial port, I2C1, SPI1, ADC1's ten inputs and the temperature sensor, 12 PWM outputs; on the ARMv7-M base (Cortex-M3/M4/M7) | ARMv7-M part A (done): in Renode, not yet tried on a real board | [Blue Pill](bluepill.md) |
| STM32F411CE | WeAct Black Pill, 25 MHz crystal (`blackpill-f411`, `blackpill-f411-usb`) | `llvm`; the interpreter not tried | 96 KB | The whole language, with the heap and the garbage collector, floats in the FPU, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1, ADC1's ten inputs and the temperature sensor, 16 PWM outputs; on the ARMv7-M base (Cortex-M4F) | ARMv7-M, the STM32F411 (done): in Renode, not yet tried on a real board | [Black Pill](blackpill.md) |
| nRF52840 | nRF52840 SuperMini, the nice!nano v2's pinout (`nrf52840-supermini`, `nrf52840-supermini-usb`) | `llvm`; the interpreter not tried | 224 KB | The whole language, with the heap and the garbage collector, and the whole hardware contract: pins with pulls, the pin event (GPIOTE), the delays, the clock and the timer event (TIMER1), UARTE0 as the console, a serial port, I2C (TWIM0), SPI (SPIM2), the SAADC's eight inputs and the temperature, 16 PWM outputs, all on any pins; a .uf2 for the board's UF2 bootloader; on the ARMv7-M base (Cortex-M4F) | ARMv7-M, the nRF52840 (done): in Renode, not yet tried on a real board | [nRF52840](nrf52840.md) |
| STM32H743VI | WeAct MiniSTM32H743, the H743-LCD (`weact-h743`, `weact-h743-usb`) | `llvm`; the interpreter not tried | 512 KB (AXI SRAM) | The whole language, with the heap and the garbage collector, doubles in the FPU, and the whole hardware contract: pins with pulls, the pin event, the delays, the clock and the timer event, USART1 as the console, a serial port, I2C1, SPI1 and SPI4, ADC1's 14 inputs (16 bits) and the temperature sensor, 16 PWM outputs; on the ARMv7-M base (Cortex-M7, fpv5-d16) | In Renode, not yet tried on a real board | [WeAct H743](h743.md) |
| PC | Windows x64 (`host`; `host-c`, through C; `host-vm`, in the VM) | `llvm`; `c`, compiled by clang; the interpreter | 256 MB | Every sample prints exactly what .NET prints | M0 (done) | [Targets](#targets-what-a-chip-has) |

## The console on the Pico's own USB port

The RP2040's and the RP2350's target files say where the console is: `"consolePort": "uart0"` (the default, and every
board's before these two), UART0 on GPIO 0 (TX) and GPIO 1 (RX) at 115200 baud through a USB-UART adapter; or `"usb"`,
the chip's own USB port as a USB CDC ACM serial port, a "USB Serial Device" that Windows 10 and 11 bind their own
`usbser.sys` to, no driver to install. Seven boards have it: `bluepill-usb` (the Blue Pill's USB port), `blackpill-f411-usb` and `weact-h743-usb` (their USB-C ports), `nrf52840-supermini-usb` (the SuperMini's USB-C port), `pico-usb` (the Pico's micro-USB port), `rp2040-w25q128-usb` (a bare RP2040 board's USB port: [RP2040 + W25Q128](rp2040-w25q128.md)) and `rp2350-zero-usb`
(the RP2350-Zero's USB-C port: [RP2350](rp2350.md#the-console-on-usb)); a board file of one's own does the same with
`{ "inherits": "pico-w", "consolePort": "usb" }`. **Not yet tried on a real board.**

```powershell
cd examples\pico-usb-serial
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoUsbSerial.dll -t pico-usb     # chipsharp-output\pico-usb\PicoUsbSerial.uf2
chipsharp flash bin\Release\net10.0\PicoUsbSerial.dll -t pico-usb     # the touch, then the copy to RPI-RP2
```

- **The device.** The Pro Micro's console, on the RP2040's USB controller: Arduino's CDC function as its descriptors
  (`UsbCdcConsole.Descriptors`, which `atmega32u4_usb.c` uses too), pid.codes' test ids **1209:0001** ("for testing
  only": a board given away needs ids of its own, in its file's `"usb"`), the product name "ChipSharp Pico". The chip
  starts it with the program, so the PC sees the port whatever the program does. The CDC function (the requests, the
  line state, the touch, the console's buffers) is `chipsharp_usb_cdc.c`, the USB controller (USBCTRL, the same block on
  the RP2040 and the RP2350) `chipsharp_rp2_usb.c`, both in `src/ChipSharp.Runtime.Shared`; `rp2040_usb.c` has what is
  the RP2040's: PLL_USB at 48 MHz (12 MHz * 100 / 5 / 5, pico-sdk 2.2.0's), clk_usb, USBCTRL_IRQ (IRQ 5), the reboot.
- **Output before the port is open is dropped**, as the Pro Micro's and Arduino's `Serial` do: the PC opens it with DTR
  or RTS on (PuTTY and the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). Bytes wait
  in a 256-byte buffer; when the PC takes nothing for 100 ms they are dropped until it takes some. `Console.Read` waits
  for the next char, and what the PC sends waits in a 256-byte buffer (the PC is told to wait while it is full).
- **The 1200-baud touch.** Opening the port at 1200 baud and closing it (DTR falls while the line coding is 1200 baud,
  Arduino's rule) reboots the chip into BOOTSEL through the boot ROM's `reset_usb_boot` (code 'UB'), as Arduino's IDE
  does with a Pico; it works after the program has ended and after a failure too. `chipsharp flash -t pico-usb` does
  it: the drive `RPI-RP2` there already is taken at once; else the port with the board's USB ids (never a Bluetooth
  port, nor another board's) is opened at 1200 baud and closed, and the drive that comes within 10 s is taken; else it
  asks for BOOTSEL held while the board is plugged in, and waits 30 s more. `--port` gives the drive, or the program's
  port when it is no folder.
- **More than a serial port.** A program can make the board a USB keyboard, mouse, gamepad, MIDI device or drive beside
  the console, on all six boards: [USB devices](../hardware/usb-devices.md).
- **UART0 and UART1** are the program's serial ports alone (`Uart.Open(0, 0, 1, 115200)`). A firmware with the live
  loader (`chipsharp run --live`) keeps the loader, and its console, on UART0 exactly as on the Pico.
- **Its cost**: 4.3 KB of flash and 588 bytes of RAM in a program that writes nothing (the blink: 5,564 bytes and 596
  against 1,204 and 8); 1.7 KB more flash and 356 bytes less RAM than the UART0 console in one that uses both ways (the
  serial example: 8,828 bytes and 608 against 7,132 and 964).
- **In the simulator.** rp2040js has a model of the USB controller; `tools/rp2040-sim/run.mjs` puts a USB host on it
  (`usb-host.mjs`, the ATmega32U4 simulator's options and lines: Windows' enumeration, the port opened with DTR, each
  line as `USB: ...`, `--usb-send`, `--usb-open`, `--usb-touch`), and the stand-in boot ROM has `reset_usb_boot`, where
  the run stops. The host checks what the model does not: the address, the data toggles, each buffer made AVAILABLE in a
  write of its own, the STALLs, nothing sent before the port opens (`PicoUsbSimulatorTests`). rp2040js's own `USBCDC`
  helper (Wokwi's, for MicroPython) is not used: it neither sets the line coding nor waits to open the port.
