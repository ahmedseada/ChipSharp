; ChipSharp runtime for Padauk chips: Pin.Write (see padauk_pin.s): the pin's output latch high (high not 0) or
; low, with interrupts off.
;
;   void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high) __reentrant
;
; high is the second parameter, SP - 10 to SP - 7; once it is kept on the stack (1 or 0), the pin is 2 bytes further.
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_write
    .globl _ChipSharp_Runtime_PinWrite
    .globl _pfs154_pin_of
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinWrite::
    mov.io a, sp
    add a, #-10
    mov p, a
    idxm a, p
    ceqsn a, #0
    goto 00001$
    inc p
    idxm a, p
    ceqsn a, #0
    goto 00001$
    inc p
    idxm a, p
    ceqsn a, #0
    goto 00001$
    inc p
    idxm a, p
    ceqsn a, #0
00001$:
    mov a, #1
    push af
    mov a, #-7
    call _pfs154_pin_of
    .if PDK_CORE - 13
    cneqsn a, #0
    goto 00009$
    .else
    ceqsn a, #0
    goto 13001$
    goto 00009$
13001$:
    .endif
    .ifdef IO_PB
    t1sn p, #3
    goto 00004$
    mov p, a
    pop af
    disgint
    ceqsn a, #0
    goto 00002$
    not p
    mov.io a, IO_PB
    and a, p
    mov.io IO_PB, a
    goto _chipsharp_pdk14_interrupts_back
00002$:
    mov.io a, IO_PB
    or a, p
    mov.io IO_PB, a
    goto _chipsharp_pdk14_interrupts_back
00004$:
    .endif
    mov p, a
    pop af
    disgint
    ceqsn a, #0
    goto 00005$
    not p
    mov.io a, IO_PA
    and a, p
    mov.io IO_PA, a
    goto _chipsharp_pdk14_interrupts_back
00005$:
    mov.io a, IO_PA
    or a, p
    mov.io IO_PA, a
    goto _chipsharp_pdk14_interrupts_back
00009$:
    pop af
    ret
