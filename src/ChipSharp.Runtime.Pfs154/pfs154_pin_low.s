; ChipSharp runtime for the Padauk PFS154: Pin.Low (see pfs154_pin.s): the pin drives low, which is what Pin.Output does
; (the latch low first, then the pin an output, with interrupts off), so it goes there. PA5 is an open-drain output: low.
;
;   void ChipSharp_Runtime_PinLow(chipsharp_i32 pin) __reentrant

    .module pfs154_pin_low
    .globl _ChipSharp_Runtime_PinLow
    .globl _ChipSharp_Runtime_PinOutput

    .area CODE
_ChipSharp_Runtime_PinLow::
    goto _ChipSharp_Runtime_PinOutput
