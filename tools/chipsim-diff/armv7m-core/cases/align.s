@ Alignment: each access that must be aligned, on an unaligned SRAM address (the fault handler steps past a fault); then
@ an unaligned LDR and STR with CCR.UNALIGN_TRP set.
    movw r4, #0x0101
    movt r4, #0x2000
    movw r5, #0x0202
    movt r5, #0x2000
    ldm r4, {r0, r1}
    stm r4, {r0, r1}
    ldmdb r5, {r0, r1}
    stmdb r5!, {r0, r1}
    ldrd r0, r1, [r4]
    strd r0, r1, [r5, #8]
    ldrex r0, [r4]
    strex r1, r0, [r4]
    ldrexh r0, [r4]
    strexh r1, r0, [r4]
    ldrexb r0, [r4]
    ldr r0, [r4]
    ldrh r1, [r4]
    str r0, [r5]
    movw r6, #0xed14
    movt r6, #0xe000
    movs r7, #8
    str r7, [r6]
    ldr r0, [r4]
    ldrh r1, [r4]
    str r0, [r5]
    strh r0, [r4, #2]
    ldrb r2, [r4]
    tbh [r4, r7, lsl #1]
    nop
    nop
    mov r8, sp
    subs r3, r4, #1
    mov sp, r5
    push {r0, r1}
    pop {r2, r3}
    mov sp, r8
