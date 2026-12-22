; ChipSharp runtime for Padauk chips: Pin.Input (see padauk_pin.s): the pin an input (PAC, PBC) with no pull-high
; (PAPH, PBPH), with interrupts off: it floats until something drives it. Pin.Input(pin, Pull.Up) is
; padauk_pin_input_pull.s.
;
;   void ChipSharp_Runtime_PinInput(chipsharp_i32 pin) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_input
    .globl _ChipSharp_Runtime_PinInput
    .globl _pfs154_pin_of
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinInput::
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
    mov.io a, IO_PBPH
    and a, p
    mov.io IO_PBPH, a
    goto _chipsharp_pdk14_interrupts_back
00001$:
    .endif
    mov p, a
    not p
    mov.io a, IO_PAC
    and a, p
    mov.io IO_PAC, a
    mov.io a, IO_PAPH
    and a, p
    mov.io IO_PAPH, a
    goto _chipsharp_pdk14_interrupts_back
