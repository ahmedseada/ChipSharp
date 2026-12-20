// ChipSharp's ESP-IDF build: what the program's objects need from the glue, and what the glue needs from them.
//
// A program that uses Wifi on a chip whose target file has an "espIdf" block is built as an ESP-IDF app
// (src/ChipSharp.Abstractions/EspIdfBuild.cs). esp-clang compiles the program and the runtime's portable files (strings,
// the heap and its collector, the console's text, the failures' messages) into objects/; ESP-IDF's GCC builds the glue
// (the runtime's IEspIdfRuntime.Glue: its .c files in components/chipsharp, its headers beside this one) and links it
// all with ESP-IDF. This header is in the generated component's include folder: the glue includes it, so the compiler
// checks each definition below against it. chipsharp_hardware.h, beside it, declares the rest of the contract.
//
// The glue defines (EspIdfBuild.GlueSymbols, the Wi-Fi study's nine, section 7, and chipsharp_spill_registers since
// try/catch: the handoff of 2026-12-20, section 1), each called from:
//
//   __chipsharp_stack_limit       an address, the lowest the stack pointer may reach: every function that can recurse
//                                 compares it (ChipSharp.Backend.Llvm's LlvmStackChecks); a .set inside the program's
//                                 task's stack, with room below it for the overflow's message
//   chipsharp_stack_overflow      what such a function calls below the limit; it calls ChipSharp_Runtime_StackOverflow
//   chipsharp_console_write       Console.Write's bytes (chipsharp_console.c)                (chipsharp_hardware.h)
//   chipsharp_failure_write       a failure's message (espressif_failures.c)                  (chipsharp_hardware.h)
//   chipsharp_halt_failure        the stop after it (espressif_failures.c): a real, named function, where the QEMU
//                                 harness stops (tests/ChipSharp.Tests/Qemu/EspQemu.cs)         (chipsharp_hardware.h)
//   chipsharp_heap_memory         the heap's memory, one region (chipsharp_heap.c)
//   chipsharp_heap_check_thread   stops a heap call from any task but the program's, or from an interrupt (chipsharp_heap.c)
//   chipsharp_scan_stack          the register windows spilled, then scan(sp - 16 bytes, the stack's top) (chipsharp_heap.c)
//   chipsharp_spill_registers     the register windows onto the stack (chipsharp_catch.c, a program that catches only)
//
// and, besides: chipsharp_start_task (the generated main.c's app_main calls it: it starts the program's task, which runs
// chipsharp_entry, and returns), chipsharp_halt (after chipsharp_entry returns: real and named, for the same harness),
// and the hardware contract's functions HardwareContract.For(the target) lists (the features' among them).
//
// The program's objects define, for the glue: chipsharp_entry (the program), and ChipSharp_Runtime_StackOverflow and
// ChipSharp_Runtime_HeapInInterrupt (their messages, then the stop: espressif_failures.c).

#ifndef CHIPSHARP_ESPIDF_H
#define CHIPSHARP_ESPIDF_H

#include <stdint.h>
#include "chipsharp_hardware.h"

// the stack checks' limit: an address, not a variable (the glue sets it with .set)
extern char __chipsharp_stack_limit[];

__attribute__((noreturn)) void chipsharp_stack_overflow(void);
__attribute__((noreturn)) void ChipSharp_Runtime_StackOverflow(void);
__attribute__((noreturn)) void ChipSharp_Runtime_HeapInInterrupt(void);

void chipsharp_heap_memory(char **start, char **end);
void chipsharp_heap_check_thread(void);
void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to));
void chipsharp_spill_registers(void);

void chipsharp_start_task(void);

#endif
