; ChipSharp runtime for Padauk chips: Pin.Toggle (see padauk_pin.s): the pin's output latch the other way, with
; one instruction (xor.io), which changes no other pin.
;
; On the PDK15 (the PFS173) the port is read, changed and written with interrupts off instead, as Pin.Write does: free-pdk's
; PDK15 instruction set marks xor io, a as not there on the PFS173 and the PFS123, while the PFS173's datasheet lists it
; (V1.05, 7.4: "xor pa, a"). Until a real PFS173 says which, the PDK15 takes the form every chip has: 8 words more, and
; a toggle that a handler cannot come between. The read is of the pins' levels, as xor.io's is (padauk_pin.s).
;
;   void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6.11-6.16 (PA, PAC, PAPH, PB, PBC, PBPH) (the same layouts on every Padauk chip, at
; the addresses of its target file: padauk_io.inc); free-pdk's https://free-pdk.github.io/instruction-sets/PDK15
; (XOR IO, A on the PFS173: "-"); PFS173 datasheet V1.05, 7.4.

    .module padauk_pin_toggle
    .globl _ChipSharp_Runtime_PinToggle
    .globl _pfs154_pin_of
    .include "padauk_io.inc"
    .if PDK_CORE - 15
    .else
    .globl _chipsharp_pdk14_interrupts_back
    .endif

    .area CODE
_ChipSharp_Runtime_PinToggle::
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
    .if PDK_CORE - 15
    .ifdef IO_PB
    t1sn p, #3
    xor.io IO_PA, a
    t0sn p, #3
    xor.io IO_PB, a
    .else
    xor.io IO_PA, a
    .endif
    ret
    .else
    disgint
    .ifdef IO_PB
    t1sn p, #3
    goto 15001$
    mov p, a
    mov.io a, IO_PB
    xor a, p
    mov.io IO_PB, a
    goto _chipsharp_pdk14_interrupts_back
15001$:
    .endif
    mov p, a
    mov.io a, IO_PA
    xor a, p
    mov.io IO_PA, a
    goto _chipsharp_pdk14_interrupts_back
    .endif
