@ LDM and STM (32-bit) with their base in the list and writeback (UNPREDICTABLE; kept from Renode: the transfers are
@ made, the base is not written back, then UNDEFINED), and an STM with its base in the list without writeback.
    movw r8, #0x0200
    movt r8, #0x2000
    movw r9, #0xaaaa
    movw r10, #0xbbbb
    movw r11, #0xcccc
    str r9, [r8]
    str r10, [r8, #4]
    str r11, [r8, #8]
    mov r4, r8
    .inst.w 0xe8b40030 @ ldmia.w r4!, {r4, r5}
    mov r4, r8
    .inst.w 0xe8b400c0 @ ldmia.w r4!, {r6, r7}
    mov r7, r8
    .inst.w 0xe8b700c0 @ ldmia.w r7!, {r6, r7}
    add r7, r8, #12
    .inst.w 0xe93700c0 @ ldmdb r7!, {r6, r7}
    movw r5, #0x0300
    movt r5, #0x2000
    movs r4, #0x44
    movs r6, #0x66
    .inst.w 0xe8a50070 @ stmia.w r5!, {r4, r5, r6}
    ldr r9, [r5]
    ldr r10, [r5, #4]
    ldr r11, [r5, #8]
    add r5, r5, #0x20
    .inst.w 0xe9250070 @ stmdb r5!, {r4, r5, r6}
    ldr r9, [r5, #-12]
    ldr r10, [r5, #-8]
    ldr r11, [r5, #-4]
    .inst.w 0xe8850070 @ stmia.w r5, {r4, r5, r6}
    ldr r9, [r5, #4]
