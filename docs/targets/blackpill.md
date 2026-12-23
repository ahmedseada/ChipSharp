# Black Pill (STM32F411CE)

The Black Pill is STMicroelectronics' STM32F411CE on WeAct Studio's board (`blackpill-f411`, the "MiniF4x1Cx" with a
25 MHz crystal and a USB-C port): one Cortex-M4 with FPU (ARMv7E-M: Thumb-2, the hardware divide, the DSP instructions
and a single-precision FPU), 96 MHz from the board's 25 MHz crystal, 512 KB of flash and 128 KB of SRAM, a heap of
96 KB. It is built through the `llvm` code generator (triple `thumbv7em-none-eabihf`, `-mcpu=cortex-m4
-mfpu=fpv4-sp-d16 -mfloat-abi=hard`) and ld.lld, on [the ARMv7-M base](bluepill.md#the-armv7-m-base) (the runtime
`armv7m`, the Blue Pill's), with the chip's facts as data (`targets/chip/stm32f411ce.json`, each with its source: ST's
RM0383 Rev 4, DS10314 Rev 8, PM0214 Rev 10 and ES0287 Rev 6) and its registers from ST's SVD (`chips/stm32f411ce.json`
over `chips/svd/STM32F411.svd`, as the cmsis-svd project keeps it, through the shared generator into
`stm32f411ce_registers.h`, `stm32f411ce_interrupts.h` and `stm32f411ce_pins.h`). On it run the whole language, with
the heap and the garbage collector, floats in the FPU, and the whole hardware contract: the pins with pull-ups and
pull-downs, the pin event on EXTI, the delays, the clock and the timer event, USART1 as the console both ways, serial
port 0 and the uart event, I2C1, SPI1, ADC1's ten inputs and its temperature sensor, and PWM on TIM1-TIM4. The build
writes the linked program, `Name.elf`, which `chipsharp flash` writes through an ST-LINK with ChipSharp's own client
([Flashing the Black Pill](#flashing-the-black-pill)).

**Not yet tried on a real board.** Everything here is built from ST's manuals and WeAct's schematic, and has run in
Renode only ([The Black Pill in Renode](#the-black-pill-in-renode)), not on a Black Pill yet (the owner's, a WeAct
Black Pill STM32F411CEU6 with a 25 MHz crystal and an ST-LINK V2 clone, is on order). What the chip does not do is in
[The Black Pill limits](#the-black-pill-limits).

```powershell
cd examples\blackpill-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillBlink.dll -t blackpill-f411      # chipsharp-output\blackpill-f411\BlackPillBlink.elf
chipsharp flash bin\Release\net10.0\BlackPillBlink.dll -t blackpill-f411      # builds, then writes it through an ST-LINK
```

```
...\chipsharp-output\blackpill-f411\BlackPillBlink.elf
flash 2.8 KB of 512 KB (0.5%), SRAM 56 bytes of 128 KB (stack 8 KB reserved)
```

## What the chip has

| | Black Pill (`blackpill-f411`) |
|---|---|
| The program's core | One Cortex-M4 with FPU (ARMv7E-M): float in the FPU (FPv4-SP), double compiler-rt's in software, exactly IEEE 754 |
| CPU clock | 96 MHz: the start-up runs the PLL from the board's 25 MHz crystal (HSE / 25 * 192 / 2, its 48 MHz output USB's), the regulator at scale 1, the flash at three wait states with its prefetch and caches (RM0383 5.4.1, 6.3.2, 3.4.1) |
| Memory for the program | 512 KB of flash at 0x08000000, 128 KB of SRAM at 0x20000000 |
| Heap, stack | 96 KB of heap, 8 KB of stack, 24 KB for the static fields; a program without objects is built without the heap |
| Flash, the image | The .elf, which ChipSharp's own ST-LINK client writes into the flash through SWD and reads back |
| USB, the console | The board's USB-C port is the chip's own USB OTG FS; on `blackpill-f411` the console is USART1 at 115200 baud on PA9 (TX) and PA10 (RX), through a USB-UART adapter (CP2102, CH340G, PL2303); on `blackpill-f411-usb` it is the USB-C port itself, a CDC serial port ([The console on the USB port](#the-console-on-the-usb-port-blackpill-f411-usb)) |
| Time | SysTick, counting the core's 96 MHz: the clock, 96 counts a microsecond; TIM5's compare (32 bits), the alarm of the delays and the timer event |
| Pins a program has | PA0-PA12, PA15, PB0-PB10, PB12-PB15, PC13 (the chip's package has no PB11; the board's PC14 and PC15 are the 32.768 kHz crystal's; the chip's PA13 and PA14 are SWD's, PH0 and PH1 the 25 MHz crystal's) |
| Serial ports | One: USART1 on PA9 and PA10, 1465 to 6 M baud (115200 is 0.04% fast) |
| I2C | I2C1 as bus 0, SDA PB7, SCL PB6 (5 V tolerant): 5861 Hz to 400 kHz |
| SPI | SPI1 as bus 0, SCK PA5, MOSI PA7, MISO PA6: 375 kHz to 48 MHz |
| As a device | On another board's bus: [I2C target](../hardware/i2c-target.md) on the same pins, to 400 kHz; [SPI peripheral](../hardware/spi-peripheral.md) with the select on PA4, all four modes, to 4 MHz (faster when no transfer is longer than its reply) |
| Analog inputs | Ten, PA0-PA7, PB0, PB1: 12 bits against VDDA (3.3 V); the temperature sensor, by the chip's own calibration |
| PWM | Sixteen outputs: TIM1's channels on PA8-PA11, TIM2's on PA0-PA3, TIM3's on PA6, PA7, PB0, PB1, TIM4's on PB6-PB9; one frequency a timer, 1 Hz to 48 MHz |
| Storage | The 128 KB sectors 5-7 after the program (384 KB, less a sector the program reaches into). Erased 128 KB, written a byte at a time; the code waits about 1 s (2 s at most) an erase, and serial bytes that arrive meanwhile are lost ([Storage](../hardware/storage.md)) |
| SD bus | On `blackpill-f411-usb`: `SdCardSdio` on PB15, PA6, PB7, PA8, PA9 and PB5, up to 24 MHz ([SD card on the SD bus](../components/sd-card-fat.md#sd-card-on-the-sd-bus)); not on `blackpill-f411`, whose console is on PA9 |
| The board's LED | PC13 (pin 45), the blue one, lit while the pin is low |
| The board's button | KEY on PA0 (pin 0), to GND through 330 ohms: low while pressed, with `Pull.Up` |
| Wokwi's part | None |

## Setting up for the Black Pill

`chipsharp setup -t blackpill-f411` installs LLVM (and probe-rs with `--with-fallback`), and with `--with-emulators`
Renode: [Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| LLVM (clang and ld.lld, 23.1) | The `llvm` code generator's toolchain, the Pico's and the Blue Pill's too; its Arm target builds the Cortex-M4 and its FPU |
| [probe-rs](https://probe.rs) 0.32 | Only for `--flasher probe-rs`: the portable `probe-rs-tools-x86_64-pc-windows-msvc.zip` from its releases, unpacked to `D:\Tools\probe-rs` (or anywhere: `CHIPSHARP_PROBE_RS` names it, or the PATH has it) |
| An ST-LINK V2 (a clone will do), V2-1 or V3 | ChipSharp's own flasher, and probe-rs, need a V2's firmware V2J26 or later (ST's [STSW-LINK007](https://www.st.com/en/development-tools/stsw-link007.html) updates a clone too) and, on Windows, ST's [STSW-LINK009](https://www.st.com/en/development-tools/stsw-link009.html) driver or WinUSB (with [Zadig](https://zadig.akeo.ie)) |
| A USB-UART adapter | For the console of `blackpill-f411`: CP2102 (Silicon Labs' driver), CH340G (WCH's), PL2303 (Prolific's). `blackpill-f411-usb` needs none: its console is the USB-C port, which Windows' own CDC driver takes |

## Flashing the Black Pill

`chipsharp flash Name.dll -t blackpill-f411` builds the program, then writes it through the ST-LINK.
ChipSharp's own ST-LINK client (`stlink`) leaves whatever mode the ST-LINK is in, checks its firmware (V2J26 or later on
a V2), enters SWD, checks that the chip on the wires is the target's (an STM32F411, by its core and its device id) and
that its flash is not read-protected, stops it at its first instruction, erases only the pages or sectors the program
touches, writes it, locks the flash, reads it all back and compares it byte for byte, then resets the chip, which runs
the program. With `CHIPSHARP_USB_TRACE=<file>` every USB transfer is written to the file. Not yet tried on a real board:
it is proven against models of the ST-LINK and the chip. With `--flasher probe-rs` it runs probe-rs twice instead
(`chipsharp setup -t blackpill-f411 --with-fallback` installs it), which also reaches a probe of another kind (a
CMSIS-DAP probe, such as a WCH-LinkE in its Arm mode, or a J-Link):

```
probe-rs download --chip STM32F411CE --verify --non-interactive --disable-progressbars Name.elf
probe-rs reset --chip STM32F411CE --non-interactive
```

`STM32F411CE` is probe-rs 0.32's name for the chip (`probe-rs chip list`; `STM32F411CEUx` finds the same one). Wire the
ST-LINK to the board's 4-pin SWD header: SWDIO to SWDIO (PA13), SWCLK to SWCLK (PA14), GND to GND, and 3.3 V to 3.3 V
unless the board has power from its USB-C port. `--port` picks the ST-LINK by its serial number when more than one is
plugged in (with `--flasher probe-rs`, the probe as probe-rs names it: `--port 0483:3748`, or `VID:PID:serial`). The runtime keeps HCLK running while the core sleeps (DBGMCU_CR's
DBG_SLEEP), so that the ST-LINK reaches a running program without the reset pin, which the 4-pin header does not have.
A chip that still does not answer (a program of another toolchain that took PA13 and PA14) needs
`"probeRs": { "connectUnderReset": true }` in a board file of your own and the ST-LINK's `RST` wired to the board's `R`
pin, or the board's NRST button held while the flash starts (both flashers read the setting). When it fails, the
message says what is likely wrong: no ST-LINK, the driver, the ST-LINK's firmware, two ST-LINKs, the wires or the
board's power, the wrong chip (an F401 is not taken for the F411), a read-protected or write-protected flash, a byte
that reads back wrong.

**Other probes.** A CMSIS-DAP v2 probe (a Raspberry Pi Debug Probe or debugprobe 2.2.0 or later, a WCH-LinkE in its Arm
mode, a DAPLink with v2 firmware) writes the board too with ChipSharp's own client: `chipsharp flash ... --flasher
cmsis-dap` (it reads the same settings; a probe with CMSIS-DAP v1 alone, and a J-Link, take `--flasher probe-rs`). On
Windows its v2 interface gets WinUSB by itself; on Linux it needs a udev rule (the message gives the line). Not yet
tried on a real probe: proven against a model of the probe and the chips.

**Through USB, by hand.** The chip's ROM bootloader takes a program through the USB-C port in DFU mode, with no probe
(RM0383 2.4: BOOT0 high, BOOT1 low, and an HSE of a whole number of MHz from 4 to 26, as the board's 25 MHz is; ST's
AN2606): hold the board's BOOT0 button, press and let go of NRST, let go of
BOOT0, and the board shows up as the ROM's USB DFU device. ChipSharp does not run this itself (dfu-util,
the usual tool, publishes no sha256 of its Windows build, only MD5 sums), but the .elf converts and writes by hand:

```
llvm-objcopy -O binary chipsharp-output\blackpill-f411\Name.elf Name.bin
dfu-util -a 0 -s 0x08000000:leave -D Name.bin
```

(On Windows the bootloader needs WinUSB, with Zadig, for dfu-util; ST's STM32CubeProgrammer writes the .elf through it
too.)

## The Black Pill's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take port * 16 + bit: PA0-PA15 are 0-15, PB0-PB15 16-31, PC13 45.
`chipsharp check -t blackpill-f411` names them as ST does ("pin 13 (PA13)"), and refuses a pin the board does not give
a program.

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0 | `A0`, the KEY button | ADC IN0; TIM2's PWM channel 1; the KEY button to GND (`Pull.Up`: low while pressed) |
| 1-3 | `A1`-`A3` | ADC IN1-IN3; TIM2's PWM channels 2-4 |
| 4 | `A4` | ADC IN4 (an SPI flash chip's CS, when one is soldered on the board's back) |
| 5, 6, 7 | `A5`, `A6`, `A7` | SPI1's SCK, MISO, MOSI; ADC IN5-IN7; TIM3's PWM 1-2 on PA6, PA7 |
| 8 | `A8` | TIM1's PWM channel 1 |
| 9, 10 | `A9`, `A10` | USART1's TX and RX: the console; TIM1's PWM 2-3 |
| 11, 12 | `A11`, `A12` | the USB-C port's D- and D+; TIM1's PWM 4 on PA11 (on `blackpill-f411-usb` the USB console's, no pin of the program's) |
| 15 | `A15` | (JTAG's JTDI after reset: a program's once it sets it) |
| 16, 17 | `B0`, `B1` | ADC IN8, IN9; TIM3's PWM 3-4 |
| 18 | `B2` | BOOT1, pulled down by the board (10K) |
| 19, 20 | `B3`, `B4` | (JTAG's JTDO and JTRST after reset: a program's once it sets them) |
| 22, 23 | `B6`, `B7` | I2C1's SCL and SDA; TIM4's PWM 1-2 |
| 24, 25 | `B8`, `B9` | TIM4's PWM 3-4 |
| 21, 26, 28-31 | `B5`, `B10`, `B12`-`B15` | plain pins |
| 45 | `C13` | the board's LED (lit low); 2 MHz and 3 mA at most, and never a source of current |

## The console

`Console.Write` goes to USART1's TX, PA9, and `Console.Read` reads its RX, PA10, at 115200 baud, 8N1 (BRR 833: 115246
baud, 0.04% fast). A failure prints .NET's message there (`Unhandled exception. System.IndexOutOfRangeException:
...`), what the port still holds is sent, and the program stops at the failure stop (BKPT).

### The console on the USB port (`blackpill-f411-usb`)

The board `blackpill-f411-usb` is `blackpill-f411` with `"consolePort": "usb"`: the console is the board's USB-C port,
which is wired straight to the chip's OTG_FS (PA11 D-, PA12 D+), as a USB CDC ACM serial port (a "USB Serial Device"
that Windows 10 and 11 bind their own `usbser.sys` to, no driver to install). It is the Pico's (`pico-usb`), the
RP2350-Zero's and the Pro Micro's console: the same device and descriptors (Arduino's CDC function), pid.codes' test
ids **1209:0001** (for testing only), the product name "ChipSharp Black Pill". **Not yet tried on a real board.**

- **What the PC sees.** The chip starts its USB with the program: OTG_FS's clock (its 48 MHz is the PLL's Q output,
  which the start-up makes anyway), PA11 and PA12 on AF10, the core through its soft reset, the transceiver on, device
  mode, then the core's own 1.5 kOhm pull-up on D+ (the board has none of its own). VBUS reaches no pin of the chip's
  (PA9 is USART1's TX), so the core's VBUS sensing is off (GCCFG's NOVBUSSENS, RM0383 22.5). Endpoint 0 answers the
  enumeration and CDC's requests; a bulk IN and a bulk OUT endpoint of 64 bytes carry the console both ways; the
  interrupt IN endpoint never sends.
- **The driver** is `chipsharp_dwc2_usb.c`, Synopsys' DWC2 core in device mode, shared with the STM32H743 (whose OTG
  core is the same): slave mode, every byte through the FIFOs, a packet at a time; SET_ADDRESS taken before its status
  stage, as the core wants (RM0383 22.17.5); every wait for the core bounded, so that a core that does not answer never
  stops the program. ES0287's OTG_FS errata are met by its design (2.12.1: the transmit FIFO is written only in the USB
  interrupt or with interrupts masked; 2.12.6: DCFG is never read back).
- **Output before the port is open is dropped**, as on the Pro Micro: `Console.Write` sends only while the PC has the
  port open (DTR or RTS on; a .NET `SerialPort` needs `DtrEnable = true`). Bytes wait in a 256-byte buffer; when the PC
  takes nothing for about 100 ms (up to about 230 ms on the STM32F103 and F411: the wait ends at the SysTick interrupt
  after it) they are dropped until it takes some. What the PC sends waits in a 256-byte buffer, and the PC is told to
  wait (NAK) while it is full, so nothing typed is lost.
- **The 1200-baud touch** (opening the port at 1200 baud and closing it) **restarts the program**: the device leaves the
  bus for 10 ms, then the chip resets (SYSRESETREQ), and the port comes back. The Black Pill is flashed through the
  ST-LINK, which needs no touch; ST's ROM DFU through USB stays a way by hand ([Flashing the Black Pill](#flashing-the-black-pill)).
  After the program has ended or failed, and after a fault, the chip goes on answering the PC.
- **USART1** is then Uart's port 0 alone (`Uart.Open(0, 9, 10, 115200)`), and PA11 and PA12 are no pins of the
  program's: `chipsharp check` refuses them as pins, pin events and PWM outputs, and the runtime ignores them as it
  ignores PA13.
- **Its cost**: 4.4 KB of flash and 732 bytes of SRAM in a program that writes nothing (the blink: 7,376 bytes and 792
  against 2,868 and 60); 3.7 KB more than USART1's console in one that uses both ways (`blackpill-usb-serial`: 10,128
  bytes and 808 against 6,332 and 136 on `blackpill-f411`). Of it the driver is 2.9 KB, the chip's file 0.5 KB, the CDC
  function 1.8 KB.
- **In Renode** (`BlackPillUsbRenodeTests`): Renode's model of the DWC2 core at OTG_FS's place, with its USB host
  terminal on it, enumerates the device, opens the port and types into it ([The Black Pill in Renode](#the-black-pill-in-renode)).

On a real board: flash it as `blackpill-f411` (`chipsharp flash bin\Release\net10.0\BlackPillUsbSerial.dll -t
blackpill-f411-usb`, the ST-LINK on the SWD header, the USB-C cable plugged into the PC), then the PC shows a "USB Serial
Device (COMn)", USB 1209:0001; open it in a terminal that sets DTR (PuTTY, the Arduino IDE's serial monitor), any speed
but 1200, and press Enter.

## The Black Pill's runtime

`src/ChipSharp.Runtime.Stm32f411` on [the ARMv7-M base](bluepill.md#the-armv7-m-base), which turns the FPU on at reset
(CPACR) before anything else runs:

- **The clock.** PWR's clock on and the regulator at scale 1 (VOS 11, while the PLL is off), the HSE on, the PLL from
  it (PLLM 25, PLLN 192, PLLP 2, PLLQ 4), PLLON, then VOSRDY, the flash's three wait states with its prefetch and both
  caches, APB1 / 2 (48 MHz), APB2 / 1 (96 MHz), SW = PLL: the steps of ST's SetSysClock for the STM32F411. Each clock
  turned on is read back before its peripheral is used (ES0287 2.2.7). SysTick counts the core's 96 MHz down from
  96 * 2^17 - 1, so a round is 2^17 microseconds exactly and the time is the rounds and the round's counts / 96 (the
  base's `armv7m_systick.c`). TIM5, a 32-bit timer, counts microseconds (96 MHz / 96), its channel 1 the alarm, never
  armed more than 50 ms ahead (as the Blue Pill's TIM4), so that while a deadline waits the clock is read at least
  every 50 ms, well within SysTick's round.
- **The events.** The timer event on TIM5's compare (IRQ 50); the pin event on EXTI's 16 lines, a pin of each number
  at a time (SYSCFG_EXTICR), their interrupts EXTI0-4, EXTI9_5 and EXTI15_10; the uart event from USART1's receiving
  (IRQ 37). The events are numbered past the NVIC's 86 (86 timer, 87 pin, 88 uart): the runtime's handlers call the
  program's methods.
- **The pins.** The STM32F4's GPIO: MODER, OTYPER, OSPEEDR, PUPDR, IDR, ODR, BSRR and AFRL/AFRH; a pull is PUPDR's,
  apart from the output's level (the STM32F1's is ODR's bit); a peripheral's pin is its alternate function (AF1 TIM1
  and TIM2, AF2 TIM3 and TIM4, AF4 I2C1, AF5 SPI1, AF7 USART1: DS10314 Table 9).
- **The buses.** USART1, I2C1 and SPI1 are the STM32F1's peripherals (the same registers and flags), so their code is
  the Blue Pill's with the F4's pins and clocks: I2C1 at 48 MHz / (2 or 3 * CCR), with the bus recovery when a device
  holds it; SPI1 at 96 MHz / 2 to 256.
- **The analog inputs and PWM.** ADC1 at 24 MHz (PCLK2 / 4), 480 cycles a sample, started by SWSTART, no calibration
  to run (the F4's ADC has none); the temperature by the chip's own two readings at 30 and 110 degrees (DS10314 Table
  72), a line through them. PWM mode 1 on TIM1-TIM4, the fewest divider that holds the frequency, TIM1's outputs on
  with MOE.

## What runs on the Black Pill

The whole language: the Black Pill has a heap, so objects, strings made at run time, the collections and the garbage
collector, as on the Blue Pill and the Pico; floats are the FPU's (`vadd.f32`, `vmul.f32`, `vdiv.f32`), doubles
compiler-rt's. In Renode, 17 of the conformance suite's 20 cases run and pass, the Blue Pill's 17: the pins, their
pulls and the pin event, the delays, the timer event, the clock, the console both ways, the serial port and its event,
PWM, and a failure's stop and message; I2C, SPI and the analog input are built and linked but have nothing to run
against there ([The Black Pill in Renode](#the-black-pill-in-renode)).

## Examples for the Black Pill

The Blue Pill's examples, on the Black Pill: the same programs, the board's own KEY button in place of a button on
PB12; and a command prompt on the board's own USB-C port. Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t
blackpill-f411` (`-t blackpill-f411-usb` for `blackpill-usb-serial`) in their folders, or flashed with `chipsharp flash
...`; each has a `README.md` with its wiring.

| Example | What it does | Black Pill |
|---|---|---|
| `blackpill-blink` | blinks the board's LED (PC13) | 2.8 KB flash, 56 bytes SRAM |
| `blackpill-button` | the board's KEY (PA0) toggles the LED through the pin event | 4.4 KB, 56 bytes |
| `blackpill-timer-blink` | the timer event blinks the LED; Main prints the uptime | 13.7 KB, 256 bytes + heap |
| `blackpill-serial` | a command prompt on the console: on, off, blink, status | 27.8 KB, 1.2 KB + heap |
| `blackpill-traffic-light` | a traffic light, the KEY as the pedestrian button, a heartbeat, no heap | 7.1 KB, 76 bytes |
| `blackpill-classes` | the traffic light with records, classes, an iterator, a List | 18.2 KB, 1.1 KB + heap |
| `blackpill-servo` | a servo sweeps on PA8 (TIM1's PWM) | 6.9 KB, 100 bytes |
| `blackpill-adc-pwm` | a knob on PA1 (ADC1) sets an LED's brightness on PA8 (TIM1's PWM) | 9.9 KB, 108 bytes |
| `blackpill-lcd-clock` | a clock on an I2C LCD, its time from a DS1307 | 28.9 KB, 280 bytes + heap |
| `blackpill-spi-shift-register` | a 74HC595 on SPI1 counts 0 to 9 on a 7-segment digit | 6.7 KB, 64 bytes |
| `blackpill-storage` | a boot count kept in the chip's flash (sectors 6 and 7) with Settings | 11.0 KB, 64 bytes |
| `blackpill-usb-serial` | a command prompt on the board's own USB-C port (`-t blackpill-f411-usb`): on, off, status | 9.9 KB, 808 bytes |

In Renode, `blackpill-storage` counts its starts across resets of the core (the STM32F4's flash interface), and
`blackpill-spi-shift-register` sends each digit's byte on SPI1 and pulses its latch, with nothing on the bus;
`blackpill-adc-pwm` is built only, as the platform has no ADC ([The Black Pill in Renode](#the-black-pill-in-renode)).

## The Black Pill in Renode

ChipSharp has no simulator of its own for the STM32F411: the tests run its programs in [Renode](https://renode.io)
(Antmicro's emulator, MIT) 1.17.1, as the Blue Pill's ([The Blue Pill in Renode](bluepill.md#the-blue-pill-in-renode)
has the adapter, the portable release, and how a run is driven). Renode has no STM32F411 platform; its STM32F412
(`platforms/cpus/stm32f412.repl` over `stm32f4.repl`) is the closest, with the F411's peripherals at the F411's
addresses: the Cortex-M4F with its NVIC and SysTick, the STM32F4's RCC, PWR and flash interface (which answer the
start-up's HSERDY, PLLRDY, VOSRDY, LATENCY and SWS as they are written), GPIO A-K with EXTI, USART1-6, TIM1-14, I2C1-3
and SPI1-5; no ADC. The machine (`RenodeMachine.BlackPill`) is that platform with ChipSharp's overlay over it, and the
GPIO's model `Stm32Gpio` (MODER, OTYPER, PUPDR, ODR, BSRR), which the Blue Pill's adapter had written for the STM32F4
and which runs here first:

| What the overlay adds | Why |
|---|---|
| `sram` 128 KB, `flash` 512 KB | the STM32F412's are 256 KB and 2 MB |
| SysTick at 96 MHz | the platform says 72 MHz: the clock and the delays count SysTick's 96 a microsecond |
| TIM1-TIM5 at 96 MHz, USART1 at 96 MHz | the platform's 10 and 50 MHz timers would make TIM5's microseconds and the PWM wrong, and Renode's UART takes BRR's speed from its clock |
| Plain memory at SYSCFG (0x40013800) | the platform has no SYSCFG (every port's pin n reaches EXTI's line n): SYSCFG_EXTICR then reads back the port the runtime wrote, which the pin event looks at |

| Runs in Renode | Does not |
|---|---|
| 17 of the conformance suite's cases (`"blackpill-f411"`): the pins, the pull-up and pull-down, the pin event, the delays, Every and After, the clock, `Console.Write` and `Console.Read`, the serial port and its event, PWM's frequency and pulses, a failure's stop and message | I2C against a device (the controller is there and answers an address nobody has with a NACK, as the LCD clock shows, but the platform has none of the suite's devices and says nothing of the bus), SPI (the controller is there, but no loopback device and nothing said of the bus's mode and clock), the ADC (not in the platform): built and linked only |
| All eight examples (`BlackPillRenodeTests`): the blink, the KEY through the pin event, the timer blink, the serial prompt, the traffic light and the KEY, the classes' traffic light, the servo's pulses, the LCD clock with no LCD and its bus recovery on PB7 | A real board's timing to the cycle, the flash's wait states and the FPU's timing; the clock tree itself (the RCC answers, but Renode's clocks are the overlay's numbers) |
| The USB console (`BlackPillUsbRenodeTests`, `RenodeMachine.BlackPillUsb`): the overlay puts Renode's DWC2 core (`USB.DesignWare_USB_OTG`) at OTG_FS's 0x50000000 with its interrupt (NVIC 67) and Renode's USB host terminal (`USB.USB_UART`) on it, which enumerates the device, opens the port with DTR on and is the run's serial port 0: the example's prompt (Enter, on, status, the prompt before the port opened dropped) and a ConsolePort echo | The 1200-baud touch (the terminal never sends SET_LINE_CODING); the NAK of the OUT endpoint while the console's buffer is full (the model takes every packet: a test types after the prompt); the bus's own timing |

Three of Renode's models differ from the chip, which the tests allow for: its GPIO keeps no OTYPER (it reads 0: a
read-modify-write of it for one pin takes the open-drain bit off the others, so PB6 drives high a moment in the I2C
bus recovery, in Renode only), its GPIO holds PB3 and PB4 in their JTAG alternate function and pull, and its SysTick
interrupt finds the count not yet reloaded, so the base's handler counts no round (the next read of the clock counts
it; a program that sleeps two rounds, 262 ms, with no deadline and nothing reading the clock, loses one in Renode: on
the chip, SysTick has reloaded long before its handler reads it).

## The Black Pill limits

| What | Where it stands |
|---|---|
| The heap | 96 KB |
| The flash | 512 KB |
| Pins | PA13 and PA14 (SWD) and PH0 and PH1 (the 25 MHz crystal) are the chip's to keep; PC14 and PC15 the board's 32.768 kHz crystal's; the package has no PB11 |
| PC13 | The LED's pin sinks 3 mA at most and switches at 2 MHz at most (DS10314 Table 8); its toggling may disturb the 32.768 kHz crystal (ES0287 2.2.10), which ChipSharp does not use |
| USB | The console on `blackpill-f411-usb` (a CDC serial port; its 1200-baud touch restarts the program); on `blackpill-f411` not used. Flashing stays the ST-LINK's: the ROM's DFU bootloader is a way by hand |
| Serial ports, buses | One of each: USART1, I2C1, SPI1 (USART2 and USART6, I2C2 and I2C3, SPI2-SPI5 are not used) |
| The clock | 96 MHz, not the chip's 100: USB's 48 MHz needs it, and a board's `clockHz` other than 96 MHz is refused |
| A crystal that does not start | The start-up waits for it, before the program |
| **Not yet tried on a real board** | Everything has run in Renode only; I2C, SPI and the ADC not at all |
