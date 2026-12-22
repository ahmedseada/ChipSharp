# A new chip: one contract, one suite, chips as data

Every chip is built the same way, so that a new one is data and one runtime, not changes all over ChipSharp:

- **The hardware contract.** `src/ChipSharp.Runtime.Shared/chipsharp_hardware.h` declares every function a chip's
  runtime provides (57): the pins, the delays, `Registers`, the timer and pin events, the clock, the console both ways,
  `Uart`, `I2c`, `Spi`, `Adc`, `Pwm`, the start-up, the failure output and the stops; each with fixed-width types
  (`chipsharp_i32` is a C# int, 32 bits, whatever C's `int`), what it must do, and its section's guard: every chip, a
  capability (`"clock"`, `"uart"`, ...) or an event of the target's `"interrupts"`. It also says how a program stops on
  every chip, which the simulators tell apart: it ended, the chip sleeps with nothing left to wake it (WFI, SLEEP, HALT,
  STOPSYS); it failed, it stops at its breakpoint (BKPT, BREAK), on the Padauk, which has none, at its `reset`
  instruction. The functions a handler may call while `Main` is inside them are `CHIPSHARP_REENTRANT`: `__reentrant` on
  SDCC's Padauk ports, as the C code generator declares them there too. `ChipSharp.Abstractions`' `HardwareContract` is
  the same list in C#, which the frontend maps `ChipSharp.Hardware` with; `HardwareContract.For(target)` is what a
  target's runtime must define. Each chip runtime's C includes the header, so the compiler checks every definition, and
  the tests check that the header, the C# list, the frontend and ChipSharp.Library say the same, and link each runtime
  with a program that references everything its target has.
- **The conformance suite** (`tests/ChipSharp.Tests/Conformance`): small C# programs, built by the build pipeline for
  each target and run in its simulator through one adapter (`ChipSimulator`: the pins its programs use there, its
  tolerances, and a run with a stimulus, pin levels, serial input, analog inputs and the simulators' shared devices,
  which comes back in the same words for every chip). A test runs on every chip whose target has what it needs
  (`[ChipTheory("uart")]`): the pins, the pin event, the delays' accuracy, the timer event (Every, After, Stop), the
  clock (Stopwatch, `Environment.TickCount64`, `DateTime.UtcNow` from `Clock.Start`), `Console.Write` and
  `Console.Read`, a serial port both ways and its event, I2C with an MPU-6050 and an address nothing answers, SPI through
  a loopback, an analog input, PWM, and a failure's stop. A program reports by toggling a pass or a fail pin, so it
  runs on a 128-byte Padauk too. The Pico and the Uno pass all 16; the PFS154 runs in `chipsim` the 9 its target has the
  guards of and passes 7, two skipped as too big for it (see [The PFS154's runtime](../targets/pfs154.md#the-pfs154s-runtime)); the STM8S103
  runs all 16 in `chipsim`, which has its I2C, SPI and ADC with devices and voltages, and passes them; the CH32V003
  runs every case in `chipsim`, its I2C, SPI, ADC and PWM with the same devices and voltages, and passes them; so do the
  ESP32 and the ESP32-S3 (all 20 cases in `chipsim`, the console's also in Espressif's QEMU).
- **Chips as data** (`src/ChipSharp.Chips`): a chip's registers (address, size, access, reset value, fields and their
  named values), interrupts, ports, pins and their functions, and memory, read from ChipSharp's own JSON description
  (`chips/pfs154.json`, `chips/stm8s103f3.json`, written from the datasheets) or from a vendor's CMSIS-SVD file (the
  RP2040's official one, `chips/svd/RP2040.svd`, from pico-sdk), or both: `chips/esp32c5.json` says `"svd":
  "svd/esp32c5.svd"` (Espressif's, as esp-pacs keeps it) and adds what SVD never says (memory, pins, ports, constants),
  the peripherals the SVD leaves out (the core's CLIC, an array of 48 registers with `"dim"`) and, with `"replace":
  true`, one it has wrong (the interrupt matrix, whose map registers it puts at the wrong addresses); the reader also
  turns Espressif's `\\` line breaks into `; `, so that no line of C ends in a backslash. `ChipHeaders` writes the C a
  runtime uses: `<chip>_registers.h` (SDCC's `__sfr __at` for the Padauk's I/O space, volatile pointers elsewhere;
  `UART1_SR`, `UART1_SR_ADDRESS`, `UART1_SR_TXE_POS`, `UART1_SR_TXE_MASK`, `CLK_CKDIVR_HSIDIV_DIV8`),
  `<chip>_interrupts.h` (`STM8S103F3_IRQ_UART1_RX`, SDCC's handler heads `STM8S103F3_HANDLER(TIM4_UPD_OVF)`, the
  Padauk's request bits), `<chip>_pins.h` (each pin's number, port, bit and mask, the ports' registers by role and their
  addresses, the pin of each function) and, for clang and GCC, `<chip>_vectors.c` (the handlers' table, each weak). The
  headers of the SDCC chips, the ESP32-C5, the CH32V003, the ESP32 and the ESP32-S3 are kept in
  `src/ChipSharp.Chips/Generated`, for their runtimes to embed (the ESP32-C5's registers header is 3.7 MB, the ESP32's
  2.3 MB and the ESP32-S3's 3.5 MB: every register and field of the chip); a test makes them
  again from `chips/` and fails when they differ: after changing a description, run the tests once with
  `$env:CHIPSHARP_REGENERATE = "1"` to write them. The tests also check the descriptions against the target files'
  facts, and the addresses the RP2040's runtime defines by hand against its SVD.
- **A Padauk chip in chipsim** (`src/ChipSharp.Simulators/Pdk14`): one CPU for every Padauk core, which decodes each
  instruction word through its core's table (`PdkCore`: PDK13, the PMS150C's 13-bit words; PDK14, the PFS154's 14-bit
  ones; PDK15, the PFS173's 15-bit ones), and one chip, as its model says. A new Padauk chip is a model in `Models`
  (`Pdk14ChipModel`): its core, program memory and RAM, ILRC, factory trim words, ports (`PortBPins = 0` when it has no
  port B), the I/O registers by its target file's names, its interrupt bits, the pins its timers' output codes drive
  (`Tm2Outputs`, `Tm3Outputs`), and any instruction of its core it does not have (`Unsupported`, with why), with each
  fact's source; and its line in `Simulation.Chips`, by the chip's name. The chip refuses a model whose registers lie
  outside its core's I/O space (the assemblers would cut such an address to another register without a word), and
  `SimulatorTargetTests` holds the model to the chip's target file.
