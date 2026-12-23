# ESP32

See also: [ESP32 and ESP32-S3 (Xtensa)](esp32-esp32s3.md), what the two chips share: setting up, building and flashing, the two images, Xtensa, chipsim and the limits; and [AI-Thinker ESP32-CAM](esp32-cam.md), the ESP32's second board (`esp32-cam`).

## The ESP32's runtime

`src/ChipSharp.Runtime.Esp32` gives the ESP32-DevKitC the hardware contract's chip half: an ordinary ChipSharp program
blinks, reads buttons, runs timer and pin events, prints and reads on the console, and makes objects, on the board as it
comes (freestanding C on the registers of Espressif's SVD, every fact with its source).

- **The clock.** The ROM leaves the CPU on the 40 MHz crystal after a power-on reset; ESP-IDF's bootloader (what
  `Name.bin` runs behind: Wokwi, a devkit with its factory bootloader) leaves it on the PLL at 80 MHz, and APB, which
  the timers and UART0 count, follows the CPU's source. So the start-up puts the CPU and APB on the crystal itself,
  ESP-IDF's `rtc_clk_cpu_freq_to_xtal(40, 1)` (the divider 1, REF_TICK's 39, `SOC_CLK_SEL` the crystal, the digital
  core's voltage 1.10 V), after UART0 has sent what it holds, and sets UART0 back to 115200 baud at 40 MHz. Proved in
  QEMU, which models the clock source and the timers' clock: the same program, booted by the ROM and behind both
  bootloaders (espflash's ESP-IDF v6.1 and arduino-esp32's v5.5), times 200 ms delays at 200 ms by both its own clock and
  RTC_CNTL's slow clock, which the switch does not move; without the switch, behind a bootloader, they took 100 ms.
  `"clockHz"` is 40000000; the build takes no other.
- **Pins**: GPIO 0-19, 21-23, 25-27 and 32-39 (20 is the ESP32-PICO-V3's alone; 24 and 28-31 do not exist), through the
  GPIO matrix's simple output and the IO MUX (whose registers are not in GPIO order: a table). GPIO 34-39 are inputs only
  without pulls: `Pin.Output` and a pull on them do nothing. The RTC pads (0, 2, 4, 12-15, 25-27, 32-39) take their
  pulls in RTCIO (`RUE`, `RDE`): IO MUX's `FUN_WPU` and `FUN_WPD` do nothing there (ESP32 errata GPIO-3.6), the classic
  ESP32 bug; an RTC pad is given back to the IO MUX (`MUX_SEL` cleared) when a pin is set up. `chipsharp check` refuses
  GPIO 6-11 (the module's flash), 37 and 38 (the chip's, but neither the WROOM-32 nor the DevKitC's headers bring them
  out) and the numbers the chip does not have.
- **Time**: the delays, `Stopwatch`, `Environment.TickCount64` and `DateTime.Now` on TIMG0's timer 0 (APB over 5, 8 ticks
  a microsecond, from 0 at start-up), the timer event on timer 1; an alarm whose time has passed is set again a few
  microseconds ahead (the ESP32's comparator may miss it, as ESP-IDF's `esp_timer` knows). The waits sleep (`WAITI 0`,
  which unmasks and waits in one instruction, so no interrupt is slept through).
- **The pin event** on the GPIO's level interrupts, not its edge ones: an edge can be lost when the status registers of
  its group are written (ESP32 errata GPIO-3.14, every revision); as the errata says, the level the pin is not at
  interrupts, and the handler turns it the other way and tells a rising change from a falling one.
- **Interrupts** through the interrupt matrix to level-1, level-triggered CPU interrupts that are not the core's own nor
  ESP-IDF's Wi-Fi's: 2 the delays, 3 the timer event, 9 the GPIO, 12 UART0's input for the console, 13 the serial ports
  a program opens and `Uart.Watch`'s software interrupt (`esp32_chip.h`); every other source routed to 6 (none).
- **The console** on UART0 (GPIO 1 TX, GPIO 3 RX), the DevKitC's USB port, at 115200 baud, both ways: writes through the
  FIFO's AHB address (errata CPU-3.3), reads with the interrupts masked (CPU-3.21, UART-3.17), `Console.Read` asleep
  until UART0's interrupt (RXFIFO_FULL or the line's timeout); .NET's messages for a failure, then the failure stop.
- **The heap**: 256 KB of DRAM's 320 KB, the shared allocator and collector. DRAM is SRAM2 from `0x3FFB0000` (192 KB)
  and all of SRAM1 (128 KB, `0x3FFE0000`-`0x3FFFFFFF`), one run of addresses on the data bus:
  - the constants and variables first (48 KB, of which the corpus needs 14 KB at most), the only part the image loads,
    so it stays clear of the ROM's data and stack in SRAM1 while the ROM boots;
  - then the heap (256 KB; it was 128 KB before SRAM1 joined it);
  - then the stack (16 KB) at the top of SRAM1;
  - the code is in IRAM's 128 KB. A program too big for IRAM and DRAM runs its own code from the flash instead
    (IROM, up to 3.2 MB from `0x400D0020`) and keeps its constants there (DROM, up to 4 MB from `0x3F400020`), read
    through the PRO CPU's cache; the runtime stays in IRAM and DRAM (see [Memory](../language/memory.md)'s
    "Code in the flash on the ESP chips"). A program that fits is built as before.

  Once the ROM has jumped to the program, its stack and data in SRAM1 are free: ChipSharp calls none of the ROM's UART,
  delay or interrupt functions, whose data is at `0x3FFE0000`-`0x3FFE0440`. The ROM's SPI flash functions keep theirs
  in SRAM2's first bytes (`0x3FFAE000`), which DRAM leaves out. Left out too: SRAM0's first 64 KB (the flash caches,
  instructions only) and the RTC memories (8 KB each). On a board whose heap is in its PSRAM (the
  [ESP32-CAM](esp32-cam.md)'s 4 MB: `link.heap`), the heap is the PSRAM and SRAM1 instead, which the runtime brings up
  and maps through the cache before the program's first object (`esp32_psram.c`); DRAM then keeps only the constants,
  the variables and the stack, in SRAM2's 192 KB.

  On the ESP32-DevKitC the heap also takes the module's PSRAM when it has one (a WROVER: 4 MB in the cache's window;
  not a WROOM-32). The board file lists it after DRAM. A program that makes objects brings it up when its heap starts;
  it joins the heap when it answers and the chip is of revision 3 (the ESP32-D0WD-V3 of a WROVER-E), and otherwise the
  program runs on DRAM without an error. Revisions 0 to 2 need code built with the PSRAM cache bug's fix, which would
  change every image of the board. With the PSRAM in the heap, GPIO16 and 17 are its own: leave them alone in a program
  that makes objects (see [Memory](../language/memory.md)).

Each part is only in a program that uses it (the GPIO's interrupt handler, too, through a pointer the first `Pin.Watch`
sets, and the serial ports' through one the first `Uart.Open` sets: a program that uses no peripheral carries that
pointer and the 15-byte stub that calls it, and nothing else of them).

**How it was proved.** In chipsim's `esp32` (the conformance suite's `esp32-devkitc` cases: pins and pulls, inputs,
the pin event, the delays, the timer event, `After`, the clock, the console both ways, a failure, the pull's link) and
in Espressif's QEMU (`tests/ChipSharp.Tests/Qemu/Esp32RuntimeQemuTests.cs`, on the tests' QEMU runner: the timing
under the three boot routes, `Console.ReadLine` with UTF-8, the timer event and a failure's message; the conformance
suite's console cases, and the backend suite's corpora on `esp32-devkitc+qemu`: all 159 programs, objects, strings,
collections and the collector among them, print what .NET prints). QEMU's esp32 machine does not model the GPIO (its
registers read 0, no input, no interrupt), the IO MUX, RTCIO or APB_CTRL (unimplemented devices): there the register
writes are what QEMU's memory trace (`-d trace:memory_region_ops_write`) logs, checked against the TRM; and chipsim,
which models the pins, takes an RTC pad's pulls from RTCIO as the chip does.

## The ESP32's peripherals

`Uart`, `I2c`, `Spi`, `Adc` and `Pwm` are in `src/ChipSharp.Runtime.Esp32` too (`esp32_uart.c`, `esp32_i2c.c`,
`esp32_spi.c`, `esp32_adc.c`, `esp32_pwm.c`, their shared helpers in `esp32_bus.h`), freestanding C on the registers,
each fact with its source in the TRM (v5), the errata or ESP-IDF (v5.5). ChipSharp.Components' drivers run on the
DevKitC as they are, only the pins changed: the I2C LCD, the DS1307, `SevenSegment` to a 74HC595 over SPI. Most of the
peripherals reach their pins through the GPIO matrix, so they go on nearly any pin; the board's `pinFunctions` are the
ones `chipsharp check` takes (never the flash's GPIO 6-11; 34-39 only as inputs). It warns where a program uses one
of the strapping pins, GPIO 0, 2, 5, 12 and 15, and says what to mind (`esp32-devkitc`'s `"pinWarnings"`); GPIO 0
read as an input, the Boot button's use, gets no warning.

A card on the chip's 4-bit SD bus (`SdCardSdio`) goes on fixed pins, GPIO 14, 15, 2, 4, 12 and 13, and a pull-up on GPIO 12
keeps the DevKitC from starting. Read [The ESP32's pins](../hardware/sd-bus.md#the-esp32s-pins) before you wire one, or put the
card on an SPI bus with `SdCard`, on nearly any pins.

```csharp
Uart.Open(1, tx: 27, rx: 26, baud: 115_200);                           // UART1, through the GPIO matrix
I2c.Open(0, sda: 21, scl: 22, frequency: 400_000);                     // I2C0 on the DevKitC's usual pins
Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 40_000_000, mode: 0);  // SPI3 (VSPI) on its own IO MUX pins
Adc.Input(36);                                                         // ADC1's channel 0: 0 to 4095
Pwm.Output(4, 50);                                                     // the LEDC: a servo's 50 Hz
```

- **Serial ports**: UART0 on GPIO 1 and 3 alone (the console's: `Uart.Open(0, 1, 3, baud)` sets the console's speed
  too, and `Console.Read` reads the port's buffer from then on), UART1 and UART2 on any pins (TX one that can drive, RX
  any); arduino-esp32's 27 and 26 for UART1 and 25 and 4 for UART2 are free on the DevKitC (UART1's own IO MUX pins are
  the flash, UART2's the WROVER's PSRAM). 39 to 5,000,000 baud from the APB's 40 MHz (115200 is 115212, 0.01% fast).
  From `Open` on, CPU interrupt 13 moves the bytes from a port's 128-byte FIFO into its 256-byte buffer, on
  RXFIFO_FULL (over 16 bytes) or the line's timeout (16 bits: RX_TOUT counts 8 bit times on the ESP32), and a program
  that polls takes the FIFO's bytes before that
  ([How soon a byte is there](../hardware/uart.md#how-soon-a-byte-is-there)); the uart event runs in it,
  and `Uart.Watch` runs it at once for bytes that already wait, through the interrupt matrix's software interrupt, its
  reason kept in memory as ESP-IDF's crosscore code keeps it. The FIFOs as the errata want: written through their AHB
  address (CPU-3.3), read with the interrupts masked (CPU-3.21, UART-3.17), the receive FIFO emptied by reading it
  (ESP-IDF: its RXFIFO_RST does not work; UART2 has none).
- **I2C**: bus 0 (I2C0) and 1 (I2C1) on any two pins that can drive, open-drain with the chip's pull-ups (weak: a bus
  wants its own resistors), 1221 Hz to 1 MHz (100 and 400 kHz exactly). The ESP32's command-list controller, the ESP32's
  own op codes (RSTART 0, WRITE 1, READ 2, STOP 3, END 4), a longer transfer several lists of up to 32 bytes; its quirks as
  ESP-IDF works round them: the TX FIFO written through AHB and the RX FIFO read through DPORT (the TRM says it has no
  FIFO mode; ESP-IDF uses it with these two rules); a NACK stops the list without a STOP, so the runtime sends one; the
  ESP32 has no FSM reset and no hardware bus clear, so after a time-out, ten NACKs in a row or a bus left busy, the
  controller is reset and the bus cleared by hand (up to nine SCL clocks while SDA is low, then a STOP); the SCL stretch
  time-out ten bus clocks of APB cycles (its 20-bit TO); SCL high for HIGH_PERIOD + 6 + the filter's 7 cycles.
- **SPI**: bus 0 is SPI2 (HSPI) and bus 1 SPI3 (VSPI) (SPI0 and SPI1 are the flash's). On the bus's own IO MUX pins
  (SPI2: SCK 14, TX 13, RX 12; SPI3: 18, 23, 19) up to the APB's 40 MHz; on others, through the GPIO matrix, up to
  13.3 MHz with an rx pin (the matrix delays an input two APB cycles, 50 ns at 40 MHz: TRM v5.9, 20.4.2; a full-duplex
  read at APB / 2 would need dummy cycles, so the top is the APB over 3, as ESP-IDF's `spi_hal_get_freq_limit` works it
  out) and 20 MHz without one (outputs are not delayed); 77 Hz up, the nearest at or below; modes 0 to 3, MISO sampled
  late where ESP-IDF's timing says (`MISO_DELAY_MODE`, with `CK_I_EDGE` as the reset and ESP-IDF leave it). The CPU moves the bytes, 64 a transaction (SPI_W0-W15), no DMA. On the DevKitC
  SPI3's pins are free; SPI2's are JTAG's, and GPIO12 a strapping pin (a device that drives it high at reset makes the
  flash 1.8 V).
- **As a device on another board's bus**: `SpiPeripheral` on SPI2 or SPI3, on any of the board's pins (RX any, SCK, TX
  and the select ones that can drive), all four modes, to 3.3 MHz (APB / 12, through the GPIO matrix: TRM v5.9, 20.4.2),
  64 bytes a transfer, in the controller's data registers: its DMA loses transfers whose length is not a multiple of 4. The
  select pin's edges come by the GPIO block's second interrupt output (GPIO_NMI, an ordinary interrupt of level 1 on CPU
  interrupt 8), so `Pin.Watch` on other pins goes on beside it. It drives its TX when it is not selected too
  ([SPI peripheral](../hardware/spi-peripheral.md)). **No `I2cTarget`**: this chip's I2C controller cannot hold the clock as
  a device, so a late answer would be lost, and `chipsharp check` says so ([I2C target](../hardware/i2c-target.md#what-each-chip-does)).
- **Analog inputs**: ADC1's GPIO 32-39 and ADC2's 0, 2, 4, 12-15 and 25-27 (on the DevKitC's headers 36, 39, 32-35, 4, 13,
  14 and 25-27: no strapping pin), 12 bits (0 to 4095), every one at 12 dB, one conversion at a time on the RTC
  controllers as ESP-IDF's `adc_oneshot` does it. ADC2 belongs to Wi-Fi while Wi-Fi runs; the freestanding build runs no
  Wi-Fi, so both are the program's. `Adc.Volts` is the reading over 4096 times 3.0 times the chip's Vref, from its eFuses (1100 mV
  without one: 3.3 V), ESP-IDF's line for 12 dB without its offset (about 142 mV), its curve above a reading of about
  2880 or the two-point calibration; the datasheet's accurate range 150 to 2450 mV. Errata GPIO-3.11: powering the ADC
  pulls GPIO 36 and 39 low for about 80 ns, once, at the first `Adc.Read`. The first `Adc.Read` also takes the DACs'
  power from ADC1's controller (`SAR1_DAC_XPD_FSM` 0, as ESP-IDF's `dac_ll_sync_by_adc(false)`): at its reset value
  an ADC1 conversion would make GPIO 25 and 26 put out a voltage. **No temperature sensor**: the TRM documents
  none and ESP-IDF's driver does not support the ESP32, so `adcTemperature` is false and `chipsharp check` refuses
  `Adc.Temperature` (a program that reaches it all the same stops with a `PlatformNotSupportedException`).
- **PWM**: the LEDC's 16 channels on any pin that can drive: 8 high-speed on 4 timers, used first, then 8 low-speed on
  4 more; outputs at one frequency share a timer, so 8 frequencies at once (a ninth stops the program, saying so), 1 Hz to
  1 MHz from the APB. The finest resolution that fits, up to 19 bits (at 20, ESP-IDF says, 100% is not reachable), and of
  it and the four below the one whose divider comes nearest: 1 kHz exactly at 14 bits, a servo's 50 Hz at 16 (a step of
  0.305 µs: 1500 µs is 1499.94). A low-speed timer and channel take new settings on their PARA_UP; on the ESP32 a duty must
  be taken before the next is set (DUTY_START clears), so a second within a period waits for it. No fades (so errata
  LEDC-3.12's decremental fade cannot happen).
- **Analog outputs**: the two 8-bit DACs, `Dac` on GPIO 25 (DAC1) and 26 (DAC2), 3.3 V * step / 255. `Output` starts at
  0 V, a new step is one register write, `Stop` holds 0 V for 10 microseconds before the DAC goes off (see
  [Analog outputs](../hardware/dac.md)). In chipsim only: Espressif's QEMU has no DAC model.
- **Pulse counters**: the PCNT's 8 units, each a pin's rising edges, on any input through the GPIO matrix, up to about
  10 MHz; the 16-bit counters made 32 bits by each call (call at least once every 32767 edges); `Measure` timed by
  CCOUNT; `Gate` by a second unit that counts falling edges, polled with interrupts masked, in step with an 8 MHz
  Padauk part's calibration loop in chipsim ([Pulse counters](../hardware/pulse-counter.md)).
- **Bit streams**: `Bitstream` (and so `Ws2812Pin`'s WS2812 LEDs) on the RMT's 8 channels, a pin each, any pin that can
  drive through the GPIO matrix; times in ticks of 25 ns. Not yet tried on a real board: chipsim's model of the RMT only
  ([Bit streams](../hardware/bitstream.md#the-esp32)).

Sizes, from `chipsharp build -t esp32-devkitc` of short programs that use one peripheral each:

| Program | IRAM (code) | DRAM (constants, variables) |
|---|---|---|
| A blink (no peripheral) | 3.7 KB | 568 bytes |
| UART1's echo (`ReadByte`, `WriteByte`) | 5.8 KB | 2.3 KB (the three ports' state and buffers, 828 bytes) |
| An analog input printed every 500 ms | 5.4 KB | 952 bytes |
| A 74HC595 over SPI3 (`Spi.Write`, a latch pin) | 5.7 KB | 1.6 KB |
| A servo (`Pwm.Output` at 50 Hz, `PulseMicroseconds`) | 8.0 KB | 1.7 KB |
| The I2C LCD (`Lcd.Line`, `Lcd.Write` of a number) | 8.3 KB | 1.7 KB |
| The DS1307 read, its seconds printed | 9.3 KB | 2.0 KB |
| `esp32c5-lcd-clock`, built for the DevKitC unchanged | 32.5 KB | 4.5 KB + 256 KB heap |

**How it was proved.** In chipsim's `esp32`, which models the ESP32's UART1 and UART2, LEDC, I2C, SPI2 and SPI3 and SAR
ADC and the GPIO matrix's peripheral signals (`src/ChipSharp.Simulators/Esp32`): the conformance suite's peripheral and
serial cases on `esp32-devkitc`, the drivers end to end (`tests/ChipSharp.Tests/Xtensa/Esp32ComponentsTests.cs`: the
LCD's text, the DS1307 running and halted, the 74HC595), and `Esp32PeripheralTests.cs`: both serial ports both ways and
the uart event, PWM in both groups and a servo's pulse, a ninth frequency's message, SPI's clocks on the IO MUX and
through the matrix and a 100-byte transfer, an I2C device that holds the clock and the bus's recovery, 41-byte
transfers, the analog readings, `chipsharp check`'s refusals, and that a program links only the peripherals it uses. In
Espressif's QEMU (`tests/ChipSharp.Tests/Qemu/Esp32PeripheralQemuTests.cs`): UART1 and UART2 both ways on its serial
ports and the uart event for bytes that waited; I2C against its TMP105 at 0x48 (a write, a repeated start, NACKs, I2C1
with nothing on it); the LEDC's duties in both groups through its LED brightness trace; SPI2's and SPI3's transactions
and settings in its memory trace. QEMU showed two register read-backs the runtime had relied on (the software
interrupt's and GPIO's OUT_SEL, which QEMU reads as 0): it no longer does. QEMU models no GPIO matrix, IO MUX or ADC,
and its I2C and SPI take no time: the pins, the analog inputs and the timing are chipsim's alone.

## A program that uses Wi-Fi: the ESP-IDF build

On `esp32-devkitc` and `esp32-cam`, a program that calls `ChipSharp.Hardware.Wifi` is built as an ESP-IDF app, as on the
ESP32-S3 (Wi-Fi wave 2, piece D1): [the ESP-IDF build](esp-idf.md) says how, and [its
runtime](esp32-esp32s3.md#a-program-that-uses-wi-fi-the-esp-idf-builds-runtime) what the program has there. Every other
program is the freestanding build above, byte for byte as before. The chip file's `"espIdf"` block
(`targets/chip/esp32.json`) has the ESP32's values, and the same `espidf-xtensa` runtime serves both chips: what differs
comes from the target (the program's core) and from ESP-IDF's own headers for the chip (its register layout), never from
an address written for one chip.

```
> chipsharp build WifiProto.dll -t esp32-devkitc
esp32-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
```

| What | On the ESP32 |
|---|---|
| ESP-IDF's target, the flash | `esp32`; ESP-IDF's bootloader at `0x1000` (where the ROM looks: esptool's `BOOTLOADER_FLASH_OFFSET`, ESP-IDF's `ESP_ROM_BOOTLOADER_OFFSET_FLASH`), the partition table at `0x8000`, the app at `0x10000` in a 1.5 MB partition, and Storage's partition from `0x190000` to the end of the 4 MB (2496 KB: wave 2's E3). `chipsharp flash` writes the three: `esptool --chip esp32 ... write-flash 0x1000 Name.bootloader.bin 0x8000 Name.partitions.bin 0x10000 Name.bin` |
| The CPU | 160 MHz, ESP-IDF's default (the freestanding build runs on the 40 MHz crystal) |
| Where `Main` runs | The APP CPU (core 1), priority 5, a static 16 KB stack; ESP-IDF's Wi-Fi task is on the PRO CPU (core 0) |
| The timer event | Core 1's CCOMPARE0, as on the S3. The ESP32 has no SYSTIMER, so FreeRTOS's tick is a core timer too, timer 0 by default, which would take that interrupt: the runtime moves the tick to timer 1 (`CONFIG_FREERTOS_CORETIMER_1`, interrupt 15, level 3; `src/ChipSharp.Runtime.EspIdf/sdkconfig.esp32`). `Interrupts.Off` holds off both, as on the S3 |
| TIMG0 | ESP-IDF's: `esp_timer` (the clock, `Stopwatch`, the delays, lwIP's timeouts) runs on its LAC timer and the task watchdog on its MWDT0. The glue never touches it (the freestanding runtime keeps its clock and timer event there) |
| The pin event | The GPIO interrupt routed to the APP CPU alone (DPORT's `APP_GPIO_INTERRUPT_MAP`), with the APP CPU's enable bit (`GPIO_PINn_REG` bit 13) and status (`GPIO_ACPU_INT`). Level interrupts, not edges, as in the freestanding runtime: an edge can be lost in a group of pins (ESP32 errata GPIO-3.14) |
| Pins | The RTC pads' pulls (GPIO 0, 2, 4, 12-15, 25-27, 32, 33) are set in RTCIO, where they work (errata GPIO-3.6); GPIO 34-39 are inputs only, which `Pin.Output` and `Pin.Low` leave alone |
| The console | UART0 at 115200 baud both ways: the DevKitC's USB bridge, the ESP32-CAM-MB's CH340. Its receive FIFO is read with core 1's interrupts off (errata CPU-3.21 and UART-3.17) |
| The ESP32-CAM | Its 4 MB PSRAM is the heap, as in the freestanding build (wave 2's E3): ESP-IDF brings it up as a quad PSRAM on GPIO 16 and 17 (`CONFIG_SPIRAM`, the board's `"espIdf": { "psram": "quad" }`) and the heap is the largest block of it, up to 4 MB; every store to it is followed by a MEMW where the PSRAM cache bug of the ESP32's early revisions needs one (`-mfix-esp32-psram-cache-issue` on the program, `CONFIG_SPIRAM_CACHE_WORKAROUND` on ESP-IDF). The app is about 52 KB bigger for it, and the internal RAM 52 KB freer |
| RAM | ESP-IDF keeps 176.5 KB for every static variable of the app (`dram0_0_seg`); the 64 KB heap and the 16 KB stack are among them. Measured with the chip's radio: 120,935 bytes of its 180,736 (66.9%), so ESP-IDF's heap keeps the rest of that segment, 58.4 KB, and SRAM1 beside it; IRAM 85.5 KB of 128 KB |
| The peripherals | The serial ports (UART0 on GPIO 1 and 3, shared with the console; UART1 and UART2 on any pins; 39 to 5,000,000 baud, REF_TICK below 77), `Uart.Close`, `Uart.DetectBaud`, I2C, SPI, the pulse counters and the bit streams, as the freestanding build has them, with its messages (Wi-Fi wave 2, piece E2b: [On the ESP32](esp-idf.md#on-the-esp32)); their clock is ESP-IDF's 80 MHz APB, so the slowest I2C clock is 2442 Hz and the slowest SPI clock 153 Hz there, which `chipsharp check` holds a Wifi program's constants to (the block's `"i2c"` and `"spi"`) |
| PWM, the ADC, the DAC | The freestanding build's, on ESP-IDF (wave 2's E2a: [ESP-IDF builds](esp-idf.md#pwm-the-adc-and-the-dac-in-a-wi-fi-program)): 16 PWM outputs at 1 Hz to 1 MHz, their timers on ESP-IDF's 80 MHz APB (one bit more of resolution than without Wifi); ADC1's GPIO 32-39; the DACs on GPIO 25 and 26. ADC2's pins (GPIO 0, 2, 4, 12-15, 25-27) are the radio's while Wi-Fi is on: `chipsharp check` refuses them as constants, the runtime otherwise |
| Storage, ConsolePort | Storage (with `Settings` and `StorageBlocks`) on the partition `storage`, `0x190000` to the end of the 4 MB, the freestanding build's checks and answers, written through ESP-IDF's partition API; `ConsolePort` on UART0, as `Uart`'s port 0 (wave 2's E3: [ESP-IDF builds](esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)). While a sector is erased the cache is off and the program's events wait (the ESP32 cannot run code from its PSRAM) |
| Bluetooth LE | A program that uses `Ble` or `BleSerial` is built with ESP-IDF too, alone or beside `Wifi` (Bluetooth LE step 7: [Bluetooth LE](../hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble)): the controller in Bluetooth LE mode alone (`CONFIG_BTDM_CTRL_MODE_BLE_ONLY`, one connection), NimBLE's task on the PRO CPU. The controller keeps 54.8 KB of the static DRAM, so a program that uses Wi-Fi and Bluetooth LE and makes objects has a 32 KB heap (the block's `"ble.heapWithWifi"`); with Bluetooth LE alone, 64 KB. Classic Bluetooth is not ChipSharp's |
| Not there | `ExternalFlash`, as without Wifi: `chipsharp check` refuses it in the target's own words |

Sizes, measured with ESP-IDF v6.1.1 (the Wi-Fi prototype's program; the heap and the stack are in the RAM's figure):

| Network | App | Internal RAM |
|---|---|---|
| The chip's radio (`wifi`) | 768.3 KB of its 4032 KB partition (the ESP32-CAM's 769.2 KB); code 563.9 KB and constants 101.2 KB in flash | 203.6 KB of 304.5 KB (DRAM 118.1 KB of 176.5 KB, IRAM 85.5 KB of 128 KB) |
| QEMU's Ethernet (`openeth`, tests) | 301.2 KB; code 173.1 KB and constants 65.4 KB in flash | 142.5 KB of 304.5 KB (DRAM 97.6 KB of 176.5 KB) |

Proven in Espressif's QEMU, the esp32 machine (the app booted from its merged image behind ESP-IDF's bootloader, on both
boards: `tests/ChipSharp.Tests/EspIdf/EspIdfEsp32D1Tests.cs`): a join over QEMU's Ethernet (`"network": "openeth"`) with
the address 10.0.2.15 from QEMU's DHCP server, then `Disconnect`; the console both ways; the delays, the clock and
`Stopwatch`; the timer event on the APP CPU, held off by `Interrupts.Off`; the pin event routed to the APP CPU alone
(QEMU's trace of the registers); the timer event and `esp_timer` counting the same second while Wi-Fi joins; five
failures, each with .NET's words and no panic or reboot; the collector while ESP-IDF's tasks and the timer event run;
and the conformance suite (`EspIdfConformanceTests`, Wi-Fi wave 2's F on the ESP32): 158 of the corpus's 159 programs
print, byte for byte, what .NET prints (`Arrays/BigArrays` keeps an array of 40 KB on its stack, more than the task's
16 KB: it stops with `Stack overflow.`, as on the S3), and so do the console cases, every catch program and the
exceptions no catch takes. On a real board only (the owner's): the radio's join, the three-file flash and the UART0 console on the DevKitC and the
ESP32-CAM.

## Examples for the ESP32

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32-devkitc` in their folders, or flashed with
`chipsharp flash ... -t esp32-devkitc` (see [Build, simulate and flash on the two
boards](esp32-esp32s3.md#build-simulate-and-flash-on-the-two-boards)); each has a README with its wiring, why those pins, and a
`chipsim esp32` command, which its test runs as written. They use the portable API alone (`Pin`, `Timing`,
`[Interrupt]`, `Console`, `Pwm`, `I2c`, and ChipSharp.Components' `Lcd`, `Ds1307` and `SevenSegment`), so the same C#
builds for the Pico or the ESP32-C5 by changing the pin numbers and `-t`. The DevKitC has no LED a program can switch (its one LED is the power
LED), so the LEDs are external ones, and the pins are those nothing else on the board needs: no strapping pin (0, 2, 5,
12, 15), no flash pin (6-11, which `chipsharp check` refuses), not UART0's 1 and 3 (the console), JTAG's 13 and 14, the
WROVER modules' PSRAM pins 16 and 17 or the input-only 34-39; the button's GPIO 19 is a digital pad, whose pull-up is
the IO MUX's; I2C is on 21 and 22, the DevKitC's usual pins, and the servo on 18. The LCD traffic light needs 14 pins,
so three of its segments go on 2 and 12 (strapping pins pulled down at reset, which a segment to GND keeps low) and 13
(JTAG's), as its README says. The console is UART0 at 115200 baud.

| Example | What it does | IRAM (code), DRAM |
|---|---|---|
| `esp32-blink` | Blinks an external LED on GPIO 23 with a delay loop | 3.7 KB, 568 bytes |
| `esp32-button` | A button between GPIO 19 and GND (`Pull.Up`) toggles the LED on GPIO 23 through the pin event | 4.1 KB, 588 bytes |
| `esp32-serial` | A command prompt on the console (`on`, `off`, `blink 200`, `status`) with `Console.ReadLine` and a `Dictionary<string, Action<string>>` | 25.5 KB, 7.0 KB + heap |
| `esp32-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime from a `Stopwatch` and `DateTime.Now` | 19.9 KB, 2.0 KB + heap |
| `esp32-classes` | A two-lane traffic light (6 LEDs on GPIO 25-27 and 21-23, a button on GPIO 19 that cuts a green): `readonly record struct Lane`, a `Signal` class, an iterator over the steps, `List<Lane>`, status lines on the console | 19.5 KB, 5.0 KB + heap |
| `esp32-traffic-light` | The CH32V003's traffic light with LEDs only (red, yellow, green on GPIO 25-27, a heartbeat on GPIO 23 from the timer event, a pedestrian button on GPIO 19), no heap; the same console lines as the Pico's, the Uno's, the CH32V003's and the ESP32-C5's LCD traffic lights | 7.4 KB, 816 bytes |
| `esp32-servo` | A servo on GPIO 18 sweeping 0 to 180 degrees with `Pwm.PulseMicroseconds` at 50 Hz (the LEDC); a step takes two PWM periods, as a duty waits until the one before is taken | 9.6 KB, 1.9 KB |
| `esp32-dac-triangle` | A triangle wave on GPIO 25 (DAC1) with `Dac.Write`: 0 V to 3.3 V and back, a step every 2 ms, the cycles counted on the console | 6.2 KB, 1.2 KB |
| `esp32-lcd-clock` | A DS1307 and a 16x2 LCD on I2C bus 0 (SDA 21, SCL 22) show the date and the time, with `DateTime` | 32.5 KB, 4.5 KB + heap |
| `esp32-lcd-traffic-light` | The owner's `PicoTrafficLightLcd` as it is (only the pins and the I2C bus differ): `List<Lane>`, `record struct`s, an iterator, a 16x2 LCD (I2C 0x27 on 21 and 22), a 7-segment turn countdown, a heartbeat on the timer event and a button on the pin event; the same console and LCD text as on the Pico | 27.4 KB, 6.7 KB + heap |
| `esp32-adc-pwm` | A potentiometer on GPIO 32 (ADC1) sets the brightness of the LED on GPIO 23 (`Pwm.Duty` at 1 kHz) and prints each change of 0.1 V (`Adc.Volts`); `pico-adc-pwm` with the ESP32's pins | 17.0 KB, 2.2 KB |
| `esp32-spi-shift-register` | A 74HC595 on SPI3 (SCK 18, MOSI 23, the latch on 19) counts 0 to 9 on a 7-segment digit; `pico-spi-shift-register` with the ESP32's pins | 7.5 KB, 1.8 KB |
| `esp32-storage` | A boot count kept in the flash with `Settings.GetInt` and `SetInt`, printed at each start; run in Espressif's QEMU, booted twice from one flash file (chipsim's ESP32 does not have the ROM's flash functions) | 12.9 KB, 1.8 KB |

The heap is 256 KB of DRAM beside what the table says. The first ten are each proved in chipsim's `esp32` by its test
(`tests/ChipSharp.Tests/Xtensa/Esp32ExampleTests.cs`): the pins' times, the button's presses, the console's lines and
what is typed on it, the servo's pulse widths as measured on its pin, the LCD's text (the clock's from a running and a
halted DS1307, and without an LCD; the traffic light's screens and lines those of the Pico's), and that the README's
wiring table, the circuit and the pins the program sets up are the same; the LCD traffic light's C# is checked to be
the C5's line for line but for the pin numbers. Each example's `diagram.json` is wired directly for Wokwi's
`board-esp32-devkit-c-v4` (the LCD a `wokwi-lcd1602` in I2C mode, the clock a `wokwi-ds1307`, the servo a
`wokwi-servo`), UART0 on the serial monitor; they have not been tried in Wokwi.

The last three run as their READMEs show: `esp32-adc-pwm` and `esp32-spi-shift-register` in chipsim (the knob given
with `--adc GPIO32=...`, the 74HC595 with `--spi 1=74hc595@GPIO19`), `esp32-storage` in Espressif's QEMU, where two
starts on one flash file say `boot 1` and `boot 2`.

Two more are ESP-IDF apps, built as such because of what they call ([A program that uses
Wi-Fi](#a-program-that-uses-wi-fi-the-esp-idf-build)); their READMEs are the owner's checklists for a first run on the
board:

| Example | What it does | ESP-IDF app, internal RAM |
|---|---|---|
| `esp32-wifi` | `esp32s3-wifi` on the DevKitC: joins a network, prints its address and the status every 10 s, keys `c`, `d`, `s` on the console, the heartbeat on GPIO 23; run in Espressif's QEMU over its Ethernet card | 762.5 KB, 138.6 KB of 304.5 KB |
| `esp32-ble-serial` | `esp32s3-ble-serial` on the DevKitC: `BleSerial`'s echo, a characteristic that counts the lines, ESP-IDF's free memory before and after the radio starts, the LED on GPIO 23 while a phone is connected; built, not run (QEMU has no Bluetooth) | 392.6 KB, 192.7 KB of 249.7 KB |
