; ChipSharp runtime for Padauk chips: Pin.Input(pin, pull) (see padauk_pin.s): the pin an input with no pull (pull
; 0: padauk_pin_input.s) or with its pull-high on (1: PAPH or PBPH, the pin's bit set), with interrupts off. The runtime
; has pull-highs only (PAPH, PBPH), so any other pull leaves the pin with none, as Pin ignores a pin the chip does not
; have (chipsharp check refuses Pull.Down on a target whose "pullDown" is false).
;
;   void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull) __reentrant
;
; pull is the second parameter, SP - 10 to SP - 7, low byte first; a Pull is 0 to 2, so its low byte says. Its code is
; a file of its own: a program that never asks for a pull has none of it.
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_input_pull
    .globl _ChipSharp_Runtime_PinInputPull
    .globl _ChipSharp_Runtime_PinInput
    .globl _pfs154_pin_of
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinInputPull::
    mov.io a, sp
    add a, #-10
    mov p, a
    idxm a, p
    .if PDK_CORE - 13
    cneqsn a, #0
    goto _ChipSharp_Runtime_PinInput
    .else
    ceqsn a, #0
    goto 13001$
    goto _ChipSharp_Runtime_PinInput
13001$:
    .endif
    ceqsn a, #1
    goto _ChipSharp_Runtime_PinInput
    mov.io a, sp
    add a, #-9
    mov p, a
    idxm a, p
    ceqsn a, #0
    goto _ChipSharp_Runtime_PinInput
    mov a, #-5
    call _pfs154_pin_of
    .if PDK_CORE - 13
    cneqsn a, #0
    ret
    .else
    ceqsn a, #0
    goto 13002$
    ret
13002$:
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
