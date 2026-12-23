; ChipSharp runtime for Padauk chips, toolchain "padauk": __cs_mul64, __cs_x = __cs_x * __cs_y in 64 bits (signed and
; unsigned alike: the low 64 bits do not depend on the signs). Shift and add, the multiplier in x: for each of x's
; bits from bit 0, y is added to t when the bit is 1, then t and x shift right as one 128-bit number, the bit just used
; going out at x's bottom and the product's next bit coming in at x's top. At the end x is the product's low 64 bits,
; and t its high 64 (the unsigned product's). y is kept; changes t, A, p and the flags.
;
; Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/: every instruction here is on the
; PDK13, PDK14 and PDK15); the PFS154 datasheet V1.07, 7 (the flags: Z is FLAG's bit 0, C its bit 1, set by a carry
; out of an addition or a borrow of a subtraction; dzsn changes them too, so no carry is kept across it).

    .module padauk_cs_mul64
    .globl __cs_mul64
    .globl __cs_x
    .globl __cs_y
    .globl __cs_t
    .globl p

    .area CODE
__cs_mul64::
    clear __cs_t+0
    clear __cs_t+1
    clear __cs_t+2
    clear __cs_t+3
    clear __cs_t+4
    clear __cs_t+5
    clear __cs_t+6
    clear __cs_t+7
    mov a, #64
    mov p, a                        ; the bits left
00001$:
    mov a, __cs_x+0
    sr a                            ; the multiplier's next bit, x's bit 0
    t1sn.io 0x00, #1
    goto 00002$                     ; 0: nothing to add, and the carry 0 comes in at the top
    mov a, __cs_y+0
    add __cs_t+0, a
    mov a, __cs_y+1
    addc __cs_t+1, a
    mov a, __cs_y+2
    addc __cs_t+2, a
    mov a, __cs_y+3
    addc __cs_t+3, a
    mov a, __cs_y+4
    addc __cs_t+4, a
    mov a, __cs_y+5
    addc __cs_t+5, a
    mov a, __cs_y+6
    addc __cs_t+6, a
    mov a, __cs_y+7
    addc __cs_t+7, a
00002$:
    ; t, x one to the right: the addition's carry comes in at t's top, t's bit 0 goes into x's top
    src __cs_t+7
    src __cs_t+6
    src __cs_t+5
    src __cs_t+4
    src __cs_t+3
    src __cs_t+2
    src __cs_t+1
    src __cs_t+0
    src __cs_x+7
    src __cs_x+6
    src __cs_x+5
    src __cs_x+4
    src __cs_x+3
    src __cs_x+2
    src __cs_x+1
    src __cs_x+0
    dzsn p
    goto 00001$
    ret
