# Analog outputs (DAC)

```csharp
Dac.Output(25);          // GPIO 25 on the ESP32: a DAC output, at 0 V
Dac.Volts(25, 1.2);      // the step nearest 1.2 V: step 93, 1.203 V
Dac.Write(25, 200);      // step 200 of 255: 2.588 V
Dac.Stop(25);            // 0 V, then the DAC off and the pin an input
```

A DAC (digital-to-analog converter) holds a pin at a voltage the program sets. Once set, the voltage stays with no
work for the program. Few chips have one; on the others a PWM output through an RC filter makes a voltage too
([PWM outputs](pwm.md)), or a DAC chip on the I2C or SPI bus (an MCP4822 on SPI:
[ChipSharp.Components' `Mcp4822`](../components/i2c-spi-parts.md#mcp4822-analog-outputs)).

| Member | What it does |
|---|---|
| `Dac.Output(pin)` | Makes the pin a DAC output at 0 V (step 0). On a pin that is one already, the output goes back to 0 V |
| `Dac.Write(pin, value)` | Sets the step: 0 (0 V) to the DAC's highest, 255 on the ESP32, 4095 on the STM32H743 |
| `Dac.Volts(pin, volts)` | Sets the step nearest a voltage, against the DAC's reference (3.3 V on both boards) |
| `Dac.Stop(pin)` | Takes the output to 0 V, holds it there 10 microseconds, switches the DAC off and lets go of the pin |

## Which chips have it

| Chip (board) | Pins | Steps | Volts of a step |
|---|---|---|---|
| ESP32 (`esp32-devkitc`) | GPIO 25 (DAC1), GPIO 26 (DAC2) | 0-255 (8 bits) | 3.3 V * step / 255: VDD3P3_RTC, the board's 3.3 V (TRM 31.4.3) |
| STM32H743 (`weact-h743`) | 4 (PA4, DAC1_OUT1), 5 (PA5, DAC1_OUT2) | 0-4095 (12 bits) | 3.3 V * step / 4096: VREF+, the board's 3.3 V (RM0433) |

The target file says how many outputs (`"dac": 2`), on which pins (`"pinFunctions"`'s `"dac"`) and which steps
(`"dac": { "value": [0, 255] }`). The ESP32-CAM (`esp32-cam`) has the ESP32's DACs, but GPIO 25 and 26 are the camera's
there and on no header: its board file gives the DAC no pin. A program that uses `Wifi` on the ESP32, built with
ESP-IDF, has the same two outputs, steps and messages ([ESP-IDF builds](../targets/esp-idf.md#pwm-the-adc-and-the-dac-in-a-wi-fi-program)).

No other chip ChipSharp has a target for has a DAC: the ESP32-S3, C3, C5 and C6, the ESP8266, the RP2040 and RP2350,
the STM32F103 and F411, the nRF52840, the CH32V003, the STM8S103, the ATmega328P, ATmega32U4 and ATtiny85, and the
PFS154. `chipsharp check` refuses the class there:

```
ChipSharp.Hardware.Dac needs analog outputs (a DAC), and the target 'pico' has none: 2 places in the top-level statements (IL_0002 and IL_000e). Build the program for a chip that has one: the original ESP32 (-t esp32-devkitc: GPIO 25 and 26) or the STM32H743 (-t weact-h743: PA4 and PA5). Elsewhere a PWM output through an RC filter makes a voltage too (Pwm), or a DAC chip on a bus: an MCP4822 on SPI, which ChipSharp.Components' Mcp4822 drives, or an MCP4725 on I2C.
```

It also refuses a pin given as a constant that is not a DAC pin (`GPIO 27 cannot be a DAC output on the target
'esp32-devkitc' ... A DAC output can be GPIO 25 or 26.`) and a constant `Write` value outside the steps (`a DAC value of
256 (Dac.Write's value) is not a step the target 'esp32-devkitc' makes ... Its steps are 0 (0 V) to 255`).

## The rules

- **Output starts at 0 V.** The step is set to 0 while the DAC is still off, and only then is the DAC switched on. So
  the first voltage the pin shows is step 0's, never the step a program before left in the register. The STM32H743's
  `Output` then waits 10 microseconds, the channel's start-up (7.5 microseconds at most, DS12110 Table 79), so the pin is
  at step 0 when it returns. Step 0 is 0 V by the formulas; on the STM32H743 it is as low as the output buffer goes,
  which the datasheet does not give (it promises the steps from 0.2 V up: see below).
- **A new value is one step.** `Write` and `Volts` change the step with one write of the DAC's register. The DAC is not
  switched off on the way, and no value in between is ever set.
- **Write outside the steps stops the program** (`System.ArgumentOutOfRangeException`), as `Pwm.Duty` does with a duty
  outside 0 to 1. A constant outside is refused by `chipsharp check` before the program runs.
- **Volts rounds to the nearest step, a half step up**: the step is volts * 255 / 3.3 + 0.5 on the ESP32 (volts *
  4096 / 3.3 + 0.5 on the STM32H743), its whole part. Below 0 V gives step 0, and above the highest step's voltage gives
  the highest step (3.3 V and more is 255, or 4095). A volts that is not a number (`double.NaN`) stops the program.

  | Volts | ESP32 step (volts) | STM32H743 step (volts) |
  |---|---|---|
  | -1.0 | 0 (0 V) | 0 (0 V) |
  | 1.0 | 77 (0.996 V) | 1241 (0.9998 V) |
  | 2.0 | 155 (2.006 V) | 2482 (1.9997 V) |
  | 3.3 or more | 255 (3.3 V) | 4095 (3.2992 V) |

- **Stop leaves the pin safe.** The DAC takes the pin to 0 V and holds it there for 10 microseconds, so whatever the pin
  drives is brought down by the DAC itself. Then the DAC is switched off and the pin is an input, as after start-up:
  not driven, no pull. On the ESP32 that is what `Pin.Input` makes; on the STM32H743 the pin is analog, as the chip's
  reset leaves it (its digital input off: it reads 0 until `Pin.Input`). A pull-down on the board then keeps the line
  at 0 V. `Stop` on a DAC pin that is not an output makes it an input all the same.
- **A program that ends leaves the outputs as they are.** When Main returns, each DAC keeps its last voltage, as a PWM
  output keeps running. Stop the outputs first where that matters (a supply stage driven by a DAC).
- **A program that fails takes them to 0 V and off** (see [At a fatal stop](#at-a-fatal-stop)).
- **A pin is one thing at a time.** `Pin`, `Pwm` or `Adc` on a DAC pin while the DAC is on is not checked; `Stop` it
  first.

The methods do not use interrupts, so an interrupt handler can call them.

## At a fatal stop

When a program stops for good as a failure, the runtime turns every DAC output off before it stops, as `Stop` does:

- step 0 on each DAC that is on, held 10 microseconds, then the DAC switched off and the pin let go (an input on the
  ESP32, analog on the STM32H743);
- every PWM output goes low at the same moment (see [PWM outputs](pwm.md#at-a-fatal-stop));
- the interrupts are off first, so no handler of the program's starts an output again.

A fatal stop is any stop the program does not come back from:

- an exception nothing catches (a throw, or a failure such as an index outside an array), right after its message has
  gone out on the console (a few milliseconds);
- a failure message of the hardware (`Dac.Write` outside the steps, a pin that is no DAC pin);
- a stack overflow, the runtime's own fatal errors (the heap verifier's);
- a fault of the CPU that the runtime traps (on the STM32H743: HardFault, MemManage, BusFault, UsageFault; on the
  ESP32: an exception of the core, such as a load from an address with nothing there), and an interrupt nothing handles.

What stays as it was:

- a program that ends (Main returns): the DACs keep their voltage, as before;
- an exception a `catch` takes: the program goes on, and so do its outputs;
- a program that hangs in a loop of its own: nothing stops, so nothing goes off;
- the ESP32's double exception and the interrupts above level 1, which ChipSharp never turns on: the core stops at
  once, in assembly, with the runtime itself in doubt;
- the interpreter (`--engine interpreter`), which has no `Dac`.

Only a program that calls `Dac.Output` or `Pwm.Output` has this code: every other program is built as before, byte for
byte.

## What each chip does

**ESP32.** Each channel is a resistor string and a buffer (TRM v5.9, 31.4). `Output` does what ESP-IDF v6.1's
`dac_oneshot` driver does to enable a channel: the pad as an analog pin (not driven, no pull, its digital input off),
the channel's step from its register rather than the cosine generator (which is its source after reset) or DMA, the
ADC1 controller's hold on the DAC's power off (`SENS_SAR_MEAS_CTRL2`, as ESP-IDF's `dac_ll_sync_by_adc(false)`), then
the channel on. ESP-IDF says that with that hold at its reset value a conversion of ADC1 makes the DAC put out a
voltage. `Adc` turns the hold off too, before its first conversion, so `Dac` and `Adc` can come in any order, and a
program that reads ADC1 without a DAC leaves GPIO 25 and 26 alone.
The TRM gives no figures for how near 0 V and 3.3 V the buffer gets, for its output impedance or for its settling time;
measure the output (an analog input on a divider, for one) where the exact voltage matters.

**STM32H743.** Each channel runs in normal mode with its output buffer, on its pin, as ST's HAL sets it up by default.
With the buffer the output follows the steps from 0.2 V to VREF+ - 0.2 V (3.1 V on the board) and drives a load of 5
kOhm or more (DS12110 Table 79); how near 0 V and 3.3 V it gets outside that is not given. Table 79 also says that in
buffered mode "the output can overshoot above the final value for low input code" as the channel starts, without
saying by how much. A full-scale change settles in 2 microseconds at most. The chip's offset trimming is left as reset
leaves it (no calibration is run). PA4 and PA5 are TT pins: 4 V at most on them.

The interpreter (`--engine interpreter`) has no `Dac`: it is the native code's alone. A program that does not use `Dac`
is byte for byte as it was: the DAC's code is in the same C file as each chip's analog inputs (`esp32_adc.c`,
`stm32h743_adc.c`), so that no program gains a file name in its symbol table (the ESP image holds the ELF's SHA-256).

## How it is tested

Not yet on a real board. On the PC: the contract, `chipsharp check` on every board, the register fields against the
SVDs, and the steps `Volts` gives. In the simulators (see [Hardware in the simulators](simulator.md#dac-outputs-in-the-simulators)):

- the ESP32 in chipsim, whose model of the two DACs prints each change of a pin's voltage;
- the STM32H743 in Renode, whose platform has no DAC: ChipSharp's overlay adds DAC1 as a small Python model, and the run
  watches its registers;
- Espressif's QEMU has no DAC model (nor GPIO): the ESP32's DAC runs in chipsim only.

Each runs the conformance suite's case: 0 V from `Output`, each step in turn with nothing between, `Volts` above the
reference giving the highest step and below 0 V step 0, and `Stop`'s 0 V before the DAC goes off. And the fatal stop's
case: the highest step, then a failure, and 0 V held 10 microseconds or more before the DAC goes off, at the stop.
