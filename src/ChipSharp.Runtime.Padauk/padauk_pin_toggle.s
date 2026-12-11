; ChipSharp runtime for Padauk PDK14 chips: Pin.Toggle (see padauk_pin.s): the pin's output latch the other way, with
; one instruction (xor.io), which changes no other pin.
;
;   void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every PDK14 chip, at
; the addresses of its target file: padauk_io.inc).

    .module padauk_pin_toggle
    .globl _ChipSharp_Runtime_PinToggle
    .globl _pfs154_pin_of
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_PinToggle::
    mov a, #-5
    call _pfs154_pin_of
    cneqsn a, #0
    ret
    t1sn p, #3
    xor.io IO_PA, a
    t0sn p, #3
    xor.io IO_PB, a
    ret
