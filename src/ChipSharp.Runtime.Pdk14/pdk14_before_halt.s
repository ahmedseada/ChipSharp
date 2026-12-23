; ChipSharp runtime for Padauk chips, toolchain "padauk": chipsharp_before_halt when the chip runtime has none, empty
; (pdk14_before_halt.c's, in assembly). A file of its own in the library: a chip runtime's, in a file linked whole,
; takes its place.

    .module pdk14_before_halt
    .globl _chipsharp_before_halt

    .area CODE
_chipsharp_before_halt::
    ret
