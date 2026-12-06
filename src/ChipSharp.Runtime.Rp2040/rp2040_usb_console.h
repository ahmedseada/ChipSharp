// ChipSharp runtime for the Raspberry Pi RP2040: the marker of a build for a board whose "consolePort" is "usb" (the
// board "pico-usb"), there in that build alone (Rp2040Runtime adds it then, with rp2040_usb.c and the shared USB files).
// No file includes it (the runtime's C includes nothing but the hardware contract): the files that have a part for the
// USB console test whether it is there (#if __has_include("rp2040_usb_console.h")) and define RP2040_USB_CONSOLE then:
// rp2040_runtime.c (the USB port started with the chip; UART0's console under another name), rp2040_uart.c (UART0's
// Console.Read under another name), rp2040_adc.c (clk_adc from the USB console's PLL_USB, never reset under it). Without
// it they are what they were, to the byte.
#define RP2040_USB_CONSOLE 1
