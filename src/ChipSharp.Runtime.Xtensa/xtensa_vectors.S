// ChipSharp runtime for Xtensa chips with the windowed register option (the ESP32's LX6, the ESP32-S3's LX7): the
// vectors, which VECBASE points at, and the level-1 interrupt and exception entry.
//
// The table (section .vectors, 1 KB aligned by the linker script: link.vectorAlign) has each vector at its offset from
// VECBASE (ESP-IDF's core-isa.h of both chips, XCHAL_*_VECOFS; the Xtensa ISA Reference Manual, "Exception Vectors"):
//
//   0x000  window overflow, call4 frames        0x040  window underflow, call4 frames
//   0x080  window overflow, call8 frames        0x0c0  window underflow, call8 frames
//   0x100  window overflow, call12 frames       0x140  window underflow, call12 frames
//   0x180-0x240  interrupt levels 2 to 5       0x280  debug (level 6)       0x2c0  NMI (level 7)
//   0x300  kernel exception (PS.UM 0)          0x340  user exception (PS.UM 1): every level-1 interrupt and exception
//   0x3c0  double exception
//
// The window handlers are what the windowed ABI needs to run at all: a call whose callee's registers are still another
// frame's (the register file holds 64, a function sees 16) traps to an overflow handler, which stores that older frame's
// a0-a3 in the 16 bytes below its callee's stack pointer and, for a call8 or call12 frame, its a4-a7 (a4-a11) at the
// bottom of its own frame, below its caller's base save area; a RETW to a frame that was spilled traps to an underflow
// handler, which loads them back. They are the ISA's (its "Windowed Register Usage" examples, as every Xtensa runtime
// has them: ESP-IDF's xtensa_vectors.S, Zephyr's): S32E and L32E with the window rotated to the frame being saved, and
// RFWO, RFWU to rotate back.
//
// The program runs with PS.UM set (the start-up's PS), so a level-1 interrupt or an exception comes to the user vector:
// a0 to EXCSAVE1, then chipsharp_user_exception (below, in .text: the vector has 0x80 bytes), which tells them apart by
// EXCCAUSE. ChipSharp uses no interrupt above level 1; the vectors of levels 2-5, the NMI, the kernel and the double
// exception are the failure stop (an interrupt nothing handles, or the runtime gone wrong), and the debug vector, where a
// BREAK goes with no debugger attached, is the failure stop's own end: the core sleeps there for good.

#define PS_INTLEVEL_MASK 0xf
#define PS_EXCM 0x10
#define PS_UM 0x20
#define PS_WOE 0x40000
#define PS_OWB_SHIFT 8
#define PS_OWB_BITS 4
#define EXCM_LEVEL 3                // XCHAL_EXCM_LEVEL: the levels PS.EXCM masks
#define EXCCAUSE_LEVEL1_INTERRUPT 4
#define EXCCAUSE_ALLOCA 5

// ---- The table ---------------------------------------------------------------------------------------------------

    .section .vectors, "ax"
    .global chipsharp_vectors
    .type chipsharp_vectors, @function
chipsharp_vectors:

    // call[j] did a call4 to call[j+1], whose registers a call of call[i] now needs: the window is rotated to call[j],
    // a0-a3 are its registers, a5 is call[j+1]'s stack pointer
    .org 0x000
    .global _WindowOverflow4
_WindowOverflow4:
    s32e a0, a5, -16
    s32e a1, a5, -12
    s32e a2, a5, -8
    s32e a3, a5, -4
    rfwo

    // RETW from call[i+1] to call[i], whose a0-a3 were spilled: a5 is call[i+1]'s stack pointer
    .org 0x040
    .global _WindowUnderflow4
_WindowUnderflow4:
    l32e a0, a5, -16
    l32e a1, a5, -12
    l32e a2, a5, -8
    l32e a3, a5, -4
    rfwu

    // a call8 frame: a0-a7 its registers, a9 call[j+1]'s stack pointer; a4-a7 go below the base save area of call[j]'s
    // own frame, whose top is call[j-1]'s stack pointer, in call[j-1]'s base save area (a1 - 12)
    .org 0x080
    .global _WindowOverflow8
_WindowOverflow8:
    s32e a0, a9, -16
    l32e a0, a1, -12
    s32e a1, a9, -12
    s32e a2, a9, -8
    s32e a3, a9, -4
    s32e a4, a0, -32
    s32e a5, a0, -28
    s32e a6, a0, -24
    s32e a7, a0, -20
    rfwo

    .org 0x0c0
    .global _WindowUnderflow8
_WindowUnderflow8:
    l32e a1, a9, -12
    l32e a0, a9, -16
    l32e a7, a1, -12
    l32e a2, a9, -8
    l32e a4, a7, -32
    l32e a3, a9, -4
    l32e a5, a7, -28
    l32e a6, a7, -24
    l32e a7, a7, -20
    rfwu

    // a call12 frame: a0-a11 its registers, a13 call[j+1]'s stack pointer
    .org 0x100
    .global _WindowOverflow12
_WindowOverflow12:
    s32e a0, a13, -16
    l32e a0, a1, -12
    s32e a1, a13, -12
    s32e a2, a13, -8
    s32e a3, a13, -4
    s32e a4, a0, -48
    s32e a5, a0, -44
    s32e a6, a0, -40
    s32e a7, a0, -36
    s32e a8, a0, -32
    s32e a9, a0, -28
    s32e a10, a0, -24
    s32e a11, a0, -20
    rfwo

    .org 0x140
    .global _WindowUnderflow12
_WindowUnderflow12:
    l32e a1, a13, -12
    l32e a0, a13, -16
    l32e a11, a1, -12
    l32e a2, a13, -8
    l32e a4, a11, -48
    l32e a8, a11, -32
    l32e a3, a13, -4
    l32e a5, a11, -44
    l32e a9, a11, -28
    l32e a6, a11, -40
    l32e a10, a11, -24
    l32e a7, a11, -36
    l32e a11, a11, -20
    rfwu

    // interrupts of levels 2 to 5: none is ever enabled
    .org 0x180
chipsharp_level2_vector:
    j chipsharp_vector_failure
    .org 0x1c0
chipsharp_level3_vector:
    j chipsharp_vector_failure
    .org 0x200
chipsharp_level4_vector:
    j chipsharp_vector_failure
    .org 0x240
chipsharp_level5_vector:
    j chipsharp_vector_failure

    // the debug exception, with no debugger attached: a BREAK, the failure stop's own (chipsharp_halt_failure). The
    // core sleeps for good, the interrupts masked (PS.INTLEVEL is 6 here, and WAITI 15 masks the rest)
    .org 0x280
chipsharp_debug_vector:
1:  waiti 15
    j 1b

    // the NMI (level 7, interrupt 14): nothing routes a source there
    .org 0x2c0
chipsharp_nmi_vector:
    j chipsharp_vector_failure

    // an exception or a level-1 interrupt with PS.UM clear, which the program never runs with
    .org 0x300
chipsharp_kernel_vector:
    j chipsharp_vector_failure

    // every level-1 interrupt and exception
    .org 0x340
chipsharp_user_vector:
    wsr a0, EXCSAVE1
    call0 chipsharp_user_exception

    // an exception in a window handler or in the entry below before it has cleared PS.EXCM: the runtime gone wrong
    .org 0x3c0
chipsharp_double_vector:
    j chipsharp_vector_failure

    // a vector nothing should reach: the failure stop, as BREAK takes it (the debug vector) when no debugger is
    // attached: the levels below the debug level open, the others masked
chipsharp_vector_failure:
    rsil a0, EXCM_LEVEL
    break 1, 15
2:  waiti 15
    j 2b
    .size chipsharp_vectors, . - chipsharp_vectors

// ---- The level-1 interrupt and exception entry -----------------------------------------------------------------
//
// On the way in (the user vector): PS.EXCM set (no window exception may come, so no register of another frame may be
// written), EPC1 where the program was, EXCCAUSE why, a0 in EXCSAVE1; every other register the interrupted function's,
// a4-a15 perhaps still an older frame's (registers it has not used yet). The entry
//
//   1. answers MOVSP's alloca exception at once (EXCCAUSE 5: a function that moved its stack pointer while its caller's
//      registers were spilled): it reloads the caller's window and returns to the MOVSP, which now goes through (ESP-IDF's
//      _xt_alloca_exc; clang uses MOVSP for a frame larger than ENTRY's 32 KB);
//   2. makes a frame below the interrupted stack pointer, past the 16 bytes there that are the interrupted function's
//      caller's base save area, and stores in it a0-a15, PS, EPC1, SAR, the loop registers (LBEG, LEND, LCOUNT), the
//      booleans (BR), SCOMPARE1, EXCCAUSE and EXCVADDR, and the FPU's registers (f0-f15, FCR, FSR: the start-up has the FPU on for good, and a
//      handler may compute with float as the program does);
//   3. spills every register window but the interrupted function's own to its frame's save areas, as ESP-IDF's
//      _xt_context_save does it (ESP-IDF's xt_asm_utils.h, SPILL_ALL_WINDOWS: a write to a12-a15 of each window round the
//      register file, which overflows the frame that holds them): with PS.EXCM clear, PS.WOE set and the interrupts at
//      most XCHAL_EXCM_LEVEL, a1 the interrupted stack pointer (the frames' overflow handlers find their save areas from
//      it) and EPC1 kept. The register file then holds no frame but this one, so the C below has all of it;
//   4. with PS.INTLEVEL 1 (no other level-1 interrupt comes: handlers do not nest), PS.EXCM clear and PS.WOE set, calls
//      chipsharp_level1_interrupt (the dispatch, xtensa_dispatch.c), or for an exception chipsharp_exception (EXCCAUSE,
//      EPC1, EXCVADDR), which does not return: the failure stop;
//   5. puts everything back (PS with EXCM set, so that nothing comes between) and returns with RFE to where the program
//      was. Its callers' frames are in memory now: their RETWs reload them with the underflow handlers.
//
// LCOUNT is 0 while the handler runs: a loop of the interrupted code would otherwise repeat the handler's code that
// reaches its end address (the same function, called from both).

    .equ FRAME_A0, 0
    .equ FRAME_A1, 4
    .equ FRAME_A2, 8
    .equ FRAME_A3, 12
    .equ FRAME_A4, 16                   // a4-a15: 16 to 60
    .equ FRAME_PS, 64
    .equ FRAME_PC, 68
    .equ FRAME_SAR, 72
    .equ FRAME_LBEG, 76
    .equ FRAME_LEND, 80
    .equ FRAME_LCOUNT, 84
    .equ FRAME_BR, 88
    .equ FRAME_SCOMPARE1, 92
    .equ FRAME_FCR, 96
    .equ FRAME_FSR, 100
    .equ FRAME_F0, 104                  // f0-f15: 104 to 164
    .equ FRAME_CAUSE, 168               // EXCCAUSE and EXCVADDR, read before the spill's window exceptions
    .equ FRAME_VADDR, 172
    // the frame, 16-byte aligned, and the interrupted function's caller's base save area above it
    .equ FRAME_SIZE, 192

    .section .text.chipsharp_user_exception, "ax"
    .literal_position
    .global chipsharp_user_exception
    .type chipsharp_user_exception, @function
    .align 4
chipsharp_user_exception:
    // a0 is free (in EXCSAVE1): is it the alloca exception?
    rsr a0, EXCCAUSE
    beqi a0, EXCCAUSE_ALLOCA, chipsharp_alloca

    addi a1, a1, -FRAME_SIZE
    s32i a2, a1, FRAME_A2
    s32i a3, a1, FRAME_A3
    rsr a2, EXCSAVE1
    s32i a2, a1, FRAME_A0
    addi a2, a1, FRAME_SIZE
    s32i a2, a1, FRAME_A1
    // a4-a15 are read, not written, until the windows are spilled: some may still be an older frame's
    s32i a4, a1, FRAME_A4
    s32i a5, a1, FRAME_A4 + 4
    s32i a6, a1, FRAME_A4 + 8
    s32i a7, a1, FRAME_A4 + 12
    s32i a8, a1, FRAME_A4 + 16
    s32i a9, a1, FRAME_A4 + 20
    s32i a10, a1, FRAME_A4 + 24
    s32i a11, a1, FRAME_A4 + 28
    s32i a12, a1, FRAME_A4 + 32
    s32i a13, a1, FRAME_A4 + 36
    s32i a14, a1, FRAME_A4 + 40
    s32i a15, a1, FRAME_A4 + 44
    rsr a2, PS
    s32i a2, a1, FRAME_PS
    rsr a2, EPC1
    s32i a2, a1, FRAME_PC
    rsr a2, SAR
    s32i a2, a1, FRAME_SAR
    rsr a2, LBEG
    s32i a2, a1, FRAME_LBEG
    rsr a2, LEND
    s32i a2, a1, FRAME_LEND
    rsr a2, LCOUNT
    s32i a2, a1, FRAME_LCOUNT
    movi a2, 0
    wsr a2, LCOUNT
    rsr a2, BR
    s32i a2, a1, FRAME_BR
    rsr a2, SCOMPARE1
    s32i a2, a1, FRAME_SCOMPARE1
    rsr a2, EXCCAUSE
    s32i a2, a1, FRAME_CAUSE
    rsr a2, EXCVADDR
    s32i a2, a1, FRAME_VADDR
    rur.fcr a2
    s32i a2, a1, FRAME_FCR
    rur.fsr a2
    s32i a2, a1, FRAME_FSR
    ssi f0, a1, FRAME_F0
    ssi f1, a1, FRAME_F0 + 4
    ssi f2, a1, FRAME_F0 + 8
    ssi f3, a1, FRAME_F0 + 12
    ssi f4, a1, FRAME_F0 + 16
    ssi f5, a1, FRAME_F0 + 20
    ssi f6, a1, FRAME_F0 + 24
    ssi f7, a1, FRAME_F0 + 28
    ssi f8, a1, FRAME_F0 + 32
    ssi f9, a1, FRAME_F0 + 36
    ssi f10, a1, FRAME_F0 + 40
    ssi f11, a1, FRAME_F0 + 44
    ssi f12, a1, FRAME_F0 + 48
    ssi f13, a1, FRAME_F0 + 52
    ssi f14, a1, FRAME_F0 + 56
    ssi f15, a1, FRAME_F0 + 60

    // the windows to memory: EXCM clear, WOE and UM set, the interrupts at most at XCHAL_EXCM_LEVEL (masked as they were
    // with EXCM set), the interrupted stack pointer in a1; EPC1 and PS from the frame afterwards
    rsr a2, PS
    movi a3, PS_INTLEVEL_MASK
    and a2, a2, a3
    bgeui a2, EXCM_LEVEL, 1f
    movi a2, EXCM_LEVEL
1:  movi a3, PS_UM | PS_WOE
    or a2, a2, a3
    wsr a2, PS
    rsync
    addi a1, a1, FRAME_SIZE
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
    addi a1, a1, -FRAME_SIZE

    // the handler: an interrupt at level 1, or an exception with the interrupts it found masked
    l32i a6, a1, FRAME_CAUSE
    bnei a6, EXCCAUSE_LEVEL1_INTERRUPT, chipsharp_exception_entry
    movi a2, PS_UM | PS_WOE | 1
    wsr a2, PS
    rsync
    movi a4, chipsharp_level1_interrupt
    callx4 a4

    // back: PS as it came (EXCM set), then the registers, a1 last
    l32i a2, a1, FRAME_PS
    wsr a2, PS
    rsync
    l32i a2, a1, FRAME_PC
    wsr a2, EPC1
    l32i a2, a1, FRAME_SAR
    wsr a2, SAR
    l32i a2, a1, FRAME_LBEG
    wsr a2, LBEG
    l32i a2, a1, FRAME_LEND
    wsr a2, LEND
    l32i a2, a1, FRAME_LCOUNT
    wsr a2, LCOUNT
    l32i a2, a1, FRAME_BR
    wsr a2, BR
    l32i a2, a1, FRAME_SCOMPARE1
    wsr a2, SCOMPARE1
    l32i a2, a1, FRAME_FCR
    wur.fcr a2
    l32i a2, a1, FRAME_FSR
    wur.fsr a2
    lsi f0, a1, FRAME_F0
    lsi f1, a1, FRAME_F0 + 4
    lsi f2, a1, FRAME_F0 + 8
    lsi f3, a1, FRAME_F0 + 12
    lsi f4, a1, FRAME_F0 + 16
    lsi f5, a1, FRAME_F0 + 20
    lsi f6, a1, FRAME_F0 + 24
    lsi f7, a1, FRAME_F0 + 28
    lsi f8, a1, FRAME_F0 + 32
    lsi f9, a1, FRAME_F0 + 36
    lsi f10, a1, FRAME_F0 + 40
    lsi f11, a1, FRAME_F0 + 44
    lsi f12, a1, FRAME_F0 + 48
    lsi f13, a1, FRAME_F0 + 52
    lsi f14, a1, FRAME_F0 + 56
    lsi f15, a1, FRAME_F0 + 60
    l32i a4, a1, FRAME_A4
    l32i a5, a1, FRAME_A4 + 4
    l32i a6, a1, FRAME_A4 + 8
    l32i a7, a1, FRAME_A4 + 12
    l32i a8, a1, FRAME_A4 + 16
    l32i a9, a1, FRAME_A4 + 20
    l32i a10, a1, FRAME_A4 + 24
    l32i a11, a1, FRAME_A4 + 28
    l32i a12, a1, FRAME_A4 + 32
    l32i a13, a1, FRAME_A4 + 36
    l32i a14, a1, FRAME_A4 + 40
    l32i a15, a1, FRAME_A4 + 44
    l32i a0, a1, FRAME_A0
    l32i a2, a1, FRAME_A2
    l32i a3, a1, FRAME_A3
    l32i a1, a1, FRAME_A1
    rsync
    rfe

    // an exception: chipsharp_exception(EXCCAUSE, EPC1, EXCVADDR), which does not return. The interrupts stay masked
    // as they were (XCHAL_EXCM_LEVEL at least); a6 has EXCCAUSE already
chipsharp_exception_entry:
    l32i a7, a1, FRAME_PC
    l32i a8, a1, FRAME_VADDR
    movi a4, chipsharp_exception
    callx4 a4
3:  j 3b

    // MOVSP's alloca exception (ESP-IDF's _xt_alloca_exc): the caller's window is reloaded with the underflow handler
    // of its call size (in the top two bits of the original a0), PS.OWB first made what that handler's RFWU rotates
    // back to; a0 is in EXCSAVE1
chipsharp_alloca:
    rsr a0, WINDOWBASE          // WINDOWBASE goes to a4: after rotw -1, a0-a3 are scratch
    rotw -1
    rsr a2, PS
    extui a3, a2, PS_OWB_SHIFT, PS_OWB_BITS
    xor a3, a3, a4              // the bits that changed from the old window base to this one
    rsr a4, EXCSAVE1            // the original a0, now a4
    slli a3, a3, PS_OWB_SHIFT
    xor a2, a2, a3              // PS.OWB = this window base
    wsr a2, PS
    rsync
    bbci.l a4, 31, chipsharp_alloca_call4
    rotw -1                     // the original a0 goes to a8
    bbci.l a8, 30, chipsharp_alloca_call8
    rotw -1
    // the underflow handlers are in the vectors, maybe further than J reaches: through a0, which each of them loads
    movi a0, _WindowUnderflow12
    jx a0
chipsharp_alloca_call8:
    movi a0, _WindowUnderflow8
    jx a0
chipsharp_alloca_call4:
    movi a0, _WindowUnderflow4
    jx a0
    .size chipsharp_user_exception, . - chipsharp_user_exception
