// ChipSharp runtime for the STM32F103C8: the marker of a build for a board whose "consolePort" is "usb" (the board
// "bluepill-usb"), there in that build alone (Stm32f103Runtime adds it then, with stm32f103_usb.c and the shared USB
// files). No file includes it: stm32f103_chip.h, which every file of the runtime includes, tests whether it is there
// (#if __has_include("stm32f103_usb_console.h")) and defines STM32F103_USB_CONSOLE then, and the files that have a part
// for the USB console test that: stm32f103_chip.h itself (PA11 and PA12, the USB port's D- and D+, out of the pins a
// program may use), stm32f103_runtime.c (the USB port started with the chip, and answering the PC after the program's
// end), stm32f103_usart.c (no console on USART1: it is the program's serial port 0 alone, and ConsolePort is the USB
// port's) and stm32f103_pwm.c (no PWM on PA11). Without it they are what they were, to the byte.
#define STM32F103_USB_CONSOLE 1
