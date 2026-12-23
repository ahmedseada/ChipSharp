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
  precision, the NVIC's interrupt lines and priority bits); the RP2350 profile does exactly what it does today, and every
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
| 2a | W5, W6, W7 | done: the core's ARMv7-M profile (tools/chipsim-diff/armv7m-core); Renode's timers, I2C, SPI, IWDG, PWR, F4 flash controller and RTC, both DMAs, the Black Pill's USB (tools/chipsim-diff/renode); ArrayMemory; ChipSharp's own F103 flash interface and F1 ADC | phase 1 |
| 2b | | the STM32F103 and F411 chips (their buses accept unaligned accesses; the 100 microsecond sync points; the deferred reset; the memories the platforms map), their chipsim commands; Armv7mScenarioTests over tests/scenarios/armv7m; test-map rules for Renode/**, Stm32/** and tests/scenarios/armv7m/**, and the STM32 class on CortexM/**; the F1 ADC's checks as a test class; the profile's unread fields read or removed; the one test run | 2a |
| 3 | | the nRF52840; the H743 (the M7's double-precision FPU); the Renode tests moved to chipsim, emulate switched | phase 2 |

## The core's ARMv7-M profile

The shared core (src/ChipSharp.Simulators/CortexM) takes a `CortexMProfile` when it is made. `CortexMProfile.Rp2350`
does what the RP2350 always did: its 131 recorded rows and chipsharp-Cloud-2's differentials (tools/chipsim-diff/m33)
stayed identical at every commit that touched the core. `CortexMProfile.CortexM3` (the STM32F103) and `CortexM4F` (the
STM32F411) are ARMv7-M: no Secure state, SAU, TT, stack limits or ARMv8-M-only encodings (those are UNDEFINED); the
NVIC, SCB and SysTick are Renode's (Renode/Cores/Arm-M, through INVIC and ICortexM); 496 interrupt lines and 4 priority
bits; the M4F's single-precision FPU on raw bits (CortexM/ExecuteFpuArmV7.cs, Vfp32.cs), the M3 with none; and Renode's
timing. Its architecture is the ARMv7-M Architecture Reference Manual (Arm DDI 0403E), cited in the code; where Renode's
CPU does otherwise, the core does as Renode does, marked "Kept from Renode". Renode's CPU (tlib, derived from QEMU) was
never read: its behaviour comes from running it.

**Proof:** tools/chipsim-diff/armv7m-core runs each case on Renode 1.17.1's own cortex-m3 or cortex-m4f and on the core,
and compares every register, flag, the time and the NVIC's state after every instruction: 620 of 630 cases identical
over 393,752 steps (30 directed cases; random integer, exception, fault and FPU suites, 40 cases a batch); 2 more
stopped by a Renode CPU abort, identical up to it. The phase-2a review's rerun at the tool's default 50 cases found a
ninth (fault seed 1, case 44: an EXC_RETURN to Handler mode from a nested PendSV), which phase 2b fixed (fault seed 1:
50 of 50). The 8 that differ (none is code ChipSharp's compiler or runtimes produce: they have no exclusives, no WFE or
SEV, no double precision on the F411, no hand-made EXC_RETURN):

| Case | Renode | The core |
|---|---|---|
| WFE after an event Renode had registered | wakes at once | sleeps (its event register was clear) |
| a jump into the middle of an instruction, then BX to an even address in the device region | faults without INVSTATE | faults with INVSTATE |
| the 16-bit encoding B616 (hexadecimal) | runs it as CPS | UNDEFINED |
| a plain-immediate data-processing encoding with an odd op and the i bit set | faults | runs it |
| STREXH | succeeds | fails |
| PKH with Rd the PC and bit 15 set | branches | UNDEFINED |
| VCVT to 32-bit fixed point, 10 fraction bits, saturating | adds OFC | IOC only |
| a write to FPCCR's ready bits | keeps bits 4 and 6 | writes them |

Also not modelled: Renode's cortex-m4f runs double-precision instructions (D16 to D31 too), which the profile makes
UNDEFINED until the H743's double FPU; and an instruction fetch from unmapped memory, a BusFault (IBUSERR) in Renode,
reads 0 here (the chip seam has no fetch fault yet).

**Timing (measured in Renode, 100 MIPS):** every step is 10 ns: an instruction, an instruction an IT block skips, a load
or store multiple, a faulting instruction, or a step asleep (WFI, WFE, a branch to itself, Lockup), which counts no
instruction. An exception costs no time: one ready at a step's start runs its handler's first instruction in that step;
one an instruction raises is taken at the end of that instruction's step. An exception return belongs to the returning
instruction's step.

**Renode's CPU, kept** (each marked in the code; tools/chipsim-diff/armv7m-core/README.md has the full list): the M3 runs
the DSP instructions; the cortex-m4f reads a Cortex-M7's CPUID; reset leaves CCR 0 and xPSR's Z set; IT, CBZ and CBNZ run inside an IT block; BX and BLX ignore their low 3 bits, BLX immediate goes to Arm state
(INVSTATE next); no alignment faults (UNALIGN_TRP ignored); STREX compares the value as well as the address; MSR and MRS
as Renode does them (flags whatever the mask, GE apart from xPSR, unprivileged reads); GE from SASX, SSAX, USUB16, UASX,
USAX, UHADD8 and UHSUB8 as Renode computes it; BKPT pends DebugMonitor; frames always 8-byte aligned; an exception return
tail-chains before it checks EXC_RETURN, and its faults are taken as tail-chains; WFE ignores exceptions PRIMASK masks;
Lockup stops counting instructions; an EXC_RETURN whose low four bits are 0101 returns to Handler mode, popping the
frame from the main stack, with SPSEL set; the MPU has PMSAv7's 8 regions; ExecuteFPCheck loads the whole FPSCR from FPDSCR; a coprocessor other than the FPU, or the
FPU on the M3, is UNDEFINSTR rather than NOCP; CPACR's CP10 field decides for CP11 too; VMRS and VMSR ignore CPACR;
lazy FP stacking leaves THREAD and USER clear; a half-precision conversion as Renode rounds it.

### rp2350js's kept quirks, row by row

The rows of docs/contributing/chipsim-rp2.md's kept table that concern the core, and what the ARMv7-M profile does with
each. OFF: the architecture's behaviour (or Renode's, where Renode's differs, as above). KEPT: Renode does the same.
N/A: the profile never reaches it. The core switches on the profile's `Architecture` (ARMv7-M: the path called `armV7`
in the code), `Exceptions` (Renode's NVIC, which goes with ARMv7-M; the profile checks the two agree) and
`Rp2350jsQuirks`. `InterruptLines` and `PriorityBits` are read by rp2350js's own exception logic (the RP2350 profile
says 3 bits, what rp2350js compares, its M33's 4 a kept quirk); an ARMv7-M chip gives its priority mask to Renode's
NVIC. The timing and the coprocessors go with the architecture (phase 2b removed them as fields).

| rp2350js quirk (chipsim-rp2.md) | ARMv7-M | Where the profile switches it |
|---|---|---|
| setup.mjs's six instruction fixes (SBC and SBCS carry, VMOV on CP11, PKH, UMAAL) | N/A: fixes, both profiles use them | the shared executors; UMAAL in ArmV7MInstructions.LongMultiply |
| exception entry pads a stack pointer of 2^31 or above; the FP context stacked as whole numbers | OFF: frames always 8-byte aligned (Renode's), the S registers stacked as their bits | CortexM33Core.ArmV7M.cs, PushStackArmV7 and PopStackArmV7 |
| an exception return deactivates the returned-to exception; a fixed priority order; 3 priority bits | OFF | the ARMv7-M path: ExceptionReturnArmV7 calls CompleteIRQ; the priority bits are the NVIC's (its priority mask) |
| a faulting instruction's cycles are not counted | OFF: 10 ns, counted | the ARMv7-M path (Architecture), ExecuteOneArmV7 |
| an undecoded 16-bit encoding throws | OFF: UNDEFINSTR | ExecuteOneArmV7 |
| BKPT and UDF call the break handler | OFF: BKPT pends DebugMonitor (Renode's), UDF is UNDEFINED | ExecuteThumb16, with the quirks off |
| BLX (register) writes LR before it reads Rm | OFF | ExecuteThumb16, with the quirks off |
| a 16-bit STMIA with its base in the list does not write back | KEPT: Renode does the same | ExecuteThumb16 (its comment says so) |
| CPS ignores nPRIV | OFF | ExecuteThumb16 |
| the PPB's quirks (VECTPENDING, SHPR1, SysTick's first wrap and the rest) | N/A: the PPB is Renode's NVIC | Exceptions = RenodeNvic |
| FPU moves through a JavaScript number | OFF: raw bits | ExecuteFpuArmV7 (Transfer, Transfer64, LoadStore) |
| VNEG and VABS set a NaN's quiet bit | OFF: the sign bit only | ExecuteFpuArmV7.Other |
| flush-to-zero read from bit 8 | OFF: FZ is bit 24 | Vfp32 |
| the FPU's flags and conversions (IOC on any NaN in VCMP, FMA rounding twice, VCVTR toward zero, fixed-point signedness, a sticky NOCP) | OFF: the architecture's, with Renode's above, including IOC for an invalid add, subtract or divide, OFC and IXC only for an overflow, IXC for an inexact normal result, and the U32 fixed-point form decoded | Vfp32 (Compare, MulAdd, ToFixed, FromFixed), ExecuteFpuArmV7 |
| TT gives only the S bit | OFF: UNDEFINED | ArmV7MInstructions.Undefined32 |
| a 32-bit STM with its base in the list stores the written-back base | OFF: the transfers, then UNDEFINED (Renode's) | ArmV7MInstructions.MultipleWithListedBase |
| no exclusive monitor; imm8 ignored; LDAB and STLEXB as word accesses | OFF: a monitor on address and value (Renode's), imm8 times 4, the ARMv8-M-only encodings UNDEFINED | ArmV7MInstructions |
| USAT saturates to sat_imm + 1; SSAT16 and USAT16 run as SSAT and USAT | OFF | ArmV7MInstructions.Saturate |
| BLX (immediate) runs as BL | OFF: Arm state, then INVSTATE (Renode's) | CortexM33Core.BlxImmediateArmV7 |
| a load to Rt 15 writes the PC | OFF: PLD and PLI are hints, LDR to the PC interworks | ExecuteThumb32, its Rt 15 block |
| the RP2350's bus throws on an unaligned word access | N/A: the chip's, not the core's; the ARMv7-M core sends LDM, STM, LDRD, STRD, exclusive and VLDR accesses unaligned (no alignment faults, Renode's), so the STM32 chips' buses accept them | the chips (phase 2b) |
| MRS and MSR (GE, IAPSR, T read as 1, SYSm 2, 6 and 7) | OFF: the architecture's, with Renode's above | ArmV7MInstructions.ReadSpecialRegister and WriteSpecialRegister |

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
| STM32_Timer | an update every ARR ticks; PSC and CCR take effect at once (OCxPE ignored); UG does nothing with UDIS set and sets UIF only with UIE set; CCxP never inverts an output; active or inactive on match gives a pulse; BDTR is tags, so TIM1 and TIM8 drive their pins without MOE; centre-aligned modes count one way; the DMA enable bits are tags (requests follow the interrupt lines as wired); CCxG, COMG, TG and CCxNE are tags | ARR + 1 ticks; PSC and a preloaded CCR at the next update; UG restarts the counter even with UDIS; CCxP inverts; the output holds its match level; MOE gates the outputs; up and down counting; DMA by its enable bits (RM0008 15.3.1, 15.3.2, 15.3.8, 14.4.18; RM0383 13.3.1, 13.3.2, 13.3.8, 12.4.18) |
| STM32F1_I2C (both chips) | no acknowledge of data bytes; written bytes reach the device all at once at STOP or a repeated START, reads come several at a time; a byte takes 8 / FREQ microseconds, not CCR's clock; interrupts are pulses; reading SR2 alone clears ADDR, writing DR clears SB; DMAEN and LAST are tags; a FREQ outside 2 to 42 MHz is refused | byte by byte at the SCL clock with ACK; interrupt lines held while flags are set; ADDR cleared by SR1 then SR2; DMA requests (RM0008 26.3.3, 26.6.2; RM0383 18.3.3, 18.6.2) |
| STM32F7_I2C (the F412's FMPI2C) | present on Renode's F412 platform only; bytes at once when NBYTES are there; no acknowledge; DMA, timing, timeout and PEC not modelled | the F411 has no FMPI2C (RM0383) |
| STM32SPI (F4) | the exchange at once (TXE always 1, BSY never); a receive buffer of four, OVR on the fifth, cleared by reading SR; 8-bit frames only; no slave mode, CRC or I2S | one received frame, OVR on the second, cleared by a DR read then an SR read; 16-bit frames (RM0383 20.3.5, 20.3.10) |
| STM32_IndependentWatchdog (F4) | PR reads the platform's 4 after reset while the counter divides by 4; PR and RLR written without the key read back what was written; PVU, RVU and WVU read 0; its reset comes at Renode's next synced state (below) | PR resets to 0; such writes are ignored (RM0383 15.4.2, 15.3.2) |
| STM32_PWR (F4) | CR resets to VOS scale 1 with the over-drive and under-drive bits set; VOSRDY sets at any VOS write; ODRDY and ODSWRDY at once | VOS scale 2 at reset, bits 16 to 19 reserved; VOSRDY waits for the regulator (RM0383 5.4.1, 5.4.2) |
| STM32F4_FlashController | sector 4 erased as 16 KB, sector 5 as 64 KB, sectors 8 to 11 exist; the flash is plain writable memory (PG and PSIZE are tags); an erase is instant, BSY and EOP never set; the error flags are tags | sector 4 is 64 KB, sectors 5 to 7 are 128 KB, 512 KB in all; the program and erase sequences with BSY (RM0383 3.3, 3.5.3, 3.5.4, 3.8.4) |
| STM32F4_RTC | the calendar starts in 2020 (INITS reads 1) and stands still until INIT is set and cleared; INIT acts only when its bit changes; ALRAF and ALRBF clear themselves a 256th of a second later, the alarm interrupt a pulse; WUTR reads WUT + 1; noon reads as hour 00; timestamp, tamper, calibration and shift are tags | year 00, INITS 0; ALRAF cleared by software; WUTR reads WUT (RM0383 17.6.2, 17.6.4, 17.6.6, 17.3.5) |
| STM32DMA (F4) | memory-to-memory (on DMA1 too) and memory-to-peripheral move the whole block at EN; EN stays set; only TCIF modelled; no circular or double-buffer mode; the platform wires only SPI2's receive | memory-to-memory on DMA2 only, at the requests' pace; EN cleared at completion; HT, TE, DME and FE; circular and double buffer (RM0383 9.3.3, 9.3.6, 9.3.8, 9.3.9, 9.3.13, 9.5.1) |
| STM32G0DMA (the F103 platform's) | EN reads 0; whole blocks at EN; TEIF a tag; a CSELR the F103 lacks; an access at DMA2's missing sixth channel fails; request inputs are counted from 1, input 0 refused | EN reads back; one transfer a request; that space reserved, reading 0 (RM0008 13.3.1, 13.4.3, 13.4.7) |
| DesignWare_USB_OTG (the Black Pill's -usb board) | nine endpoints, FIFO sizes are tags, no FIFO bounded; GCCFG is a later core's (bit 21 VBDEN, so the runtime's NOVBUSSENS turns VBUS detection on and SRQINT fires at the host's bus reset); CSRST does nothing and reads 0, AHBIDL always 1, flushes at once; the receive FIFO gives only SETUP and OUT data entries (popping a SETUP sets STUP, STPKTRX and XFRC; an OUT packet with bytes sets XFRC; popping the last entry leaves the interrupt line up until a register write recomputes it); an OUT packet is taken whenever the endpoint is active and not NAKing, one longer than MPSIZ dropped, sizes never count down; an IN transfer goes as one packet once XFRSIZ bytes are in the FIFO; STALL, global NAKs, SOF and suspend are tags; ENUMSPD reads 01; DOEPCTL0's EPENA reads 1; some reset values a later core's; SDIS only delays the host's first bus reset | endpoint 0 and 3 each way, 1.25 KB of FIFO RAM (RM0383 22.2.3); bit 21 NOVBUSSENS (22.16.2); a real soft reset; the "transfer completed" and "SETUP done" entries (22.16.2, 22.17.6); only an armed endpoint takes data, sizes count down, packets of MPSIZ (22.16.4); the handshakes and their interrupts; ENUMSPD 11 |
| USBHost and USB_UART (Renode's host side) | the bus reset 1 s after registration, the first SETUP 1 s later, 3 tries; never reads the device descriptor; SET_ADDRESS 3 then SET_CONFIGURATION 1; reads the configuration descriptor, sends DTR on, never SET_LINE_CODING; an empty OUT packet when it starts listening; typed bytes as one packet of any length at the next 100 microsecond sync point | a PC's host: a full USB 2.0 chapter 9 enumeration, the line coding set (PSTN 1.2 6.3.10), packets of at most 64 bytes |
| STM32F103's flash interface (ChipSharp's overlay, in Python in Renode; Stm32F103FlashInterface) | ACR reads 0 at reset; no BSY, erase and program take no time; PG has no effect and a write of any width goes into the flash; no PGERR or WRPRTERR; MER and the option bytes do nothing; OBR and WRPR read back what was written; a wrong key neither locks nor faults; the keys match at any width; AR is not updated, and an erase goes to whatever address AR names | ACR 30 (hexadecimal) at reset (PM0075 3.1); BSY and the erase and program times (3.4); half-word programming only (2.3.3); OBR and WRPR as 3.7 and 3.8; a wrong key locks until reset (2.3.2); 32-bit accesses (3) |
| ArrayMemory (the F412's SYSCFG, ChipSharp's overlay; marked where the chip places it, phase 2b) | plain memory: EXTICR routes nothing (every port's pin n reaches EXTI line n) | EXTICR selects each line's port (RM0383 7.2) |
| STM32_UART | no overrun (ORE always 0, the queue unbounded); TXE always 1, a byte sent at the DR write, TC at once; a byte goes out with UE or TE set (the chip needs both); M forced to 0; received bytes paced a frame apart, IDLE a frame after the last; the speed from the platform's clock, not the RCC's (USART2 and 3 on the Blue Pill at 8 MHz) | the shift register and its timing; overrun; 9-bit words; the APB clocks |

ChipSharp's own, beyond Renode: the STM32F1's ADC (Stm32/Peripherals/Stm32F1Adc.cs), written from RM0008 chapter 11
(and DS5319 for its times and the temperature sensor), each fact cited in the code; Renode has no F1 ADC, so no recorded
run reaches it, and its proof is a check of each RM0008 procedure: 159 checks in 22 facts, Stm32F1AdcTests
(tests/ChipSharp.Tests/Armv7m). Where RM0008 says nothing, the model's
summary says what it chose.

Renode's time model, which chipsim's ARMv7-M chips follow (tests/scenarios/armv7m/README.md, asked of Renode itself):
the core runs at 100 MIPS on both machines, 10 ns an instruction whatever the 72 or 96 MHz clock, with Renode's
default quantum of 100 microseconds; ChipSharp's overlay and script set neither. Peripheral clocks are the platform's
and the overlay's (on the Blue Pill TIM1 to TIM4 and USART1 at 72 MHz, the other timers at 10 MHz; on the F412 SysTick,
TIM1 to TIM5 and USART1 at 96 MHz).

A model's timer catches up with the chip's time only when it is used: a register read that does not touch the timer
(SysTick's CSR) does not, so a COUNTFLAG or a scheduled action can be seen one step late if the chip's steps are coarser
than Renode's. The ARMv7-M chips therefore keep time in the core's instructions (10 ns each, as Renode's 100 MIPS), or
call `ChipClockSource.Synchronize()` before each model access; the framework's differential at a 16 MHz chip's 62.5 ns
steps showed 8 to 14 such one-step slips, none at 10 ns (tools/chipsim-diff/renode, its `--coarse` option).
SimulatedChip's own alarms round to 62.5 ns and at least one step (SimulatedChip.cs, Schedule), so the ARMv7-M chips
give their own nanoseconds and alarms at 10 ns.

Also kept from Renode's framework: `ScheduleAction` with a delay of 0 runs at once, and its action is given the time
it was scheduled, not the time it runs.

A reset a model asks for (the IWDG's) happens at Renode's next synced state: the end of the 100 microsecond quantum it
falls in, counted from the RunFor's start, or the RunFor's end (tools/chipsim-diff/renode, iwdg_f4); the chips queue it
there, not at once.

On the platforms but not ported (no recorded run reaches them): the F4's two bxCAN controllers, CRC, Ethernet, RNG and
bit-banding, and the F412's tags (QuadSPI, FSMC, DFSDM1, SDIO, WWDG).

The models' differentials against Renode are a dev tool, tools/chipsim-diff/renode (its README says how to run them):
37 runs, every line the same, or the same event that Renode's own log puts a few nanoseconds late inside a long RunFor
(counted apart, at most 10 ns).

Renode's own virtual time reads a few nanoseconds late for a model event inside a long `emulation RunFor` (the CPU's
quantum), and `RunFor`'s decimals can lose a nanosecond to a double's truncation; the recorded runs keep their times at a
resolution these cannot reach (tests/scenarios/armv7m/README.md).
