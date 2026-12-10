// ChipSharp runtime, shared: the sign that the program owns the console's port (ChipSharp.Hardware.ConsolePort).
//
// Only the build of a program that calls ConsolePort has this file: the code generators add it to the code of such a
// program (ChipSharp.Abstractions' ConsolePortRuntime). It declares nothing. Each chip's file that writes the runtime's
// own text on the console (its chipsharp_failure_write: "Unhandled exception. ...") asks whether it is there, and writes
// nothing when it is:
//
//   #if __has_include("chipsharp_console_port.h")
//   void chipsharp_failure_write(const char *text, chipsharp_count count)
//   {
//       (void)text; // the program owns the console's port: the runtime's text goes nowhere
//       (void)count;
//   }
//   #else
//   ... the console, as always
//   #endif
//
// So a program that owns the port gets only its own bytes on it, from start-up on (a failure stops it without a word),
// and the build of a program without ConsolePort has no such file: its runtime is compiled exactly as it always was, and
// the program is the same, byte for byte.

#ifndef CHIPSHARP_CONSOLE_PORT_H
#define CHIPSHARP_CONSOLE_PORT_H
#endif
