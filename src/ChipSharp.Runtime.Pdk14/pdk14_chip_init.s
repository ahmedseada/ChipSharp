; ChipSharp runtime for Padauk chips, toolchain "padauk": chipsharp_chip_init when the chip runtime has none, empty
; (pdk14_chip_init.c's, in assembly). A file of its own in the library: a chip runtime's, in a file linked whole, takes
; its place.

    .module pdk14_chip_init
    .globl _chipsharp_chip_init

    .area CODE
_chipsharp_chip_init::
    ret
