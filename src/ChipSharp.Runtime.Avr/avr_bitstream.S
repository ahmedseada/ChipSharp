// ChipSharp runtime for the AVRs: the bit streams' loops (avr_bitstream.c says what they are for), counted in the
// clock's cycles. Each is one function, in a section of its own (the linker keeps the loops of a program that calls
// Bitstream, and none of any other), made by the macros below from the chip's header (avr_bitstream_chip.h, which
// AvrRuntime.Bitstream writes for the board): how the loops write the port (AVR_BITSTREAM_STORE), the ports of the OUT
// loops, and each loop's shape, a 0's high, a 1's high and a bit in cycles.
//
//   void avr_bitstream_<shape>_<port>(const u8 *data, volatile u8 *port, u16 count, u16 levels)
//
// as avr-gcc's convention passes them: data in r25:r24, port (PORTx's data address, for ST) in r23:r22, count (1 or
// more) in r21:r20, levels in r19:r18 (r18 PORTx with the pin high, r19 with it low). Interrupts are off (the C turned
// them off and read PORTx). Every register used is one a call may change (r18-r27, r30, r31): HI r18, LO r19, the
// bits' levels r20 (and r21), the byte being sent r22, the next one r23 (or the bits left r21), the bytes left r25:r24,
// the bytes X, PORTx Z.
//
// The cycles (Microchip's AVR Instruction Set Manual, DS40002198C, 2024; AVRe, which "use[s] AVRe to represent both"
// AVRe and AVRe+, Table 5-1: the ATtiny85's core and the ATmega328P's and ATmega32U4's): OUT 1 (Table 6-84), ST Z 2
// (Table 6-116), LD X+ 2 (Table 6-66), MOV 1 (Table 6-75), LDI 1 (Table 6-69), DEC 1 (Table 6-49), LSL 1 (Table 6-73),
// SBRC 1 when it skips nothing and 2 when it skips one word (Table 6-100), SBIW 2 (Table 6-98), NOP 1 (Table 6-81),
// RJMP 2 (Table 6-90), BREQ and BRNE 1 when not taken and 2 when taken (Tables 6-14, 6-23). Every write of a loop is the
// same instruction (all OUT or all ST), so wherever in its cycles the pin changes, it is the same place in each: the
// time from one edge to the next is the cycles from one write to the next. A fill of n cycles is RJMPs to the next
// instruction (2 cycles, one word) and a NOP for an odd one.
//
// Two forms of loop, every bit of each exactly a bit's cycles, a byte's last one too. T = 0 at the write of a bit's
// high; store is a write's cycles (1 for OUT, 2 for ST).
//
// A bit at a time (COMPACT, some 60 bytes), when the shape leaves room: 16 MHz and 16.5 MHz.
//
//   WRITE HI                   T = 0, the line high (a 1 or a 0)
//   SBRC byte, 7; MOV n, HI    this bit's level, n: LO from the bit before, HI for a 1 (2 cycles either way)
//   DEC bits                   Z at the byte's last bit
//   fill  (zero - store - 3)
//   WRITE n                    T = zero: the line low for a 0, still high for a 1
//   MOV n, LO; BREQ last       on (1 cycle), or to the byte's last bit's path (2)
//   LSL byte                   the next bit into bit 7 (1: as long as the BREQ taken is longer)
//   fill  (one - zero - store - 3)
//   WRITE LO                   T = one: the line low
//   fill  (bit - one - store - 2); RJMP back
//
//   the last bit's path: the next byte's work (LD it, LDI 8 bits, SBIW the bytes left), each before the WRITE LO where
//   the fill has room for it, the rest after; then BRNE back (2), or on to RET after the last byte. SBIW's flags reach
//   BRNE: nothing between changes them (WRITE, LD, LDI, NOP, RJMP leave SREG alone).
//
// A byte's 8 bits written out (UNROLLED, 150 to 250 bytes), for any clock the shapes are made for: 8 MHz, whose 10
// cycles a bit leave the compact loop no room. Bit k (7 first):
//
//   WRITE HI                   T = 0
//   MOV next, LO               the next bit's level: low...
//   fill  (zero - store - 1)
//   WRITE level                T = zero
//   SBRC byte, b; MOV next, HI ...high, when the next bit is a 1: 2 cycles either way
//   fill  (one - zero - store - 2)
//   WRITE LO                   T = one
//   the byte's work: bit 7 LD the next byte (2), bit 6 SBIW the bytes left (2), bit 1 MOV byte, next (1), bit 0 BREQ
//   out (1, not taken) and RJMP back to bit 7 (2)
//   fill  (bit - one - store - work)
//
// the flags SBIW sets at bit 6 being what BREQ reads at bit 0. Either loop loads the byte after the one it sends, and
// so the byte after the last one too, which it never sends: a read of RAM (or of the data space just past it), nothing
// more. The last bit's low lasts while the loop returns and the C sleeps the reset through.

#include "avr_bitstream_chip.h"

#ifndef AVR_BITSTREAM_NONE

// n cycles of nothing: RJMPs to the next instruction, 2 cycles and one word each, and a NOP for an odd cycle
.macro FILL n
    .if (\n) < 0
    .error "avr_bitstream.S: a bit too short for its loop's instructions"
    .endif
    .rept (\n) / 2
    rjmp 3f
3:
    .endr
    .if (\n) % 2
    nop
    .endif
.endm

// PORTx = reg: ST through Z (store 2) or OUT to the port's I/O address (store 1)
.macro WRITE store, io, reg
    .if \store == 2
    st Z, \reg
    .else
    out \io, \reg
    .endif
.endm

// Bit k of the byte (7 first), whose level is in cur; the next bit's goes into nxt.
.macro BIT store, io, zero, one, period, k, cur, nxt
    WRITE \store, \io, r18
    mov \nxt, r19
    FILL (\zero - \store - 1)
    WRITE \store, \io, \cur
    .if \k
    sbrc r22, \k - 1
    .else
    sbrc r23, 7
    .endif
    mov \nxt, r18
    FILL (\one - \zero - \store - 2)
    WRITE \store, \io, r19
    .if \k == 7
    ld r23, X+
    FILL (\period - \one - \store - 2)
    .elseif \k == 6
    sbiw r24, 1
    FILL (\period - \one - \store - 2)
    .elseif \k == 1
    mov r22, r23
    FILL (\period - \one - \store - 1)
    .elseif \k == 0
    FILL (\period - \one - \store - 3)
    breq 2f
    rjmp 1b
    .else
    FILL (\period - \one - \store)
    .endif
.endm

// The unrolled loop, for any clock the shapes are made for (8 MHz too): a byte's 8 bits written out, the byte's work
// spread over them (see the top of the file).
.macro UNROLLED store, io, zero, one, period
    movw r26, r24
    movw r30, r22
    movw r24, r20
    ld r22, X+
    mov r20, r19
    sbrc r22, 7
    mov r20, r18
1:
    BIT \store, \io, \zero, \one, \period, 7, r20, r21
    BIT \store, \io, \zero, \one, \period, 6, r21, r20
    BIT \store, \io, \zero, \one, \period, 5, r20, r21
    BIT \store, \io, \zero, \one, \period, 4, r21, r20
    BIT \store, \io, \zero, \one, \period, 3, r20, r21
    BIT \store, \io, \zero, \one, \period, 2, r21, r20
    BIT \store, \io, \zero, \one, \period, 1, r20, r21
    BIT \store, \io, \zero, \one, \period, 0, r21, r20
2:
    ret
.endm

// The compact loop, a bit at a time, for a clock with cycles to spare (16 MHz, 16.5 MHz: some 60 bytes where the
// unrolled loop takes 200 to 250): the byte's last bit takes a path of its own, exactly as long. room2 and room3 are the
// cycles that path has for the next byte's work (LD it, LDI 8 bits, SBIW the bytes left) between the 1's low and the
// writes around it; each goes in the first that has room, and SBIW's flags reach BRNE (WRITE and FILL leave them).
.macro COMPACT store, io, zero, one, period, room2, room3, ld2, ldi2, sbiw2
    movw r26, r24
    movw r30, r22
    movw r24, r20
    ld r22, X+                                // the first byte
    ldi r21, 8                                // its bits
    mov r20, r19
1:
    WRITE \store, \io, r18                    // T = 0: high
    sbrc r22, 7                               // this bit's level: LO (from the bit before)...
    mov r20, r18                              // ...or HI for a 1
    dec r21                                   // Z at the byte's last bit
    FILL (\zero - \store - 3)
    WRITE \store, \io, r20                    // T = zero: a 0 falls
    mov r20, r19                              // the next bit's level, low until its SBRC
    breq 2f                                   // 1 cycle, or 2 to the byte's last bit's path
    lsl r22                                   // the next bit into bit 7
    FILL (\one - \zero - \store - 3)
    WRITE \store, \io, r19                    // T = one: a 1 falls
    FILL (\period - \one - \store - 2)
    rjmp 1b
2:
    .if \ld2
    ld r22, X+
    .endif
    .if \ldi2
    ldi r21, 8
    .endif
    .if \sbiw2
    sbiw r24, 1
    .endif
    FILL (\room2 - 2 * \ld2 - \ldi2 - 2 * \sbiw2)
    WRITE \store, \io, r19                    // T = one: a 1 falls
    .if \ld2 == 0
    ld r22, X+
    .endif
    .if \ldi2 == 0
    ldi r21, 8
    .endif
    .if \sbiw2 == 0
    sbiw r24, 1
    .endif
    FILL (\room3 - 2 * (1 - \ld2) - (1 - \ldi2) - 2 * (1 - \sbiw2))
    brne 1b
    ret
.endm

// A loop: name, the port's I/O address (OUT; 0 for ST), store, then the shape: zero, one, period. The compact loop
// when the shape leaves it room (a 0's high 3 cycles more than a write, its low as much, and the byte's work in the
// last bit's low), else the unrolled one.
.macro LOOP name, io, store, zero, one, period
    .section .text.\name, "ax", @progbits
    .global \name
    .type \name, @function
\name:
    .set room2, (\one - \zero - \store - 3)
    .set room3, (\period - \one - \store - 2)
    .set left, room2
    .set ld2, 0
    .set ldi2, 0
    .set sbiw2, 0
    .if left >= 2
    .set ld2, 1
    .set left, left - 2
    .endif
    .if left >= 1
    .set ldi2, 1
    .set left, left - 1
    .endif
    .if left >= 2
    .set sbiw2, 1
    .endif
    .if (\zero - \store) >= 3 && room2 >= 0 && room3 >= (2 * (1 - ld2) + (1 - ldi2) + 2 * (1 - sbiw2))
    COMPACT \store, \io, \zero, \one, \period, room2, room3, ld2, ldi2, sbiw2
    .else
    UNROLLED \store, \io, \zero, \one, \period
    .endif
    .size \name, . - \name
.endm

// PORTx's I/O address from the port's PINx data address (PORTx is 2 after PINx; I/O addresses are data addresses less 0x20)
#define IO_OF(pin_register) ((pin_register) + 2 - 0x20)

#if AVR_BITSTREAM_STORE == 2
    LOOP avr_bitstream_v5_0, 0, 2, AVR_BITSTREAM_V5
    LOOP avr_bitstream_classic_0, 0, 2, AVR_BITSTREAM_CLASSIC
#else
    LOOP avr_bitstream_v5_0, IO_OF(AVR_BITSTREAM_PORT0), 1, AVR_BITSTREAM_V5
    LOOP avr_bitstream_classic_0, IO_OF(AVR_BITSTREAM_PORT0), 1, AVR_BITSTREAM_CLASSIC
#if AVR_BITSTREAM_PORTS > 1
    LOOP avr_bitstream_v5_1, IO_OF(AVR_BITSTREAM_PORT1), 1, AVR_BITSTREAM_V5
    LOOP avr_bitstream_classic_1, IO_OF(AVR_BITSTREAM_PORT1), 1, AVR_BITSTREAM_CLASSIC
#endif
#if AVR_BITSTREAM_PORTS > 2
    LOOP avr_bitstream_v5_2, IO_OF(AVR_BITSTREAM_PORT2), 1, AVR_BITSTREAM_V5
    LOOP avr_bitstream_classic_2, IO_OF(AVR_BITSTREAM_PORT2), 1, AVR_BITSTREAM_CLASSIC
#endif
#if AVR_BITSTREAM_PORTS > 3
    LOOP avr_bitstream_v5_3, IO_OF(AVR_BITSTREAM_PORT3), 1, AVR_BITSTREAM_V5
    LOOP avr_bitstream_classic_3, IO_OF(AVR_BITSTREAM_PORT3), 1, AVR_BITSTREAM_CLASSIC
#endif
#if AVR_BITSTREAM_PORTS > 4
    LOOP avr_bitstream_v5_4, IO_OF(AVR_BITSTREAM_PORT4), 1, AVR_BITSTREAM_V5
    LOOP avr_bitstream_classic_4, IO_OF(AVR_BITSTREAM_PORT4), 1, AVR_BITSTREAM_CLASSIC
#endif
#endif

#endif
