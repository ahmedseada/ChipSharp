// ChipSharp runtime for the ATmega328P: how SpiPeripheral (atmega328p_spi_peripheral.c) shares the pin change interrupt
// of port B with the pin event (atmega328p_events.c), whose watched pins may be on it too. Only a program that uses
// SpiPeripheral has this file; atmega328p_events.c finds out by __has_include, and is what it was without it.

#ifndef ATMEGA328P_SPI_PERIPHERAL_H
#define ATMEGA328P_SPI_PERIPHERAL_H

// The select pin's bit in PCMSK0 while the bus is open, else 0
extern unsigned char chipsharp_spi_select_watched;

// The pin event's handler, once the program watches a pin, and the one that runs before it
extern void (*volatile chipsharp_pin_event)(unsigned char source);
void chipsharp_pins_changed(unsigned char source);

// The pin event's handler put in, and the pins of a port (0 is B) watched for others than the pin event
#define PINS_HANDLER(handler) (chipsharp_pin_event = (handler), chipsharp_interrupt_hooks[HOOK_PINS] = chipsharp_pins_changed)
#define OTHER_PINS(group) ((group) == 0 ? chipsharp_spi_select_watched : 0u)

#endif
