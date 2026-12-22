; ChipSharp runtime for Padauk chips: Pin.Release (see padauk_pin.s): the pin lets go, an input (PAC, PBC) first,
; then its pull-high on (PAPH, PBPH), with interrupts off: what Pin.Input(pin, Pull.Up) does, without its look at the
; pull.
;
;   void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_release
    .globl _ChipSharp_Runtime_PinRelease
    .globl _pfs154_pin_of
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinRelease::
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
    mov.io a, IO_PBC
    and a, p
    mov.io IO_PBC, a
    not p
    mov.io a, IO_PBPH
    or a, p
    mov.io IO_PBPH, a
    goto _chipsharp_pdk14_interrupts_back
00001$:
    .endif
    mov p, a
    not p
    mov.io a, IO_PAC
    and a, p
    mov.io IO_PAC, a
    not p
    mov.io a, IO_PAPH
    or a, p
    mov.io IO_PAPH, a
    goto _chipsharp_pdk14_interrupts_back
