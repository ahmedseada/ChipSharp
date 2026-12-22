// ChipSharp runtime, every chip with "uartLine": true: what the chips share of ChipSharp.Hardware.Uart's line control,
// Open's frame formats, WaitSent and Sending, SendBreak and BreakReceived, and the RS485 driver-enable pin
// (DriverEnable). ChipSharp.Abstractions' UartLineRuntime writes this header next to the code of a program that calls
// one of their runtime functions (chipsharp_hardware.h, "Serial line control"), with the two lines below that say which
// of them the program calls; each chip's UART file asks whether it is there (__has_include) and only then compiles its
// part. A program that calls none is built as before, without it, to the byte.
//
//   CHIPSHARP_UART_BREAKS          the program calls Uart.BreakReceived: the receive interrupt watches for breaks
//   CHIPSHARP_UART_DRIVER_ENABLE   the program calls Uart.DriverEnable: the sends switch the driver-enable pin
//
// Neither is there for a program that does not call it, so a program that only opens a port with a frame format, waits
// for its bytes to go or sends breaks has the receiving and sending of a port without them.

#ifndef CHIPSHARP_UART_LINE_H
#define CHIPSHARP_UART_LINE_H

/* the program's uses */

// UartParity's values (System.IO.Ports.Parity's), as the runtime functions take them.
#define CHIPSHARP_UART_PARITY_NONE 0
#define CHIPSHARP_UART_PARITY_ODD 1
#define CHIPSHARP_UART_PARITY_EVEN 2

// True for a format the API has at all: parity none, odd or even; 7 or 8 data bits; 1 or 2 stop bits. Which of them a
// chip has is its own (its target's "uart.formats", which chipsharp check reads; its UART file, which stops the program).
#define CHIPSHARP_UART_FORMAT_KNOWN(parity, data_bits, stop_bits)                                                      \
    ((parity) >= CHIPSHARP_UART_PARITY_NONE && (parity) <= CHIPSHARP_UART_PARITY_EVEN                                \
        && ((data_bits) == 7 || (data_bits) == 8) && ((stop_bits) == 1 || (stop_bits) == 2))

// The bits of a character in the format: the start bit, the data bits, the parity bit if any, the stop bits (10 for
// 8N1, 11 for 8E1 and 8N2, 12 for 8E2).
#define CHIPSHARP_UART_FRAME_BITS(parity, data_bits, stop_bits)                                                        \
    (1u + (unsigned int)(data_bits) + ((parity) != CHIPSHARP_UART_PARITY_NONE ? 1u : 0u) + (unsigned int)(stop_bits))

// The microseconds bits take at baud, rounded up (bits * 1000000 stays in 32 bits for the 12 of a character, and for a
// break's 13 at any speed a chip makes).
#define CHIPSHARP_UART_MICROSECONDS(bits, baud)                                                                        \
    (((unsigned long)(bits) * 1000000ul + (unsigned long)(baud) - 1ul) / (unsigned long)(baud))

#endif
