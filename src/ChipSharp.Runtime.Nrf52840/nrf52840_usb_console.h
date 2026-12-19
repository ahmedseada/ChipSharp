// ChipSharp runtime for the nRF52840: the marker of a build for a board whose "consolePort" is "usb" (the board
// "nrf52840-supermini-usb"), there in that build alone (Nrf52840Runtime adds it then, with nrf52840_usb.c and the shared
// USB files). No file includes it: the files that have a part for the USB console test whether it is there (#if
// __has_include("nrf52840_usb_console.h")) and define NRF52840_USB_CONSOLE then: nrf52840_runtime.c (USB started with
// the chip, and answering the PC after the program's end), nrf52840_uarte.c (no console on UARTE0: it is the program's
// serial port 0 alone). Without it they are what they were, to the byte.
#define NRF52840_USB_CONSOLE 1
