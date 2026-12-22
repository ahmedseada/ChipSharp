; ChipSharp runtime for Padauk chips: Pin.Read (see padauk_pin.s): 1 when the pin is high, else 0 (the port's data
; register reads the pins' levels), a C# int: SDCC returns its 4 bytes at the address the caller pushes last, SP - 4.
;
;   chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_read
    .globl _ChipSharp_Runtime_PinRead
    .globl _pfs154_pin_of
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinRead::
    mov a, #-7
    call _pfs154_pin_of
    .if PDK_CORE - 13
    cneqsn a, #0
    goto 00003$
    .else
    ceqsn a, #0
    goto 13001$
    goto 00003$
13001$:
    .endif
    .ifdef IO_PB
    t1sn p, #3
    goto 00001$
    mov p, a
    mov.io a, IO_PB
    goto 00002$
00001$:
    .endif
    mov p, a
    mov.io a, IO_PA
00002$:
    and a, p
    ceqsn a, #0
    mov a, #1
00003$:
    push af
    mov.io a, sp
    add a, #-6
    mov p, a
    idxm a, p
    mov p, a
    pop af
    idxm p, a
    inc p
    mov a, #0
    idxm p, a
    inc p
    idxm p, a
    inc p
    idxm p, a
    ret
