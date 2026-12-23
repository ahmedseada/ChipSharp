; ChipSharp runtime for Padauk chips: Console.Write and Console.WriteLine of a long and a ulong, as .NET writes them
; (decimal, a minus sign first when negative; chipsharp_console.c's int64 part, in assembly: SDCC's C of it needs its
; 64-bit division, and a buffer of 23 bytes). A Padauk chip has no division: as padauk_console_number.s does for an int,
; each digit is how many times its power of ten, from 10^19 down to 10, goes into what is left, found by subtracting it
; until that borrows (and adding it back); the units are what is left at the end. Leading zeros are left out; 0 is "0".
;
;   ChipSharp_Runtime_WriteInt64, WriteLineInt64     Console.Write(long), WriteLine(long)
;   ChipSharp_Runtime_WriteUInt64, WriteLineUInt64   Console.Write(ulong), WriteLine(ulong)
;
; Their parameter at a fixed address, as SDCC calls them (one for all four): 8 bytes, the lowest first. Its scratch is
; padauk_console_text.s's (the unit's two bytes: the digits left and the digit; narrow: whether a digit has been
; written), which only text uses meanwhile.
;
; The powers of ten are not in tables, as the int's are: 19 of 8 bytes would take 160 words of ret k. The power is in
; RAM instead, 10^19 at first, and is divided by 10 after each digit, by long division (64 steps of a shift and a
; subtraction, the remainder in A). That takes about 1100 cycles a digit, 10 ms for 19 digits at 2 MHz, about as long as
; the console takes to send 20 characters at 57600 baud; the whole file is 116 words. RAM of its own: the parameter's 8
; bytes and the power's 8.
;
; Sources: the PFS154 datasheet V1.07, 7 (the instructions and their flags: Z is FLAG's bit 0, C its bit 1, set by a
; subtraction that borrows; the same on every Padauk chip). free-pdk's instruction sets
; (https://free-pdk.github.io/instruction-sets/): every instruction here is on the PDK13, PDK14 and PDK15.

    .module padauk_console_long
    .globl _ChipSharp_Runtime_WriteInt64
    .globl _ChipSharp_Runtime_WriteInt64_PARM_1
    .globl _ChipSharp_Runtime_WriteLineInt64
    .globl _ChipSharp_Runtime_WriteLineInt64_PARM_1
    .globl _ChipSharp_Runtime_WriteUInt64
    .globl _ChipSharp_Runtime_WriteUInt64_PARM_1
    .globl _ChipSharp_Runtime_WriteLineUInt64
    .globl _ChipSharp_Runtime_WriteLineUInt64_PARM_1
    .globl _ChipSharp_Runtime_WriteLine
    .globl _padauk_console_end
    .globl _padauk_console_put
    .globl _padauk_console_unit
    .globl _padauk_console_narrow

    .area DATA
_ChipSharp_Runtime_WriteInt64_PARM_1::
_ChipSharp_Runtime_WriteLineInt64_PARM_1::
_ChipSharp_Runtime_WriteUInt64_PARM_1::
_ChipSharp_Runtime_WriteLineUInt64_PARM_1::
number:
    .ds 8
power:                              ; 10^k, from 10^19 down to 10
    .ds 8

    .area CODE
_ChipSharp_Runtime_WriteLineInt64::
    call _ChipSharp_Runtime_WriteInt64
    goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteLineUInt64::
    call _ChipSharp_Runtime_WriteUInt64
    goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteUInt64::
    call _padauk_console_end
    goto digits
_ChipSharp_Runtime_WriteInt64::
    call _padauk_console_end
    mov a, number+7
    sl a                            ; the sign, into the carry
    t1sn.io 0x00, #1
    goto digits
    mov a, #0x2d                    ; '-', then the magnitude: 0 - the number, unsigned (long.MinValue's too)
    call _padauk_console_put
    not number+0
    not number+1
    not number+2
    not number+3
    not number+4
    not number+5
    not number+6
    not number+7
    inc number+0
    addc number+1
    addc number+2
    addc number+3
    addc number+4
    addc number+5
    addc number+6
    addc number+7
digits:
    clear _padauk_console_narrow
    mov a, #19
    mov _padauk_console_unit+0, a   ; the digits left before the units: 19 for 10^19, ... 1 for 10
    clear _padauk_console_unit+1    ; the digit
    clear power+0                   ; 10^19: 0x8ac7230489e80000
    clear power+1
    mov a, #0xe8
    mov power+2, a
    mov a, #0x89
    mov power+3, a
    mov a, #0x04
    mov power+4, a
    mov a, #0x23
    mov power+5, a
    mov a, #0xc7
    mov power+6, a
    mov a, #0x8a
    mov power+7, a
00001$:
    mov a, power+0
    sub number+0, a
    mov a, power+1
    subc number+1, a
    mov a, power+2
    subc number+2, a
    mov a, power+3
    subc number+3, a
    mov a, power+4
    subc number+4, a
    mov a, power+5
    subc number+5, a
    mov a, power+6
    subc number+6, a
    mov a, power+7
    subc number+7, a
    t1sn.io 0x00, #1                ; a borrow: it did not go in
    goto 00004$
    mov a, power+0
    add number+0, a
    mov a, power+1
    addc number+1, a
    mov a, power+2
    addc number+2, a
    mov a, power+3
    addc number+3, a
    mov a, power+4
    addc number+4, a
    mov a, power+5
    addc number+5, a
    mov a, power+6
    addc number+6, a
    mov a, power+7
    addc number+7, a
    ; the digit, unless it is a leading 0 (Z: the digit and narrow both 0); narrow not 0 once one is written
    mov a, _padauk_console_unit+1
    or a, _padauk_console_narrow
    t0sn.io 0x00, #0
    goto 00002$
    mov a, _padauk_console_unit+1
    add a, #0x30
    mov _padauk_console_narrow, a
    call _padauk_console_put
00002$:
    dzsn _padauk_console_unit+0
    goto 00003$
    mov a, number+0                 ; the units
    add a, #0x30
    goto _padauk_console_put
00003$:
    ; power / 10, exactly: the quotient's bits come in at bit 0 as the power's go out at bit 63 into the remainder (A),
    ; from which 10 is taken whenever it can be. The digit's count, 64 steps, ends at 0: the next digit's start
    mov a, #64
    mov _padauk_console_unit+1, a
    mov a, #0
00005$:
    sl power+0
    slc power+1
    slc power+2
    slc power+3
    slc power+4
    slc power+5
    slc power+6
    slc power+7
    slc a
    sub a, #10
    t0sn.io 0x00, #1                ; a borrow: 10 does not go in, back; the carry stays set (A wraps past 255)
    add a, #10
    t1sn.io 0x00, #1                ; no borrow: the quotient's bit is 1
    inc power+0
    dzsn _padauk_console_unit+1
    goto 00005$
    goto 00001$
00004$:
    inc _padauk_console_unit+1
    goto 00001$
