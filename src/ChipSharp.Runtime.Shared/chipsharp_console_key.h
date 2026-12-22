// ChipSharp runtime, shared: the sign that the program asks whether console input waits (Console.KeyAvailable), for the
// chips whose C compiler is SDCC (the STM8S103's).
//
// Only the build of a program that reads Console.KeyAvailable has this file: the c code generator adds it to the code of
// such a program (ChipSharp.Abstractions' ConsoleKeyRuntime). It declares nothing. SDCC's linker takes a runtime file's
// module whole when the program uses any of its functions (no section of its own for each function, as clang's chips
// have, whose linker drops what nothing calls), so a chip built with SDCC compiles its
// ChipSharp_Runtime_ConsoleKeyAvailable only when this file is there:
//
//   #if __has_include("chipsharp_console_key.h")
//   chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void) { ... }
//   #endif
//
// So the build of a program without it has no such file: its runtime is compiled exactly as it always was, and the
// program is the same, byte for byte.

#ifndef CHIPSHARP_CONSOLE_KEY_H
#define CHIPSHARP_CONSOLE_KEY_H
#endif
