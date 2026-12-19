// ChipSharp runtime for the STM32F411CE: the marker of a build for a board whose "consolePort" is "usb" (the board
// "blackpill-f411-usb"), there in that build alone (Stm32f411Runtime adds it then, with stm32f411_usb.c and the shared USB
// files). No file includes it: stm32f411_chip.h tests whether it is there (#if __has_include("stm32f411_usb_console.h"))
// and defines STM32F411_USB_CONSOLE then, for the runtime's files that have a part for the USB console: stm32f411_chip.h
// itself (PA11 and PA12, the USB port's, out of the pins a program may use), stm32f411_runtime.c (the USB port started
// with the chip, and answering the PC after the program's end), stm32f411_usart.c (no console on USART1: Uart's port 0
// is the program's alone, and ConsolePort is the USB port's), stm32f411_pwm.c (no PWM on PA11). Without it they are what
// they were, to the byte.
#define STM32F411_USB_CONSOLE 1
