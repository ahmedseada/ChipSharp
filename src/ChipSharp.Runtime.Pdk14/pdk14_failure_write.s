; ChipSharp runtime for Padauk chips, toolchain "padauk": chipsharp_failure_write when the chip runtime has none: the
; text goes nowhere, as the Padauk chips' failures say nothing, console or not (pdk14_failure_write.c's, in assembly).
; Its parameters, the text's address and its count (2 bytes each), at a fixed address as SDCC's calling convention
; passes them: one cell for both, as nothing reads them. A file of its own in the library: a chip runtime's, in a file
; linked whole, takes its place.

    .module pdk14_failure_write
    .globl _chipsharp_failure_write
    .globl _chipsharp_failure_write_PARM_1
    .globl _chipsharp_failure_write_PARM_2

    .area DATA
_chipsharp_failure_write_PARM_1::
_chipsharp_failure_write_PARM_2::
    .ds 2

    .area CODE
_chipsharp_failure_write::
    ret
