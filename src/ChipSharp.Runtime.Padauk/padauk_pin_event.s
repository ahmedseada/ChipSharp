; ChipSharp runtime for Padauk chips: the pin event (Pin.Watch, WatchRising, WatchFalling, Unwatch) of the
; program's [Interrupt(Event.Pin)] method, its entry chipsharp_isr_irq0 (the target's "interrupts.pin.irq": PA0's
; request bit). A Padauk chip has an interrupt on two pins, PA0 (INTRQ bit 0) and PB0 (bit 1), each for the edges INTEGS
; gives it (both, rising, falling), which the chip itself picks: those two pins are all the pin event watches
; (chipsharp check holds a pin given as a constant to "pinFunctions.pinEvent"; any other pin of the chip stops the
; program, a number no pin has is ignored). One method handles both: it runs once for an interrupt, whichever of the
; watched pins asked. A chip without port B (the PMS150C: no "interruptSources.pb0", so no INT_PB0) has PA0's alone,
; and the PB0 parts are left out (.ifdef INT_PB0).
;
;   ChipSharp_Runtime_PinWatch, ...Rising, ...Falling, PinUnwatch   the pin's edges watched from now on (Unwatch:
;                                     none); changes from before are forgotten (its request bit cleared)
;
; and in the interrupt handler (INTSRC), for PA0's request with its enable bit on, or PB0's: the requests of the watched
; pins clear, then the method runs. INTEGS is write-only, so the edges of both pins are kept (pin_edges: RAM, 1 byte),
; T16's bit (falling, which chipsharp_chip_init sets: the clock's rounds) written with them. The functions' parameter is
; on the stack (pdk14_runtime.h), copied with interrupts off.
;
; Sources: PFS154 datasheet V1.07, 5.7 (the interrupt controller), 6.4 and 6.5 (INTEN, INTRQ: PA0's and PB0's bits), 6.8
; (INTEGS) (the same layouts on every Padauk chip, at the addresses of its target file: padauk_io.inc; the PMS150C's
; INTEGS has PA0's bits 1-0 and T16's bit 4, bits 3-2 reserved, which stay 0: PMS150C datasheet V1.13, 6.8). On a chip with
; ROP, PA0 and PB0 have the interrupts while ROP bits 0 and 1 are 0, as the start-up writes them (free-pdk's
; device/periph/rop.h).

    .module padauk_pin_event
    .globl _ChipSharp_Runtime_PinWatch
    .globl _ChipSharp_Runtime_PinWatchRising
    .globl _ChipSharp_Runtime_PinWatchFalling
    .globl _ChipSharp_Runtime_PinUnwatch
    .globl _chipsharp_isr_irq0
    .globl _chipsharp_pdk14_arguments
    .globl _chipsharp_pdk14_argument_1
    .globl _chipsharp_pdk14_interrupts_back
    .globl _chipsharp_halt_failure
    .include "padauk_io.inc"

    .area DATA
pin_edges:
    .ds 1

    .area INTSRC (CODE)
    .ifdef INT_PB0
    t0sn.io IO_INTEN, #INT_PA0
    t1sn.io IO_INTRQ, #INT_PA0
    goto 00001$
    goto 00002$
00001$:
    t0sn.io IO_INTEN, #INT_PB0
    t1sn.io IO_INTRQ, #INT_PB0
    goto 00003$
00002$:
    t0sn.io IO_INTEN, #INT_PA0
    set0.io IO_INTRQ, #INT_PA0
    t0sn.io IO_INTEN, #INT_PB0
    set0.io IO_INTRQ, #INT_PB0
    call _chipsharp_isr_irq0
00003$:
    .else
    ; PA0 alone (a chip without port B): its request, with its enable bit on
    t0sn.io IO_INTEN, #INT_PA0
    t1sn.io IO_INTRQ, #INT_PA0
    goto 00003$
    set0.io IO_INTRQ, #INT_PA0
    call _chipsharp_isr_irq0
00003$:
    .endif

    .area CODE
_ChipSharp_Runtime_PinWatch::
    disgint
    call _chipsharp_pdk14_argument_1
    mov a, #0
    goto watch
_ChipSharp_Runtime_PinWatchRising::
    disgint
    call _chipsharp_pdk14_argument_1
    mov a, #1
    goto watch
_ChipSharp_Runtime_PinWatchFalling::
    disgint
    call _chipsharp_pdk14_argument_1
    mov a, #2
    goto watch
_ChipSharp_Runtime_PinUnwatch::
    disgint
    call _chipsharp_pdk14_argument_1
    mov a, #3
; A: the edges, as INTEGS has them (0 both, 1 rising, 2 falling), or 3: none; the pin in the arguments' bytes 0-3
watch:
    mov p, a
    mov a, _chipsharp_pdk14_arguments+1
    or a, _chipsharp_pdk14_arguments+2
    or a, _chipsharp_pdk14_arguments+3
    ceqsn a, #0
    goto 00019$
    mov a, _chipsharp_pdk14_arguments+0
    ceqsn a, #0
    goto 00011$
    ; PA0: INTEGS bits 0-1, INTRQ and INTEN bit 0
    set0.io IO_INTEN, #INT_PA0
    mov a, p
    .if PDK_CORE - 13
    cneqsn a, #3
    goto 00019$
    .else
    ceqsn a, #3
    goto 13001$
    goto 00019$
13001$:
    .endif
    mov a, pin_edges
    and a, #0xfc
    or a, p
    mov pin_edges, a
    or a, #0x10
    mov.io IO_INTEGS, a
    set0.io IO_INTRQ, #INT_PA0
    set1.io IO_INTEN, #INT_PA0
    goto 00019$
00011$:
    .ifdef INT_PB0
    ceqsn a, #8
    goto 00012$
    ; PB0: INTEGS bits 2-3, INTRQ and INTEN bit 1
    set0.io IO_INTEN, #INT_PB0
    mov a, p
    .if PDK_CORE - 13
    cneqsn a, #3
    goto 00019$
    .else
    ceqsn a, #3
    goto 13002$
    goto 00019$
13002$:
    .endif
    sl p
    sl p
    mov a, pin_edges
    and a, #0xf3
    or a, p
    mov pin_edges, a
    or a, #0x10
    mov.io IO_INTEGS, a
    set0.io IO_INTRQ, #INT_PB0
    set1.io IO_INTEN, #INT_PB0
    goto 00019$
    .endif
    ; another number: 1, 2 and 16 and up (8 and up without port B) are no pin, ignored; the others are pins the event
    ; cannot watch
00012$:
    ceqsn a, #1
    goto 00013$
    goto 00019$
00013$:
    ceqsn a, #2
    goto 00014$
    goto 00019$
00014$:
    .ifdef IO_PB
    sub a, #16
    .else
    sub a, #8
    .endif
    t1sn.io 0x00, #1
    goto 00019$
    ; System.ArgumentException: Pin {0} cannot be watched: the chip's pin event watches pin 0 (PA0) and pin 8
    ; (PB0), the two pins with an interrupt.
    goto _chipsharp_halt_failure
00019$:
    goto _chipsharp_pdk14_interrupts_back
