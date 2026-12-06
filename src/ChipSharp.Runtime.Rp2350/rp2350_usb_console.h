// ChipSharp runtime for the Raspberry Pi RP2350: the marker of a build for a board whose "consolePort" is "usb" (the
// board "rp2350-zero-usb"), there in that build alone (Rp2350Runtime adds it then, with rp2350_usb.c and the shared USB
// files). No file includes it: the files that have a part for the USB console test whether it is there (#if
// __has_include("rp2350_usb_console.h")) and define RP2350_USB_CONSOLE then: rp2350_runtime.c (the USB port started with
// the chip, and answering the PC after the program's end and its faults), rp2350_uart.c (no console on UART0: UART0 and
// UART1 are the program's serial ports alone), rp2350_adc.c (clk_adc from the USB console's PLL_USB, never reset under
// it). Without it they are what they were, to the byte.
#define RP2350_USB_CONSOLE 1
