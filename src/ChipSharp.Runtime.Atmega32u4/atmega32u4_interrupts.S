// ChipSharp runtime for the ATmega32U4: the entries of the interrupts the runtime's events use, which the AVR runtime's
// vector table (avr_vectors.S) names: avr-libc's __vector_<n>, the datasheet's vector number less one (DS Table 9-1;
// avr-libc's iom32u4.h has the same: INT0_vect _VECTOR(1), ..., USART1_RX_vect _VECTOR(25)), in place of its weak ones.
// Not yet tried on a real board.
//
//   __vector_1    INT0: D3 (PD0)             source 0   the pin event (atmega32u4_events.c)
//   __vector_2    INT1: D2 (PD1)             source 1
//   __vector_3    INT2: D0 (PD2)             source 2
//   __vector_4    INT3: D1 (PD3)             source 3
//   __vector_7    INT6: D7 (PE6)             source 4
//   __vector_9    PCINT0: port B             source 5
//   __vector_18   TIMER1_COMPB               source 6   the timer event (atmega32u4_events.c)
//   __vector_25   USART1_RX                  source 7   a byte received (atmega32u4_uart.c)
//   __vector_17   TIMER1_COMPA               source 8   an edge of D9's PWM (atmega32u4_pwm.c)
//
// The others the runtime uses are C handlers of their own: __vector_10 USB_GEN and __vector_11 USB_COM
// (atmega32u4_usb.c), __vector_20 TIMER1_OVF (atmega32u4_runtime.c).
//
// As the Uno's atmega328p_interrupts.S: each entry saves r24, puts its source in it and goes to one common part, which
// saves what a C function may change (r0, SREG, r1, r18-r27, r30, r31), clears r1, calls chipsharp_interrupt(source)
// (atmega32u4_runtime.c), and puts it all back (RETI).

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
    entry 3, 2
    entry 4, 3
    entry 7, 4
    entry 9, 5
    entry 18, 6
    entry 25, 7
    entry 17, 8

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
    call chipsharp_interrupt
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
