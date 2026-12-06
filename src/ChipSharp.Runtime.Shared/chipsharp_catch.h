// ChipSharp runtime, shared: what a chip's failures file needs in a program that catches exceptions (chipsharp_catch.c).
//
// Only the build of such a program has this file: the code generators add it, with chipsharp_catch.c, to the code of a
// program with a catch (ChipSharp.Abstractions' CatchRuntime). It is a sign more than a header: each failures file of a
// chip with a heap asks whether it is there (__has_include, which includes nothing: ChipSharp's own C includes nothing but
// the hardware contract), declares the two functions below when it is, and sends the text it writes through
// chipsharp_catch_write with a macro of its writer's name, put after the writer is declared (or defined) and before it is
// used:
//
//   #if __has_include("chipsharp_catch.h")
//   #define CHIPSHARP_CATCHES 1
//   void chipsharp_catch_write(...);
//   void chipsharp_catch_failed(...);
//   #define chipsharp_failure_write(text, count) chipsharp_catch_write(chipsharp_failure_write, text, count)
//   #endif
//
// (a function-like macro: the writer's name without parentheses, the function itself, is passed on), and where a failure
// stops, before it stops, calls chipsharp_catch_failed with its writer:
//
//   #if defined(CHIPSHARP_CATCHES)
//       chipsharp_catch_failed(chipsharp_failure_write);
//   #endif
//
// A build of a program without a catch has no such file, so its failures files are compiled exactly as they always were,
// and the program is the same, byte for byte.

#ifndef CHIPSHARP_CATCH_H
#define CHIPSHARP_CATCH_H

// Keeps a piece of a failure's text while a catch of the try blocks running may take the failure's exception, or writes
// it with write when none can (or the text is too long to keep).
void chipsharp_catch_write(void (*write)(const char *bytes, unsigned int count), const char *bytes, unsigned int count);

// The failure's text is whole: when a catch takes the exception it names, the exception is made and thrown there, and
// this does not return; else what was kept is written with write, and the failure goes on to stop as it always did.
void chipsharp_catch_failed(void (*write)(const char *bytes, unsigned int count));

#endif
