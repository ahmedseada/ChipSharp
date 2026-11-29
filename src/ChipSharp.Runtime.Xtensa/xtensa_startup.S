// ChipSharp runtime for Xtensa chips with the windowed register option: the reset handler, and the spill of the
// register windows.
//
// chipsharp_reset is where the program starts: the ELF's entry point, where the chip's boot ROM jumps once it has loaded
// the program (the ESP32's and the ESP32-S3's), or a debugger starts it. Nothing of the ROM's is kept: its stack, its
// register windows and its vectors are left behind (the ROM jumps here from a windowed call of its own). In this order,
// it
//
//   1. masks the interrupts (PS.INTLEVEL 15) and turns the window exceptions off (PS.WOE 0, PS.EXCM 0): the ROM's
//      frames still in the register file are not spilled to its stack, they are dropped;
//   2. turns every interrupt off (INTENABLE 0: the ROM's UART interrupt, ESP-IDF's ETS_UART0_INUM, may be on), points
//      VECBASE at the runtime's vectors (chipsharp_vectors, xtensa_vectors.S), and makes this the only frame: WINDOWBASE
//      0, WINDOWSTART its bit alone;
//   3. puts the stack pointer at the top of the stack (__chipsharp_stack_top, 16-byte aligned), turns the FPU on
//      (CPENABLE bit 0: coprocessor 0, which every float instruction needs, for good: the interrupt entry saves its
//      registers) and stops any zero-overhead loop the ROM left (LCOUNT 0);
//   4. sets the program's PS: user vector mode (UM), window exceptions on (WOE), the interrupts still masked;
//   5. calls chipsharp_chip_boot (call4), the chip's first steps, before the variables are set up: what cannot wait,
//      such as the watchdogs the ESP32's ROM leaves running and its second core. Empty unless the chip's runtime has
//      one; it may use the stack, but no variable;
//   6. calls chipsharp_start (call4, xtensa_runtime.c), which sets up .data and .bss and runs the program.
//
// This frame calls with call4 alone, so that its own window, when a deeper call spills it, needs nothing above its stack
// pointer (a call8 frame's overflow reads its caller's stack pointer there); its a0 is 0, the end of a debugger's
// backtrace. The interrupts stay masked until the chip's runtime lowers PS.INTLEVEL (chipsharp_chip_init, once it has set
// up what may interrupt).

#define PS_UM 0x20
#define PS_WOE 0x40000
#define PS_INTLEVEL_ALL 0xf
#define EXCM_LEVEL 3

    .section .text.chipsharp_reset, "ax"
    .literal_position
    .global chipsharp_reset
    .type chipsharp_reset, @function
    .align 4
chipsharp_reset:
    movi a0, PS_INTLEVEL_ALL
    wsr a0, PS
    rsync
    movi a0, 0
    wsr a0, INTENABLE
    movi a0, chipsharp_vectors
    wsr a0, VECBASE
    movi a0, 0
    wsr a0, WINDOWBASE
    rsync
    movi a0, 1
    wsr a0, WINDOWSTART
    rsync
    movi a1, __chipsharp_stack_top
    movi a0, -16
    and a1, a1, a0
    movi a0, 1
    wsr a0, CPENABLE
    movi a0, 0
    wsr a0, LCOUNT
    movi a0, PS_UM | PS_WOE | PS_INTLEVEL_ALL
    wsr a0, PS
    rsync
    movi a0, 0
    call4 chipsharp_chip_boot
    call4 chipsharp_start
1:  waiti 15
    j 1b
    .size chipsharp_reset, . - chipsharp_reset

    // chipsharp_stack_overflow: a function that checks the stack found it below __chipsharp_stack_limit (LlvmStackChecks)
    // and called here, with call8, never to come back. The stack pointer may be below the stack already, so, as the
    // reset handler does: the interrupts masked and the window exceptions off while this window is made the only one
    // (WINDOWSTART its WINDOWBASE's bit alone: the frames' spills would write below the stack), the stack pointer back at
    // the top of the stack, PS as the program's, and ChipSharp_Runtime_StackOverflow called from there (call4), which
    // says so on a chip with a console and stops. No ENTRY: this runs in its caller's window, whose registers it may
    // take.
    .section .text.chipsharp_stack_overflow, "ax"
    .literal_position
    .global chipsharp_stack_overflow
    .type chipsharp_stack_overflow, @function
    .align 4
chipsharp_stack_overflow:
    movi a2, PS_INTLEVEL_ALL
    wsr a2, PS
    rsync
    rsr a2, WINDOWBASE
    ssl a2
    movi a3, 1
    sll a3, a3
    wsr a3, WINDOWSTART
    rsync
    movi a1, __chipsharp_stack_top
    movi a2, -16
    and a1, a1, a2
    movi a2, PS_UM | PS_WOE | PS_INTLEVEL_ALL
    wsr a2, PS
    rsync
    movi a0, 0
    call4 ChipSharp_Runtime_StackOverflow
1:  waiti 15
    j 1b
    .size chipsharp_stack_overflow, . - chipsharp_stack_overflow

    // The chip's first steps: none, unless the chip's runtime defines chipsharp_chip_boot.
    .section .text.chipsharp_chip_boot, "ax"
    .weak chipsharp_chip_boot
    .type chipsharp_chip_boot, @function
    .align 4
chipsharp_chip_boot:
    entry a1, 32
    retw
    .size chipsharp_chip_boot, . - chipsharp_chip_boot

// chipsharp_spill_registers: every register window but its own goes to its frame's save areas on the stack, so that
// the program's values are all in memory: what the garbage collector's conservative scan of the stack calls first (on
// this core a caller's values live in its window of the register file, not on the stack, until something spills them).
// From the caller's frame up, every frame's a0-a3 are in the 16 bytes below its callee's stack pointer and the rest of
// its registers at the bottom of its own frame; the caller's own a0-a3 are the 16 bytes below its stack pointer, which
// nothing uses until it returns, so a scan from its stack pointer less 16 to the top of the stack has every value.
//
// ESP-IDF's way (xt_asm_utils.h, SPILL_ALL_WINDOWS, from Zephyr): a write to a12-a15 of each window round the 64
// registers, with the window rotated by 12 registers at a time and back to this one, overflows each frame that held
// them. The overflow exceptions need PS.EXCM clear and PS.WOE set, and the interrupts masked (a rotated window has no
// stack pointer in a1): PS.INTLEVEL is at least XCHAL_EXCM_LEVEL meanwhile, and PS and EPC1 (which each overflow
// exception sets) are put back. Callable from C, from an interrupt's handler too.

    .section .text.chipsharp_spill_registers, "ax"
    .global chipsharp_spill_registers
    .type chipsharp_spill_registers, @function
    .align 4
chipsharp_spill_registers:
    entry a1, 32
    rsr a2, PS
    rsr a3, EPC1
    s32i a3, a1, 0
    extui a4, a2, 0, 4
    bgeui a4, EXCM_LEVEL, 1f
    movi a4, EXCM_LEVEL
1:  movi a3, PS_UM | PS_WOE
    or a4, a4, a3
    wsr a4, PS
    rsync
    and a12, a12, a12
    rotw 3
    and a12, a12, a12
    rotw 3
    and a12, a12, a12
    rotw 3
    and a12, a12, a12
    rotw 3
    and a12, a12, a12
    rotw 4
    l32i a3, a1, 0
    wsr a3, EPC1
    wsr a2, PS
    rsync
    retw
    .size chipsharp_spill_registers, . - chipsharp_spill_registers
