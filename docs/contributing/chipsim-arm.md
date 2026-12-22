# chipsim's ARMv7-M chips (W6g)

The ARMv7-M boards (the STM32F103 Blue Pill and the STM32F411 Black Pill first, then the nRF52840 SuperMini and the
STM32H743 WeAct, each with its -usb board) run in Renode today (`"emulate": ["renode"]` in their chip files; the tests in
tests/ChipSharp.Tests/Renode). W6g runs them in chipsim instead, as W6e did for tools/avr-sim
([chipsim's AVR chips](chipsim-avr.md)): Renode stays as the reference the recorded runs come from.

## Sources and licences

- **Renode's peripheral models** (Antmicro, MIT): renode-infrastructure (github.com/renode/renode-infrastructure) at
  commit `137582ff0564c25f0bf3ea24870018c87a66f88c`, the one Renode 1.17.1 pins (the renode repository's tag v1.17.1,
  its src/Infrastructure submodule), so that the models are those of the Renode that records the runs. Each ported file
  keeps its own header ("Copyright (c) 2010-2026 Antmicro", "This file is licensed under the MIT License") and the whole
  MIT text, then "Ported to C# from renode-infrastructure <path> at commit 137582ff..., changed: ...".
  THIRD-PARTY-NOTICES.txt has the entry (29).
- **Renode's CPU is not used**: its CortexM.cs wraps tlib, which comes from QEMU. The CPU is chipsharp-Cloud-2's
  CortexM33Core (a port of rp2350js, MIT), shared (agreed with chipsharp-Cloud-2 and the coordinator): its generic files
  moved from src/ChipSharp.Simulators/Rp2350/ to src/ChipSharp.Simulators/CortexM/ in a pure move (the first commit that
  touched them, once Cloud-2's instruction-level harness tools/chipsim-diff/m33/ was in main; the core reaches its chip
  through ICortexMChip, and its PPB state is CortexMCoreState, which the RP2350's IM33Chip and M33CoreState extend), and
  go behind one profile object (CortexMProfile: ARMv8-M or ARMv7-M, rp2350js's kept quirks on or off, the FPU's
  precision, the coprocessors, the NVIC's priority bits); the RP2350 profile does exactly what it does today, and every
  commit that touches the shared files keeps the RP2350 scenarios (Rp2ScenarioTests: 98 + 17, the 16 two-chip runs with
  an RP2350) identical and the RP2040 untouched. The ARMv7-M profile turns rp2350js's kept quirks (the ones
  docs/contributing/chipsim-rp2.md lists under "Where rp2040js and rp2350js differ from the silicon") off, the
  ARMv8-M-only parts (the Secure state, SAU, TT, SG/BXNS/BLXNS, the stack limits, LDA/STL, EXC_RETURN's and FPCCR's v8
  bits) off, and routes the coprocessors to the FPU alone (CP10/11; any other faults). Its NVIC, SCB, SysTick and MPU
  are ARMv7-M's (Renode's NVIC, ported), not rp2350js's PPB, which stays with the RP2350. Its timing follows Renode's
  (the reference of the recorded runs), not rp2350js's cycle table.
- **Renode's platforms** (renode repository at v1.17.1: platforms/cpus/stm32f103.repl, stm32f4.repl, stm32f412.repl)
  and **ChipSharp's own overlay** (tests/ChipSharp.Tests/Renode/RenodeMachine.cs: the register tags, the Python models of
  the flash controllers and the GPIO watches, the USB models of the -usb boards) say which model sits where. The Black
  Pill runs on Renode's STM32F412 platform (Renode has no F411): chipsim's F411 follows it, each difference from the
  F411's own datasheet listed.
- **Written from the reference manual** (ChipSharp's own code, Apache-2.0, no Antmicro header): what Renode has no model
  of, as the STM32F1's ADC (ST's RM0008), each fact cited.

## Where things go

| Path | What |
|---|---|
| src/ChipSharp.Simulators/CortexM/ | the Cortex-M core shared with the RP2350 (namespace ChipSharp.Simulators.CortexM; not "Arm": the root .gitignore's `[Aa][Rr][Mm]/`, Visual Studio's build folder, would leave an Arm folder out of git at any depth) |
| src/ChipSharp.Simulators/Renode/ | the part of Renode's framework the models need (registers, timers, IRQ lines), ported, chip-neutral |
| src/ChipSharp.Simulators/Renode/Peripherals/ | Renode's models, ported (one file a model, its path as Renode's) |
| src/ChipSharp.Simulators/Stm32/ | the chips (STM32F103, STM32F411): the memory map and wiring as Renode's platform and ChipSharp's overlay |
| tests/scenarios/armv7m/ | the recorded Renode runs (the README says how), as tests/scenarios/avr |

## Rules

- Port, do not redesign: a model does what Renode's does, its quirks kept, marked and listed below; a fix is ChipSharp's
  own code in a file of its own or a marked block, named in the file's "Changed:" line.
- A ported file goes in a folder the root .gitignore does not catch: its Visual Studio rules ignore folders named Debug,
  Release, ARM, x64, x86, bin, obj and more, at any depth, so a Renode path such as Main/Debug/ is renamed (Debugging/),
  and `git check-ignore -v` on every new file prints nothing before it is committed (a file left out still builds in the
  worktree, not in git).
- The owner's rules: CLAUDE.md (no test suite or area runs; one run of the changed classes at the end), no hex in
  user-facing docs, plain words, every fact cited, no "Set" prefix on new methods.

## How it is proven

Each model by a differential against Renode's own (the model's code driven through the same register reads and writes,
times and pins, compared step by step), then the chips by the recorded runs: tests/scenarios/armv7m, Renode 1.17.1's
runs of the corpus and the examples on ChipSharp's platform and overlay, each printed line and byte the same in chipsim.

## Phases

| Phase | Worker | Pieces | Depends on |
|---|---|---|---|
| 1 | W1 | the recorder and tests/scenarios/armv7m (Blue Pill, Black Pill) | Renode 1.17.1 (setup's) |
| 1 | W2 | Renode's framework subset; NVIC with SysTick (its peripheral side) | |
| 1 | W3 | RCC (the F4's model; the F103's tags), GPIO and AFIO (F1, F2+), EXTI, USART | W2's framework |
| 2 | | the core shared behind the ARMv7-M switch; the STM32F103 and F411 chips; timers, I2C, SPI, IWDG, the F4's PWR, flash controller and RTC (every Black Pill start-up waits on PWR's VOSRDY and the flash's latency, and Storage erases and writes the flash), the F103's flash controller (ChipSharp's overlay model), the F412's SYSCFG as memory, the F1's ADC (RM0008), USB FS and OTG FS, the shared device layer on their buses; the NVIC's CPU-side behaviour proven with the core (phase 1 drove it as Renode's monitor does); the model differentials committed under tools/chipsim-diff/renode; test-map rules for Renode/** and tests/scenarios/armv7m/**; the scenarios compared | phase 1, Cloud-2's answer |
| 3 | | the nRF52840; the H743 (the M7's double-precision FPU); the Renode tests moved to chipsim, emulate switched | phase 2 |

## Where Renode differs from the silicon (kept for now)

Each is marked "Kept from Renode" in its port (the NVIC's in one list at the head of NVIC.cs) and was checked against
Renode 1.17.1; the chip's behaviour is ST's
reference manual's (RM0008 for the F103, RM0383 for the F411).

| Model | Renode (and chipsim, for now) | The chip |
|---|---|---|
| STM32F103's RCC | not modelled: two tags (RCC_CR, RCC_CFGR) read constant values, writes dropped; the rest of the RCC unmapped (reads 0), so the start-up's waits end at once | the clock tree, its ready flags after the oscillators start |
| STM32F1GPIOPort | CRL and CRH read 0 after reset; ODR drives every pin, inputs too, and reads the lines; BSRR and BRR skip input pins; LCKR not modelled | CRL/CRH reset to floating inputs; ODR drives outputs only; the lock sequence |
| STM32F1AFIO | a timer reaches its pins only once its remap field has been written; a MAPR2 write fails (no table for TIM12, 15, 16, 17); SWJ_CFG and the other remaps are tags; an EXTICR port code past G is refused and the line keeps its port | the default mapping without a write; MAPR2's remaps |
| STM32_GPIOPort (F2+) | OTYPER is tags (no open-drain); an analog pin reads 0 but its line keeps its level; an output pin takes the outside level once it becomes an input; BRR at offset 40; LCKK reads back the last write once armed | open-drain outputs; the lock's LCKK as RM0383 has it |
| STM32F4_EXTI | an edge holds the output line up until PR is cleared; a masked line sets no PR bit; SWIER raises lines without PR and reads 0; the F4's line 23 passes its level through; EMR has no effect (no event lines) | a pending bit per edge; SWIER sets PR |
| STM32F4_RCC | each ready flag follows its enable at once, SWS follows SW; tag fields keep their reset value; CIR not modelled; each BDCR write sets the RTC's enable from RTCEN | ready flags after the oscillator starts; the clock interrupts |
| NVIC (with SysTick) | SysTick starts at its top value (2^24 - 1) and writing RELOAD does not load it, so it counts from there until CURRENT is written; writing CURRENT loads RELOAD at once; CURRENT never reads 0, the period is RELOAD ticks, not RELOAD + 1; RELOAD 0 stops it at its next wrap; a RELOAD from 0 while enabled starts it again from that value; CALIB reads NOREF, TENMS as the frequency / 100 and SKEW when that division leaves a remainder; AIRCR reads BFHFNMINS set without TrustZone; VECTCLRACTIVE, ISRPENDING and ISRPREEMPT are tags; ICTR reads 7 while 496 lines exist; the ITNS registers answer without TrustZone; writes to SHCSR's active bits skip the active-exception stack; some registers answer a CPU's access and a debugger's differently | writing CURRENT clears it to 0 and the next tick loads RELOAD; the period is RELOAD + 1; CALIB as the chip's; ICTR as its lines |
| DesignWare_USB_OTG (the Black Pill's -usb board) | nine endpoints, FIFO sizes are tags, no FIFO bounded; GCCFG is a later core's (bit 21 VBDEN, so the runtime's NOVBUSSENS turns VBUS detection on and SRQINT fires at the host's bus reset); CSRST does nothing and reads 0, AHBIDL always 1, flushes at once; the receive FIFO gives only SETUP and OUT data entries (popping a SETUP sets STUP, STPKTRX and XFRC; an OUT packet with bytes sets XFRC); an OUT packet is taken whenever the endpoint is active and not NAKing, one longer than MPSIZ dropped, sizes never count down; an IN transfer goes as one packet once XFRSIZ bytes are in the FIFO; STALL, global NAKs, SOF and suspend are tags; ENUMSPD reads 01; DOEPCTL0's EPENA reads 1; some reset values a later core's; SDIS only delays the host's first bus reset | endpoint 0 and 3 each way, 1.25 KB of FIFO RAM (RM0383 22.2.3); bit 21 NOVBUSSENS (22.16.2); a real soft reset; the "transfer completed" and "SETUP done" entries (22.16.2, 22.17.6); only an armed endpoint takes data, sizes count down, packets of MPSIZ (22.16.4); the handshakes and their interrupts; ENUMSPD 11 |
| USBHost and USB_UART (Renode's host side) | the bus reset 1 s after registration, the first SETUP 1 s later, 3 tries; never reads the device descriptor; SET_ADDRESS 3 then SET_CONFIGURATION 1; reads the configuration descriptor, sends DTR on, never SET_LINE_CODING; an empty OUT packet when it starts listening; typed bytes as one packet of any length at the next 100 microsecond sync point | a PC's host: a full USB 2.0 chapter 9 enumeration, the line coding set (PSTN 1.2 6.3.10), packets of at most 64 bytes |
| STM32F103's flash interface (ChipSharp's overlay, in Python in Renode; Stm32F103FlashInterface) | ACR reads 0 at reset; no BSY, erase and program take no time; PG has no effect and a write of any width goes into the flash; no PGERR or WRPRTERR; MER and the option bytes do nothing; OBR and WRPR read back what was written; a wrong key neither locks nor faults; the keys match at any width | ACR 0x30 (PM0075 3.1); BSY and the erase and program times (3.4); half-word programming only (2.3.3); OBR and WRPR as 3.7 and 3.8; a wrong key locks until reset (2.3.2); 32-bit accesses (3) |
| ArrayMemory (the F412's SYSCFG, ChipSharp's overlay) | plain memory: EXTICR routes nothing (every port's pin n reaches EXTI line n) | EXTICR selects each line's port (RM0383 7.2) |
| STM32_UART | no overrun (ORE always 0, the queue unbounded); TXE always 1, a byte sent at the DR write, TC at once; a byte goes out with UE or TE set (the chip needs both); M forced to 0; received bytes paced a frame apart, IDLE a frame after the last; the speed from the platform's clock, not the RCC's (USART2 and 3 on the Blue Pill at 8 MHz) | the shift register and its timing; overrun; 9-bit words; the APB clocks |

ChipSharp's own, beyond Renode: the STM32F1's ADC (Stm32/Peripherals/Stm32F1Adc.cs), written from RM0008 chapter 11
(and DS5319 for its times and the temperature sensor), each fact cited in the code; Renode has no F1 ADC, so no recorded
run reaches it, and its proof is a check of each RM0008 procedure (159 checks). Where RM0008 says nothing, the model's
summary says what it chose.

Renode's time model, which chipsim's ARMv7-M chips follow (tests/scenarios/armv7m/README.md, asked of Renode itself):
the core runs at 100 MIPS on both machines, 10 ns an instruction whatever the 72 or 96 MHz clock, with Renode's
default quantum of 100 microseconds; ChipSharp's overlay and script set neither. Peripheral clocks are the platform's
and the overlay's (on the Blue Pill TIM1 to TIM4 and USART1 at 72 MHz, the other timers at 10 MHz; on the F412 SysTick,
TIM1 to TIM5 and USART1 at 96 MHz).

A model's timer catches up with the chip's time only when it is used: a register read that does not touch the timer
(SysTick's CSR) does not, so a COUNTFLAG or a scheduled action can be seen one step late if the chip's steps are
coarser than Renode's. The ARMv7-M chips therefore keep time in the core's instructions (10 ns each, as Renode's 100
MIPS), or call `ChipClockSource.Synchronize()` before each model access; the framework's differential at a 16 MHz
chip's 62.5 ns steps showed 8 to 14 such one-step slips, none at 10 ns (phase 1's differential; phase 2 commits it under
tools/chipsim-diff/renode). SimulatedChip's own alarms round to 62.5 ns and at least one step (SimulatedChip.cs,
Schedule), so the ARMv7-M chips give their own nanoseconds and alarms at 10 ns.

Also kept from Renode's framework: `ScheduleAction` with a delay of 0 runs at once, and its action is given the time
it was scheduled, not the time it runs.

Renode's own virtual time reads a few nanoseconds late for a model event inside a long `emulation RunFor` (the CPU's
quantum), and `RunFor`'s decimals can lose a nanosecond to a double's truncation; the recorded runs keep their times at a
resolution these cannot reach (tests/scenarios/armv7m/README.md).
