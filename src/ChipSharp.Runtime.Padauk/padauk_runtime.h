// ChipSharp runtime for Padauk PDK14 chips (the PFS154 and the chips like it): what its files share. The chip's
// registers, interrupts and pins are those of the headers ChipSharp.Chips writes from chips/<chip>.json, which
// padauk_chip.h includes (<chip>_registers.h: SDCC's __sfr __at, one name for each register of the I/O space, the same
// names on every chip); the system clock, the factory's trim and the code options those of the target (padauk_clock.h);
// both written by the runtime for each build.
//
// Time is T16's count, which chipsharp_chip_init starts: the IHRC (16 MHz, trimmed) / 16, a count each microsecond
// whatever the system clock, read with ldt16 (padauk_t16.s). The delays watch it go by; the clock (padauk_clock.s) also
// counts its rounds, so that it has 48 bits of microseconds; the timer event (padauk_timer.s) wakes up through TM2 when
// the clock says its time has come. Most of the runtime is assembly, as SDCC's C keeps every value it works out in RAM
// of its own; the C here keeps its expressions simple for the same reason. The assembly reaches the I/O space by the
// names of padauk_io.inc (IO_PA, IO_TM2C, INT_TM2, ...), which the runtime writes from the chip's target file.
//
// A program's mistake (a pin that cannot do what it is asked, a frequency the chip cannot make) stops it with
// PADAUK_MISTAKE(): the failure stop at once, .NET's exception and message in a comment where it is found. The chips
// send no message, even on the console: chipsharp_hardware_failure would keep its numbers in RAM (18 bytes) and cost
// a word of program memory for each character of its text.

#ifndef PADAUK_RUNTIME_H
#define PADAUK_RUNTIME_H

#include "chipsharp_hardware.h"
#include "pdk14_runtime.h"
#include "padauk_chip.h"
#include "padauk_clock.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef unsigned long u32;
typedef long i32;
typedef unsigned long long u64;

#define PADAUK_MISTAKE() chipsharp_halt_failure()

// T16's count: microseconds (padauk_t16.s). The runtime's own global symbols keep the PFS154's names (pfs154_t16,
// pfs154_pin_of, pfs154_clock_*, pfs154_timer_*): SDCC's linker takes the library's modules in the order of its symbol
// hash table, and padauk_ names move the PFS154's code (4 of the 5 examples' images change).
u16 pfs154_t16(void);

#endif
