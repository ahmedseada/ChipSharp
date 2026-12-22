; ChipSharp runtime for Padauk chips: Pin.Low (see padauk_pin.s): the pin drives low, as Pin.Write low then
; Pin.Output: its output latch (PA, PB) low first, then the pin an output (PAC, PBC), with interrupts off, so it never
; drives high on its way. PA5 is an open-drain output: low.
;
;   void ChipSharp_Runtime_PinLow(chipsharp_i32 pin) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_low
    .globl _ChipSharp_Runtime_PinLow
    .globl _pfs154_pin_of
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinLow::
    mov a, #-5
    call _pfs154_pin_of
    .if PDK_CORE - 13
    cneqsn a, #0
    ret
    .else
    ceqsn a, #0
    goto 13001$
    ret
13001$:
    .endif
    disgint
    .ifdef IO_PB
    t1sn p, #3
    goto 00001$
    mov p, a
    not p
    mov.io a, IO_PB
    and a, p
    mov.io IO_PB, a
    not p
    mov.io a, IO_PBC
    or a, p
    mov.io IO_PBC, a
    goto _chipsharp_pdk14_interrupts_back
00001$:
    .endif
    mov p, a
    not p
    mov.io a, IO_PA
    and a, p
    mov.io IO_PA, a
    not p
    mov.io a, IO_PAC
    or a, p
    mov.io IO_PAC, a
    goto _chipsharp_pdk14_interrupts_back
