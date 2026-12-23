; ChipSharp runtime for Padauk chips, toolchain "padauk": the unsigned quotient and remainder of 8 bits, C#'s / and %
; of two bytes (the caller makes sure y is not 0).
;
;   __cs_divu8   __cs_x = __cs_x / __cs_y, and __cs_t the remainder
;   __cs_modu8   __cs_x = __cs_x % __cs_y
;
; Long division, a quotient bit a step: x shifts left into the remainder (t, and p+1 for the bit a remainder of more
; than half of 2^8 carries out), y is taken from it when it goes in, and the quotient's bit comes in at x's bottom,
; where the shift left a 0. y is kept; changes t, A, p and the flags.
;
; Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/: every instruction here is on the
; PDK13, PDK14 and PDK15); the PFS154 datasheet V1.07, 7 (the flags: Z is FLAG's bit 0, C its bit 1, set by a carry
; out of an addition or a borrow of a subtraction; dzsn changes them too, so no carry is kept across it).

    .module padauk_cs_divu8
    .globl __cs_divu8
    .globl __cs_modu8
    .globl __cs_x
    .globl __cs_y
    .globl __cs_t
    .globl p

    .area CODE
__cs_modu8::
    call __cs_divu8
    mov a, __cs_t+0
    mov __cs_x+0, a
    ret

__cs_divu8::
    clear __cs_t+0
    clear p+1
    mov a, #8
    mov p, a                        ; the bits left
00001$:
    sl __cs_x+0
    slc __cs_t+0
    slc p+1
    mov a, __cs_y+0
    sub __cs_t+0, a
    subc p+1
    t0sn.io 0x00, #1                ; no borrow: y went in, the quotient's bit is 1
    goto 00002$
    inc __cs_x+0
    goto 00003$
00002$:
    ; a borrow: y back, the quotient's bit 0
    mov a, __cs_y+0
    add __cs_t+0, a
    clear p+1
00003$:
    dzsn p
    goto 00001$
    ret
