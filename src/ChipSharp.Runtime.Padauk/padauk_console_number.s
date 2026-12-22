; ChipSharp runtime for Padauk chips: Console.Write and Console.WriteLine of an int and a uint, as .NET writes them
; (decimal, a minus sign first when negative; chipsharp_console.c's int32 part, in assembly: SDCC's C of it takes 257
; words, and its 32-bit division by 10 SDCC's helpers more). A Padauk chip has no division: each digit is how many times
; its power of ten, from 10^9 down to 10, goes into what is left, found by subtracting it until that borrows (and adding
; it back); the units are what is left at the end. Leading zeros are left out; 0 is "0".
;
;   ChipSharp_Runtime_WriteInt32, WriteLineInt32     Console.Write(int), WriteLine(int)
;   ChipSharp_Runtime_WriteUInt32, WriteLineUInt32   Console.Write(uint), WriteLine(uint)
;
; Their parameter at a fixed address, as SDCC calls them (one for all four). Its scratch is padauk_console_text.s's
; (the unit's two bytes: the power and the digit; narrow: whether a digit has been written), which only text uses
; meanwhile. The powers are in four tables of ret k, one for each byte, so that the subtraction's carry goes from byte to
; byte in the flag C (mov and call change no flag, add does). RAM of its own: the parameter's 4 bytes.
;
; Sources: the PFS154 datasheet V1.07, 7 (the instructions and their flags; the same on every Padauk chip).

    .module padauk_console_number
    .globl _ChipSharp_Runtime_WriteInt32
    .globl _ChipSharp_Runtime_WriteInt32_PARM_1
    .globl _ChipSharp_Runtime_WriteLineInt32
    .globl _ChipSharp_Runtime_WriteLineInt32_PARM_1
    .globl _ChipSharp_Runtime_WriteUInt32
    .globl _ChipSharp_Runtime_WriteUInt32_PARM_1
    .globl _ChipSharp_Runtime_WriteLineUInt32
    .globl _ChipSharp_Runtime_WriteLineUInt32_PARM_1
    .globl _ChipSharp_Runtime_WriteLine
    .globl _padauk_console_end
    .globl _padauk_console_put
    .globl _padauk_console_unit
    .globl _padauk_console_narrow
    .include "padauk_io.inc"

    .area DATA
_ChipSharp_Runtime_WriteInt32_PARM_1::
_ChipSharp_Runtime_WriteLineInt32_PARM_1::
_ChipSharp_Runtime_WriteUInt32_PARM_1::
_ChipSharp_Runtime_WriteLineUInt32_PARM_1::
number:
    .ds 4

    .area CODE
_ChipSharp_Runtime_WriteLineInt32::
    call _ChipSharp_Runtime_WriteInt32
    goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteInt32::
    call _padauk_console_end
    mov a, number+3
    and a, #0x80
    .if PDK_CORE - 13
    cneqsn a, #0
    goto digits
    .else
    ceqsn a, #0
    goto 13001$
    goto digits
13001$:
    .endif
    mov a, #0x2d                    ; '-', then the magnitude: 0 - the number, unsigned (int.MinValue's too)
    call _padauk_console_put
    not number+0
    not number+1
    not number+2
    not number+3
    inc number+0
    addc number+1
    addc number+2
    addc number+3
    goto digits
_ChipSharp_Runtime_WriteLineUInt32::
    call _ChipSharp_Runtime_WriteUInt32
    goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteUInt32::
    call _padauk_console_end
digits:
    clear _padauk_console_narrow
    mov a, #1
    mov _padauk_console_unit+0, a   ; the power: 1 for 10^9, ... 9 for 10
00002$:
    clear _padauk_console_unit+1    ; its digit
00003$:
    mov a, _padauk_console_unit+0
    call power0
    sub number+0, a
    mov a, _padauk_console_unit+0
    call power1
    subc number+1, a
    mov a, _padauk_console_unit+0
    call power2
    subc number+2, a
    mov a, _padauk_console_unit+0
    call power3
    subc number+3, a
    t1sn.io 0x00, #1                ; a borrow: it did not go in
    goto 00004$
    mov a, _padauk_console_unit+0
    call power0
    add number+0, a
    mov a, _padauk_console_unit+0
    call power1
    addc number+1, a
    mov a, _padauk_console_unit+0
    call power2
    addc number+2, a
    mov a, _padauk_console_unit+0
    call power3
    addc number+3, a
    ; the digit, unless it is a leading 0
    mov a, _padauk_console_unit+1
    or a, _padauk_console_narrow
    .if PDK_CORE - 13
    cneqsn a, #0
    goto 00005$
    .else
    ceqsn a, #0
    goto 13002$
    goto 00005$
13002$:
    .endif
    mov a, #1
    mov _padauk_console_narrow, a
    mov a, _padauk_console_unit+1
    add a, #0x30
    call _padauk_console_put
00005$:
    inc _padauk_console_unit+0
    mov a, _padauk_console_unit+0
    ceqsn a, #10
    goto 00002$
    mov a, number+0                 ; the units
    add a, #0x30
    goto _padauk_console_put
00004$:
    inc _padauk_console_unit+1
    goto 00003$

; The powers of ten's bytes, from byte 0 (power0) to byte 3 (power3), by A: 1 for 10^9 (0x3b9aca00), 2 for 10^8
; (0x05f5e100), 3 for 10^7 (0x00989680), 4 for 10^6 (0x000f4240), 5 for 10^5 (0x000186a0), 6 for 10^4 (0x00002710),
; 7 for 1000 (0x000003e8), 8 for 100, 9 for 10.
power0:
    pcadd a
    ret #0x00
    ret #0x00
    ret #0x80
    ret #0x40
    ret #0xa0
    ret #0x10
    ret #0xe8
    ret #0x64
    ret #0x0a
power1:
    pcadd a
    ret #0xca
    ret #0xe1
    ret #0x96
    ret #0x42
    ret #0x86
    ret #0x27
    ret #0x03
    ret #0x00
    ret #0x00
power2:
    pcadd a
    ret #0x9a
    ret #0xf5
    ret #0x98
    ret #0x0f
    ret #0x01
    ret #0x00
    ret #0x00
    ret #0x00
    ret #0x00
power3:
    pcadd a
    ret #0x3b
    ret #0x05
    ret #0x00
    ret #0x00
    ret #0x00
    ret #0x00
    ret #0x00
    ret #0x00
    ret #0x00
