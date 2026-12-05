// ChipSharp runtime for the ATtiny85: the entries of the interrupts the runtime's events use, which the AVR runtime's
// vector table (avr_vectors.S) names: avr-libc's __vector_<n>, in place of its weak ones (iotnx5.h; the datasheet's
// Table 9-1 numbers them one more).
//
//   __vector_1    INT0: PB2                source 0   the pin event (attiny85_events.c)
//   __vector_2    PCINT0: PB0-PB4          source 1
//   __vector_10   TIM0_COMPA               source 2   the timer event (attiny85_events.c)
//
// Each entry saves r24, puts its source in it and goes to one common part, which saves what a C function may change
// (r0, SREG, r1, r18-r27, r30, r31), clears r1 (compiled code takes it to be 0), calls chipsharp_interrupt(source)
// (attiny85_runtime.c), which calls the handler the runtime put in for that kind of interrupt, if any, and puts it all
// back (RETI), as the Uno's (atmega328p_interrupts.S). The ATtiny85's avr25 core has no CALL: RCALL reaches every
// address of its 8 KB (the program counter wraps round), as the vector table's RJMPs do.

#define SREG 0x3f

    .section .text.chipsharp_interrupt_entries, "ax", @progbits

.macro entry vector, source
    .global __vector_\vector
    .type __vector_\vector, @function
__vector_\vector:
    push r24
    ldi r24, \source
    rjmp common
    .size __vector_\vector, . - __vector_\vector
.endm

    entry 1, 0
    entry 2, 1
    entry 10, 2

common:
    push r0
    in r0, SREG
    push r0
    push r1
    clr r1
    push r18
    push r19
    push r20
    push r21
    push r22
    push r23
    push r25
    push r26
    push r27
    push r30
    push r31
    rcall chipsharp_interrupt
    pop r31
    pop r30
    pop r27
    pop r26
    pop r25
    pop r23
    pop r22
    pop r21
    pop r20
    pop r19
    pop r18
    pop r1
    pop r0
    out SREG, r0
    pop r0
    pop r24
    reti
