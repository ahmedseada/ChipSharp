# The ARMv7-M core differential

The shared Cortex-M core (src/ChipSharp.Simulators/CortexM) with its ARMv7-M profiles (`CortexMProfile.CortexM3` for
the STM32F103, `CortexMProfile.CortexM4F` for the STM32F411) checked against Renode 1.17.1's own CPU: the same programs
on both sides, and the whole state compared after every instruction. If every case stays identical, the core runs as
Renode's cortex-m3 and cortex-m4f run, quirks included. Renode's behaviour here comes from running Renode, never from
its CPU's source (tlib is QEMU-derived and GPL: the owner's rule allows protocol facts only).

The RP2350's profile is checked by [the m33 differentials](../m33/README.md), against rp2350js.

This is a dev tool, run by hand. Its C# runner is not in ChipSharp.slnx, and no test builds or runs it
(tools/test-map.json maps tools/chipsim-diff/armv7m-core to no tests).

## The two sides

- **Renode**: renode/step.py, run by Renode's monitor (`python "execfile(...)"`), makes a fresh machine for each case from
  renode/cortex-m3.repl or renode/cortex-m4f.repl: Renode's CPU, its NVIC with SysTick (4 priority bits, as
  stm32f103.repl and stm32f4.repl), and flash and SRAM as plain memory. It loads the case, steps the CPU one instruction
  at a time (`cpu.Step(1)`), and writes the state after each step. Each CPU runs in its own Renode, so that each machine's
  virtual time is its own.
- **The core**: cs/CoreRun.cs runs the same case through `CortexM33Core` with the profile, on cs/ScratchChip.cs: the same
  memory, and the ported NVIC (src/ChipSharp.Simulators/Renode/Cores/Arm-M) on a `ChipSharp.Simulators.Renode.Core.Machine`
  over a `SimulatedChip`, wired as an ARMv7-M chip wires it (below).

A state line holds r0 to r15, xPSR, PRIMASK, BASEPRI, FAULTMASK, CONTROL, MSP, PSP, on the Cortex-M4F FPSCR, S0 to S31,
FPCCR and FPCAR, then the virtual time in nanoseconds (`t=`), the instructions counted (`n=`), the NVIC's active and
pending exceptions (`a=`, `p=`), its IRQ line and masked-interrupt flag (`irq=`, `wk=`), CFSR, HFSR and SHCSR. After the
last step, the SRAM's hash (FNV-1a). Two traces are identical when every line is equal.

## Suites

| Suite | Runs |
|---|---|
| `directed` | cases/*.s on both CPUs (a file that starts with `@ m4f only` on the Cortex-M4F alone), each the body of the common program with the int suite's handlers, for 400 steps or as many as its `@ steps` line says. They pin the quirks down one by one: alignment, MSR and MRS, IT blocks, the parallel instructions, CPACR, the FP frame, data processing on the PC, stores with Rn 15, the FPU's arithmetic under every FPSCR configuration (fpu-arith.s) and its half-precision conversions (fpu-half.s). |
| `int` | Random Thumb-2 programs: data processing (shifted, immediate, register), shifts, multiplies and divides, saturation, bit fields, the DSP extension's parallel and multiply instructions, loads and stores of every form and size, LDM, STM, PUSH, POP, exclusives, table branches, branches, IT blocks, MSR and MRS. Registers and flags start random. |
| `exc` | The int suite with exceptions: SVC, PendSV, SysTick (counting through the NVIC), interrupt lines raised and lowered by the case, priorities, BASEPRI, PRIMASK and FAULTMASK, nested and tail-chained exceptions, handlers that return by BX, POP or LDR, Thread mode on either stack, privileged or not, WFI and WFE. |
| `fault` | The int suite with faults: UNDEFINED encodings, UDF, BKPT, coprocessor instructions, division by 0 with DIV_0_TRP, unaligned accesses with UNALIGN_TRP, a bad EXC_RETURN, INVSTATE, faults with their handler disabled or masked (escalation to HardFault), a fault in HardFault (Lockup). |
| `fpu` | The Cortex-M4F alone: the FPU's data processing, conversions, compares, moves, loads and stores, VMRS and VMSR, from special values (zeros, subnormals, infinities, NaNs, rounding boundaries) and a random FPSCR (rounding mode, FZ, DN, AHP, flags), with CPACR, lazy stacking (FPCCR.LSPEN) and exceptions taken with an FP frame. |

## Setting up

1. Install the .NET SDK on PATH.
2. Renode 1.17.1 from setup (`chipsharp setup -t bluepill --with-emulators` fetches it for the STM32 boards), or the
   `renode` the environment variable `CHIPSHARP_RENODE` names.
3. LLVM's llvm-mc, ld.lld and llvm-objcopy from setup's llvm tool, or the bin folder `CHIPSHARP_LLVM` names: the cases
   are assembled from their source each time.
4. Build: `dotnet build tools/chipsim-diff/armv7m-core/cs -c Release` (on src/ChipSharp.Simulators by relative path,
   with 0 warnings under the repository's Directory.Build.props). Rebuild after the core changes.

## Running

From tools/chipsim-diff/armv7m-core:

```
dotnet cs/bin/Release/net10.0/armv7mdiff.dll diff <suite> [--seed S] [--count N]
```

generates the cases into out/<suite>-<seed>/cases.txt (git-ignored), runs them on Renode and on the core at once, and
compares the traces into report.txt. It prints a line such as `exc seed 2: 50 cases, 35000 steps: 50 identical, 0
differ`. The parts run on their own too: `gen`, `renode`, `run` and `compare` (run the tool without arguments for their
arguments).

Times on a shared 4-core machine: `directed` about 150 s; the default 50 cases of `int`, `exc` or `fault` 4 to 5 min (40 took 3 to 4); 30 cases of
`fpu` about 5 min. Renode takes most of it.

### Renode's aborts

Renode's CPU sometimes stops its machine with a CPU abort (its log, out/<suite>-<seed>/renode.txt.<cpu>.log, says why;
an SRS instruction, for example, or an assertion in some FPU paths), after which nothing can run. step.py sees the
machine's time jump to the end of its quantum (a step is 10 ns otherwise), writes `X Renode aborted` and ends the case.
compare.cs compares such a case up to there and counts it apart: `1 Renode aborted (identical before)`. The generator
makes no SRS or RFE. Renode's ported NVIC can also throw on a byte write past its priorities, which ends Renode; the
runner starts Renode again after that case, both sides write `X the NVIC threw`, and the case is compared up to there.

## Reading a difference

report.txt gives, for each case that differs, the line where it does, the line before it, Renode's line and the core's,
and the fields that differ (Renode's value, then the core's). The case's image is in cases.txt (`mem 8000000 ...`);
`llvm-objdump -D --triple=thumbv7em-none-eabi` on it shows the instruction at the PC of the line before. A field that
differs right after an exception entry often comes from a state set earlier (the stacked xPSR, CONTROL.FPCA, a lazy FP
frame); `t=` and `n=` show when an instruction was counted.

## What Renode's CPU does (kept by the profiles)

Where Renode's CPU differs from the ARMv7-M Architecture Reference Manual (Arm DDI 0403E), the profiles keep Renode's
behaviour; the code marks each place "Kept from Renode". Each was found by this differential and is pinned by its cases.

**The CPUs**
- The Cortex-M3 runs the DSP extension's instructions (ARMv7E-M), as Renode's cortex-m3 does.
- Renode's cortex-m4f reads a Cortex-M7's CPUID (r1p2).
- At reset, CCR reads 0, FPCCR has ASPEN and LSPEN, and xPSR has the Z flag besides T.

**Decoding**
- An IT, CBZ or CBNZ inside an IT block runs whatever the block's condition.
- A branch taken inside an IT block ends the block; MSR's write of the IT bits is overridden by the block's advance.
- BX and BLX ignore their encoding's three low bits; BLX with an immediate switches to the Arm state (a UsageFault,
  INVSTATE, at the next step), and with its H bit set is UNDEFINED.
- A store of the PC is UNDEFINED; a store with Rn 15 runs, its base the aligned PC, with no writeback.
- A parallel addition or subtraction reads the PC as its address plus 6.
- Data processing with Rn 15 (shifted register or modified immediate) reads it as 0; ORR and MOV (shifted register)
  with the second halfword's bit 15 set are UNDEFINED, the others run as if it were clear.
- The multiply spaces are decoded leniently: no encoding in them is UNDEFINED; in the plain binary immediate space, the
  op field's bit 0 is ignored.
- BXJ (UNDEFINED in ARMv7-M) runs as BX.
- An LDM or STM (32-bit) that writes back a base in its list makes its transfers from the base as it was, does not
  write it back, and is then UNDEFINED, the registers it loaded kept.
- The 16-bit STM with its base in the list does not write the base back (as rp2350js).
- No access is an alignment fault: LDM, STM, PUSH, POP, LDRD, STRD and the exclusives at unaligned addresses run, and
  CCR.UNALIGN_TRP is ignored.
- STREX succeeds when the address and the value still match what LDREX read.

**Special registers**
- MSR to the APSR writes the flags whatever its mask, never GE; with SYSm's bit 1 set it writes the IT bits too. MSR
  from unprivileged code writes nothing at all, the APSR neither.
- MRS's EPSR part reads the T bit. Unprivileged code reads MSP and CONTROL, and PSP and the masks as 0.
- The GE bits are kept apart from xPSR: MRS and the stacked xPSR never show them; SEL uses them.
- SASX and SSAX set their GE halves swapped; USUB16, UASX and USAX set GE by a signed compare; UHADD8 and UHSUB8 take
  each lane's top bit from the next lane.
- CONTROL.FPCA can be set by MSR on the Cortex-M3 too.

**Exceptions**
- BKPT pends the DebugMonitor exception.
- A fault an instruction raises (UNDEFINED, NOCP, BKPT's DebugMonitor) stacks the IT state of the next instruction, as
  if the faulting one had run.
- A branch that clears the T bit (BX, BLX, a load to the PC) is itself the UsageFault (INVSTATE), its own address the
  return address: an LDM or POP keeps the registers it loaded and its writeback, an LDR does not. An exception return
  that pops a clear T bit faults at the next instruction, as the architecture says.
- In Thread mode, BX to an address from FFFFFF00 (hexadecimal) up keeps it whole as the PC, bit 0 included.
- Frames are always 8-byte aligned (STKALIGN is ignored).
- Exception entry keeps CONTROL.SPSEL (Handler mode runs on MSP all the same); a return to Handler mode clears it.
- At an exception return, when the NVIC has an exception ready, it is taken at once without popping the frame (R0 to
  R3, R12 and LR keep the handler's values), before the EXC_RETURN is checked; CONTROL.SPSEL takes its bit 2 first. An
  EXC_RETURN with no return to it, a frame whose IPSR does not fit the mode returned to (INVPC), and FP registers to
  restore with CPACR denying the FPU (NOCP) are UsageFaults taken the same way, nothing popped. Not quite every
  EXC_RETURN with no return to it: see "Where the core and Renode differ" (an EXC_RETURN to Handler mode from a
  handler nested in another).
- The Cortex-M3 stacks and restores FP frames when CONTROL.FPCA is set (its S registers are 0).
- A branch to itself (B or B.W, unconditional) runs once, then sleeps as WFI does until an exception would preempt.
- WFE wakes for the event register or an exception the NVIC can take, not for one PRIMASK masks.
- Lockup sets the PC to EFFFFFFE (hexadecimal) and stops counting instructions.

**The FPU and the coprocessors**
- Coprocessor instructions other than CP10 and CP11, and every FPU instruction on the Cortex-M3, are UNDEFINED
  (UNDEFINSTR), not NOCP.
- CPACR's CP10 field decides for CP11's instructions too; VMRS and VMSR run whatever CPACR says.
- NOCP stacks the IT state of the next instruction.
- The lazy-state check and a new FP context (ExecuteFPCheck) come before the decoding, so an UNDEFINED encoding in the
  FPU's space faults with CONTROL.FPCA set.
- VMSR writes all 32 bits of the FPSCR.
- Lazy stacking sets neither FPCCR.THREAD nor FPCCR.USER; the ready bits are those Renode's NVIC gives (UFRDY too).
- An FP frame stacked at once (LSPEN clear) has a marker word in its reserved slot after the FPSCR.
- VCVT to an integer raises IXC with IOC when it saturates a value with a fraction; VCVT to a 16-bit fixed-point value
  with no fraction bits raises UFC for a subnormal operand.
- Half precision (VCVTB, VCVTT from single precision): the value is rounded in the FPSCR's mode to the alternative
  format's range, and IEEE half precision reads that format's top exponent as an infinity; a value below 2^-25 is a zero
  in every mode; a single-precision subnormal is a zero. Any inexact result raises UFC alone; an IEEE infinity from a
  finite value raises OFC and IXC with it. A signalling NaN is quietened without its sign; in the alternative format a
  quiet NaN is a zero with no flag.

**The known difference**
- Renode's cortex-m4f runs the double-precision instructions and has D16 to D31. FPv4-SP and the profile have neither:
  those encodings are UNDEFINED. The fpu suite makes none (D registers appear only as pairs of S registers, in loads,
  stores and moves); the double-precision FPU comes with the STM32H743.

## Where the core and Renode differ (left)

The cases the differential has found where the core does not do what Renode's CPU does. None is an instruction or a
path ChipSharp's compiler and runtimes produce (no exclusives, no WFE or SEV, no double-precision on the F411, no
hand-made EXC_RETURN), so the recorded runs do not reach them.

| Case | Renode | The core |
|---|---|---|
| `fault-2-34`: WFE after an event Renode had registered | wakes at once | sleeps (its event register was clear) |
| `int-1-23`: a jump into the middle of an instruction, then BX to an even address in the device region | faults without INVSTATE | faults with INVSTATE |
| `int-5-8`: the 16-bit encoding B616 (hexadecimal) | runs it as CPS | UNDEFINED |
| `int-5-30`: a plain-immediate data-processing encoding with an odd op and the i bit set | faults | runs it |
| `fpu-3-6`: STREXH | succeeds | fails |
| `fpu-3-16`: PKH with Rd the PC and bit 15 set | branches | UNDEFINED |
| `fpu-3-25`: VCVT to 32-bit fixed point, 10 fraction bits, saturating | adds OFC | IOC only |
| `fpu-3-27`: a write to FPCCR's ready bits | keeps bits 4 and 6 | writes them |
| `fault-1-44` (found at 50 cases): PendSV, nested in an interrupt, returns with EXC_RETURN FFFFFFF5 (hexadecimal) | pops the frame and returns to Handler mode | INVPC, escalated to HardFault |

Also: Renode's cortex-m4f runs double-precision instructions (and has D16 to D31), which the profile makes UNDEFINED
until the H743's double FPU; and an instruction fetch from unmapped memory, a BusFault (IBUSERR) in Renode, reads 0
here, as the chip seam has no fetch fault yet.

## Time

Renode runs both machines at 100 MIPS (PerformanceInMips 100): each step is 10 ns of virtual time whatever the clock,
and the ARMv7-M profiles' time (`CortexMArchitecture.ArmV7M`) counts the same way:

- Every step is 10 ns: an instruction, an instruction an IT block skips, a load or store multiple, a faulting
  instruction, and a step spent asleep (WFI, WFE, a branch to itself, Lockup).
- Asleep, or after Lockup, a step counts no instruction (`n=`); every other step counts one.
- An exception entry costs no step: an exception the NVIC holds ready when a step starts is taken, and the handler's
  first instruction runs, in that step; one an instruction raises (SVC, a fault, a write that pends or unmasks one, a
  return that tail-chains) is taken at the end of that instruction's step.
- An exception return belongs to the step of the instruction that returns.

The chip moves its clock by the instructions the core reports, and SysTick reads the time through the NVIC's
`ICortexM.SyncTime` (the chip's `ICortexMChip.SyncTime`).
