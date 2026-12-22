// ChipSharp runtime for the STM8S103F3: the handlers of the vector table, which SDCC writes in the file with main() (the
// STM8 runtime's stm8_startup.c) from the handlers declared there. They are stm8s103f3_runtime.c's, in every program:
// TIM1's update counts the clock's rounds; the others go to the hooks of the modules a program has (the timer event,
// the pin event, UART1's receiving).

#ifndef STM8_VECTORS_H
#define STM8_VECTORS_H

#include "stm8s103f3_interrupts.h"

STM8S103F3_HANDLER(EXTI_PORTA);
STM8S103F3_HANDLER(EXTI_PORTB);
STM8S103F3_HANDLER(EXTI_PORTC);
STM8S103F3_HANDLER(EXTI_PORTD);
STM8S103F3_HANDLER(TIM1_UPD_OVF);
STM8S103F3_HANDLER(TIM1_CAP_COM);
STM8S103F3_HANDLER(UART1_RX);

// UART1's transmission complete, for a program that has a driver-enable pin (Uart.DriverEnable: stm8s103f3_uart.c's
// line control, only in its build, which has chipsharp_uart_line.h saying so)
#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
STM8S103F3_HANDLER(UART1_TX);
#endif
#endif

#endif
