# ESP32-S3

See also: [ESP32 and ESP32-S3 (Xtensa)](esp32-esp32s3.md), what the two chips share: setting up, building and flashing, the two images, Xtensa, chipsim and the limits; and its [ESP32-S3 N16R8](esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram) section, the USB-C boards with 16 MB of flash and the heap in 8 MB of octal PSRAM (`esp32s3-n16r8`).

## The ESP32-S3's runtime

`src/ChipSharp.Runtime.Esp32s3`, on the `xtensa` runtime and the Espressif layer it shares with the ESP32-C5 (below),
gives an ESP32-S3-DevKitC-1 program the hardware contract's chip half: `Pin` (with pulls both ways), the pin and timer
events, the delays, the clock (`Stopwatch`, `DateTime.Now`, `Environment.TickCount64`, `Clock.Start`), `Registers`, the
console (`Console.Write`, `WriteLine`, `Read`, `ReadLine`, and the failures' messages), and the heap and garbage
collector; its peripherals are [below](#the-esp32-s3s-peripherals).

- **The console is on both Micro-USB ports.** What a program writes goes to the chip's own USB Serial/JTAG port (the port
  marked **USB**, GPIO 19 and 20) and to UART0 at 115200 baud (the port marked **UART**, a CP2102N on GPIO 43 TX and
  44 RX); `Console.Read` takes the next byte of whichever has one. Whichever port the PC is on, its terminal shows the
  program. That is ESP-IDF's own default on the S3 (UART0 the console, the USB Serial/JTAG port its secondary output:
  esp_system's Kconfig) and what the ROM does with its messages. The ESP32-C5's console is its USB port alone, because
  the C5 has one UART for programs and keeps it for `Uart`; the S3 has three, UART1 and UART2 on any pin through the
  GPIO matrix, so the console keeps UART0, which a program's `Uart` port 0 shares with it (below). The USB half is the
  C5's: packets, a zero-length packet after a full one, and a port with no PC dropped after 50 ms instead of waiting for
  ever. UART0 is set up on its first use the same whoever started the program: its clock the crystal (`SCLK_SEL` 3, as
  the ROM leaves it: `ESP_ROM_UART_CLK_IS_XTAL`), CLKDIV 347 3/16 (ESP-IDF's rounding, 115,212 baud), 8N1, the FIFOs
  emptied once the ROM's last bytes are out. A long text waits for UART0's line (87 us a byte); input on UART0 waits in
  its 128-byte FIFO until `Read` takes it.
- **Pins**: GPIO 0-21 and 26-48 (ESP-IDF's `SOC_GPIO_VALID_GPIO_MASK`, in two banks: GPIO_OUT and GPIO_OUT1); another
  number is ignored, as the contract says. Every pad has a pull-up and a pull-down. The board leaves a program GPIO 0-18,
  21, 38-42 and 45-48 (its `"pinFunctions"`), the same rule for every DevKitC-1: 26-37 are never a program's (26-32 the
  module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them), 19-20 are the USB port and
  43-44 UART0, the console's. GPIO 0, 3, 45 and 46 are strapping pins (0 is the Boot button; 45 high at reset makes the
  flash's supply 1.8 V): `chipsharp check` and `build` warn of a use of each, but Boot read (the board file's
  `"pinWarnings"`, which the N16R8's inherits), 39-42 are JTAG's only when the eFuses say so, and the RGB LED's data pin is 38 or 48:
  - 38 on a DevKitC-1 v1.1, the board file's `RGB_LED` (Espressif's user guide's pin layout);
  - 48 on a DevKitC-1 v1.0 and on the USB-C N16R8 clones, whose own target (`esp32s3-n16r8`) says 48.

  Both are a program's pins on either board, so a program for the other version only changes the pin it writes.
- **Time** is SYSTIMER's (16 ticks a microsecond from the crystal), so it does not depend on the CPU's clock and is the
  same however the program was started: by the ROM, which leaves the CPU on the 40 MHz crystal (SYSCLK_CONF's reset,
  ESP-IDF's `CPU_CLK_FREQ_ROM`), or behind ESP-IDF's second-stage bootloader (`Name.bin`, Wokwi, a board's factory
  bootloader), which leaves it on the PLL at 80 MHz (`CPU_CLK_FREQ_MHZ_BTLD`). The start-up puts the CPU on the
  crystal, undivided, either way, as ESP-IDF's `rtc_clk_cpu_freq_to_xtal` does (`PRE_DIV_CNT` 0, then `SOC_CLK_SEL` 0),
  so APB is 40 MHz too; raising it needs ESP-IDF's PLL and voltage sequence, untried, and the build takes
  `"clockHz": 40000000` only. (The ROM never writes `SYSCLK_CONF`: its reset `PRE_DIV_CNT` of 1 is not applied while
  `CLK_DIV_EN` is clear, which a write of the register sets; chipsim models that.) In chipsim, which models the CPU's
  clock, the same program's delays, clock and timer event are the same at 40, 80 and 240 MHz while its busy loop runs 2
  and 6 times as fast; in QEMU, which does not model it (below), the same program prints the same times booted by the
  ROM and behind both prebuilt ESP-IDF bootloaders, and a second of the program's is a second on the PC's clock.
- **Interrupts** go through the interrupt matrix (`INTERRUPT_CORE0`, a source's map register holding the core's
  interrupt) to level-1, external, level-triggered interrupts of core 0, none that ESP-IDF keeps for the radio: 1 the
  delays' alarm (SYSTIMER's alarm 0), 2 the timer event (alarm 1), 3 the pin event (the GPIO source), 8 UART0's input
  and 9 the USB port's (each wakes `Console.Read`), 5 the uart event and 12 the serial ports' receive buffers; 13, 17
  and 18 are left free. Every other source is mapped to interrupt 6, one of the core's own (its timer 0), which takes
  nothing from the matrix, as ESP-IDF does (`INT_MUX_DISABLED_INTNO`) and the ESP32's runtime. The waits sleep in
  `WAITI 0`, which lowers the level and waits in one instruction, so an interrupt that comes between the check and the
  sleep is never lost.
- **The heap** is 309 KB in three regions (`link.heap`, see [Memory](../language/memory.md)):
  - 256 KB between the variables and the 16 KB stack at the top of SRAM1's part for the program: 117.75 KB stay for the
    code, the constants and the variables (the largest program of the corpora needs 73 KB);
  - 21 KB at `0x3FCE9700`: the ROM's boot stacks and the memory its start-up alone uses, free once it has jumped to the
    program (the ROM's data its functions use, `0x3FCEEE34` on, stays out);
  - 32 KB at `0x3FCF0000`: SRAM2's first half (data only); its second half is the data cache's.

  A program that makes no object has the 256 KB for its variables and stack too. Left out: SRAM0 (32 KB, instructions
  only, partly the instruction cache's) and the RTC memories (8 KB each).

  Then the module's octal PSRAM, when it has one (an N8R8, N16R8 or N32R8; not an N8): the board file lists it after
  the three regions, the first 16 MB of the data cache's window (the MMU's entries 0-255; a program whose code runs from the flash maps it from entry 256). A program that makes objects brings it up when its heap
  starts (`esp32s3_psram.c`); when it answers, the heap takes as much of it as the PSRAM has, and when it does not, the
  program runs on the 309 KB without an error. An N8R2's quad PSRAM does not answer the octal commands and is not used
  (see [Memory](../language/memory.md)).

  On the USB-C N16R8 boards (`esp32s3-n16r8`) the heap is the module's 8 MB of octal PSRAM instead (its board file's
  `link.heap` is `"psram"` alone), which `esp32s3_psram.c` brings up before the first object, and SRAM1 keeps 373.75 KB
  for the code, the constants and the variables (see
  [The ESP32-S3 N16R8](esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)).

**The Espressif layer** (`src/ChipSharp.Runtime.Espressif`, the class `EspressifRuntime`) is what the ESP32-C5 and the
ESP32-S3 share, written once: `espressif_runtime.c` (the start-up, the pins, SYSTIMER's count, the delays, the clock,
the registers), `espressif_events.c` (the timer and pin events), `espressif_usb_console.c` (the console on the USB
Serial/JTAG port, `Console.Read`, and a second port where the chip has one), `espressif_failures.c` (.NET's messages),
and `espressif_i2c.c`, `espressif_spi.c` and `espressif_pwm.c` (the buses and the LEDC,
[below](#the-esp32-s3s-peripherals)). The blocks were compared register by register in the two SVDs: SYSTIMER is the same (the C5 adds an ETM bit), the USB
Serial/JTAG controller is the same (the C5 adds line-coding interrupts), and the GPIO block and the IO MUX have the
same registers and fields by name at other offsets (the S3 has a second bank, its CPU's interrupt status is
`GPIO_PCPU_INT` where the C5's is `GPIO_PROCPU_INT`, and its matrix-input bit is bit 7 where the C5's is bit 8); the
UARTs (the C5's has the `_SYNC` registers and `REG_UPDATE`, its clock in PCR) and the clock and reset registers are not
the same, and stay each chip's. The code uses the registers' names; each chip's header (`esp32c5_chip.h`,
`esp32s3_chip.h`) has its data (its pins and banks, the interrupt sources and the lines they go to, which IO MUX
function is the GPIO matrix) and the few helpers its core needs (interrupts off and on, routing, enabling, the wait for
an interrupt), and the chip's runtime writes `espressif_chip.h`, which includes it. The layer also has the GPIO
matrix's helpers for the buses (`esp_pad`, `esp_connect_output`, `esp_connect_input`, `esp_open_drain`). The C5's
programs are what they were, a little smaller: when the layer came, every program of the corpora and every example was
28 to 72 bytes smaller (44 for most: the delay alarm's handler calls the wake instead of having it inlined), with the
same output and the same cycles, its static RAM 4 bytes either way (the `.bss` alignment after the smaller code). When
the buses moved into the layer, the C5's runtime listed them where its own were, so its objects kept their order, and
its programs stayed what they were: every program of the corpora and every example the same size and the same cycles,
`esp32c5-servo` 8 bytes smaller (7,264 to 7,256 bytes of program), the LCD clock and the LCD traffic light the same
(26,184 and 20,792).

**How it was proved.** In chipsim's esp32s3: the conformance suite's cases on `esp32s3-devkitc` (outputs, inputs,
pulls, the pin and timer events, the delays, the clock, the console out and in, a failure, no pull code for a program
that asks for none), the samples, the second bank's pins with pulls and edges, the times at three CPU clocks, and
`Console.Read` from UART0 and from USB. In Espressif's QEMU (`qemu-system-xtensa -machine esp32s3`, through the tests'
QEMU runner, [Espressif's QEMU](../contributing/tests.md#espressifs-qemu-the-esp32-and-the-esp32-s3)): every program of the corpora, 159,
printing on UART0 what .NET prints (the backend suite's `esp32s3-devkitc+qemu`: the heap and the collector, classes,
strings, collections, exceptions, generics, delegates, dates, floats, ...), the conformance suite's console cases, the
same timing program loaded by QEMU, booted by the chip's ROM and behind espflash's and the arduino-esp32 core's ESP-IDF
bootloaders, printing the same times under `-icount` (and, without it, SYSTIMER's seconds those of the PC's clock),
`Console.ReadLine` and `Read` of UTF-8 sent to UART0, and an index out of range said as .NET says it. What QEMU's
esp32s3 does not model, so what chipsim checks instead: the GPIO block (its model answers `GPIO_STRAP` alone:
`GPIO_OUT`, `GPIO_ENABLE` and `GPIO_IN` read 0 whatever is written), the IO MUX (a stub), the USB Serial/JTAG controller
(a stub that reads 0: the console's USB half finds no PC and drops its bytes after 50 ms), and the CPU's clock
(`SYSCLK_CONF` reads the PLL at 80 MHz whoever boots, and ignores writes).

## The ESP32-S3's peripherals

`Uart`, `I2c`, `Spi`, `Adc` (with `Adc.Temperature`) and `Pwm` make ChipSharp.Components' drivers (the I2C character
LCD, the DS1307, the sensors, SevenSegment over SPI) run on the S3 as on the other boards. The S3's I2C controllers, its
general-purpose SPI controllers and its LEDC are the ESP32-C5's generation, register for register (the two SVDs compared
field by field, as for the GPIO block): their code is the Espressif layer's (`espressif_i2c.c`, `espressif_spi.c`,
`espressif_pwm.c`) and serves both chips, each chip's differences its data in its chip header. The ADCs are not the
C5's (the S3 reads them through SENS, the RTC controllers; the C5 through APB_SARADC), and the UARTs stay each chip's:
`esp32s3_adc.c` and `esp32s3_serial.c` are the S3's own. Every clock is the 40 MHz crystal, so no speed or frequency
depends on APB or the CPU's clock. None of it uses the PLL, the radio or a ROM function.

- **Uart**: ports 0, 1 and 2 are the chip's UART0, UART1 and UART2 (`"uart": 3`). Port 0 is UART0 on GPIO 43 and 44,
  its IO MUX pins, the board's UART port: the console's second port, which the program then shares with the console,
  as the Pico's UART0 is shared (the console writes there at the program's speed, and `Console.Read` takes the port's
  buffer too). Ports 1 and 2 go through the GPIO matrix to any of the board's pins (TX push-pull, RX with its pull-up).
  100 to 2,500,000 baud from the crystal (ESP-IDF's `uart_ll_set_baudrate`: an integer divider, then 12 bits and
  sixteenths; 115200 is 115,212 baud). Received bytes go to a 256-byte buffer a port from core interrupt 12; the uart
  event is core interrupt 5 (a watched port's source, and FROM_CPU_INTR0 for bytes that were already there).
- **I2c**: buses 0 and 1 (I2C0, I2C1) on any two of the board's pins, open-drain with their pull-ups, 200 Hz to 1 MHz
  (100 and 400 kHz exact: the crystal undivided, 200 and 50 cycles a half period). Where the S3 differs from the C5:
  CTR's `SDA_FORCE_OUT` and `SCL_FORCE_OUT` are 1 for open-drain (0 on the C5: each SVD, and ESP-IDF's
  `i2c_ll_enable_pins_open_drain`), and the clock is the controller's own `I2C_CLK_CONF` (the C5's is PCR's). On both, a
  refused address or byte ends with the STOP the controller sends itself (the TRM: "the master will generate an
  I2C_NACK_INT interrupt and a STOP condition"), which the runtime waits for (`BUS_BUSY`), as ESP-IDF does: nothing is
  reset for it (ESP-IDF resets the controller only after a time-out or on a busy bus; the S3's `FSM_RST` would not do it
  anyway, soc_caps.h: "FSM_RST only resets the FSM, not using it"). A held clock, or a bus that stays busy, resets the
  controller and on the S3 clears the bus with nine SCL pulses (`SCL_SP_CONF`, `SOC_I2C_SUPPORT_HW_CLR_BUS`). The state
  machines' own time-outs stay as the reset leaves them.
- **Spi**: bus 0 is GP-SPI2 (FSPI), bus 1 GP-SPI3, on any of the board's pins through the GPIO matrix, modes 0-3,
  39063 Hz to 20 MHz (the crystal over 1024 to over 2, the highest at or below the one asked for), 64 bytes a
  transaction. SPI2's IO MUX pins (SCK 12, MOSI 11, MISO 13) are used through the matrix like any others: on the S3
  the matrix behaves as the IO MUX pins do at 40 MHz or lower (ESP-IDF's SPI master guide for the S3), so the direct
  pins would add nothing at 20 MHz.
- **As a device on another board's bus**: `I2cTarget` on I2C0 or I2C1, to 400 kHz, each byte of a write held at its
  acknowledgement until core interrupt 13 has taken it (the TRM's 27.4.3), so a late program loses nothing for up to 105 ms
  ([I2C target](../hardware/i2c-target.md)); `SpiPeripheral` on GP-SPI2 or GP-SPI3, all four modes, to 40 MHz (the APB's),
  4095 bytes a transfer, moved by GDMA channels 2 and 1 straight into and out of the program's buffers, its transfers ended by
  the select pin's edge on core interrupt 18 (GPIO_NMI, beside the pin event's: `Pin.Watch` on other pins goes on)
  ([SPI peripheral](../hardware/spi-peripheral.md)). Any of the board's pins through the GPIO matrix.
- **Adc**: ADC1's channels on GPIO 1-10 and ADC2's on 11-20 (the board leaves 1-18), one at a time through their RTC
  controllers as ESP-IDF's `adc_oneshot_read` does, 12 bits at 12 dB: 0 to 4095, and 4095 is 3.1 V (ESP-IDF's ADC guide
  for the S3: Vmax at 12 dB). ADC2 is the radio's too, which never runs here. Before each reading, as ESP-IDF's
  `adc_oneshot_read`, the SAR's reference (`ADC_SAR1_DREF` 4) and its initial code from the eFuses (ESP-IDF's
  `esp_efuse_rtc_calib_get_init_code`, "ADC calib V1") are written over the chip's internal analog I2C bus, by the bus
  master's registers as the S3's ROM writes them (its `rom_i2c_writeReg_Mask`, read from Espressif's ROM image: no ROM
  call). Not done: a chip whose eFuses hold no calibration keeps its initial code (ESP-IDF self-calibrates it), and the
  readings are not fitted to eFuse values (`adc_cali_curve_fitting.c`), so a reading may be some percent off the nominal.
  `Adc.Temperature` sets the sensor's range over the same bus (`TSENS_DAC` 15, -10 to 80 C, offset 0, as ESP-IDF's
  `temperature_sensor_ll_set_range`) and reads it with ESP-IDF's formula for that range (0.4386 * raw - 20.52), without
  the eFuse's correction (`TEMP_CALIB`).
- **Pwm**: the LEDC's 8 low-speed channels (the S3 has no high-speed ones) on any of the board's pins, on its 4 timers:
  4 frequencies at once, 5 Hz to 1 MHz from the crystal (`LEDC_CONF.APB_CLK_SEL` 3, XTAL; APB would be 40 MHz only while
  the CPU runs on the crystal, RC_FAST is about 17.5 MHz and not exact). A timer's resolution is the finest the
  frequency leaves, up to 13 bits: the counter has 14 (`SOC_LEDC_TIMER_BIT_WIDTH`; 20 on the C5), but a duty of 100% is
  broken at the widest resolution on the S3 (ESP-IDF's `ledc.c`: "due to a hardware bug, 100% duty cycle ... is not
  reachable when the binded timer selects the maximum duty resolution"; the ESP32 keeps to 19 of its 20 for the same
  bug). 13 bits at 50 Hz (a servo's pulse to 2.44 us), 5 at 1 MHz; 5 Hz is the lowest, as the divider's most (1024)
  and 2^13 make 4.8 Hz. A timer is set up as ESP-IDF's `ledc_timer_config` does: its divider and resolution and
  `PARA_UP` written while it is held in reset, then let go (a timer takes them at its next overflow otherwise, and one
  that never ran never overflows). A new duty takes effect at the next period (`DUTY_START` and `PARA_UP`, after a fade
  of one step in `CONF1`, as ESP-IDF's `ledc_set_duty`). `Pwm.Stop` turns the channel's signal off at its next period and
  leaves the timer running, as `ledc_stop` does.
- **PulseCounter**: the PCNT's 4 units, each a pin's rising edges, on any of the board's pins through the GPIO matrix,
  up to about 10 MHz; `Measure` timed by SYSTIMER; `Gate` by a second unit that counts falling edges, polled with
  interrupts masked (`espressif_pulse_counter.h`, shared with the C6: [Pulse counters](../hardware/pulse-counter.md)).
- **Bitstream** (and ChipSharp.Components' `Ws2812Pin`): the RMT's 4 TX channels, 4 pins at once, on any of the board's
  pins through the GPIO matrix, the RGB LED's 38 and 48 among them. 25 ns ticks of the crystal; a WS2812's times are
  whole ticks. Interrupts are held off while a frame goes out, about 30 us an LED (`espressif_bitstream.h`, shared with
  the C3, C5 and C6: [Bit streams](../hardware/bitstream.md#the-esp32-s3-c3-c5-and-c6)). Not yet tried on a real board:
  chipsim's RMT model runs it (`Esp32s3Ws2812Tests`); Espressif's QEMU has no RMT (an unimplemented device).
- **What is not linked**: a program links a peripheral's code only when it uses it. One thing every S3 program has: the
  core's interrupt 12 is named by the dispatch, so its handler is a stub that calls through a pointer `Uart.Open` sets
  (as the ESP32's interrupt 13), 16 bytes of image; with `Console.Read`, the console's look at whether `Uart` has port 0
  adds 32 more. The first six examples are 16 to 48 bytes larger for it than they were before the peripherals came
  (`esp32s3-blink` 4,400 to 4,432 bytes, `esp32s3-serial` 28,544 to 28,592).

**How it was proved.** In chipsim's esp32s3 only: Espressif's QEMU models none of the S3's I2C, SPI, LEDC, ADC or GPIO
(`QemuModelTests`). The conformance suite's cases on `esp32s3-devkitc`: I2C to an MPU-6050 and to an address nothing
answers, SPI through a loopback, an analog input's readings, a PWM output's frequency and pulses until `Stop`, a serial
port both ways at 9600 baud, and the uart event. `Esp32s3PeripheralTests`: UART1 and UART2 through the matrix and the
uart event of bytes that waited, port 0 shared with the console, 8 outputs on 4 frequencies with a servo's pulse, the
ninth output and the fifth frequency refused, 5 Hz, 100% at 13 bits, SPI3 at 20 MHz and a 100-byte transfer, a device that holds the
clock and the bus's recovery, I2C1 with transfers longer than the FIFO, ADC1 and ADC2 and the temperature sensor, what
`chipsharp check` refuses, and what each program links. `Esp32s3ComponentsTests`: the `Lcd` driver writing on a 1602
on I2C0, the `Ds1307` read, set and started on I2C1, and `SevenSegment` to a 74HC595 over SPI3. chipsim runs the S3's
LEDC, I2C and SPI on the C5's models with the S3's layout and clocks (the same IP), and the ADCs on a model of SENS
(`EspS3Adc`) with the analog I2C bus's SAR block and the eFuses' calibration (`EspS3AnalogI2c`). Those models are as
strict as the TRMs where a lenient one would hide a board's failure (`Esp32s3StrictPeripheralTests`): the LEDC takes
a timer's and a channel's fields only with `PARA_UP`, at the next overflow (or at once while a timer is held in
reset), and 100% at 14 bits is not clean; the I2C controller takes its timing only with `CONF_UPGATE`, finishes no
list with a command it does not have, and sends its own STOP after a NACK; GP-SPI takes its settings only with
`CMD.UPDATE`; SYSTIMER stops while core 1, which never runs, is a core it is told to stall with; a conversion without
the SAR's reference and initial code, or a sensor read outside ESP-IDF's ranges, is said.

## Examples for the ESP32-S3

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32s3-devkitc` in their folders, or flashed with
`chipsharp flash ... -t esp32s3-devkitc` (see [Build, simulate and flash on the two
boards](esp32-esp32s3.md#build-simulate-and-flash-on-the-two-boards)); each has a README with its wiring, why those pins, and a
`chipsim esp32s3` command, which its test runs as written. The first six are the ESP32's six on the S3's pins, the
same portable C# (`Pin`, `Timing`, `[Interrupt]`, `Console`); the servo, the LCD clock and the LCD traffic light are the
ESP32-C5's (`Pwm`, `I2c`, ChipSharp.Components' `Lcd`, `Ds1307` and `SevenSegment`): the servo's and the clock's C#
unchanged, pins and all, the traffic light's with only some pin numbers changed. The board's own LED is an RGB LED (a
WS2812 on GPIO 38, 48 on a v1.0 board), not a pin to switch, so the LEDs are external ones, on pins nothing else on the
board needs: no strapping pin (0, 3, 45, 46), not USB's 19 and 20, UART0's 43 and 44 (the console's), the module's flash
and PSRAM (26-37, which `chipsharp check` refuses), JTAG's 39-42 or the RGB LED. The LED and the button are the
ESP32-C5's examples' GPIO 4 and 5, lane 1 and the button of the classes example the C5's 4, 5, 6 and 9, the servo the
C5's 6, the LCD's I2C bus the C5's 4 and 5, all on the header with `RST`; the LCD traffic light's 14 pins are all plain
ones there too (its lights, button and LCD on the C5's pins, the heartbeat on 7 and the segments on 15-18 and 11-13).
The console is on both Micro-USB ports ([The ESP32-S3's runtime](#the-esp32-s3s-runtime)).

| Example | What it does | Code, SRAM1 in all |
|---|---|---|
| `esp32s3-blink` | Blinks an external LED on GPIO 4 with a delay loop | 3.8 KB, 4.2 KB |
| `esp32s3-button` | A button between GPIO 5 and GND (`Pull.Up`) toggles the LED on GPIO 4 through the pin event | 3.8 KB, 4.2 KB |
| `esp32s3-serial` | A command prompt on the console (`on`, `off`, `blink 200`, `status`) with `Console.ReadLine` and a `Dictionary<string, Action<string>>`, typed on either port, answered on both | 25.5 KB, 32.0 KB + heap |
| `esp32s3-timer-blink` | Blinks the LED from the timer event while `Main` prints the uptime from a `Stopwatch` and `DateTime.Now` (SYSTIMER) | 19.2 KB, 20.6 KB + heap |
| `esp32s3-classes` | A two-lane traffic light (6 LEDs on GPIO 4-6 and 10-12, a button on GPIO 9 that cuts a green): `readonly record struct Lane`, a `Signal` class, an iterator over the steps, `List<Lane>`, status lines on the console | 17.9 KB, 22.4 KB + heap |
| `esp32s3-traffic-light` | The CH32V003's traffic light with LEDs only (red, yellow, green on GPIO 4-6, a heartbeat on GPIO 7 from the timer event, a pedestrian button on GPIO 9), no heap; the same console lines as the Pico's, the Uno's, the CH32V003's and the ESP32-C5's LCD traffic lights | 7.6 KB, 8.3 KB |
| `esp32s3-servo` | `esp32c5-servo` as it is: a servo on GPIO 6 sweeping 0 to 180 degrees with `Pwm.PulseMicroseconds` at 50 Hz (the LEDC, 13 bits from the crystal) | 9.0 KB, 10.6 KB |
| `esp32s3-lcd-clock` | `esp32c5-lcd-clock` as it is: a DS1307 and a 16x2 LCD on I2C bus 0 (SDA 4, SCL 5) show the date and the time, with `DateTime` | 31.1 KB, 35.1 KB + heap |
| `esp32s3-lcd-traffic-light` | The owner's `PicoTrafficLightLcd` as it is (only the pins and the I2C bus differ): `List<Lane>`, `record struct`s, an iterator, a 16x2 LCD (I2C 0x27 on 4 and 5), a 7-segment turn countdown, a heartbeat on the timer event and a button on the pin event; the same console and LCD text as on the Pico | 25.1 KB, 31.3 KB + heap |
| `esp32s3-adc-pwm` | A potentiometer on GPIO 2 (ADC1) sets the brightness of the LED on GPIO 4 (`Pwm.Duty` at 1 kHz) and prints each change of 0.1 V (`Adc.Volts`); `pico-adc-pwm` with the S3's pins | 17.3 KB, 19.2 KB |
| `esp32s3-spi-shift-register` | A 74HC595 on GP-SPI2 (SCK 12, MOSI 11, the latch on 10) counts 0 to 9 on a 7-segment digit; `pico-spi-shift-register` with the S3's pins | 7.6 KB, 9.1 KB |
| `esp32s3-storage` | A boot count kept in the flash with `Settings.GetInt` and `SetInt`, printed at each start; run in Espressif's QEMU, booted twice from one flash file (chipsim's S3 does not have the ROM's flash functions) | 13.1 KB, 14.8 KB |

The last three run as their READMEs show: `esp32s3-adc-pwm` and `esp32s3-spi-shift-register` in chipsim (the knob given
with `--adc GPIO2=...`, the 74HC595 with `--spi 0=74hc595@GPIO10`), `esp32s3-storage` in Espressif's QEMU, where two
starts on one flash file say `boot 1` and `boot 2`. Not yet tried on a real board.

One example is the ESP32-S3 N16R8 board's (`-t esp32s3-n16r8`): `esp32s3n16r8-rgb-led` cycles the colours of the
board's own WS2812 on GPIO 48 with `Ws2812Pin` on the RMT. Not yet tried on a real board; its README has the commands.
Every other `esp32s3-*` example builds for the N16R8 too, the same C# on the same pins: each README has a section "On the
ESP32-S3 N16R8 board" with the build and flash commands for `-t esp32s3-n16r8` and the size that build prints (a program
that makes objects has its heap in the board's 8 MB of PSRAM, so its SRAM1 figure has no 256 KB heap beside it).

One example uses Wi-Fi: `esp32s3-wifi` joins a network with `Wifi.Connect` (30 s at most), prints the result, the
address and how long the join took, then the status every 10 s from the timer event; keys typed on UART0 disconnect
(`d`), connect again (`c`) and print the status (`s`). It is built as an ESP-IDF app ([ESP-IDF builds](esp-idf.md):
764.4 KB of its 1536 KB partition, internal RAM 131.8 KB of 349.8 KB), so chipsim does not run it: its test boots it in
Espressif's QEMU over its Ethernet card (10.0.2.15 from QEMU's DHCP, the keys typed on UART0), and its README is the
owner's checklist for the first join on a real board. Not yet tried on a real board.

Five more use the network, each an ESP-IDF app with a README that is the checklist for its first run on a real board; none
has been tried on one yet:

| Example | What it does | App, internal RAM |
|---|---|---|
| `esp32s3-web-get` | Joins a network and fetches a web page with `Net`'s sockets | 784.8 KB, 133.2 KB |
| `esp32s3-access-point` | Makes a Wi-Fi network of its own (`WifiAccessPoint`) and serves one page on it, at 192.168.4.1 | 773.9 KB, 132.0 KB |
| `esp32s3-espnow-pair` | Two boards find each other and count to each other over ESP-NOW (`EspNow`), with no network | 657.9 KB, 131.2 KB |
| `esp32s3-clock-sync` | Sets the clock from a time server (`Sntp`) once a day and prints it every second | 784.7 KB, 133.2 KB |
| `esp32s3-mqtt` | Switches the LED on GPIO 4 by MQTT messages and publishes how long it has run (`MqttClient`) | 792.7 KB, 133.2 KB |

One example uses Bluetooth LE: `esp32s3-ble-serial` advertises "ChipSharp S3", echoes what a phone's serial terminal
sends (`BleSerial`, Nordic's UART Service) and counts the lines in a characteristic of its own that nRF Connect reads and
subscribes to; the LED on GPIO 4 is on while a phone is connected. It is built as an ESP-IDF app too, through ESP-IDF's
NimBLE host ([Bluetooth LE](../hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble): 416.4 KB of its 1536 KB partition, internal RAM 119.1 KB of 349.8 KB); Espressif's
QEMU has no Bluetooth, so it is built, not run, and its README is the owner's checklist for a phone. The same program
builds for `esp32-devkitc`. Not yet tried on a real board.

SRAM1 counts the code's bytes too; the heap is 256 KB beside it, and 53 KB more in its two other regions. A program too big
for SRAM1 (about 118 KB for its code, constants and variables) runs its own code from the flash and keeps its constants
there instead, read through the two caches, the runtime in SRAM1 ([Memory](../language/memory.md); the windows are in
[ESP32 and ESP32-S3](esp32-esp32s3.md)'s table). Each is
proved in chipsim's `esp32s3` by its test (`tests/ChipSharp.Tests/Xtensa/Esp32s3ExampleTests.cs`): the pins' times, the button's presses, the console's lines on
USB and the same on UART0, commands typed on each, the servo's pulse widths as measured on its pin, the LCD's text (the
clock's from a running and a halted DS1307, and without an LCD; the traffic light's screens and lines those of the
Pico's), and that the README's wiring table, the circuit and the pins the program sets up are the same; the servo's and
the clock's C# are checked to be the C5's, and the LCD traffic light's the C5's line for line but for the pin numbers.
Each example's `diagram.json` is wired directly for Wokwi's `board-esp32-s3-devkitc-1` (the LCD a `wokwi-lcd1602` in I2C
mode, the clock a `wokwi-ds1307`, the servo a `wokwi-servo`), UART0 on the serial monitor; they have not been tried in
Wokwi.
