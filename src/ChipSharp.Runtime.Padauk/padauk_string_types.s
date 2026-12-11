; ChipSharp runtime for Padauk PDK14 chips: the two string types, whose address a string's first two bytes hold
; (src/ChipSharp.Frontend/Strings.cs: chipsharp_string_type for 1 byte a char, chipsharp_wide_string_type for 2). On
; the other chips they are TIR's type descriptors; on these, only the console looks at them, and by their address
; alone (padauk_console_text.s), so each is one word of program memory, next to each other: ret 1 and ret 2, the size
; of their chars. A file of its own: a program with a string it never writes takes these two words, not the console.

    .module padauk_string_types
    .globl _chipsharp_string_type
    .globl _chipsharp_wide_string_type

    .area CODE
_chipsharp_string_type::
    ret #1
_chipsharp_wide_string_type::
    ret #2
