// ChipSharp runtime, shared: the sign that the program asks for the console's input without waiting (Console.KeyAvailable
// or ChipSharp.Hardware.ConsolePort) and does not receive with ChipSharp.Hardware.Uart.
//
// Only the build of such a program has this file: the llvm code generator adds it to the program's code
// (ChipSharp.Abstractions' UartConsoleRuntime). It declares nothing. Where the console is a serial port that Uart has too,
// those two take what the port's receive interrupt has brought, as Uart.ReadByte and Uart.Available did before they took
// the UART's FIFO too. A chip whose console is in another file than its Uart (the ESP32, the ESP32-S3, the ESP32-C3)
// reaches the buffer through functions of its own, but in the build of a program with this file under Uart's names:
//
//   #if __has_include("chipsharp_uart_console.h")
//   #define chipsharp_esp32_uart_waiting ChipSharp_Runtime_UartAvailable
//   #endif
//
// So the program is the same as before, byte for byte: an ESP32's image has the SHA-256 of its ELF file in it, which
// has the functions' names.

#ifndef CHIPSHARP_UART_CONSOLE_H
#define CHIPSHARP_UART_CONSOLE_H
#endif
