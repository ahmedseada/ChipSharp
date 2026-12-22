; ChipSharp runtime for Padauk chips: Console.Write and Console.WriteLine of a bool, as .NET writes it: "True" for
; anything but 0, else "False" (chipsharp_console.c's bool part, in assembly). A file of its own: a program that writes
; bools and no numbers has no number's code.
;
;   ChipSharp_Runtime_WriteBool, WriteLineBool    Console.Write(bool), WriteLine(bool): the bool as a C# int
;
; Their parameter at a fixed address, as SDCC calls them. RAM of its own: the parameter's 4 bytes.

    .module padauk_console_bool
    .globl _ChipSharp_Runtime_WriteBool
    .globl _ChipSharp_Runtime_WriteBool_PARM_1
    .globl _ChipSharp_Runtime_WriteLineBool
    .globl _ChipSharp_Runtime_WriteLineBool_PARM_1
    .globl _ChipSharp_Runtime_WriteLine
    .globl _padauk_console_end
    .globl _padauk_console_put
    .include "padauk_io.inc"

    .area DATA
_ChipSharp_Runtime_WriteBool_PARM_1::
_ChipSharp_Runtime_WriteLineBool_PARM_1::
value:
    .ds 4

    .area CODE
_ChipSharp_Runtime_WriteLineBool::
    call _ChipSharp_Runtime_WriteBool
    goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteBool::
    call _padauk_console_end
    mov a, value+0
    or a, value+1
    or a, value+2
    or a, value+3
    .if PDK_CORE - 13
    cneqsn a, #0
    goto 00001$
    .else
    ceqsn a, #0
    goto 13001$
    goto 00001$
13001$:
    .endif
    mov a, #0x54                    ; "True"
    call _padauk_console_put
    mov a, #0x72
    call _padauk_console_put
    mov a, #0x75
    goto 00002$
00001$:
    mov a, #0x46                    ; "False"
    call _padauk_console_put
    mov a, #0x61
    call _padauk_console_put
    mov a, #0x6c
    call _padauk_console_put
    mov a, #0x73
00002$:
    call _padauk_console_put
    mov a, #0x65
    goto _padauk_console_put
