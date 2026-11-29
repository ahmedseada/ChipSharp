; ChipSharp runtime for the Padauk PFS154: Pin.Release (see pfs154_pin.s): the pin lets go, an input (PAC, PBC) first,
; then its pull-high on (PAPH, PBPH), with interrupts off: what Pin.Input(pin, Pull.Up) does, without its look at the
; pull.
;
;   void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin) __reentrant

    .module pfs154_pin_release
    .globl _ChipSharp_Runtime_PinRelease
    .globl _pfs154_pin_of
    .globl _chipsharp_pdk14_interrupts_back

    pac = 0x11
    paph = 0x12
    pbc = 0x15
    pbph = 0x16

    .area CODE
_ChipSharp_Runtime_PinRelease::
    mov a, #-5
    call _pfs154_pin_of
    cneqsn a, #0
    ret
    disgint
    t1sn p, #3
    goto 00001$
    mov p, a
    not p
    mov.io a, pbc
    and a, p
    mov.io pbc, a
    not p
    mov.io a, pbph
    or a, p
    mov.io pbph, a
    goto _chipsharp_pdk14_interrupts_back
00001$:
    mov p, a
    not p
    mov.io a, pac
    and a, p
    mov.io pac, a
    not p
    mov.io a, paph
    or a, p
    mov.io paph, a
    goto _chipsharp_pdk14_interrupts_back
