; ChipSharp runtime for Padauk chips, toolchain "padauk": chipsharp_pdk14_reset_init when the chip runtime has none,
; empty: what pdk14_startup.s calls first after reset, before RAM is cleared (the clock), as SDCC's start-up calls
; __sdcc_external_startup. A file of its own in the library: a chip runtime's, in a file linked whole, takes its place.

    .module pdk14_reset_init
    .globl _chipsharp_pdk14_reset_init

    .area CODE
_chipsharp_pdk14_reset_init::
    ret
