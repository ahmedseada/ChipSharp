; ChipSharp runtime for Padauk chips, toolchain "padauk": the program's start, linked whole. What pdk14_startup.c and
; the start-up SDCC writes into its file do on the SDCC route, in assembly (ChipSharp's own toolchain compiles no C), at
; the places ChipSharp's linker gives them (docs/contributing/padauk-backend.md, "The linker's layout"):
;
;   RESET (word 0)   a nop, as SDCC's start-up begins on every Padauk chip that runs today; p's high byte 0, which idxm
;                    takes as the high byte of the address; sp at the first even address after the variables
;                    (__cs_stack_start, the linker's: the stack grows up from there); the chip's start (the clock, the
;                    factory's trim, easypdkprog's calibration marker, the code options: a chip runtime's
;                    chipsharp_pdk14_reset_init, padauk_chip_init.s; an empty one in pdk14_reset_init.s), before
;                    anything else as SDCC's start-up calls __sdcc_external_startup first; then every byte of the
;                    variables, from 2 up to the stack's start (__cs_stack_start), as SDCC's start-up clears its
;                    variables only: the stack needs no clearing, and a chip with more RAM starts no later; then the jump
;                    to GSINIT's first word (__cs_gsinit, the linker's: the program's file is linked first, so its
;                    starting values come first in GSINIT, and no file can label that word). 15 of RESET's 16 words.
;   GSINIT           every file's starting values, in link order (none here)
;   GSFINAL          after them, as pdk14_startup.c's main(): chipsharp_chip_init (the chip runtime's, or the empty one
;                    of pdk14_chip_init.s), interrupts on (none comes before the program or the runtime enables one),
;                    the program (chipsharp_entry), then the stop for good (chipsharp_halt, pdk14_stops.s)
;   PREG             p, the pseudo-register the runtime uses as SDCC does: 2 bytes at RAM 0, which SDCC's start-up
;                    defines on the SDCC route
;
; chipsharp_entry returns a C# int, 4 bytes, through an address its caller pushes last, as SDCC's pdk14 calling
; convention has it (pdk14_startup.c): room for them on the stack first, then their address. The program has ended
; when it returns, so they stay there. With the return address, 8 bytes of stack below the program's.
;
; The interrupt's code is at word 0x10 itself (pdk14_interrupt.s's INTHEAD, the linker's place for it), where the SDCC
; route has a goto to it.
;
; Sources: SDCC 4.6.0's start-up as it compiles pdk14_startup.c for pdk14 (its listing: nop, clear p+1, sp, call
; __sdcc_external_startup, its RAM cleared with idxm, GSINIT, GSFINAL's jump to main; facts only, none of its code);
; the PFS154 datasheet V1.07, 7 (sp, idxm, engint; the same on every Padauk chip); free-pdk's instruction sets.

    .module pdk14_startup
    .globl p
    .globl _chipsharp_pdk14_reset_init
    .globl _chipsharp_chip_init
    .globl _chipsharp_entry
    .globl _chipsharp_halt
    .globl __cs_stack_start
    .globl __cs_gsinit

    .area PREG
p::
    .ds 2

    .area RESET (CODE)
    nop
    clear p+1
    mov a, #__cs_stack_start
    mov.io sp, a
    call _chipsharp_pdk14_reset_init
    mov a, #2
    mov p, a
00001$:
    mov a, p
    ceqsn a, #__cs_stack_start      ; the variables' end: the stack needs no clearing
    goto 00002$
    goto __cs_gsinit
00002$:
    mov a, #0
    idxm p, a
    inc p
    goto 00001$

    .area GSFINAL (CODE)
    call _chipsharp_chip_init
    engint
    push af                         ; chipsharp_entry's 4 bytes, then their address
    push af
    mov.io a, sp
    add a, #-4
    push af
    call _chipsharp_entry
    goto _chipsharp_halt
