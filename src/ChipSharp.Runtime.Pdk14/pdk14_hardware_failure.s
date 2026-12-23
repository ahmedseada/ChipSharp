; ChipSharp runtime for Padauk chips, toolchain "padauk": chipsharp_hardware_failure, the stop of a program that gave a
; pin, port, bus, frequency or mode the chip does not have: the failure stop (chipsharp_halt_failure), as
; pdk14_hardware_failure.c's, in assembly. Its parameters (the text's address, 2 bytes, then four C# ints) at a fixed
; address as SDCC's calling convention passes them: one cell of 4 bytes for all, as nothing reads them (the C file's
; take 18). A file of its own in the library.

    .module pdk14_hardware_failure
    .globl _chipsharp_hardware_failure
    .globl _chipsharp_hardware_failure_PARM_1
    .globl _chipsharp_hardware_failure_PARM_2
    .globl _chipsharp_hardware_failure_PARM_3
    .globl _chipsharp_hardware_failure_PARM_4
    .globl _chipsharp_hardware_failure_PARM_5
    .globl _chipsharp_halt_failure

    .area DATA
_chipsharp_hardware_failure_PARM_1::
_chipsharp_hardware_failure_PARM_2::
_chipsharp_hardware_failure_PARM_3::
_chipsharp_hardware_failure_PARM_4::
_chipsharp_hardware_failure_PARM_5::
    .ds 4

    .area CODE
_chipsharp_hardware_failure::
    goto _chipsharp_halt_failure
