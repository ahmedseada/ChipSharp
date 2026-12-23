; ChipSharp runtime for Padauk chips, toolchain "padauk": the cells of the arithmetic helpers (padauk_cs_*.s), which
; ChipSharp's own code generator (src/ChipSharp.Backend.Padauk) calls for what the chips have no instruction for: a
; product, a quotient and a remainder, and a shift by a count only known when the program runs, of 8, 16, 32 and 64
; bits. The caller writes the operands here, the lowest byte first, and reads the result in __cs_x; the exact rules
; are docs/contributing/padauk-backend.md's, "The arithmetic helpers".
;
;   __cs_x   the first operand, and the result
;   __cs_y   the second operand
;   __cs_t   the helpers' own: a product's high half, a remainder
;
; A file of its own in the library, which a helper's use brings: 24 bytes of RAM.

    .module padauk_cs_cells
    .globl __cs_x
    .globl __cs_y
    .globl __cs_t

    .area DATA
__cs_x::
    .ds 8
__cs_y::
    .ds 8
__cs_t::
    .ds 8
