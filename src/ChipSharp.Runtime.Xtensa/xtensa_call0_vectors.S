// ChipSharp runtime for Xtensa chips without the windowed register option (the call0 ABI): the vectors, which VECBASE
// points at, and the level-1 interrupt and exception entry.
//
// The table (section .vectors, in the target's "link.ramCode" region, aligned by link.vectorAlign) has each vector at its
// offset from VECBASE, as the LX106 has them (QEMU's core-lx106/core-isa.h, XCHAL_*_VECOFS; the ESP8266 RTOS SDK's
// startup.c points VECBASE at its own table at 0x40100000 the same way). No window vectors: the core has no windows.
//
//   0x10  debug (level 2, XCHAL_DEBUGLEVEL)     0x20  NMI (level 3, interrupt 14)     0x30  kernel exception (PS.UM 0)
//   0x50  user exception (PS.UM 1): every level-1 interrupt and exception            0x70  double exception
//
// The program runs with PS.UM set (the start-up's PS), so a level-1 interrupt or an exception comes to the user vector:
// a0 to EXCSAVE1, then chipsharp_user_exception (below), which tells them apart by EXCCAUSE. The kernel and the double
// exception and the NMI (which nothing of ChipSharp's raises: the ESP8266 routes a source to it only through DPORT's
// NMI_INT_ENABLE register, which the runtime leaves 0) are the failure stop; the debug vector, where a BREAK goes with
// no debugger attached, is the failure stop's own end: the core sleeps there for good.

#define PS_INTLEVEL_MASK 0xf
#define PS_UM 0x20
#define EXCCAUSE_LEVEL1_INTERRUPT 4

// ---- The table ---------------------------------------------------------------------------------------------------

    .section .vectors, "ax"
    .global chipsharp_vectors
    .type chipsharp_vectors, @function
chipsharp_vectors:

    // the debug exception, with no debugger attached: a BREAK, the failure stop's own (chipsharp_halt_failure). The
    // core sleeps for good (WAITI 15 masks every interrupt)
    .org 0x10
chipsharp_debug_vector:
1:  waiti 15
    j 1b

    // the NMI (level 3): nothing routes a source there
    .org 0x20
chipsharp_nmi_vector:
    j chipsharp_vector_failure

    // an exception or a level-1 interrupt with PS.UM clear, which the program never runs with
    .org 0x30
chipsharp_kernel_vector:
    j chipsharp_vector_failure

    // every level-1 interrupt and exception
    .org 0x50
chipsharp_user_vector:
    wsr a0, EXCSAVE1
    j chipsharp_user_exception

    // an exception in the entry below before it has cleared PS.EXCM: the runtime gone wrong
    .org 0x70
chipsharp_double_vector:
    j chipsharp_vector_failure

    // a vector nothing should reach: the failure stop, as BREAK takes it (the debug vector, level 2) when no debugger is
    // attached: the level-1 interrupts masked, below the debug level, so that the core takes the BREAK
chipsharp_vector_failure:
    rsil a0, 1
    break 1, 15
2:  waiti 1
    j 2b
    .size chipsharp_vectors, . - chipsharp_vectors

// ---- The level-1 interrupt and exception entry -----------------------------------------------------------------
//
// On the way in (the user vector): PS.EXCM set (the level-1 interrupts masked: XCHAL_EXCM_LEVEL 1), EPC1 where the
// program was, EXCCAUSE why, a0 in EXCSAVE1; every other register the interrupted code's. With no register windows, the
// interrupted code's registers are all here, a0-a15, and the call0 ABI keeps nothing below a stack pointer, so the entry
//
//   1. makes a frame below the interrupted stack pointer and stores in it a0-a15, PS, EPC1, SAR, EXCCAUSE and EXCVADDR
//      (the core has no loop registers, booleans, SCOMPARE1 or FPU to keep: core-isa.h);
//   2. for a level-1 interrupt (EXCCAUSE 4), with PS.INTLEVEL 1 (no other level-1 interrupt comes: handlers do not nest)
//      and PS.EXCM clear, calls chipsharp_level1_interrupt (the dispatch, xtensa_dispatch.c, which the xtensa runtime
//      writes for the target) through a register (CALLX0: it is in the code region, perhaps further than CALL0 reaches);
//      for an exception, chipsharp_exception(EXCCAUSE, EPC1, EXCVADDR), which does not return: the failure stop;
//   3. puts everything back (PS with EXCM set, so that nothing comes between) and returns with RFE to where the program
//      was.
//
// The C the entry calls keeps a12-a15 (the ABI's callee-saved registers) and may change the others: all are restored.
// The entry is in .iram.text with the vectors: J reaches it from the user vector.

    .equ FRAME_A0, 0                    // a0-a15: 0 to 60
    .equ FRAME_PS, 64
    .equ FRAME_PC, 68
    .equ FRAME_SAR, 72
    .equ FRAME_CAUSE, 76
    .equ FRAME_VADDR, 80
    // the frame, 16-byte aligned
    .equ FRAME_SIZE, 96

    .section .iram.text.chipsharp_user_exception, "ax"
    .literal_position
    .global chipsharp_user_exception
    .type chipsharp_user_exception, @function
    .align 4
chipsharp_user_exception:
    addi a1, a1, -FRAME_SIZE
    s32i a2, a1, FRAME_A0 + 8
    rsr a2, EXCSAVE1
    s32i a2, a1, FRAME_A0
    addi a2, a1, FRAME_SIZE
    s32i a2, a1, FRAME_A0 + 4
    s32i a3, a1, FRAME_A0 + 12
    s32i a4, a1, FRAME_A0 + 16
    s32i a5, a1, FRAME_A0 + 20
    s32i a6, a1, FRAME_A0 + 24
    s32i a7, a1, FRAME_A0 + 28
    s32i a8, a1, FRAME_A0 + 32
    s32i a9, a1, FRAME_A0 + 36
    s32i a10, a1, FRAME_A0 + 40
    s32i a11, a1, FRAME_A0 + 44
    s32i a12, a1, FRAME_A0 + 48
    s32i a13, a1, FRAME_A0 + 52
    s32i a14, a1, FRAME_A0 + 56
    s32i a15, a1, FRAME_A0 + 60
    rsr a2, PS
    s32i a2, a1, FRAME_PS
    rsr a2, EPC1
    s32i a2, a1, FRAME_PC
    rsr a2, SAR
    s32i a2, a1, FRAME_SAR
    rsr a2, EXCCAUSE
    s32i a2, a1, FRAME_CAUSE
    rsr a3, EXCVADDR
    s32i a3, a1, FRAME_VADDR
    bnei a2, EXCCAUSE_LEVEL1_INTERRUPT, chipsharp_exception_entry

    // a level-1 interrupt: PS.INTLEVEL 1, EXCM clear, UM set; then the dispatch
    movi a2, PS_UM | 1
    wsr a2, PS
    rsync
    movi a2, chipsharp_level1_interrupt
    callx0 a2

    // back: PS as it came (EXCM set), then the registers, a1 last
    l32i a2, a1, FRAME_PS
    wsr a2, PS
    rsync
    l32i a2, a1, FRAME_PC
    wsr a2, EPC1
    l32i a2, a1, FRAME_SAR
    wsr a2, SAR
    l32i a0, a1, FRAME_A0
    l32i a2, a1, FRAME_A0 + 8
    l32i a3, a1, FRAME_A0 + 12
    l32i a4, a1, FRAME_A0 + 16
    l32i a5, a1, FRAME_A0 + 20
    l32i a6, a1, FRAME_A0 + 24
    l32i a7, a1, FRAME_A0 + 28
    l32i a8, a1, FRAME_A0 + 32
    l32i a9, a1, FRAME_A0 + 36
    l32i a10, a1, FRAME_A0 + 40
    l32i a11, a1, FRAME_A0 + 44
    l32i a12, a1, FRAME_A0 + 48
    l32i a13, a1, FRAME_A0 + 52
    l32i a14, a1, FRAME_A0 + 56
    l32i a15, a1, FRAME_A0 + 60
    l32i a1, a1, FRAME_A0 + 4
    rsync
    rfe

    // an exception: chipsharp_exception(EXCCAUSE, EPC1, EXCVADDR), which does not return. The interrupts stay masked as
    // they were (PS.EXCM's level at least); a2 has EXCCAUSE and a3 EXCVADDR already
chipsharp_exception_entry:
    mov a4, a3
    l32i a3, a1, FRAME_PC
    movi a5, chipsharp_exception
    callx0 a5
3:  j 3b
    .size chipsharp_user_exception, . - chipsharp_user_exception
