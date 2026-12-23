// ChipSharp runtime for ARMv6-M chips (Cortex-M0 and M0+): memory copied and filled, which LLVM calls for structs and arrays
// and the frontend for spans.
//
//   memcpy, __aeabi_memcpy, 4, 8     (to, from, count): the two do not overlap
//   memmove, __aeabi_memmove, 4, 8   (to, from, count): they may
//   memset                           (to, value, count)
//   __aeabi_memset, 4, 8             (to, count, value): the RTABI's order
//   __aeabi_memclr, 4, 8             (to, count): zeros
//
// By words (LDM and STM, four at a time) where both addresses are as far from a multiple of 4 as each other, after the bytes
// up to one; by bytes where they are not, as the core faults on a word at an address that is no multiple of 4. Up to 7 bytes
// are a jump into a row of single copies: most copies are that small. In assembly for these: clang's Thumb-1 code of the same
// took 44 cycles for 4 bytes, which take 23 here, and has no LDM of four words.
//
// Memory only: nothing here may be used on a peripheral's registers or FIFO, whose width and order matter. The drivers there
// have loops of their own (the USB's DPRAM in chipsharp_rp2_usb.c, the flash's in rp2040_storage.c).

    .syntax unified
    .cpu cortex-m0plus
    .thumb

    .macro function name
    .global \name
    .type \name, %function
    .thumb_func
\name:
    .endm

// ---- memcpy ----------------------------------------------------------------------------------------------------------
//
// 0 to 7 bytes go from the last to the first, 8 or more from the first on: memmove below counts on both.

    .section .text.memcpy, "ax", %progbits
    .p2align 2
    function memcpy
    function __aeabi_memcpy
    function __aeabi_memcpy4
    function __aeabi_memcpy8
    cmp r2, #8
    bhs 1f
    movs r3, #7               // past the copies of the bytes there are not, 4 bytes of code each
    subs r3, r2
    lsls r3, #2
    add pc, r3                // PC reads as the address 4 further: the first copy below
    nop
    .irp at, 6, 5, 4, 3, 2, 1, 0
    ldrb r3, [r1, #\at]
    strb r3, [r0, #\at]
    .endr
    bx lr

1:  mov ip, r0                // what memcpy returns
    movs r3, r0
    eors r3, r1
    lsls r3, #30
    beq 3f

    // by bytes, four at a time
    subs r2, #4
2:  .irp at, 0, 1, 2, 3
    ldrb r3, [r1, #\at]
    strb r3, [r0, #\at]
    .endr
    adds r1, #4
    adds r0, #4
    subs r2, #4
    bhs 2b
    lsls r2, #31              // the 0 to 3 left: C, two or three; N, an odd one
    bcc 9f
    ldrb r3, [r1]
    strb r3, [r0]
    ldrb r3, [r1, #1]
    strb r3, [r0, #1]
    bmi 8f
    mov r0, ip
    bx lr

    // the bytes up to a multiple of 4: one, then two
3:  lsls r3, r0, #30
    beq 5f
    lsls r3, r0, #31
    beq 4f
    ldrb r3, [r1]
    strb r3, [r0]
    adds r1, #1
    adds r0, #1
    subs r2, #1
    lsls r3, r0, #30
    beq 5f
4:  ldrh r3, [r1]
    strh r3, [r0]
    adds r1, #2
    adds r0, #2
    subs r2, #2

    // four words at a time
5:  subs r2, #16
    blo 7f
    push {r4, r5, r6}
6:  ldmia r1!, {r3, r4, r5, r6}
    stmia r0!, {r3, r4, r5, r6}
    subs r2, #16
    bhs 6b
    pop {r4, r5, r6}

    // the 0 to 15 left, the low bits of r2: no LDM, STM, load or store below changes the flags
7:  lsls r2, #29              // C, 8 of them; N, 4
    bcc 71f
    ldmia r1!, {r3}
    stmia r0!, {r3}
    ldmia r1!, {r3}
    stmia r0!, {r3}
71: bpl 72f
    ldmia r1!, {r3}
    stmia r0!, {r3}
72: lsls r2, #2               // C, 2 of them; N, 1
    bcc 9f
    ldrh r3, [r1]
    strh r3, [r0]
    bpl 10f
8:  ldrb r3, [r1, #2]
    strb r3, [r0, #2]
    mov r0, ip
    bx lr
9:  bpl 10f
    ldrb r3, [r1]
    strb r3, [r0]
10: mov r0, ip
    bx lr
    .size memcpy, . - memcpy
    .size __aeabi_memcpy, . - __aeabi_memcpy
    .size __aeabi_memcpy4, . - __aeabi_memcpy4
    .size __aeabi_memcpy8, . - __aeabi_memcpy8

// ---- memmove ---------------------------------------------------------------------------------------------------------

    .section .text.memmove, "ax", %progbits
    .p2align 2
    function memmove
    function __aeabi_memmove
    function __aeabi_memmove4
    function __aeabi_memmove8
    subs r3, r0, r1
    cmp r3, r2
    blo 2f                    // the target starts inside the source: from the end back

    // the target is before the source, or the two are apart: from the start on
    cmp r2, #8
    bhs 1f
    mov ip, r0
    movs r3, #7               // as memcpy's row, but from the first byte on: both addresses back by the bytes there are not
    subs r3, r2
    subs r0, r3
    subs r1, r3
    lsls r3, #2
    add pc, r3
    nop
    .irp at, 0, 1, 2, 3, 4, 5, 6
    ldrb r3, [r1, #\at]
    strb r3, [r0, #\at]
    .endr
    mov r0, ip
    bx lr

1:  ldr r3, =memcpy           // 8 or more from the first on, or up to 7 from the last back
    bx r3

2:  cmp r2, #8
    blo 1b
    push {r4, r5, r6, r7}
    movs r3, r0
    eors r3, r1
    lsls r3, #30
    bne 7f

    // the bytes down to a multiple of 4
3:  adds r3, r0, r2
    lsls r3, #30
    beq 4f
    subs r2, #1
    ldrb r3, [r1, r2]
    strb r3, [r0, r2]
    b 3b

    // four words at a time, then one
4:  subs r2, #16
    blo 6f
5:  adds r7, r1, r2
    ldmia r7!, {r3, r4, r5, r6}
    adds r7, r0, r2
    stmia r7!, {r3, r4, r5, r6}
    subs r2, #16
    bhs 5b
6:  adds r2, #12              // the 0 to 15 left, less 4
    bmi 62f
61: ldr r3, [r1, r2]
    str r3, [r0, r2]
    subs r2, #4
    bpl 61b
62: adds r2, #4               // the 0 to 3 left
    pop {r4, r5, r6, r7}
    b 1b

    // by bytes, four at a time
7:  adds r4, r1, r2
    adds r5, r0, r2
    subs r2, #4
8:  subs r4, #4
    subs r5, #4
    .irp at, 3, 2, 1, 0
    ldrb r3, [r4, #\at]
    strb r3, [r5, #\at]
    .endr
    subs r2, #4
    bpl 8b
    b 62b
    .size memmove, . - memmove
    .size __aeabi_memmove, . - __aeabi_memmove
    .size __aeabi_memmove4, . - __aeabi_memmove4
    .size __aeabi_memmove8, . - __aeabi_memmove8
    .ltorg

// ---- memset ----------------------------------------------------------------------------------------------------------

    .section .text.memset, "ax", %progbits
    .p2align 2
    function __aeabi_memclr
    function __aeabi_memclr4
    function __aeabi_memclr8
    movs r2, #0
    b 1f
    .size __aeabi_memclr, . - __aeabi_memclr
    .size __aeabi_memclr4, . - __aeabi_memclr4
    .size __aeabi_memclr8, . - __aeabi_memclr8
    function memset
    movs r3, r2
    movs r2, r1
    movs r1, r3
    function __aeabi_memset
    function __aeabi_memset4
    function __aeabi_memset8
1:  cmp r1, #8
    bhs 2f
    movs r3, #7
    subs r3, r1
    lsls r3, #1               // 2 bytes of code each
    add pc, r3
    nop
    .irp at, 6, 5, 4, 3, 2, 1, 0
    strb r2, [r0, #\at]
    .endr
    bx lr

2:  mov ip, r0
    uxtb r2, r2               // the byte in all four of the word
    lsls r3, r2, #8
    orrs r2, r3
    lsls r3, r2, #16
    orrs r2, r3
    lsls r3, r0, #30          // the bytes up to a multiple of 4: one, then two
    beq 4f
    lsls r3, r0, #31
    beq 3f
    strb r2, [r0]
    adds r0, #1
    subs r1, #1
    lsls r3, r0, #30
    beq 4f
3:  strh r2, [r0]
    adds r0, #2
    subs r1, #2
4:  movs r3, r2
    subs r1, #16
    blo 6f
    push {r4, r5}
    movs r4, r2
    movs r5, r2
5:  stmia r0!, {r2, r3, r4, r5}
    subs r1, #16
    bhs 5b
    pop {r4, r5}
6:  lsls r1, #29              // the 0 to 15 left, as in memcpy
    bcc 61f
    stmia r0!, {r2, r3}
61: bpl 62f
    stmia r0!, {r2}
62: lsls r1, #2
    bcc 7f
    strh r2, [r0]
    bpl 8f
    strb r2, [r0, #2]
    mov r0, ip
    bx lr
7:  bpl 8f
    strb r2, [r0]
8:  mov r0, ip
    bx lr
    .size memset, . - memset
    .size __aeabi_memset, . - __aeabi_memset
    .size __aeabi_memset4, . - __aeabi_memset4
    .size __aeabi_memset8, . - __aeabi_memset8
