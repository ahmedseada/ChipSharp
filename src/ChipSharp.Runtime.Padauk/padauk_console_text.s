; ChipSharp runtime for Padauk chips: Console.Write and Console.WriteLine of text and chars, as .NET writes them
; (src/ChipSharp.Runtime.Shared/chipsharp_console.c's text part, in assembly: SDCC's C of that file takes 900 words and
; more RAM than these chips have). The bytes go out one at a time through padauk_console.s: no buffer.
;
; Text is UTF-16 (a string's chars, 1 byte each when all are below U+0100, else 2: src/ChipSharp.Frontend/Strings.cs),
; written as UTF-8: a char below U+0080 one byte, below U+0800 two, else three; a high surrogate and the low one after it
; one character of four bytes, even when they come in two writes (Console.Write('\uD83D'); Console.Write('\uDE00')); a
; surrogate alone U+FFFD (EF BF BD), as .NET's UTF-8 encoder writes it. Lines end with "\r\n", as .NET ends them on
; Windows, where the samples' expected outputs come from.
;
;   ChipSharp_Runtime_WriteString, WriteLineString   Console.Write(string), WriteLine(string): null writes nothing
;   ChipSharp_Runtime_WriteChar, WriteLineChar       Console.Write(char), WriteLine(char): the char as a C# int
;   ChipSharp_Runtime_WriteLine                      Console.WriteLine(): "\r\n"
;   ChipSharp_Runtime_WriteChars                     ChipSharp.Library's Runtime.WriteChars: count UTF-16 chars from
;                                                    an address (a DateTime's text, which it writes a few at a time)
;   padauk_console_end                               a high surrogate still waiting written as U+FFFD, before what is
;                                                    no text (a number, a bool, a line's end)
;
; The other overloads (a long, a ulong, a float, a number's hex digits in printed text) are not on these chips yet:
; chipsharp_console.c's C of them needs more RAM than the chips have (a long's digits, SDCC's 64-bit division), or more
; program memory (a float's text, about 2800 words). A program that writes one stops at the link: SDCC names the
; function it does not find.
;
; SDCC calls these as it calls any C function of the program: their parameters at fixed addresses (_PARM_1, _PARM_2),
; which they share, as none calls another meanwhile. An address is SDCC's generic pointer: a string the program writes
; is its constant, in program memory (bit 15 set), the other modules' text is in RAM (padauk_console_read reads both).
; A string object (TIR's layout, 2-byte pointers): its type's address (2 bytes), its length (a C# int), 2 bytes of
; padding, its chars from byte 8 on. SDCC writes the type's address of a constant string with its low byte only (the
; high byte 0), so the two string types (padauk_string_types.s, next to each other) are told apart by their low bytes.
; RAM of its own: 9 bytes, the parameters' among them.
;
; A program that writes from an [Interrupt] method while Main writes too can get the two texts mixed, or one twice: the
; parameters at fixed addresses are SDCC's way on this chip (its pdk14 port has no stack for them but __reentrant
; functions'); write from one of the two.
;
; Sources: The Unicode Standard 15, 3.9 (UTF-8, UTF-16's surrogates); .NET's UTF8Encoding (a lone surrogate is
; U+FFFD); the PFS154 datasheet V1.07, 7 (the instructions; the same on every Padauk chip).

    .module padauk_console_text
    .globl _ChipSharp_Runtime_WriteString
    .globl _ChipSharp_Runtime_WriteString_PARM_1
    .globl _ChipSharp_Runtime_WriteLineString
    .globl _ChipSharp_Runtime_WriteLineString_PARM_1
    .globl _ChipSharp_Runtime_WriteChar
    .globl _ChipSharp_Runtime_WriteChar_PARM_1
    .globl _ChipSharp_Runtime_WriteLineChar
    .globl _ChipSharp_Runtime_WriteLineChar_PARM_1
    .globl _ChipSharp_Runtime_WriteChars
    .globl _ChipSharp_Runtime_WriteChars_PARM_1
    .globl _ChipSharp_Runtime_WriteChars_PARM_2
    .globl _ChipSharp_Runtime_WriteLine
    .globl _padauk_console_end
    .globl _padauk_console_unit
    .globl _padauk_console_narrow
    .globl _padauk_console_put
    .globl _padauk_console_read
    .globl _chipsharp_wide_string_type
    .include "padauk_io.inc"

    .area DATA
_ChipSharp_Runtime_WriteString_PARM_1::
_ChipSharp_Runtime_WriteLineString_PARM_1::
_ChipSharp_Runtime_WriteChar_PARM_1::
_ChipSharp_Runtime_WriteLineChar_PARM_1::
_ChipSharp_Runtime_WriteChars_PARM_1::
pointer:                            ; the address of what comes next (a char's 4 bytes: its unit in the first 2)
    .ds 2
_ChipSharp_Runtime_WriteChars_PARM_2::
left:                               ; how many are left (WriteChars' count: 4 bytes, its upper 2 in unit)
    .ds 2
_padauk_console_unit::
unit:                               ; the UTF-16 code unit being written
    .ds 2
_padauk_console_narrow::
narrow:                             ; not 0 while a string of 1 byte a char is written
    .ds 1
pending:                            ; the high surrogate that waits for its low one; its high byte 0 when none waits
    .ds 2

    .area CODE
_ChipSharp_Runtime_WriteLineString::
    call _ChipSharp_Runtime_WriteString
_ChipSharp_Runtime_WriteLine::
    call _padauk_console_end
    mov a, #0x0d
    call _padauk_console_put
    mov a, #0x0a
    goto _padauk_console_put

; The string at pointer (none: null): its chars from byte 8 on, as many as its length says (its low 16 bits: no string
; of these chips has more chars than their 2K words).
_ChipSharp_Runtime_WriteString::
    mov a, pointer+0
    or a, pointer+1
    .if PDK_CORE - 13
    cneqsn a, #0
    ret
    .else
    ceqsn a, #0
    goto 13001$
    ret
13001$:
    .endif
    call fetch
    sub a, #<_chipsharp_wide_string_type
    mov narrow, a
    mov a, #1
    call skip
    call fetch
    mov left+0, a
    call fetch
    mov left+1, a
    mov a, #4
    call skip
    goto units

; A char: its UTF-16 code unit, the low 2 bytes of the C# int.
_ChipSharp_Runtime_WriteLineChar::
    call _ChipSharp_Runtime_WriteChar
    goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteChar::
    mov a, pointer+0
    mov unit+0, a
    mov a, pointer+1
    mov unit+1, a
    goto unit_out

; count chars of 2 bytes from pointer: none for a count of 0 or less.
_ChipSharp_Runtime_WriteChars::
    clear narrow
    mov a, unit+1
    and a, #0x80
    ceqsn a, #0
    ret
units:
    mov a, left+0
    or a, left+1
    .if PDK_CORE - 13
    cneqsn a, #0
    ret
    .else
    ceqsn a, #0
    goto 13002$
    ret
13002$:
    .endif
    mov a, left+0
    sub a, #1
    mov left+0, a
    subc left+1
    call fetch
    mov unit+0, a
    clear unit+1
    mov a, narrow
    ceqsn a, #0
    goto 00002$
    call fetch
    mov unit+1, a
00002$:
    call unit_out
    goto units

; A: the byte at pointer; pointer + 1.
fetch:
    mov a, pointer+0
    mov p, a
    mov a, pointer+1
    inc pointer+0
    addc pointer+1
    goto _padauk_console_read

; pointer + A.
skip:
    add pointer+0, a
    addc pointer+1
    ret

_padauk_console_end::
    mov a, pending+1
    ceqsn a, #0
    goto replacement
    ret

; The code unit in unit, after the one that waits: a high surrogate waits for the next unit; a low one after it makes
; the pair's character; anything else after it makes it U+FFFD.
unit_out:
    mov a, pending+1
    .if PDK_CORE - 13
    cneqsn a, #0
    goto 00010$
    .else
    ceqsn a, #0
    goto 13003$
    goto 00010$
13003$:
    .endif
    mov a, unit+1
    and a, #0xfc
    ceqsn a, #0xdc
    goto 00011$
    goto pair
00011$:
    call replacement
00010$:
    mov a, unit+1
    and a, #0xfc
    ceqsn a, #0xd8
    goto 00012$
    mov a, unit+0
    mov pending+0, a
    mov a, unit+1
    mov pending+1, a
    ret
00012$:
    ceqsn a, #0xdc
    goto encode
replacement:                        ; U+FFFD; nothing waits after it
    clear pending+1
    mov a, #0xef
    call _padauk_console_put
    mov a, #0xbf
    call _padauk_console_put
    mov a, #0xbd
    goto _padauk_console_put

; unit, not a surrogate, as UTF-8: 1, 2 or 3 bytes.
encode:
    mov a, unit+1
    ceqsn a, #0
    goto 00020$
    mov a, unit+0
    and a, #0x80
    ceqsn a, #0
    goto 00021$
    mov a, unit+0
    goto _padauk_console_put
00020$:
    and a, #0xf8
    ceqsn a, #0
    goto 00022$
00021$:                             ; U+0080 to U+07FF: 110xxxxx 10xxxxxx
    call high6
    or a, #0xc0
    call _padauk_console_put
    goto low6
00022$:                             ; U+0800 to U+FFFF: 1110xxxx 10xxxxxx 10xxxxxx
    mov a, unit+1
    swap a
    and a, #0x0f
    or a, #0xe0
    call _padauk_console_put
    call high6
    or a, #0x80
    call _padauk_console_put
low6:
    mov a, unit+0
    and a, #0x3f
    or a, #0x80
    goto _padauk_console_put

; A: unit's bits 6-11.
high6:
    mov a, unit+0
    swap a
    sr a
    sr a
    and a, #0x03
    mov p, a
    mov a, unit+1
    sl a
    sl a
    or a, p
    and a, #0x3f
    ret

; The high surrogate that waits and the low one in unit: U+10000 + (high's 10 bits << 10) + low's 10 bits, 4 bytes. Its
; bits 10-20 are H = high's 10 bits + 0x40: 11110xxx (H >> 8), 10xxxxxx (H's bits 2-7), 10xxxxxx (H's bits 0-1, the
; low's bits 6-9), 10xxxxxx (the low's bits 0-5).
pair:
    mov a, pending+0
    add a, #0x40
    mov p, a
    mov a, pending+1
    and a, #0x03
    addc a
    or a, #0xf0
    call _padauk_console_put
    mov a, p
    sr a
    sr a
    or a, #0x80
    call _padauk_console_put
    mov a, p
    and a, #0x03
    swap a
    mov p, a
    mov a, unit+1
    and a, #0x03
    sl a
    sl a
    or a, p
    mov p, a
    mov a, unit+0
    swap a
    sr a
    sr a
    and a, #0x03
    or a, p
    or a, #0x80
    call _padauk_console_put
    clear pending+1
    goto low6
