; ChipSharp runtime for Padauk chips: the pins (ChipSharp.Hardware.Pin) by ChipSharp's numbers, port * 8 + bit:
; PA0 and PA3-PA7 are 0 and 3-7, PB0-PB7 8-15. A number no pin has (1, 2, 16 and up, below 0; 8 and up on a chip
; without port B, the PMS150C) is ignored, and reads as low.
;
; The cores: every file of the Padauk runtime builds for the PDK13, PDK14 and PDK15 (padauk_io.inc's PDK_CORE, the
; target's "pdk.core"). PDK13 has no cneqsn (free-pdk's PDK13 instruction set): where a file has one, its PDK13 form
; (.if PDK_CORE - 13 ... .else) is ceqsn and a goto past the instruction cneqsn would skip, the same A, a word more. A
; chip without port B (no "ports.B", so no IO_PB) leaves the port's parts out (.ifdef IO_PB): no "pb" registers to
; give, and 8 words fewer here.
;
; The functions are in assembly, each in a file of its own (padauk_pin_*.s), as they are called often and a handler may
; call one while Main is inside it (the contract's CHIPSHARP_REENTRANT, SDCC's __reentrant): their parameters are on the
; stack, the first nearest the return address, each low byte first (pdk14_arguments.s), and they keep nothing in RAM.
; Toggle changes the pin with one instruction (xor.io), which changes no other pin (on the PDK15, a read, change and
; write with interrupts off: padauk_pin_toggle.s); the others read, change and write a register of the port with
; interrupts off, so a handler that changes another pin of the port meanwhile loses nothing.
; A port's data register reads the pins' levels (as set0 and set1 do), so writing one pin's output writes the latch of
; each input of the port with its level. Pin.Output leaves the latch as it is: an input made an output drives the level
; last written to it (low from start-up), or, when a write to another pin of its port came between, the level it read
; then (what the line was at, so it carries on at it); Pin.Low sets the latch low first.
;
;   pfs154_pin_of   the pin of a chipsharp_i32 whose last byte is at SP + A, A below 0, from inside pfs154_pin_of: its
;                   mask in A, 0 when no pin has the number; and the number in p (bit 3 set for port B)
;
; Sources: PFS154 datasheet V1.07, 5.9 (the IO pins); each chip's datasheet, its pins (none has PA1 or PA2; the PMS150C
; has port A only: PMS150C datasheet V1.13, 3); the pins a chip has are its target file's "ports". The cores'
; instructions: free-pdk's instruction sets, https://free-pdk.github.io/instruction-sets/PDK13 (no cneqsn), PDK14, PDK15.

    .module padauk_pin
    .globl _pfs154_pin_of
    .include "padauk_io.inc"

    .area CODE
_pfs154_pin_of::
    mov p, a
    mov.io a, sp
    add a, p
    mov p, a
    idxm a, p
    ceqsn a, #0
    ret #0
    dec p
    idxm a, p
    ceqsn a, #0
    ret #0
    dec p
    idxm a, p
    ceqsn a, #0
    ret #0
    dec p
    idxm a, p
    mov p, a
    .ifdef IO_PB
    sub a, #16
    .else
    sub a, #8
    .endif
    t1sn.io 0x00, #1
    ret #0
    mov a, p
    add a, #1
    pcadd a
    ret #0x01
    ret #0x00
    ret #0x00
    ret #0x08
    ret #0x10
    ret #0x20
    ret #0x40
    ret #0x80
    .ifdef IO_PB
    ret #0x01
    ret #0x02
    ret #0x04
    ret #0x08
    ret #0x10
    ret #0x20
    ret #0x40
    ret #0x80
    .endif
