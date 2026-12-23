; ChipSharp runtime for Padauk chips, toolchain "padauk": their start and their stop, linked whole (they take the place
; of the PDK14 runtime's empty ones). padauk_startup.c's three functions, in assembly (ChipSharp's own toolchain compiles
; no C), the same instructions in the same order; what differs between the chips is padauk_start.inc's, written for
; the target, and whether the chip has port B (padauk_io.inc's IO_PB: not on the PMS150C).
;
;   chipsharp_pdk14_reset_init   what pdk14_startup.s calls first after reset, before RAM is cleared, as SDCC's start-up
;                                calls __sdcc_external_startup, interrupts off; as easypdkprog (the Easy PDK programmer's
;                                tool) needs it, and before anything else: on a chip with the factory's trim of the IHRC
;                                (the flash chips: "padauk.factoryIhrcTrim", a ret k that easypdkprog never erases) that
;                                trim into IHRCR, then the system clock CLKMD gives (the IHRC and ILRC on, the watchdog
;                                off, which is on after reset), then at once the ten words of easypdkprog's calibration
;                                marker (Free-PDK's EASY_PDK_CALIBRATE_IHRC: and a, #k for 'R', 'C', 1, the system clock in
;                                hertz, 5000 mV and IHRCR's address), which it finds in the image and replaces, when it
;                                writes the program, with the IHRCR that makes the system clock exact; without that (in a
;                                simulator, or written with --nocalibrate) they are ANDs that change nothing but A. Then,
;                                on a chip with ROP (the code options), what "padauk.rop" gives, after the marker, which
;                                easypdkprog wants at once after the clock
;   chipsharp_chip_init          T16 counting microseconds for the delays, the clock and the timer event: the IHRC / 16,
;                                its interrupt when bit 15 falls, as it goes round; every pin's digital input on (PADIER as
;                                the target's "padauk.padier" says, PBDIER), so that Pin.Read reads it and its change can
;                                wake the chip; no interrupt request left
;   chipsharp_before_halt        what the program's stop does first: no pin's change wakes the chip any more (PADIER,
;                                PBDIER off), so that stopsys stops it for good
;
; Sources: padauk_startup.c (its steps); PFS154 datasheet V1.07: 5.4.3 (Table 3, CLKMD for each system clock), 6.3
; (CLKMD), 6.6 (T16M: bits 7-5 the clock, 100 the IHRC; bits 4-3 the divider, 10 /16; bits 2-0 the interrupt's bit, 111
; bit 15: 0x97), 6.8 (INTEGS: bit 4, T16's falling edge: 0x10), 6.9 and 6.10 (PADIER, PBDIER), the same on every Padauk
; chip (each chip's registers header, chips/<chip>.json); the trim word and IHRCR from free-pdk's pdk-includes,
; device/pfs154.h. ROP: free-pdk's device/periph/rop.h and its tutorial, "Code Options".

    .module padauk_chip_init
    .globl _chipsharp_pdk14_reset_init
    .globl _chipsharp_chip_init
    .globl _chipsharp_before_halt
    .include "padauk_io.inc"
    .include "padauk_start.inc"

    .area CODE
_chipsharp_pdk14_reset_init::
    .ifdef PADAUK_FACTORY_TRIM
    call PADAUK_FACTORY_TRIM        ; the factory's trim, a ret k: its word
    mov.io IO_IHRCR, a
    .endif
    mov a, #PADAUK_CLKMD
    mov.io IO_CLKMD, a
    and a, #PADAUK_IHRC_MARK_0      ; easypdkprog's marker: ten words, at once after the clock
    and a, #PADAUK_IHRC_MARK_1
    and a, #PADAUK_IHRC_MARK_2
    and a, #PADAUK_IHRC_MARK_3
    and a, #PADAUK_IHRC_MARK_4
    and a, #PADAUK_IHRC_MARK_5
    and a, #PADAUK_IHRC_MARK_6
    and a, #PADAUK_IHRC_MARK_7
    and a, #PADAUK_IHRC_MARK_8
    and a, #PADAUK_IHRC_MARK_9
    .ifdef PADAUK_ROP
    mov a, #PADAUK_ROP
    mov.io IO_ROP, a
    .endif
    ret

_chipsharp_chip_init::
    mov a, #0x97                    ; T16M: the IHRC / 16, the interrupt when bit 15 changes
    mov.io IO_T16M, a
    mov a, #0x10                    ; INTEGS: T16's on the falling edge
    mov.io IO_INTEGS, a
    mov a, #PADAUK_PADIER
    mov.io IO_PADIER, a
    .ifdef IO_PB
    mov a, #0xff
    mov.io IO_PBDIER, a
    .endif
    mov a, #0
    mov.io IO_INTRQ, a
    ret

_chipsharp_before_halt::
    mov a, #0
    mov.io IO_PADIER, a
    .ifdef IO_PB
    mov.io IO_PBDIER, a
    .endif
    ret
