// ChipSharp runtime of an ESP-IDF build (the runtime "espidf-xtensa"): the part esp-clang compiles with the program, in
// the program's own folder (EspIdfXtensaRuntime.Startup), so that it sees the signs ChipSharp's code generators add to
// the code of a program that uses a part (ChipSharp.Abstractions' ConsolePortRuntime, ...), as the freestanding chips'
// runtime files do (__has_include). ESP-IDF's GCC builds the glue in a component of its own, the same for every program of
// a board (EspIdfXtensaRuntime.Glue), which cannot see them; what such a sign changes is here instead, and takes the place
// of the glue's weak definition at the link. A program without the sign gets an object with nothing in it.
//
//   chipsharp_failure_write   in a program that owns the console's port (ChipSharp.Hardware.ConsolePort: Wi-Fi wave 2,
//                             piece E3): nowhere, from start-up on, as the freestanding builds' chipsharp_failure_write
//                             (espressif_usb_console.c, esp32_console.c), so the port carries only the program's bytes;
//                             espidf_xtensa.c's, the console's, is weak for this

#include "chipsharp_hardware.h"

#if __has_include("chipsharp_console_port.h")
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
    (void)text; // the program owns the console's port: the runtime's text goes nowhere
    (void)count;
}
#endif
