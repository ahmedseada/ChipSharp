# The RP2040 and RP2350 simulators in chipsim (W6e, RP2 half)

tools/rp2040-sim and tools/rp2350-sim run a Pico's or an RP2350 board's program in Node.js, on rp2040js and rp2350js.
This half of W6e moves both into chipsim (src/ChipSharp.Simulators), in C#, so that a run needs no Node.js: the same
program and options give the same output, line for line and byte for byte. The Node versions stay: they are the
reference new scenarios are recorded from. The AVR half is [chipsim-avr.md](chipsim-avr.md); both build on chipsim's
shared device layer. How to run the three commands is in [The RP2040 and RP2350 in
chipsim](../hardware/simulator.md#the-rp2040-and-rp2350-in-chipsim); this page is the contract the pieces were built
against, what is left, the speed, and the API a test or a new part uses ([Handoff API](#handoff-api)).

## Sources and licences

| Source | What is taken | Licence |
|---|---|---|
| [rp2040js](https://github.com/wokwi/rp2040js) at tag v1.4.1 (commit 8693315), the version tools/rp2040-sim's package-lock.json pins (npm's tarball checked by its sha512) | ported to C# in `Rp2040/`: the Cortex-M0+ core, the chip and its peripherals (39 files); not the GDB server, the assemblers or its USB CDC helper | MIT, Copyright (c) 2021 Uri Shaked |
| [rp2350js](https://github.com/c1570/rp2350js) at commit b0d4cd4494bf80ee5497934113276da66e73f954, the commit tools/rp2350-sim/setup.mjs pins, with the six fixes setup.mjs applies | ported to C# in `Rp2350/`: the chip and its peripherals, and in `CortexM/`: the Cortex-M33 core (with its FPU), shared with the ARMv7-M chips; not the Hazard3 RISC-V cores, not the save-state code | MIT, Copyright (c) 2021-2025 Uri Shaked, Copyright (c) 2023-2026 github.com/c1570 |
| tools/rp2040-sim and tools/rp2350-sim (run.mjs, pio.mjs, uart-line.mjs, uart-wire.mjs, usb-host.mjs, usb-classes.mjs, device-mode.mjs, two-chips.mjs, psram.mjs, devices/buses.mjs) | ported to C# in `Rp2/` | ChipSharp's own (Apache-2.0) |
| The RP2350's boot ROM (Raspberry Pi's [pico-bootrom-rp2350](https://github.com/raspberrypi/pico-bootrom-rp2350)) | not in the repository: setup's `rp2350-bootrom` (setup/tools.json: release A2's `bootrom-combined.bin`, 32,768 bytes, pinned by its SHA-256, that of rp2350js's copy, and confirmed against the release's download on 2026-12-22), which `chipsharp setup --with-emulators` fetches for the RP2350 boards; or the file `CHIPSHARP_RP2350_BOOTROM` names | BSD-3-Clause (its LICENSE.TXT), except two mufplib files it says are licensed separately: setup/tools.json's entry says so |

Each ported file starts with the MIT notice of its source, then "Ported to C# from <repository> <path> at <version>,
changed: ..." naming every change. THIRD-PARTY-NOTICES.txt has the two (entries 21 and 22), and entry 27 for the npm
uf2 package's block decoding (MIT), which rp2350js's UF2 loader imports and Rp2350/LoadFirmware.cs ports. ChipSharp's own
code is never in a ported file, so that the notices stay true.

## Where things go

- `src/ChipSharp.Simulators/Rp2040/`: rp2040js, ported (one C# file for a TypeScript file, or for a few small ones).
- `src/ChipSharp.Simulators/Rp2350/`: rp2350js, ported. Its peripherals have moved on from rp2040js's (its usb.ts
  differs in 883 lines, pio.ts in 546, clocks.ts in 383), so they are ported apart, not shared.
- `src/ChipSharp.Simulators/CortexM/`: rp2350js's Cortex-M33 core (src/cortex-m33's core.ts, registers.ts,
  conditions.ts, execute-thumb16.ts, execute-thumb32.ts, execute-fpu.ts and fpu-helpers.ts), ported in `Rp2350/` and
  moved here in W6g to be shared with the ARMv7-M chips ([chipsim's ARMv7-M chips](chipsim-arm.md)), with no change to
  what it does. It reaches its chip through `ICortexMChip` (the memory, the logger, each core's NVIC, SCB and FPU state
  as `CortexMCoreState`, the coprocessors other than the FPU's), which the RP2350's `IM33Chip` extends with the PPB and
  the SIO. The coprocessors (coprocessor.ts), the PPB (whose `M33CoreState` derives from `CortexMCoreState`), the SIO,
  the chip, the dual core and the harness's hooks stay in `Rp2350/`.
- `src/ChipSharp.Simulators/Rp2/`: ChipSharp's own: the seams between ported parts (ICoreBus), JavaScript's number
  operations (Js), the runners (rp2040-sim's and rp2350-sim's run.mjs), the USB host, two chips, the adapter that puts
  the RP2 chips on chipsim's shared devices.
- `chipsim rp2040 <image.uf2> [run.mjs's options]`, `chipsim rp2350 ...` and `chipsim two-chips ...` run them, with the
  options, the output and the exit codes of the .mjs they replace; each is also an `int Run(args, stdout, stderr)` a test
  can call in its own process.
- `tests/scenarios/rp2040/`, `rp2350/`, `two-chips/`: the recorded runs (below).

## Rules for every piece

- **Port, do not redesign.** The same names (PascalCase), the same order of operations, the same arithmetic, the same
  cycle counts, the same order of events: a program runs instruction for instruction as in the Node simulator, and
  prints the same lines.
- **Numbers are JavaScript's.** Time is nanoseconds in a double, worked out in the same order as the JavaScript (a
  product then a quotient is not a quotient then a product); a bitwise operation converts as JavaScript does
  (`Rp2.Js`: ToInt32, ToUint32, `>>>`, Math.imul, Math.fround, Math.clz32); a typed array wraps as it does (a
  Uint8Array element takes the low 8 bits); printed numbers go through the shared JsText (toFixed, String(number),
  Math.round), never .NET's own formats.
- **NaN's bits.** .NET's `double.NaN` is the negative quiet NaN (its bits fff8...), JavaScript's the positive one
  (7ff8...): where a port makes a NaN whose bits matter (the M33's FPU, a trace of a register's bits), it makes
  JavaScript's (`BitConverter.UInt64BitsToDouble(0x7FF8000000000000)`), not `double.NaN`.
- **Order is kept.** Where JavaScript iterates a Map or a Set, the C# keeps insertion order. The clock's alarms run in
  rp2040js's order: an alarm scheduled for a time others are already due at runs before them.
- **Hooks for the harness.** Where run.mjs replaces or wraps a part of the library at run time (PIO's run, the
  exception entry, peripheral reads and writes, the peripheral map, the PPB, the QMI's PSRAM, the ADC's reads), the port
  has a hook in that place, listed in the file's "changed:".
- **No static mutable state**: several chips, and several runs at once in one process, must not share any.
- **Output.** A runner prints exactly what its .mjs prints, to the same stream; standard error is the same except the
  wall-clock time ConsoleLogger puts on each line.
- **The owner's rules**: no new tests and no test suites run to prove a piece (build it, and run it by hand against the
  recordings); plain words; every fact cites its source; no hex literals in user-facing docs; small what/why commits.

## Where rp2040js and rp2350js differ from the silicon (kept for now)

The port keeps them, so that its output is the Node simulator's; each is marked in the code ("kept from rp2040js:")
and is to be fixed later as a change of its own, with its own new expected outputs.

| Where | rp2040js or rp2350js does | The silicon does | Source |
|---|---|---|---|
| rp2040js, SBCS (the M0+ core) | the overflow flag of a subtract with carry is worked out wrongly for some operands | the ARMv6-M ARM's AddWithCarry | docs/contributing/tests.md |
| rp2040js, exception entry | starts a handler at its vector's address with bit 0 still set; run.mjs clears it as the handler starts (its exceptionEntry), two-chips.mjs does not, and their ports do the same | the ARMv6-M ARM's ExceptionTaken: bit 0 is the Thumb state, not part of the PC | run.mjs, exceptionEntry |
| rp2040js, the NVIC | leaves an interrupt pending as its handler starts, for the block to clear; two-chips.mjs clears an I2C or SPI interrupt's pending bit there (its exceptionEntry), run.mjs does not, and their ports do the same | the ARMv6-M ARM B3.4.1: the NVIC clears it as the handler starts | two-chips.mjs, exceptionEntry |
| rp2350js, the PPB | NVIC_IPR and SysTick at offsets other than the M33's (rp2350-sim's run.mjs moves the accesses to them) | the ARMv8-M ARM's addresses | tools/rp2350-sim/run.mjs |
| rp2350js, six instructions | SBC and SBCS's carry, VMOV on coprocessor 11, PKHBT and PKHTB, UMAAL: tools/rp2350-sim/setup.mjs fixes them, and the port has its fixes, marked | the ARMv8-M ARM | setup.mjs |

| rp2040js, ASRS and LSRS by a register | with the register's low byte 0, set C from bit 31 | leave C as it was | the ARMv6-M ARM, ASR (register), LSR (register) |
| rp2040js, LSLS by a register | by 33 to 255, sets C from bit (32 - n) mod 32 of the input | clears C | the ARMv6-M ARM, LSL (register) |
| rp2040js, RORS | with Rm's low byte 0, sets C from bit 31 | leaves C | the ARMv6-M ARM, ROR (register) |
| rp2040js, BLX LR | goes to the next instruction (LR is written before Rm is read) | goes to LR's old value | the ARMv6-M ARM, BLX (register) |
| rp2040js, STM with Rn in the list | does not write back | writes back the base (UNKNOWN when Rn is not the lowest) | the ARMv6-M ARM, STM |
| rp2040js, SEV | only logs | sets the event register | the ARMv6-M ARM, SEV |
| rp2040js, MSR and MRS | MSR IPSR (any xPSR write) sets IPSR; MRS xPSR reads the T bit as 1; MRS of SYSm 1, 2, 6, 7 reads 0 with a warning, MSR of SYSm 1, 2 writes nothing | IPSR and EPSR are read-only, EPSR reads 0; those SYSm read and write the flags | the ARMv6-M ARM, MRS, MSR |
| rp2040js, privilege | nPRIV is never checked, for MSR or CPS | unprivileged code may not change PRIMASK, CONTROL | the ARMv6-M ARM |
| rp2040js, BKPT and UDF | call onBreak and go on | halt in debug, else a HardFault | the ARMv6-M ARM |
| rp2040js, an encoding it does not decode | skipped, with two warnings | a HardFault | the ARMv6-M ARM |
| rp2040js, exception entry and return | cost 0 cycles | entry takes 15 | the Cortex-M0+ Technical Reference Manual |
| rp2040js, a GPIO pin's first update | calls its listeners with (InputPullDown, Input): lastValue starts as Input, as its field initializer runs before ctrl and padValue are set | no such event | rp2040js gpio-pin.ts |
| rp2040js, the interpolator | lane 1's result ORs in lane 0's FORCE_MSB | lane 1's own | RP2040 datasheet 2.3.1.6 |
| rp2040js, the boot ROM | bus writes change it | read-only | RP2040 datasheet 2.6 |
| rp2040js, an unaligned word read of the boot ROM | gives 0 (undefined), after logger.error when the logger does not throw | a fault | RP2040 datasheet 2.6 |

| rp2040js, CLK_REF_DIV, CLK_ADC_DIV, CLK_RTC_DIV | read their divider from bits 5:4 | bits 9:8 (the integer part) | RP2040 datasheet 2.15.7 |
| rp2040js, the XOSC | stable at once; its COUNT does not count down | starts up, COUNT counts down | RP2040 datasheet 2.16 |
| rp2040js, the watchdog | ignores TICK's COUNT and CYCLES; after a timeout with the default handler, its periodic alarm fires again at the same instant for ever (the run hangs, in Node too) | counts down CYCLES; resets the chip | RP2040 datasheet 4.7 |
| rp2040js, the UART | TX is always empty, and its TX interrupt always raised | the FIFO fills and drains at the baud rate | RP2040 datasheet 4.2 |
| rp2040js, the SSI and the bus | the SSI always reads ready; the bus performance counters never count | | RP2040 datasheet 2.1.5, 4.10 |
| rp2040js, the RTC | its alarm is not modelled | raises its interrupt | RP2040 datasheet 4.8 |
| rp2040js, PWM | EN always reads 0 (each channel's en has no getter); a B pin's edges are counted only while gpioDirection is 0 (`&&` where `&` was meant) | EN reads back; B counts on its own pin's edges | RP2040 datasheet 4.5 |

| rp2040js, I2C | IC_INTR_MASK has no write case, so the mask stays 0 and the I2C interrupts never fire; an abort clears the abort reasons (bits 8:0) in place of TX_FLUSH_CNT and ORs its count into bits 31:23 | the mask is written; an abort sets the reasons and TX_FLUSH_CNT | RP2040 datasheet 4.3 |
| rp2040js, the ADC | the round robin masks the channel with CS_AINSEL_SHIFT (12), so AINSEL becomes 0 or 4; writing CS's ERR_STICKY clears FCS's UNDER; reading the FIFO does not check the interrupt again | the round robin walks the channels; ERR_STICKY clears itself | RP2040 datasheet 4.9 |
| rp2040js, SPI | MasterMode reads MS from SSPCR0, and spiMode swaps modes 2 and 3 (nothing reads either) | MS is SSPCR1's | RP2040 datasheet 4.4 |

| rp2040js, DMA | TIMER3's `>>> 36` shifts by 4; transfers take no simulated time; the DREQ counter is not modelled (CHn_DBG_CTDREQ reads 0) | X is bits 31:16; a transfer takes bus cycles, paced by the DREQ counter | RP2040 datasheet 2.5.3, 2.5.7 |
| rp2040js, PIO | the FIFOs stay 4 deep (FJOIN ignored); CTRL's CLKDIV_RESTART only warns; pins past 31 are dropped, not wrapped; step() steps disabled state machines too (pio.mjs steps only the enabled ones, so run.mjs never shows it) | FJOIN gives 8 deep; the dividers restart; pins wrap modulo 32 | RP2040 datasheet 3.5.3, 3.5.6, 3.7 |

| rp2040js, USB | device mode takes a buffer the moment it is AVAILABLE (BUFF_STATUS then, an IN packet's bytes at the host 10 µs later) and ignores the address, DATA PID, STALL and LAST; clearing BUS_RESET also sets line state J and CONNECTED; USB_MUXING with TO_DIGITAL_PAD but not TO_PHY sets CONNECTED; a double-buffered IN endpoint's buffer 0 sets BUFF_STATUS only with INTERRUPT_PER_BUFF; an endpointReadDone before the last one landed moves that endpoint's alarm, and each firing delivers one buffer | the controller waits for the host's token and answers by the buffer control's PID, STALL and LAST | RP2040 datasheet 4.1.2.5 |

| rp2350js, M33 exception entry | an SP of 0x80000000 or above, taken from R13, is stacked as padded (bit 9 set, 4 more bytes popped on return); the FP context (S0-S15, at entry and in the lazy flush) is stacked as each value's whole part (ToUint32), not its bits, and popped back as the nearest float | only an SP that is not 8-aligned is padded; the FP context's raw bits are stacked | ARMv8-M ARM, exception entry and PreserveFPState |
| rp2350js, M33 exceptions | exception return clears the active bit of the exception returned to (the IPSR read after the stacked xPSR comes back), not the one returning; the first pending exception in the order NMI, SVCall, PendSV, SysTick, interrupts that beats the current priority is taken, not the highest; priorities compare by 3 bits | the returning exception is deactivated; the highest-priority pending exception is taken; the RP2350's M33 has 4 priority bits | ARMv8-M ARM, ExceptionReturn; RP2350 datasheet 3.7 |
| rp2350js, M33 instructions | a faulting instruction's cycles are not added; an undecoded Thumb-16 encoding throws; BKPT and UDF call onBreak and go on; BLX LR writes LR before reading Rm; STMIA with Rn in the list does not write the base back; CPS does not check CONTROL.nPRIV | UsageFault (UNDEFINSTR) for an undefined encoding; BKPT halts or faults without a debugger; BLX reads Rm first; CPS is ignored unprivileged | ARMv8-M ARM |
| rp2350js, the PPB | ICSR's VECTPENDING is the lowest-numbered pending exception, enabled or not, and ISRPENDING counts disabled interrupts; SHPR1 is not modelled; RETTOBASE and ISRPREEMPT read 0; SysTick wraps through 0xffffff after a CVR write or the first enable (the first interrupt after 2^24 ticks) and loads RVR only at that wrap | VECTPENDING is the highest-priority enabled pending exception; SysTick loads RVR at the next tick | ARMv8-M ARM, ICSR and SysTick |

| rp2350js, the FPU's moves | a move of a float register's bits (VMOV, VLDR/VSTR, VLDM/VSTM, VPUSH/VPOP, VSEL, VCVT's bits) goes through a JavaScript number, which sets a signalling NaN's quiet bit | moves the 32 bits as they are | execute-fpu.ts floatToBits, bitsToFloat |
| rp2350js, VNEG and VABS | set the quiet bit of a signalling NaN | flip or clear the sign bit only | execute-fpu.ts |
| rp2350js, FPSCR flush-to-zero | read from bit 8 (IOE) | bit 24 (FZ) | fpu-helpers.ts checkInput, postProcess |
| rp2350js, the FPU's flags and converts | IOC for any NaN in VCMP as in VCMPE, none for an invalid add, subtract or divide; OFC and IXC for any infinite result, no IXC for an inexact normal one; the FMA family rounds twice; VCVTR rounds toward zero without IXC; the fixed-point VCVT takes the size bit as the signedness, its U32 form not decoded; the sticky NOCP makes any later undecoded FPU encoding a UsageFault | the ARMv8-M ARM's FPProcessException and rounding | execute-fpu.ts, fpu-helpers.ts |
| rp2350js, Thumb-32 | TT gives only the S bit, of the current state; STM with Rn in the list stores the written-back Rn; no exclusive monitor (STREX always succeeds), LDREX/STREX ignore imm8, LDAB/LDAH load a word and STLEXB/STLEXH store one; USAT saturates to sat_imm+1 bits, SSAT16/USAT16 run as SSAT/USAT; BLX (immediate) runs as BL; a load to Rt 15 (PLD/PLI) writes the PC; MRS APSR leaves out GE, IAPSR gives bits 26:24, XPSR bits 31:24 with T read as 1, SYSm 2, 6 and 7 read 0 with a warning; MSR APSR does not write GE, IAPSR writes bits 26:24, SYSm 2 and 3 warn | the ARMv8-M ARM | execute-thumb32.ts |

| rp2350js, the watchdog | counts down at 2 MHz (the RP2040-E1 double decrement); TICK's COUNT reads 0 and its CYCLES is ignored | counts once per tick of its tick generator (pico-sdk doubles the load value only on the RP2040) | RP2350 datasheet 12.9 |
| rp2350js, the timer | counts the simulated time's microseconds whatever TICKS' generators hold; PAUSE only warns | counts the ticks TICKS gives; PAUSE stops the counter | RP2350 datasheet 12.8 |
| rp2350js, the UART | TXFE always set, TXFF never, the TX interrupt always raised (as rp2040js) | the TX FIFO fills and drains at the baud rate | RP2350 datasheet 12.1 |
| rp2350js, PLL, RESETS, CLOCKS | a PLL's LOCK is set at once; RESET_DONE reads every block out of reset whatever RESET holds; the frequency counter always says done and passed and counts nothing | a PLL locks some time after power-up; a block held in reset reads 0; the frequency counter counts | RP2350 datasheet 6.5, 7.5, 8.1 |
| rp2350js, the TRNG and the QMI | the TRNG gives the same xorshift32 numbers every run from a fixed seed; the QMI's direct-mode transfers take no time (BUSY never set, the TX FIFO always empty) | the TRNG is random; a transfer takes SCK cycles | RP2350 datasheet 12.12, 12.14 |

| rp2350js, the RP2350's bus | an unaligned word access, or one to an unmapped address, throws and stops the run; a halfword write at an address ending in 3 is cut short (the core never sends one) | a UsageFault (unaligned) or a BusFault | ARMv8-M ARM; RP2350 datasheet 2.1 |
| rp2350js, the RP2350's resets and SIO | a watchdog reset restarts only the cores, the PWM and the watchdog; GPIO_HI_OUT and GPIO_HI_OE's QSPI bits (31:26) drive no pin; any write to FIFO_ST clears both WOF and ROE (`value \| bit`), and the FIFO interrupt is lowered only by a FIFO_ST write that finds the FIFO empty; SPAREIRQ_IRQ_4 is 40 | the PSM resets the other blocks too; those bits drive the QSPI pins; each flag clears by its own bit, and the interrupt follows VLD, WOF and ROE; SPAREIRQ_IRQ_4 is 50 | RP2350 datasheet 3.1, 7.4, 3.2 |
| rp2350js, the RP2350's GPIO pins | a pin's first update tells its listeners (InputPullDown, Input); with both pulls on, a pin reads InputPullDown | no such event; the pad is a bus keeper | RP2350 datasheet 9.8 |

| rp2350js, the RP2350's I2C | IC_INTR_MASK has no write case, so the I2C's interrupts never fire; an abort clears bits 8:0 and ORs its count into bits 31:23 (both as rp2040js); IC_SDA_HOLD, IC_ENABLE_STATUS and IC_FS_SPKLEN are not modelled (a read warns and gives all ones, a write warns), where rp2040js 1.4.1 models them | the mask gates the interrupts; the abort source and count are separate fields; the three registers exist | RP2350 datasheet 12.2 |
| rp2350js, the RP2350's USB | as rp2040js's USB row above (a buffer taken the moment it is AVAILABLE, the address, DATA PID, STALL and LAST ignored, ...), and no host mode: HOST_NDEVICE is only stored | the controller also works as a USB host | RP2350 datasheet 12.7 |

| rp2350js, the RP2350's PWM | the RP2040's layout: eight slices, EN/INTR/INTE/INTF/INTS at 0xa0 to 0xb0, one wrap interrupt, each slice's pins at 16 + 2n past the first 16; EN reads 0; PH_ADV and PH_RET never move the counter (tested after they are cleared) | twelve slices, EN at 0xf0, two interrupts, slices 8 to 11 on GPIO 32 to 47; PH_ADV and PH_RET advance and retard the counter | RP2350 datasheet 12.5 |
| rp2350js, the RP2350's DMA | the RP2040's write mask (BSWAP and SNIFF_EN cannot be set); transfers take no time and the DREQ counter is not modelled; INCR_READ_REV, INCR_WRITE_REV and the TRANS_COUNT modes but 1 and 15 are not modelled; the pacing timer's period is X/Y clk_sys cycles | those bits and modes exist; a transfer takes bus cycles, paced by the DREQ counter; the period is Y/X | RP2350 datasheet 12.6 |
| rp2350js, the RP2350's PIO | RX PUTGET, FJOIN_RX_GET and FJOIN_RX_PUT, WAIT JMPPIN, MOV PINDIRS, MOV's IRQ STATUS and the state machines' IRQ flags 4 to 7 in INTR are not modelled; CLKDIV's INT 0 divides by FRAC/256; pins past 31 are dropped, not wrapped; a WAIT on a pin completes as that pin changes, matched without GPIOBASE; an EXEC runs its instruction inside itself, so one that executes itself recurses until Node's stack runs out (the port stops at depth 1000 with the same RangeError) | those features exist; INT 0 is a divider of 65536; pins wrap modulo 32 past GPIOBASE; an EXEC'd instruction runs in the next cycle | RP2350 datasheet 11 |
| rp2350js, the RP2350's ADC | as rp2040js's ADC row above (AINSEL masked with 12, ERR_STICKY clearing FCS's UNDER, a FIFO read not rechecking the interrupt) | as there | RP2350 datasheet 12.4 |

**One known difference** (not kept, but not reproduced either): an LDRH or LDRSH whose base plus register offset passes
4294967295 and lands on an odd address in flash or RAM. rp2040js's readUint16 gets the unwrapped number and answers
from the aligned word; the port's bus takes the wrapped 32-bit address. Only an unaligned load, which faults on the
silicon, reaches it.

The M33's seam has a like one: exception entry writes the return address as rp2350js's `returnAddr & ~1`, a negative
number from 0x80000000 up, which rp2350js's chip passes to the PPB as it is; the port's bus takes a 32-bit unsigned
address, so only a frame pushed into the PPB prints another number, in its unimplemented-register warning.

And one that Node itself does not hold to: under V8's TurboFan, where it inlines rp2350js's floatToBits or bitsToFloat
into fpuExecute, a move (VMOV, VLDR/VSTR, VLDM/VSTM, VPUSH/VPOP, VSEL, VCVT's bits) keeps a signalling NaN's bits, where
every other tier sets its quiet bit; and hot VFMA-family code returns the addend's NaN when the addend and the product
are both NaN, where the other tiers return the product's. Node's own output then depends on when V8 optimises. The port
gives the unoptimised tiers' bits (the interpreter's, Sparkplug's and Maglev's on x64), whatever the host. The integers a
quieted move changes are 2139095041 to 2143289343 and -8388607 to -4194305 moved into an S register before a VCVT; no
recorded scenario reaches either case.

The RP2350's DMA has a like one: copying a register JavaScript holds as a negative number (the PIO's IRQ after an
IRQ_FORCE of bit 31), the port's bus carries the 32 unsigned bits, rp2350js the negative number; only an
unimplemented-register warning's number shows it, and neither run.mjs nor two-chips.mjs prints warnings.

More are added as later work finds them.

**Not ported:** the RP2350's Hazard3 RISC-V cores. No scenario runs a program on them, and ChipSharp builds the RP2350's
programs for its Arm cores (targets/chip/rp2350.json).

## How each piece is proven

- **The cores:** a differential trace: the same program run in the Node library and in the C# port, the PC, the cycle
  count, the registers, the flags, PRIMASK and IPSR, and the clock's nanoseconds (as their bits) compared after every
  instruction, over millions of instructions of real programs and of random instructions.
- **The chips:** every recorded scenario run by chipsim and compared with what the Node simulator printed: standard
  output byte for byte, every file it wrote (the UART's bytes, the USB file, the flash file, the profile), the exit code,
  and standard error but for the wall-clock time; any difference listed with its reason. A PNG file (a display's
  picture) is compared by what it holds, its IHDR and every pixel, not by its bytes: .NET's deflate and Node's zlib
  pack the same pixels differently (the coordinator's ruling).
- **The recordings** (`tests/scenarios/rp2040`, `rp2350`, as `tests/scenarios/avr`): every run the tests make of the Node
  simulators, recorded once with the real Node simulator, the files of each run replaced by placeholders; a DS1307 that
  would read the PC's clock is given a fixed date, so that both sides read the same; a run where the Node harness itself
  failed is kept and marked. Two chips have no test runs: their scenarios are new programs (an I2C target, an SPI
  peripheral, a UART pair), recorded with the Node simulator first.

## The differences that are left (P6's sweep)

`chipsim rp2040` has every option of tools/rp2040-sim/run.mjs, `chipsim rp2350` every option of tools/rp2350-sim/run.mjs
(P5), and `chipsim two-chips` tools/rp2040-sim/two-chips.mjs's, with uart-wire.mjs and device-mode.mjs (P5). On the
recordings all give their Node simulator's output byte for byte. P6's sweep, on main with P5 (89e475c8), every recorded
run through Rp2040Run.Run, Rp2350Run.Run and TwoChips.Run in one process, two at a time: tests/scenarios/rp2040's 720
test runs and 35 documented runs, tests/scenarios/rp2350's 98 and 17, and tests/scenarios/two-chips' 41, all identical
(911 of 911); the two runs on the PC's sockets (an ESP-AT modem's and the W5500's, rp2040's d009 and d010) are compared
without their times, as a run on the PC's sockets is. What else differs is where Node itself fails or a message is V8's
own:

- `--serial 1=constructor`, an HC-12 command named like an Object.prototype property ("toString"), AT 1.x's
  `AT+CIPSTART` with a fractional link number, and a UDP local port Node's bind refuses: Node stops with a TypeError or
  its worker throws; chipsim gives the usage error, ERROR, "ALREADY CONNECTED" (what 2.x and 3.3 answer) and "no UDP
  on port ... (ERR_SOCKET_BAD_PORT)".
- `AT+CIPRECVDATA` with a fractional count while more data is kept: Node loops forever; chipsim takes the count's whole
  part, which gives the same bytes wherever Node finishes.
- A `--profile-waits` file that is not JSON: the message is V8's own parse error, which chipsim words otherwise.
- A microphone file (`--i2s mic@...=<file>`) that does not exist, an unreadable `--usb-scsi :file:`, an exception in an
  alarm while the core sleeps: Node crashes with its stack trace, chipsim with .NET's.
- two-chips.mjs: a pin past a chip's GPIO pins in `--show`, `--wire`, `--spi` or `--input`, a UF2 block outside flash, a
  folder given as an image: Node's uncaught error ends the run with exit code 1 and its stack trace; chipsim prints the
  error's type and V8's message, with the same exit code and standard output.
- An ESP-AT modem's lines against the bytes on the wire, on a loaded PC: their order follows the PC's sockets, in Node
  as in chipsim, so such runs are compared without times.

## Speed against Node

Every recorded run but the two on the PC's sockets (909 runs), timed alone on both sides: one process at a time, Node
then chipsim for each run, so that what else the machine did fell on both alike; in two passes, each run's shorter time
kept. Node: main's (89e475c8) tools/rp2040-sim/run.mjs, tools/rp2350-sim/run.mjs and two-chips.mjs (Node.js 22, rp2040js
1.4.1, rp2350js bundled at b0d4cd4, avr8js 0.21.1); chipsim: the Release build's `chipsim rp2040`, `rp2350` and
`two-chips` (.NET 10, compiled as it runs). Each time is the whole process's wall time, its start included: an empty run
takes about 0.03 s on either side, and the usage error 0.08 s in run.mjs (its modules read) and 0.06 s in chipsim. The
machine (Linux, 4 cores) was shared with three other sessions' builds, which made every time longer on both sides: a
load average of 4.2 at the median and 10.9 at most. The part of pass 2 that ran during another worker's test run was
timed again after it. The ratio held from pass to pass: Node's total over chipsim's was 1.19 in pass 1 and 1.21 in pass
2. The last column is chipsim in one process, one run after another, as the tests run it (P6's comparer, one run at a
time, its own reading and comparing of each run's files included).

| Set | Runs | Node | chipsim | Node / chipsim | Median run, Node | Median run, chipsim | chipsim in one process |
|---|---|---|---|---|---|---|---|
| rp2040, the tests' runs | 720 | 373.0 s | 320.5 s | 1.16 | 0.15 s | 0.18 s | 162.2 s |
| rp2040, the documented runs | 33 | 30.9 s | 22.5 s | 1.37 | 0.22 s | 0.23 s | 13.5 s |
| rp2350, the tests' runs | 98 | 34.2 s | 31.2 s | 1.10 | 0.15 s | 0.20 s | 10.0 s |
| rp2350, the documented runs | 17 | 7.4 s | 6.1 s | 1.21 | 0.17 s | 0.22 s | 2.8 s |
| two-chips | 41 | 19.5 s | 15.7 s | 1.24 | 0.40 s | 0.31 s | 4.3 s |
| all | 909 | 465.0 s | 396.0 s | 1.17 | | | 192.8 s |

By how long a run takes on Node:

| Runs that take, on Node | Runs | Node | chipsim | Node / chipsim |
|---|---|---|---|---|
| under 0.3 s | 706 | 104.2 s | 135.6 s | 0.77 |
| 0.3 s to 1 s | 113 | 62.6 s | 70.1 s | 0.89 |
| 1 s to 3 s | 54 | 90.2 s | 68.1 s | 1.33 |
| 3 s or more | 36 | 208.1 s | 122.3 s | 1.70 |

A short run, as most of the tests' are (706 of the 909 take Node under 0.3 s), is about 30 % slower in chipsim: its
process spends the start of each run compiling the simulator's code (0.03 s more at the median). A run of a second or
more is 1.3 to 1.7 times faster, the RP2350's longest about 2.9 times (rp2350's 0036, 9.75 s against 3.40 s). In one
process, where the compiled code stays, the 909 runs take 193 s against Node's 465 s: 2.4 times faster.

The ten slowest runs on each side, by their id in the scenario file, with the time on that side, then the other side's,
in seconds:

- rp2040, the tests' runs, Node's ten slowest: 0681 14.34/8.56, 0465 12.45/7.97, 0139 8.36/5.34, 0464 7.86/4.17, 0706 7.85/4.75, 0509 7.77/4.39, 0705 7.53/3.86, 0623 7.14/3.33, 0508 6.68/3.60, 0511 6.43/3.59
- rp2040, the tests' runs, chipsim's ten slowest: 0681 8.56/14.34, 0465 7.97/12.45, 0139 5.34/8.36, 0706 4.75/7.85, 0509 4.39/7.77, 0464 4.17/7.86, 0705 3.86/7.53, 0508 3.60/6.68, 0511 3.59/6.43, 0604 3.41/4.74
- rp2040, the documented runs, Node's ten slowest: d019 4.77/3.17, d028 4.68/2.70, d012 4.13/2.51, d030 3.63/1.95, d029 2.46/1.71, d031 2.12/1.48, d007 1.84/1.11, d015 1.02/0.67, d018 0.97/0.79, d025 0.76/1.00
- rp2040, the documented runs, chipsim's ten slowest: d019 3.17/4.77, d028 2.70/4.68, d012 2.51/4.13, d030 1.95/3.63, d029 1.71/2.46, d031 1.48/2.12, d007 1.11/1.84, d025 1.00/0.76, d005 0.88/0.62, d018 0.79/0.97
- rp2350, the tests' runs, Node's ten slowest: 0036 9.75/3.40, 0027 3.96/2.15, 0028 1.72/1.16, 0024 0.84/0.71, 0001 0.74/0.64, 0060 0.66/0.94, 0045 0.49/0.47, 0052 0.48/0.79, 0016 0.47/0.49, 0093 0.43/0.46
- rp2350, the tests' runs, chipsim's ten slowest: 0036 3.40/9.75, 0027 2.15/3.96, 0028 1.16/1.72, 0060 0.94/0.66, 0052 0.79/0.48, 0024 0.71/0.84, 0001 0.64/0.74, 0040 0.52/0.28, 0068 0.49/0.36, 0016 0.49/0.47
- rp2350, the documented runs, Node's ten slowest: d012 4.42/2.18, d003 0.45/0.54, d008 0.23/0.39, d013 0.22/0.23, d014 0.21/0.27, d004 0.19/0.23, d001 0.19/0.19, d005 0.18/0.23, d007 0.17/0.26, d011 0.15/0.22
- rp2350, the documented runs, chipsim's ten slowest: d012 2.18/4.42, d003 0.54/0.45, d008 0.39/0.23, d014 0.27/0.21, d007 0.26/0.17, d013 0.23/0.22, d005 0.23/0.18, d004 0.23/0.19, d011 0.22/0.15, d016 0.21/0.14
- two-chips, Node's ten slowest: 0027 2.15/1.22, 0028 2.12/1.27, 0030 1.37/0.98, 0029 1.05/0.88, 0031 0.89/0.81, 0016 0.75/0.49, 0009 0.72/0.53, 0002 0.67/0.49, 0025 0.66/0.72, 0012 0.58/0.47
- two-chips, chipsim's ten slowest: 0028 1.27/2.12, 0027 1.22/2.15, 0030 0.98/1.37, 0029 0.88/1.05, 0031 0.81/0.89, 0025 0.72/0.66, 0009 0.53/0.72, 0011 0.51/0.52, 0024 0.51/0.47, 0002 0.49/0.67

Each run's standard output and exit code were also checked against the recording on both sides, every time: all the
same.

## The M33's differential, kept

tools/chipsim-diff/m33 reruns the Cortex-M33's instruction-level differentials against the patched rp2350js, from the
repository alone (its README says how): the core with Thumb-16, exceptions and the PPB; the FPU helpers; Thumb-32; random
programs through the core's own step; and the RP2350 from reset through the boot ROM over the recorded runs, after every
instruction of each core. It copies none of rp2350js: it bundles the copy `npm ci` in tools/rp2350-sim makes, and takes
the boot ROM as chipsim does. A change to the M33 core keeps these identical, as it keeps tests/scenarios/rp2350's runs.

## Handoff API

What a test, the command line or a new part uses. All of it is public in src/ChipSharp.Simulators, in the namespace
`ChipSharp.Simulators.Rp2` unless named.

### The entry points

| Entry point | Takes | Gives |
|---|---|---|
| `Simulation.Command(string[] arguments, TextWriter output, TextWriter errors)` (`ChipSharp.Simulators`, Simulation.cs) | chipsim's whole command line: `rp2040`, `rp2350` or `two-chips`, then the .mjs file's arguments | the exit code. `two-chips --help` (or `-h`) alone prints `TwoChips.Usage` and gives 0; `rp2040` and `rp2350` hand everything to the runner, so `--help` there is run.mjs's unknown option (2). When `output` is the console's, standard output is written in UTF-8, as Node writes it |
| `Rp2040Run.Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)` (Rp2040Run.cs) | tools/rp2040-sim/run.mjs's arguments without the script: the image and the options | the exit code |
| `Rp2350Run.Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)`, and the same with `Func<string, string?> environment` (Rp2350Run.cs) | tools/rp2350-sim/run.mjs's arguments; `environment` reads the variables the boot ROM is found by (the first form passes `Environment.GetEnvironmentVariable`) | the exit code |
| `TwoChips.Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)`, and the same with `Func<string, string?> environment` (TwoChips.cs) | two-chips.mjs's arguments: the controller's image, the device's, then the options; `environment` as above | the exit code; `TwoChips.Usage` is the usage text |

Each runner writes to `stdout` and `stderr` what its .mjs writes to standard output and standard error, each line ended
with "\n" whatever the writer's NewLine (console.log's), numbers as JavaScript prints them; it writes the files its
options name (`--uart0`, `--usb-file`, `--flash-file`, `--profile`, a device's file) when the run ends, as the .mjs
does. Nothing goes to the process's console: the chips' logger and their direct warnings (the ported RP2040's and
RP2350's `Logger` and `ConsoleWarn`) are given `stderr`. The .mjs's `process.exit` is an exception inside the runner,
caught in Run, which returns its code. A program that goes wrong, or an error inside the simulated chip while it runs an
instruction, is a "stopped:" line and exit code 3, not an exception; only what makes Node crash with a stack trace (the
differences above) leaves Run as a .NET exception.

| Exit code | `Rp2040Run`, `Rp2350Run` | `TwoChips` |
|---|---|---|
| 0 | the program ran, to its end or for the whole time | it ran for its time |
| 1 | the image is not valid (not readable, not whole 512-byte blocks, no UF2 magic, another family, a block outside flash; on the RP2040 boot2's CRC wrong); on the RP2350 the boot ROM found no valid IMAGE_DEF | an image missing or not valid; the RP2350's boot ROM missing or wrong; an error two-chips.mjs would not catch (Node's uncaught error): chipsim prints `<TypeError or RangeError>: <V8's message>` |
| 2 | a usage error (the message, then the usage); on the RP2350 the boot ROM missing or wrong; on the RP2040 a bus part the parser takes and chipsim's shared devices lack (none today) | a usage error |
| 3 | the program went wrong: a breakpoint, a core stuck in an exception handler, an error the simulator stops on, the stand-in ROM's flash functions misused or flash run while XIP is off (the RP2040), the PSRAM's checks (the RP2350), an error the USB host saw | a program went wrong |

**The RP2350's boot ROM** (Rp2350BootRom.cs): `Rp2350BootRom.Load(Func<string, string?> environment, out string? error)`
gives the 32 KB (`Size`, 32768) or null with a whole message in `error`. It looks first at the file the variable
`Variable` ("CHIPSHARP_RP2350_BOOTROM") names, or at `FileName` ("bootrom-combined.bin") in the folder it names; else at
the tool `ToolId` ("rp2350-bootrom") in chipsharp setup's tools folder (ChipSharp.Abstractions' `InstalledTools.Find`:
CHIPSHARP_TOOLS, else the user's local data folder, `<root>/rp2350-bootrom-<version>/bootrom-combined.bin`). The bytes
must have the SHA-256 `Sha256`, that of rp2350js's embedded A2 image, which setup/tools.json pins too and which the
release's download matched on 2026-12-22, so the port runs the bytes rp2350js runs. `chipsharp setup --with-emulators`
fetches it for the RP2350 boards. Rp2350Run and TwoChips call it once per run, with the `environment` they were given: a
test passes its own function rather than set a process-wide variable.

**Threads.** No static mutable state (the rule above): each Run builds its own chips, clock, buses, devices and USB
host, and the static tables (option names, a device's registers) are only read. Runs go in parallel in one process (P6's
sweep ran two at a time). What runs share is outside the process: a part whose sockets are the PC's (`--serial
<uart>=espat`, the W5500's `--spi`) listens on or connects to the PC's ports, so two such runs at once can take the same
port; and two runs given the same file write it both.

### Seams for a new part

- **A device on an I2C or SPI bus** goes in chipsim's shared catalog (Devices/DeviceCatalog.cs, SpiParts.cs: chip-
  neutral, as catalog.mjs is), not in Rp2/: `Rp2Buses.Attach(Rp2Chip chip, IReadOnlyList<BusDevice> devices,
  IReadOnlyList<DeviceAnalogInput> analog, bool spiClockToDevices = true)` puts the parsed `--i2c` and `--spi` parts on
  an RP2 chip's buses through its controllers' callbacks (`IRp2I2c`, `IRp2Spi`) and returns what to call when the run
  ends (each bus's `Finish`); the RP2350's runner passes `spiClockToDevices: false`, as its run.mjs gives the devices
  no clock. A new catalog part then runs on both RP2 chips with no runner change.
- **A device on a serial port** (`--serial`) is a row of `SerialDevices`' DEVICES table (Devices/SerialDevices.cs: its
  name, its options, a hook that parses options of its own, and what makes it): an `ISerialDevice` that takes each byte
  from a `SerialWire` once its stop bit has ended and answers through `SerialWire.Send`, reaching a pin of its own (the
  HC-12's SET) through `ISerialPins`. `SerialDevices.Start` puts the devices on any chip's `ISerialPort`s: the RP2040's
  UARTs and the AVR chips' USARTs take the same table.
- **A device on pins** (a latch, a chip select, a `--pin` chain, the `--lcd`, the Padauk socket) watches an `Rp2Chip`,
  chipsim's `SimulatedChip` over an RP2 chip's model: GPIO0 to GPIO7 are its first port and so on, named GPIOn
  (`FindPin`, `Pin`); its buses are the controllers'; its analog inputs are GPIO26 to GPIO29; `Schedule` and
  `Unschedule` are the chip's clock's alarms, in rp2040js's order (`RunsTickEvents` is false, so `SimulatedChip.At`
  throws there); `Drive` drives a pin from outside as `--input` does, `Driven`, `DevicePins` and `LevelPins` choose
  which changes a pin's devices hear, and `ListenToPins` hands them over after the runner's own line.
- **Another RP2 chip, or a chip's new model**, implements `IRp2Model` (Rp2Chip.cs: its name, clock and alarms, GPIO
  pins, clk_sys and clk_peri, I2C and SPI controllers, RAM and PC), as `Rp2040Model` and `Rp2350Model` do; its UARTs
  give uart-line.mjs's lines through `IUartLinePort` (Rp2UartLine.cs; internal to the assembly, as the runners are its
  only users).
- **USB**: the host (UsbHost.cs, usb-host.mjs) drives any controller through `IRp2UsbController` (IRp2UsbController.cs:
  the block's atomic writes and DPRAM writes, its callbacks, the bus reset, the SETUP packet); rp2040js's
  RPUSBController implements it, `Rp2350UsbController` adapts rp2350js's. A USB class the host drives is UsbClasses.cs
  (usb-classes.mjs), with its options in `UsbClasses.CLASS_OPTIONS` and `CLASS_USAGE`, which both runners take through
  `UsbHost.USB_OPTIONS` and `USB_USAGE`.
- **Two chips wired together** (DeviceMode.cs, device-mode.mjs): the bus's two sides meet through `II2cBusController`,
  `II2cBusTarget`, `ISpiBusController` and `ISpiBusPeripheral`. `DeviceMode.TargetMode` and `PeripheralMode` make an
  RP2040's or RP2350's I2C or SPI block the bus's device, `I2cController` and `SpiController` its controller,
  `BusTarget` and `BusPeripheral` take the Uno's (Avr/AvrDeviceMode.cs); `WireI2c` and `WireSpi` join them, and
  `ResetBlocks` resets a block as RESETS does. The serial line between two chips is UartWire.cs (uart-wire.mjs). A chip
  that joins two-chips gives these.
- **The hooks**, where a .mjs replaces or wraps a part of the library at run time; each is named in its file's
  "changed:" line, and a replacement calls the part's own method for the library's answer: the M0+'s
  `CortexM0Core.ExceptionEntry` (a delegate; run.mjs's and two-chips.mjs's exceptionEntry); each block's
  `ReplacedReadUint32`, `ReplacedWriteUint32` and `ReplacedWriteUint32Atomic` (Rp2040/Peripheral.cs and
  Rp2350/Peripheral.cs: device-mode.mjs, uart-wire.mjs, usb-host.mjs), and on the RP2350 `ReplacedReadUint32ViaCore`
  and `ReplacedWriteUint32ViaCore` (the PPB's moved registers); `RP2350.Peripherals`, the peripheral map the harness
  puts its own blocks in (XOSC, PLL_USB, TICKS; psram.mjs's XIP_CTRL), `RP2350.BusAccess` (psram.mjs's watch of the XIP
  space), `ReplacedStepThings` (PIO stepped by the cycle) and `ReplacedOnTrace`; `RPXIPQMI.ReplacedPsramByte` (Rp2350/XipRp2350.cs:
  the PSRAM's answers); the RP2040's PIO `ReplacedRun` and `ReplacedRestart` (pio.mjs runs the state machines itself); the
  UARTs' `ReplacedFlags` (uart-line.mjs's FR); the ADCs' `OnADCRead`; and `Logger` and `ConsoleWarn` on both chips.

## Phases

| Phase | What it did | Proven by |
|---|---|---|
| P0 | This contract; Rp2/Js.cs (JavaScript's number operations) and ICoreBus; rp2040js's clock and logger ported; the recordings of every run the tests made of rp2040-sim and rp2350-sim, and of the documented commands | a seeded run of 20,000 alarm operations identical to rp2040js under Node, each time compared as its bits; each recording played back byte for byte from its data alone with the real Node |
| P1 | rp2040js's Cortex-M0+ core, PPB and Timer32, memory map, GPIO, SIO (interpolators, timer, FIFO), clocks, PLL, XOSC, watchdog, SSI, UART, RTC and PWM; Rp2040Run, the first part of run.mjs (the UF2, boot2, the stand-in boot ROM, the pin, PWM and UART lines, uart-line.mjs's formats and breaks, the basic options); `chipsim rp2040` | 12 million random and 57 million sample instructions traced against rp2040js after every instruction, identical; 311,340 chip operations identical; 542 of the 573 recorded runs that use only these options identical (the 31 others P2's) |
| P2 | I2C, SPI and ADC on the shared devices (Rp2Chip, Rp2Buses: `--i2c`, `--spi`, `--adc`, `--pin`, `--lcd`, `--wave`, `--loop`, `--padauk`); PIO stepped cycle by cycle as pio.mjs steps it; DMA; the USB controller, the USB host and its classes (UsbHost, UsbClasses) | 717 of 720 RP2040 runs identical (the 3 left P3's), 17 of 33 documented runs; differentials against rp2040js for PIO and DMA (2,550 cases), the USB controller, the host and its HID parsing |
| P3 | rp2350js's Cortex-M33 with Thumb-32 and its FPU, the coprocessors and the PPB, with setup.mjs's six fixes; the rest of rp2040-sim's run.mjs: `--serial` and its devices (Devices/SerialDevices.cs, which the AVR chips take too), `--uart-timing`, `--profile`, `--i2s`, `--tm1638`, the bus parts through the shared DeviceCatalog | 720 of 720 RP2040 runs, 33 of 35 documented runs (the 2 left two-chips, P5); 5,003,119 instructions identical to the patched rp2350js; 2.5 million random-program steps and 24 million FPU and Thumb-32 cases; 303 timed serial-device runs |
| P4 | rp2350js's chip from its Arm side: the bus, both cores, the interrupts, the SIO, GPIO, the UF2 loading and 19 peripherals; rp2350-sim's run.mjs (Rp2350Run) and the code both run.mjs files share (Rp2Options, Rp2Text, Rp2UartLine); the boot ROM as setup data (Rp2350BootRom, setup/tools.json's `rp2350-bootrom`); `chipsim rp2350` | the 61 RP2350 runs that need no P5 block identical, the 32 others stopped with their message; 69.0 million instructions and 216.8 million events identical to the patched rp2350js, through the boot ROM; the RP2040's 720 still identical |
| P5 | the RP2350's PIO, DMA, PWM, ADC, I2C, SPI and USB (Rp2350UsbController) and psram.mjs (Rp2350Psram); two-chips.mjs with uart-wire.mjs and device-mode.mjs (TwoChips, UartWire, DeviceMode; the Uno from the AVR half); tests/scenarios/two-chips, 41 runs on 15 small programs, recorded from two-chips.mjs | RP2040 720 of 720 and 35 of 35, RP2350 98 of 98 and 17 of 17, two chips 41 of 41; block differentials against the patched rp2350js and device-mode.mjs (5.9 million operations); all 115 RP2350 runs identical after every instruction |
| P6 | the tests' runs of the three .mjs files moved to chipsim, in process (W1, W2); setup installs no Node.js for the RP2 boards and fetches the RP2350's boot ROM, its hash confirmed against the release (W2); every scenario swept once more, the speed against Node, the user docs (docs/hardware/simulator.md, the boards' pages) and this page's final state: the differences, the speed table, the handoff API (W3) | the sweep: 911 of 911 identical; the speed table above |
