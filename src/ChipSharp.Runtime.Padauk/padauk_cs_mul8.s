; ChipSharp runtime for Padauk chips, toolchain "padauk": __cs_mul8, __cs_x = __cs_x * __cs_y in 8 bits (C#'s byte and
; sbyte products alike: the low 8 bits do not depend on the signs). Shift and add, the product in A: for each of y's
; bits from bit 0 (shifted out of y), x at its place is added when the bit is 1, and x doubles. Changes y, A, p and the
; flags.
;
; Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/: every instruction here is on the
; PDK13, PDK14 and PDK15); the PFS154 datasheet V1.07, 7 (the flags: Z is FLAG's bit 0, C its bit 1, set by a carry
; out of an addition or a borrow of a subtraction; dzsn changes them too, so no carry is kept across it).

    .module padauk_cs_mul8
    .globl __cs_mul8
    .globl __cs_x
    .globl __cs_y
    .globl p

    .area CODE
__cs_mul8::
    mov a, #8
    mov p, a                        ; the bits left
    mov a, #0                       ; the product
00001$:
    sr __cs_y+0                     ; the multiplier's next bit, from bit 0
    t0sn.io 0x00, #1
    add a, __cs_x+0                 ; 1: the multiplicand, at its place, into the product
    sl __cs_x+0                     ; the multiplicand times 2, for the next bit
    dzsn p
    goto 00001$
    mov __cs_x+0, a
    ret
