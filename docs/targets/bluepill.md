# Blue Pill (STM32F103C8)

The Blue Pill is STMicroelectronics' STM32F103C8 (`bluepill`, the cheap board of that name, the USB-C ones too): one
Cortex-M3 (ARMv7-M: Thumb-2, the hardware divide, no FPU), 72 MHz from the board's 8 MHz crystal, 64 KB of flash and
20 KB of SRAM, a heap of 12 KB. It is built through the `llvm` code generator (triple `thumbv7m-none-eabi`,
`-mcpu=cortex-m3 -mfpu=none -mfloat-abi=soft`) and ld.lld, on **the ARMv7-M base** (the runtime `armv7m`, which the
STM32F411, nRF52840, RP2350 and STM32H743 build on: [The ARMv7-M base](#the-armv7-m-base)), with the chip's facts as
data (`targets/chip/stm32f103c8.json`, each with its source: ST's RM0008 Rev 21, DS5319 Rev 20 and PM0056 Rev 7) and
its registers from ST's SVD (`chips/stm32f103c8.json` over `chips/svd/STM32F103xx.svd`, as the cmsis-svd project keeps
it, through the shared generator into `stm32f103c8_registers.h`, `stm32f103c8_interrupts.h` and `stm32f103c8_pins.h`).
On it run the whole language, with the heap and the garbage collector, and the whole hardware contract: the pins with
pull-ups and pull-downs, the pin event on EXTI, the delays, the clock and the timer event, USART1 as the console both
ways, serial port 0 and the uart event, I2C1, SPI1, ADC1's ten inputs and its temperature sensor, and PWM on TIM1-TIM3.
The build writes the linked program, `Name.elf`, which `chipsharp flash` writes through an ST-LINK with ChipSharp's own
client ([Flashing the Blue Pill](#flashing-the-blue-pill)).

**Not yet tried on a real board.** Everything here is built from ST's manuals and has run in Renode only
([The Blue Pill in Renode](#the-blue-pill-in-renode)), not on a Blue Pill yet (the owner's, a Type-C Blue Pill with an
ST-LINK V2 clone, is on order). What the chip does not do is in [The Blue Pill limits](#the-blue-pill-limits).

```powershell
cd examples\bluepill-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillBlink.dll -t bluepill      # chipsharp-output\bluepill\BluePillBlink.elf
chipsharp flash bin\Release\net10.0\BluePillBlink.dll -t bluepill      # builds, then writes it through an ST-LINK
```

```
...\chipsharp-output\bluepill\BluePillBlink.elf
flash 2.4 KB of 64 KB (3.7%), SRAM 52 bytes of 20 KB (stack 4 KB reserved)
```

## What the chip has

| | Blue Pill (`bluepill`) |
|---|---|
| The program's core | One Cortex-M3 r1p1 (ARMv7-M), no FPU: float and double are compiler-rt's, in software, exactly IEEE 754 |
| CPU clock | 72 MHz: the start-up runs the PLL at 9 times the board's 8 MHz crystal (HSE), the flash at two wait states (RM0008 7.2, 3.3.3) |
| Memory for the program | 64 KB of flash at 0x08000000, 20 KB of SRAM at 0x20000000 (many C8T6 parts hold 128 KB that ST tests for 64; ChipSharp uses 64) |
| Heap, stack | 12 KB of heap, 4 KB of stack, 4 KB for the static fields; a program without objects is built without the heap |
| Flash, the image | The .elf, which ChipSharp's own ST-LINK client writes into the flash through SWD and reads back |
| USB, the console | The board's USB port is the chip's own USB. On `bluepill` the console is USART1 at 115200 baud on PA9 (TX) and PA10 (RX), through a USB-UART adapter (CP2102, CH340G, PL2303); on `bluepill-usb` it is the USB port, a CDC serial port ([The console on the USB port](#the-console-on-the-usb-port-bluepill-usb)) |
| Time | SysTick, counting the core's 72 MHz: the clock, 72 counts a microsecond; TIM4's compare, the alarm of the delays and the timer event |
| Pins a program has | PA0-PA12, PA15, PB0-PB15, PC13 (the board's PC14 and PC15 are the 32.768 kHz crystal's; the chip's PA13 and PA14 are SWD's, PD0 and PD1 the 8 MHz crystal's) |
| Serial ports | One: USART1 on PA9 and PA10, 1099 to 4.5 M baud (115200 is exact) |
| I2C | I2C1 as bus 0, SDA PB7, SCL PB6 (5 V tolerant): 4396 Hz to 400 kHz |
| SPI | SPI1 as bus 0, SCK PA5, MOSI PA7, MISO PA6: 281.25 kHz to 18 MHz |
| As a device | On another board's bus: [I2C target](../hardware/i2c-target.md) on the same pins, to 400 kHz; [SPI peripheral](../hardware/spi-peripheral.md) with the select on PA4, all four modes, to 4 MHz (faster when no transfer is longer than its reply) |
| Analog inputs | Ten, PA0-PA7, PB0, PB1: 12 bits against VDDA (3.3 V); the temperature sensor |
| PWM | Twelve outputs: TIM1's channels on PA8-PA11, TIM2's on PA0-PA3, TIM3's on PA6, PA7, PB0, PB1; one frequency a timer, 1 Hz to 36 MHz |
| Storage | The flash after the program, to the end of the 64 KB. Erased 1 KB, written 2 bytes at a time; the code waits 20-40 ms an erase ([Storage](../hardware/storage.md)) |
| The board's LED | PC13 (pin 45), lit while the pin is low |
| Wokwi's part | None |

## Setting up for the Blue Pill

`chipsharp setup -t bluepill` installs LLVM (and probe-rs with `--with-fallback`), and with `--with-emulators` Renode:
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| LLVM (clang and ld.lld, 23.1) | The `llvm` code generator's toolchain, the Pico's and the ESP32-C5's too; its Arm target builds the Cortex-M3 |
| [probe-rs](https://probe.rs) 0.32 | Only for `--flasher probe-rs`: the portable `probe-rs-tools-x86_64-pc-windows-msvc.zip` from its releases, unpacked to `D:\Tools\probe-rs` (or anywhere: `CHIPSHARP_PROBE_RS` names it, or the PATH has it) |
| An ST-LINK V2 (a clone will do), V2-1 or V3 | ChipSharp's own flasher, and probe-rs, need a V2's firmware V2J26 or later (ST's [STSW-LINK007](https://www.st.com/en/development-tools/stsw-link007.html) updates a clone too) and, on Windows, ST's [STSW-LINK009](https://www.st.com/en/development-tools/stsw-link009.html) driver (built on WinUSB) or WinUSB (with [Zadig](https://zadig.akeo.ie)); on Linux a udev rule (the flash's message gives the line). A WCH-LinkE works too, in its Arm mode (CMSIS-DAP: `wlink mode-switch --dap`), with `--flasher probe-rs` |
| A USB-UART adapter | For the console of `bluepill` (not `bluepill-usb`'s, which is the board's USB port): CP2102 (Silicon Labs' driver), CH340G (WCH's), PL2303 (Prolific's) |
| [Renode](https://github.com/renode/renode/releases) 1.17.1 | Only for the tests that run the Blue Pill's programs: the portable `renode-1.17.1.windows-portable.zip` (not the setup.exe), unpacked to `D:\Tools\renode` (or `CHIPSHARP_RENODE`, or the PATH) |

## Flashing the Blue Pill

`chipsharp flash Name.dll -t bluepill` builds the program, then writes it through the ST-LINK.
ChipSharp's own ST-LINK client (`stlink`) leaves whatever mode the ST-LINK is in, checks its firmware (V2J26 or later on
a V2), enters SWD, checks that the chip on the wires is the target's (by its core and its device id; on the Blue Pill
any STM32F1, and a GD32 or CKS32 clone, is taken) and that its flash is not read-protected, stops it at its first
instruction, erases only the pages or sectors the program touches, writes it, locks the flash, reads it all back and
compares it byte for byte, then resets the chip, which runs the program. With `CHIPSHARP_USB_TRACE=<file>` every USB
transfer is written to the file. Not yet tried on a real board: it is proven against models of the ST-LINK and the chip.
With `--flasher probe-rs` it runs probe-rs twice instead (`chipsharp setup -t bluepill --with-fallback` installs it),
which also reaches a probe of another kind (a CMSIS-DAP probe, such as a WCH-LinkE in its Arm mode, or a J-Link):

```
probe-rs download --chip STM32F103C8 --verify --non-interactive --disable-progressbars Name.elf
probe-rs reset --chip STM32F103C8 --non-interactive
```

Wire the ST-LINK to the board's 4-pin SWD header: `SWDIO` to `IO` (PA13), `SWCLK` to `CLK` (PA14), `GND` to `GND`, and
`3.3V` to `3.3` unless the board has power from its USB port. `--port` picks the ST-LINK by its serial number when more
than one is plugged in (with `--flasher probe-rs`, the probe as probe-rs names it: `--port 0483:3748`, or `VID:PID:serial`). The runtime keeps SWD on (AFIO_MAPR's SWJ_CFG 010: only
JTAG goes, so PA15, PB3 and PB4 are the program's) and HCLK running while the core sleeps (DBGMCU_CR's DBG_SLEEP), so
that the ST-LINK reaches a running program without the reset pin, which the 4-pin header does not have. A chip that
still does not answer (a program of another toolchain that turned SWD off) needs `"probeRs": { "connectUnderReset": true }`
(both flashers read it) in a board file of your own and the ST-LINK's `RST` wired to the board's `R` pin, or the
board's reset button held while the flash starts. When it fails, the message says what is likely wrong: no ST-LINK, the
driver, the ST-LINK's firmware, two ST-LINKs, the wires or the board's power (with the voltage the ST-LINK reads), the
wrong chip, a read-protected or write-protected flash, a byte that reads back wrong.

**Other probes.** A CMSIS-DAP v2 probe (a Raspberry Pi Debug Probe or debugprobe 2.2.0 or later, a WCH-LinkE in its Arm
mode, a DAPLink with v2 firmware) writes the board too with ChipSharp's own client: `chipsharp flash ... --flasher
cmsis-dap` (it reads the same settings; a probe with CMSIS-DAP v1 alone, and a J-Link, take `--flasher probe-rs`). On
Windows its v2 interface gets WinUSB by itself; on Linux it needs a udev rule (the message gives the line). Not yet
tried on a real probe: proven against a model of the probe and the chips.

**Clones.** Many Blue Pills carry a clone of the STM32F103C8: a CKS32F103C8 answers SWD with the core ID 0x2BA01477
(ST's is 0x1BA01477). ChipSharp's own flasher takes either as an STM32F1 and writes its flash the STM32's way; probe-rs
writes a CKS32 as an STM32F103C8, and a GigaDevice GD32F103C8 must be written as one, with
`"probeRs": { "chip": "GD32F103C8" }` in a board file that inherits `bluepill`. Neither has been tried.

## The Blue Pill's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take port * 16 + bit: PA0-PA15 are 0-15, PB0-PB15 16-31, PC13 45.
`chipsharp check -t bluepill` names them as ST does ("pin 13 (PA13)"), and refuses a pin the board does not give a
program.

| Pin | On the board | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0-3 | `A0`-`A3` | ADC IN0-IN3; TIM2's PWM channels 1-4 |
| 4 | `A4` | ADC IN4 |
| 5, 6, 7 | `A5`, `A6`, `A7` | SPI1's SCK, MISO, MOSI; ADC IN5-IN7; TIM3's PWM 1-2 on PA6, PA7 |
| 8 | `A8` | TIM1's PWM channel 1 |
| 9, 10 | `A9`, `A10` | USART1's TX and RX: the console; TIM1's PWM 2-3 |
| 11, 12 | `A11`, `A12` | the USB port's D- and D+ (PA12 pulled up by the board); TIM1's PWM 4 on PA11 |
| 15 | `A15` | (JTAG's JTDI after reset: the runtime frees it) |
| 16, 17 | `B0`, `B1` | ADC IN8, IN9; TIM3's PWM 3-4 |
| 18 | `B2` | BOOT1, on the board's jumper |
| 19, 20 | `B3`, `B4` | (JTAG's JTDO and NJTRST after reset: the runtime frees them) |
| 22, 23 | `B6`, `B7` | I2C1's SCL and SDA |
| 21, 24-31 | `B5`, `B8`-`B15` | plain pins |
| 45 | `C13` | the board's LED (lit low); 2 MHz and 3 mA at most |

## The console

`Console.Write` goes to USART1's TX, PA9, and `Console.Read` reads its RX, PA10, at 115200 baud, 8N1 (BRR 625: exact). A
failure prints .NET's message there (`Unhandled exception. System.IndexOutOfRangeException: ...`), what the port still
holds is sent, and the program stops at the failure stop (BKPT).

## The console on the USB port (`bluepill-usb`)

The board `bluepill-usb` is the Blue Pill with its console on its own USB port: the program makes the STM32F103's USB a
CDC serial port, which Windows 10 and 11 show as a **USB Serial Device (COMn)**, USB `1209:0001`, with their own driver
(`usbser.sys`): nothing to install, and no USB-UART adapter. `Console.Write`, `Console.Read`, the failures' messages and
`ConsolePort` go there; USART1 (PA9, PA10) is left to the program as serial port 0 (`Uart.Open(0, 9, 10, baud)`). It is
flashed as `bluepill` is, through the ST-LINK (`chipsharp setup -t bluepill-usb` installs the same tools), with the USB
cable giving the board its power: wire only the ST-LINK's SWDIO, SWCLK and GND then. Not yet tried on a real board.

```powershell
cd examples\bluepill-usb-serial
dotnet build -c Release
chipsharp flash bin\Release\net10.0\BluePillUsbSerial.dll -t bluepill-usb
```

- **Check R10 first.** R10, from PA12 (D+) to 3.3 V, tells the PC a full-speed device is there, and the USB standard
  wants 1.5 kohm (DS5319, Table 45: "the USBDP (D+) pin must be pulled up with a 1.5 kOhm resistor"). Many Blue Pills
  carry 10 kohm (`103`) or 4.7 kohm (`472`): D+ then sits near the PC's threshold, and some PCs and hubs enumerate the
  board while others say "Device descriptor request failed". With the board unpowered, measure between `A12` and
  `3.3`. About 1.5 kohm is right; on 10 kohm replace R10 with 1.5 kohm (0603, `152`) or solder 1.8 kohm from `A12` to
  `3.3` (together 1.5 kohm); on 4.7 kohm, 2.2 kohm does the same. A USB-C Blue Pill without the 5.1 kohm resistors on
  its CC pins needs an A-to-C cable.
- **The PC sees the board anew at every start.** The F103 has no pull-up of its own to switch, and R10 is always there,
  so the PC would not notice a reset (the one probe-rs makes after a flash, the reset button, the touch below). The
  start-up holds PA12 low for 10 ms before it starts the USB peripheral: the PC sees the device go, then a new one, and
  enumerates it.
- **Open the port with DTR.** What the program writes before a terminal has opened the port (DTR or RTS on: PuTTY and
  the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`) is dropped, as on the Pico and the
  Pro Micro; so is what the PC does not take within about 100 ms (up to about 230 ms on the STM32F103 and F411: the
  wait ends at the SysTick interrupt after it), until it takes some again. Any speed will do but 1200.
- **The 1200-baud touch restarts the program.** A terminal that opens the port at 1200 baud and closes it makes the
  chip leave the bus (the USB peripheral off, PA12 low for 10 ms) and reset (SYSRESETREQ): the program starts again and
  the port comes back. The F103 has no USB boot loader, and the ST-LINK needs no touch to flash.
- **PA11 and PA12 are the USB port's.** `chipsharp check -t bluepill-usb` refuses them for `Pin`, `Pin.Watch` and `Pwm`
  (PA11 is TIM1's channel 4: eleven PWM outputs here), saying what they are; the runtime ignores them, as it does PA13
  and PA14, and refuses PA11 as a PWM pin given only as the program runs.
- **The program's end and its faults** keep answering the PC: what the console holds goes out, then the chip answers
  its requests for ever, its other interrupts off, so a terminal can still open and close the port and touch it.
- **How it works.** The chip's USB full-speed device peripheral (RM0008 chapter 23) on its interrupt USB_LP_CAN_RX0
  (IRQ 20), clocked at 48 MHz by the PLL / 1.5 (the start-up's USBPRE 0), drives endpoint 0 and the three endpoints of
  the CDC function the Pico and the RP2350-Zero share (`chipsharp_usb_cdc.c`: 0x81, 0x02 and 0x83), their buffers in
  the 512-byte packet memory, which the CPU sees a half-word in each 32-bit word (`stm32f103_usb.c`; TinyUSB 0.18.0's
  driver of the block was the cross-check). Suspend, resume and remote wake-up are left out (ES096 2.12.1 and 2.12.2 do
  not apply). The USB console takes 5.1 KB of flash (the CDC function 1.8 KB, the driver 3.2 KB, the descriptors 157
  bytes) and 641 bytes of RAM. An `[Interrupt]` method that runs longer than about 50 ms can make the PC give up a
  request meanwhile, as on `pico-usb`: the USB interrupt has the same priority as the program's.
- **Clones.** A GD32F103's USB prescaler divides by 1.5 at the same setting: it should work, untried.

## The Blue Pill's runtime

`src/ChipSharp.Runtime.Stm32f103` on the ARMv7-M base:

- **The clock.** HSE on, flash latency 2 and the prefetch buffer, AHB / 1, APB1 / 2 (36 MHz), APB2 / 1, ADC / 6
  (12 MHz), the PLL from the HSE times 9, then SW = PLL: ST's SetSysClockTo72, register for register. SysTick counts
  the core's 72 MHz down from 72 * 2^17 - 1, so a round is 2^17 microseconds exactly and the time is the rounds and the
  round's counts / 72 (the base's `armv7m_systick.c`). TIM4 counts microseconds (72 MHz / 72) in 16 bits, its channel 1
  the alarm, never armed more than 50 ms ahead.
- **The events.** The timer event on TIM4's compare (IRQ 30); the pin event on EXTI's 16 lines, a pin of each number
  at a time (AFIO_EXTICR), their interrupts EXTI0-4, EXTI9_5 and EXTI15_10; the uart event from USART1's receiving (IRQ
  37). The events are numbered past the NVIC's 43 (43 timer, 44 pin, 45 uart): the runtime's handlers call the
  program's methods.
- **The buses.** I2C1 is ST's I2C of the STM32F1 (the one the CH32V003 and the STM8 have too), so its transfers are
  the CH32V003 runtime's under ST's names; its bus reset also does ES096's sequence for a BUSY flag that stays set.
  SPI1 the same, at 72 MHz / 4 to 256.
- **The analog inputs and PWM.** ADC1 calibrated once (RSTCAL, CAL), 239.5 cycles a sample, started by SWSTART; the
  temperature by DS5319 Table 51's typical V25 (1.43 V) and slope (4.3 mV/C). PWM mode 1 on TIM1-TIM3, the fewest
  divider that holds the frequency, TIM1's outputs on with MOE.

## The ARMv7-M base

`src/ChipSharp.Runtime.ArmV7M` (the runtime `armv7m`, `targets/arch/armv7m.json`) is what every ARMv7-M chip shares,
the Cortex-M3, M4 and M7, and the ARMv8-M Mainline cores that run the same code (the RP2350's Cortex-M33). Everything
that differs from one core or chip to another is data, so a later chip's file says it and adds a runtime for its own
peripherals; nothing of the base changes:

| A chip's file says | The Blue Pill's (Cortex-M3) | An M4F (STM32F411, nRF52840) | An M7 (STM32H743) | What the base does with it |
|---|---|---|---|---|
| `triple`, `cpu` | `thumbv7m-none-eabi`, `cortex-m3` | `thumbv7em-none-eabihf`, `cortex-m4` | `thumbv7em-none-eabihf`, `cortex-m7` | clang's `--target` and `-mcpu` |
| `mfpu`, `mfloatAbi` | `none`, `soft` | `fpv4-sp-d16`, `hard` | `fpv5-d16`, `hard` | clang's `-mfpu` and `-mfloat-abi`; the FPU turned on at reset; compiler-rt for what the FPU lacks |
| `vectors` | 43 | the chip's IRQs | the chip's IRQs | the vector table's entries, `chipsharp_isr_irq0` to `vectors - 1` |
| `nvicPriorityBits` | 4 | 4 (STM32), 3 (nRF52) | 4 | every interrupt at the lowest priority; BASEPRI masks them |
| `link.vectorAlign` | 256 | the table's size, a power of two | the same | checked against `vectors` |
| `interrupts.timer.irq` | 43 | past the chip's IRQs | the same | the timer event's entry the base calls |

What the base does, file by file:

- **The start-up** (`armv7m_startup.c`). The reset handler, in assembly so that nothing compiled comes first, turns the
  FPU on when the code is built for one (`__ARM_FP`): CPACR's CP10 and CP11 (ARMv7-M ARM B3.2.20), then DSB and ISB.
  Then `.data` and `.bss`, VTOR at the vector table (B3.2.5: the core found it through the chip's boot alias, which the
  RP2350 and a chip with a bootloader do not have), every interrupt and SysTick, PendSV and SVCall at the lowest
  priority, the chip's `chipsharp_chip_init`, the program, and `chipsharp_halt`: the chip's `chipsharp_before_halt`,
  then PRIMASK, every NVIC enable and pending bit and SysTick off, and WFI forever.
- **The vector table** (`armv7m_vectors.c`, written from `vectors`): the stack's top, the reset handler, NMI,
  HardFault, MemManage, BusFault, UsageFault, SVCall, DebugMonitor, PendSV, SysTick, then the IRQs, each weak.
- **Interrupts and masking** (`armv7m.h`). All of ChipSharp's interrupts share one priority, so no handler preempts
  another, as on every chip of ChipSharp. Interrupts.Off, the heap's lock and the runtime's critical sections raise
  BASEPRI to it (`msr basepri_max`), which leaves the faults, NMI and any interrupt a chip runtime gives a higher priority
  alone (a later USB stack, say). A wait for an interrupt uses PRIMASK instead (`cpsid i`, the check, `wfi`, `cpsie i`),
  as WFI wakes for an interrupt PRIMASK holds back but not for one BASEPRI masks (B1.5.19).
- **Time** (`armv7m_systick.c`, `armv7m_time.c`). The microseconds since start-up on SysTick, a round being the core's
  megahertz times the largest power of two that fits its 24 bits, so the time is exact; a position below the last one
  read counts a round, so no look at SysTick's pending bit is needed. On it and the chip's alarm (`chipsharp_alarm_set`:
  one of its timers' compares, whose interrupt calls `armv7m_alarm`), the delays (WFI until the alarm; polled when
  masked), the clock, Stopwatch, the timer event, Interrupts.Off and the registers. A later chip gives its core clock
  and its alarm, nothing more.
- **The compiler's helpers** (`armv7m_helpers.c`). ARMv7-M divides 32-bit numbers itself (UDIV, SDIV), multiplies them
  into 64 bits and shifts 64-bit ones in a few instructions, so ARMv6-M's helpers (`armv6m_helpers.c`,
  `armv6m_divmod.S`) are not there: only the RTABI's 64-bit division (two steps of Knuth's algorithm D on UDIV for a
  32-bit divisor, Hacker's Delight's udivdi3 for a larger one, with the RTABI's two entry points in a few lines of
  assembly) and the memory functions.
- **Float.** compiler-rt (the armv6m runtime's copy, llvmorg-23.1.6) for what the FPU does not do: everything on the
  M3; on an fpv4-sp-d16 M4F the doubles, the conversions between float and double and to and from longs; on an
  fpv5-d16 M7 the conversions to and from longs alone (`CompilerRt.Sources(FloatHardware, hardFloatAbi)`). With the
  hard-float ABI the units define COMPILER_RT_ARMHF_TARGET and ARMv6-M's comparisons take `pcs("aapcs")`, so that the
  `__aeabi_` functions keep the run-time ABI's integer-register convention. The clang flags have `-ffp-contract=off`,
  so that the runtime's C never becomes a fused multiply-add on an FPU that has one (C# rounds twice).
- **The heap, the failures.** The heap's needs (`armv7m_heap.c`: r4-r11 scanned, the lock on BASEPRI, IPSR's check),
  ARMv6-M's failure stop and stack overflow (`armv6m_failures.c`), and for a chip with a console .NET's messages
  (`armv7m_console_failures.c`, the CH32V003's and the ESP32-C5's, word for word).

What a later chip adds: its target file (the facts above), its description and SVD under `chips/` (the headers come
from the generator), and a runtime of its own with `chipsharp_chip_init` (its clock, then `armv7m_systick_start` with
its core's hertz), `chipsharp_alarm_set` and its timer's interrupt, and its peripherals. The tests
(`ArmV7MRuntimeTests`) build the Blue Pill's program with an M4F's and an M7's facts to show that the base takes them:
the FPU on at reset, VFP instructions for what the FPU does, compiler-rt for the rest.

## What runs on the Blue Pill

The whole language: the Blue Pill has a heap, so objects, strings made at run time, the collections and the garbage
collector, as on the Pico. In Renode, 17 of the conformance suite's 20 cases run and pass: the pins, their pulls and the
pin event, the delays, the timer event, the clock, the console both ways, the serial port and its event, PWM, and a
failure's stop and message; I2C, SPI and the analog input are built and linked but have nothing to run against there
([The Blue Pill in Renode](#the-blue-pill-in-renode)).

## Examples for the Blue Pill

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t bluepill` in their folders, or flashed with
`chipsharp flash ... -t bluepill`; each has a `README.md` with its wiring.

| Example | What it does | Blue Pill |
|---|---|---|
| `bluepill-blink` | blinks the board's LED (PC13) | 2.4 KB flash, 60 bytes SRAM |
| `bluepill-button` | a button on PB12 toggles the LED through the pin event | 4.0 KB, 52 bytes |
| `bluepill-timer-blink` | the timer event blinks the LED; Main prints the uptime | 12.0 KB, 256 bytes + heap |
| `bluepill-serial` | a command prompt on the console: on, off, blink, status | 27.6 KB, 1.2 KB + heap |
| `bluepill-traffic-light` | a traffic light, a pedestrian button, a heartbeat, no heap | 7.1 KB, 76 bytes |
| `bluepill-classes` | the traffic light with records, classes, an iterator, a List | 18.2 KB, 1.1 KB + heap |
| `bluepill-servo` | a servo sweeps on PA8 (TIM1's PWM) | 6.7 KB, 92 bytes |
| `bluepill-adc-pwm` | a knob on PA1 (ADC1) sets an LED's brightness on PA8 (TIM1's PWM) | 9.5 KB, 100 bytes |
| `bluepill-lcd-clock` | a clock on an I2C LCD, its time from a DS1307 | 28.8 KB, 276 bytes + heap |
| `bluepill-spi-shift-register` | a 74HC595 on SPI1 counts 0 to 9 on a 7-segment digit | 6.6 KB, 64 bytes |
| `bluepill-storage` | a boot count kept in the chip's flash with Settings | 10.8 KB, 64 bytes |
| `bluepill-usb-serial` | a command prompt on the USB console (`-t bluepill-usb`): on, off, status | 9.4 KB, 716 bytes |

In Renode, `bluepill-storage` counts its starts across resets of the core (the overlay's model of the flash interface);
`bluepill-adc-pwm` and `bluepill-spi-shift-register` are built only, as the platform has no ADC and no SPI controller
([The Blue Pill in Renode](#the-blue-pill-in-renode)).

## The Blue Pill in Renode

ChipSharp has no simulator of its own for the STM32F103: the tests run its programs in [Renode](https://renode.io)
(Antmicro's emulator, MIT), whose STM32F103 platform (`platforms/cpus/stm32f103.repl`) has the Cortex-M3 with its NVIC
and SysTick, USART1-5, GPIO A-G with AFIO and EXTI, TIM1-14, I2C1-2 and DMA; no SPI, no ADC, and the RCC only as tags.
Renode is the portable release, `renode-1.17.1.windows-portable.zip` (its sha256 checked against the one the release
publishes), unpacked to `D:\Tools\renode`; `CHIPSHARP_RENODE` names another, or the PATH has it. The tests that need it
are skipped, saying why, without it.

The adapter (`tests/ChipSharp.Tests/Renode`) runs Renode headless (`--disable-gui`) and drives its monitor over a socket
(`-P`): the platform with ChipSharp's overlay over it, the .elf (`sysbus LoadELF`, VTOR at 0x08000000), USART1 on a
server socket terminal (`emulation CreateServerSocketTerminal`, `connector Connect sysbus.usart1`) which the run reads,
then the virtual time in steps (`emulation RunFor`) to each time the world acts: a pin driven from outside, bytes typed
(the UART's `WriteChar`). Time is virtual and skips ahead while the core sleeps (`emulation SetAdvanceImmediately`). The
pins are seen through Python hooks on the writes to the GPIO's registers (CRL, CRH, ODR, BSRR, BRR), which keep a model
of each pin and write each change with its virtual time; a peripheral's edges (PWM) come from the pin's line; USART1's
speed from BRR. Where the run stops says how the program ended: `chipsharp_halt` (it ended), the HardFault's handler
after the failure stop's BKPT (it failed), anywhere else (the time ran out). What the overlay adds to Renode's platform:

| What | Why |
|---|---|
| `RCC_CR` and `RCC_CFGR` tags answering HSERDY, PLLRDY and SWS = PLL | the start-up waits for them; the platform's own init (an SVD fetched over the network to name what it does not model) is replaced |
| TIM1-TIM4 at 72 MHz, USART1 at 72 MHz | the platform's 10 MHz timers and 8 MHz UART would make TIM4's microseconds and USART1's baud rate wrong (Renode sends and receives at BRR's speed of its clock) |
| The pulls | Renode's GPIO has none: the hooks drive an input nothing outside drives to its pull's level, as the pad's resistor would |

| Runs in Renode | Does not |
|---|---|
| 17 of the conformance suite's cases: the pins, the pull-up and pull-down, the pin event, the delays, Every and After, the clock, `Console.Write` and `Console.Read`, the serial port and its event, PWM's frequency and pulses, a failure's stop and message | I2C against a device (the controller is there and answers an address nobody has with a NACK, as the LCD clock shows, but the platform has none of the suite's devices and says nothing of the bus), SPI and the ADC (not in the platform): built and linked only |
| All eight examples: the blink, the button through the pin event, the timer blink, the serial prompt, the traffic light and its button, the classes' traffic light, the servo's pulses, the LCD clock with no LCD | A real board's timing to the cycle (Renode's instructions take no time of their own beyond its MIPS), the flash's wait states, the clones |
| `bluepill-usb`: the blink built for it, PA12 held low for 10 ms at the start (`BluePillUsbRenodeTests`) | The USB console itself: the platform has no USB peripheral. Renode's `USB.STM32_USB` (the STM32L5's) reads its packet memory byte by byte, not the F103's half-word in each 32-bit word; a bridge for that, with `USB.USB_UART` as the PC, could run it later, and a host that sends SET_LINE_CODING (USB_UART does not) the 1200-baud touch |

Later chips add a machine (`RenodeMachine`: the platform, the overlay, the GPIO's model, the serial ports) and an
adapter (`RenodeChipSimulator`): the STM32F411 on `stm32f412.repl` with its memory overridden, the nRF52840 on
`nrf52840.repl`, the STM32H743 on `stm32h743.repl`. The GPIO model of the STM32F4 and H7 (`Stm32Gpio`: MODER, OTYPER,
PUPDR, ODR, BSRR) runs both the Black Pill's and the WeAct H743's pins; the nRF52840 has a GPIO model of its own
(`NrfGpio`).

## The Blue Pill limits

| What | Where it stands |
|---|---|
| The heap | 12 KB |
| The flash | 64 KB (a part with 128 KB still gets 64) |
| Pins | PA13 and PA14 (SWD) and PD0 and PD1 (the crystal) are the chip's to keep; PC14 and PC15 the board's crystal's |
| USB | The console on `bluepill-usb`, a CDC serial port (R10 must be 1.5 kohm); nothing else of USB. On `bluepill` not used: the console is USART1 through an adapter |
| Serial ports, buses | One of each: USART1, I2C1, SPI1 (USART2 and 3, I2C2 and SPI2 are not used) |
| A crystal that does not start | The start-up waits for it, before the program |
| **Not yet tried on a real board** | Everything has run in Renode only; the clones (CKS32, GD32) not at all |
