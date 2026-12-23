; ChipSharp runtime for Padauk chips, toolchain "padauk": __cs_shl64, __cs_x = __cs_x << A, C#'s << of 64 bits: A is the count, 0 to 63 (the caller
; has masked it, as C# does). One step of the 64 bits for each, a 0 in at the bottom, bit by bit. Changes A, p and the flags.
;
; Sources: free-pdk's instruction sets (https://free-pdk.github.io/instruction-sets/: every instruction here is on the
; PDK13, PDK14 and PDK15); the PFS154 datasheet V1.07, 7 (the flags: Z is FLAG's bit 0, C its bit 1, set by a carry
; out of an addition or a borrow of a subtraction; dzsn changes them too, so no carry is kept across it).

    .module padauk_cs_shl64
    .globl __cs_shl64
    .globl __cs_x
    .globl p

    .area CODE
__cs_shl64::
    mov p, a
    inc p                           ; the steps left, and one: none for a count of 0
00001$:
    dzsn p
    goto 00002$
    ret
00002$:
    sl __cs_x+0
    slc __cs_x+1
    slc __cs_x+2
    slc __cs_x+3
    slc __cs_x+4
    slc __cs_x+5
    slc __cs_x+6
    slc __cs_x+7
    goto 00001$
