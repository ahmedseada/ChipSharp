; ChipSharp runtime for Padauk chips, toolchain "padauk": the unsigned quotient and remainder of 64 bits, C#'s / and %
; of two ulongs (the caller makes sure y is not 0).
;
;   __cs_divu64   __cs_x = __cs_x / __cs_y, and __cs_t the remainder
;   __cs_modu64   __cs_x = __cs_x % __cs_y
;
; Long division, a quotient bit a step: x shifts left into the remainder (t, and p+1 for the bit a remainder of more
; than half of 2^64 carries out), y is taken from it when it goes in, and the quotient's bit comes in at x's bottom,
; where the shift left a 0. y is kept; changes t, A, p and the flags.
;
; Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/: every instruction here is on the
; PDK13, PDK14 and PDK15); the PFS154 datasheet V1.07, 7 (the flags: Z is FLAG's bit 0, C its bit 1, set by a carry
; out of an addition or a borrow of a subtraction; dzsn changes them too, so no carry is kept across it).

    .module padauk_cs_divu64
    .globl __cs_divu64
    .globl __cs_modu64
    .globl __cs_x
    .globl __cs_y
    .globl __cs_t
    .globl p

    .area CODE
__cs_modu64::
    call __cs_divu64
    mov a, __cs_t+0
    mov __cs_x+0, a
    mov a, __cs_t+1
    mov __cs_x+1, a
    mov a, __cs_t+2
    mov __cs_x+2, a
    mov a, __cs_t+3
    mov __cs_x+3, a
    mov a, __cs_t+4
    mov __cs_x+4, a
    mov a, __cs_t+5
    mov __cs_x+5, a
    mov a, __cs_t+6
    mov __cs_x+6, a
    mov a, __cs_t+7
    mov __cs_x+7, a
    ret

__cs_divu64::
    clear __cs_t+0
    clear __cs_t+1
    clear __cs_t+2
    clear __cs_t+3
    clear __cs_t+4
    clear __cs_t+5
    clear __cs_t+6
    clear __cs_t+7
    clear p+1
    mov a, #64
    mov p, a                        ; the bits left
00001$:
    sl __cs_x+0
    slc __cs_x+1
    slc __cs_x+2
    slc __cs_x+3
    slc __cs_x+4
    slc __cs_x+5
    slc __cs_x+6
    slc __cs_x+7
    slc __cs_t+0
    slc __cs_t+1
    slc __cs_t+2
    slc __cs_t+3
    slc __cs_t+4
    slc __cs_t+5
    slc __cs_t+6
    slc __cs_t+7
    slc p+1
    mov a, __cs_y+0
    sub __cs_t+0, a
    mov a, __cs_y+1
    subc __cs_t+1, a
    mov a, __cs_y+2
    subc __cs_t+2, a
    mov a, __cs_y+3
    subc __cs_t+3, a
    mov a, __cs_y+4
    subc __cs_t+4, a
    mov a, __cs_y+5
    subc __cs_t+5, a
    mov a, __cs_y+6
    subc __cs_t+6, a
    mov a, __cs_y+7
    subc __cs_t+7, a
    subc p+1
    t0sn.io 0x00, #1                ; no borrow: y went in, the quotient's bit is 1
    goto 00002$
    inc __cs_x+0
    goto 00003$
00002$:
    ; a borrow: y back, the quotient's bit 0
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
    clear p+1
00003$:
    dzsn p
    goto 00001$
    ret
