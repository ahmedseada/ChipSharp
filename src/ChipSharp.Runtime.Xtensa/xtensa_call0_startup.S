// ChipSharp runtime for Xtensa chips without the windowed register option (the call0 ABI: the ESP8266's LX106): the
// reset handler, the chip's first steps' default, and the stack check's end.
//
// The call0 ABI (Xtensa ISA Reference Manual, "CALL0 Register Usage"; LLVM's and GCC's for a core whose
// XCHAL_HAVE_WINDOWED is 0, as QEMU's core-lx106/core-isa.h says of the LX106): 16 address registers and no window
// rotation; a0 the return address, a1 the stack pointer, a2-a7 the arguments (a2-a5 the result), a12-a15 kept across a
// call (the callee saves them), the rest the caller's to keep. CALL0 and CALLX0 put the return address in a0, RET jumps
// to it. Nothing spills or reloads a frame behind the program's back: there are no window exceptions.
//
// chipsharp_reset is where the program starts: the ELF's entry point, where the chip's boot ROM jumps once it has loaded
// the program (the ESP8266's, which loads the image's IRAM and DRAM segments), or a debugger starts it. It is in
// .iram.text, with the vectors (the target's "link.ramCode"), as the code region may not be readable yet (the ESP8266's
// flash, until its cache is on). In this order, it
//
//   1. masks the interrupts (PS.INTLEVEL 15, PS.EXCM 0) and turns every interrupt off (INTENABLE 0: the ROM may have
//      left its UART's on), and points VECBASE at the runtime's vectors (chipsharp_vectors, xtensa_call0_vectors.S);
//   2. puts the stack pointer at the top of the stack (__chipsharp_stack_top, 16-byte aligned) and sets the program's PS:
//      user vector mode (UM), so that a level-1 interrupt or an exception comes to the user vector, the interrupts still
//      masked;
//   3. calls chipsharp_chip_boot (CALL0), the chip's first steps, before the variables are set up and before any code
//      of the code region runs: what cannot wait (the ESP8266's watchdog the ROM leaves running, its flash cache). Empty
//      unless the chip's runtime has one, which must be in .iram.text too; it may use the stack, but no variable;
//   4. calls chipsharp_start (xtensa_runtime.c, in the code region) through a register (CALLX0): the code region may be
//      further than CALL0's 512 KB (the ESP8266's flash at 0x40210000, IRAM at 0x40100000).
//
// a0 is 0 in this frame, the end of a debugger's backtrace. The interrupts stay masked until the chip's runtime lowers
// PS.INTLEVEL (chipsharp_chip_init, once it has set up what may interrupt).

#define PS_UM 0x20
#define PS_INTLEVEL_ALL 0xf

    .section .iram.text.chipsharp_reset, "ax"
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
    movi a1, __chipsharp_stack_top
    movi a0, -16
    and a1, a1, a0
    movi a0, PS_UM | PS_INTLEVEL_ALL
    wsr a0, PS
    rsync
    movi a0, 0
    call0 chipsharp_chip_boot
    movi a2, chipsharp_start
    movi a0, 0
    callx0 a2
1:  waiti 15
    j 1b
    .size chipsharp_reset, . - chipsharp_reset

    // The chip's first steps: none, unless the chip's runtime defines chipsharp_chip_boot (in .iram.text).
    .section .iram.text.chipsharp_chip_boot, "ax"
    .weak chipsharp_chip_boot
    .type chipsharp_chip_boot, @function
    .align 4
chipsharp_chip_boot:
    ret
    .size chipsharp_chip_boot, . - chipsharp_chip_boot

    // chipsharp_stack_overflow: a function that checks the stack found it below __chipsharp_stack_limit (LlvmStackChecks)
    // and called here, never to come back. The stack pointer may be below the stack already: the interrupts masked
    // (nothing of the program runs again), the stack pointer back at the top of the stack, and
    // ChipSharp_Runtime_StackOverflow called from there, which says so on a chip with a console and stops.
    .section .text.chipsharp_stack_overflow, "ax"
    .literal_position
    .global chipsharp_stack_overflow
    .type chipsharp_stack_overflow, @function
    .align 4
chipsharp_stack_overflow:
    movi a2, PS_UM | PS_INTLEVEL_ALL
    wsr a2, PS
    rsync
    movi a1, __chipsharp_stack_top
    movi a2, -16
    and a1, a1, a2
    movi a2, ChipSharp_Runtime_StackOverflow
    movi a0, 0
    callx0 a2
1:  waiti 15
    j 1b
    .size chipsharp_stack_overflow, . - chipsharp_stack_overflow
