// ChipSharp runtime, shared: the sign that a program has other USB device classes beside its USB console
// (ChipSharp.Hardware's UsbKeyboard, UsbMouse and UsbGamepad).
//
// Only the build of a program that calls one of them has this file, and with it chipsharp_usb_class.c, the classes'
// own files and the device's descriptors (ChipSharp.Abstractions' UsbClassRuntime, the runtimes' UsbClassDevice). It
// declares nothing. The USB console's code (chipsharp_usb_cdc.c) and each controller's driver ask whether it is there
// (__has_include) and then answer the classes' requests and move their endpoints' packets too. The build of any other
// program has no such file: its USB code is compiled exactly as it always was, and the program is the same, byte for byte.

#ifndef CHIPSHARP_USB_CLASS_H
#define CHIPSHARP_USB_CLASS_H
#endif
