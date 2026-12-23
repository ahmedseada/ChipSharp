; ChipSharp runtime for Padauk chips, toolchain "padauk": the signed quotient and remainder of 32 bits, C#'s / and % of
; two ints, as .NET gives them: the quotient rounded toward zero, the remainder with the dividend's sign (the caller
; makes sure y is not 0, and not -1 when x is the smallest value).
;
;   __cs_divs32   __cs_x = __cs_x / __cs_y
;   __cs_mods32   __cs_x = __cs_x % __cs_y
;
; The magnitudes' quotient or remainder (padauk_cs_divu32.s), negated when the signs differ (the quotient) or the
; dividend is negative (the remainder); the sign waits on the stack meanwhile. A magnitude is 0 - the number, unsigned,
; so the smallest value's is 2^31. Changes y (its magnitude), t, A, p and the flags.
;
; Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/: every instruction here is on the
; PDK13, PDK14 and PDK15); the PFS154 datasheet V1.07, 7 (the flags: Z is FLAG's bit 0, C its bit 1, set by a carry
; out of an addition or a borrow of a subtraction; dzsn changes them too, so no carry is kept across it).

    .module padauk_cs_divs32
    .globl __cs_divs32
    .globl __cs_mods32
    .globl __cs_divu32
    .globl __cs_modu32
    .globl __cs_x
    .globl __cs_y

    .area CODE
__cs_divs32::
    mov a, __cs_x+3
    xor a, __cs_y+3             ; bit 7: the quotient's sign
    push af
    call magnitudes
    call __cs_divu32
    goto signed
__cs_mods32::
    mov a, __cs_x+3             ; bit 7: the remainder's sign, the dividend's
    push af
    call magnitudes
    call __cs_modu32
signed:
    pop af
    sl a
    t1sn.io 0x00, #1                ; negative: x = -x
    ret
negate:
    not __cs_x+0
    not __cs_x+1
    not __cs_x+2
    not __cs_x+3
    inc __cs_x+0
    addc __cs_x+1
    addc __cs_x+2
    addc __cs_x+3
    ret

; x and y, their magnitudes.
magnitudes:
    mov a, __cs_x+3
    sl a
    t0sn.io 0x00, #1
    call negate
    mov a, __cs_y+3
    sl a
    t1sn.io 0x00, #1
    ret
    not __cs_y+0
    not __cs_y+1
    not __cs_y+2
    not __cs_y+3
    inc __cs_y+0
    addc __cs_y+1
    addc __cs_y+2
    addc __cs_y+3
    ret
