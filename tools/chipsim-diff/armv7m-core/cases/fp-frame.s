@ m4f only
@ steps 160
@ The FP frame's reserved word (after the FPSCR): an SVC with CONTROL.FPCA set, first with FPCCR.LSPEN clear (the FP
@ registers stacked at once), then set (stacked by the handler's first FP instruction); the frame read back after each.
    movw r0, #0xed88
    movt r0, #0xe000
    mov r1, #0xf00000
    str r1, [r0]
    dsb
    isb
    movw r0, #0xef34
    movt r0, #0xe000
    mov r1, #0x80000000
    str r1, [r0]
    movw r2, #0x1234
    vmov s0, r2
    vmsr fpscr, r2
    mov r6, sp
    svc #1
    ldr r3, [r6, #-4]
    ldr r4, [r6, #-8]
    ldr r5, [r6, #-12]
    mov r1, #0xc0000000
    str r1, [r0]
    vmov s0, r2
    svc #2
    ldr r3, [r6, #-4]
    ldr r4, [r6, #-8]
    ldr r5, [r6, #-12]
