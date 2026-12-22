// ChipSharp runtime for Padauk chips: their start-up and their stop, linked whole (they take the place of the
// PDK14 runtime's empty ones). The same on every chip and core (PDK13, PDK14, PDK15); what differs is padauk_clock.h's,
// written for the target, and whether the chip has port B (its header's PBDIER_ADDRESS: not on the PMS150C).
//
//   __sdcc_external_startup   what SDCC's start-up calls first, before the variables are set and main(), interrupts
//                             off; as easypdkprog (the Easy PDK programmer's tool, src/ChipSharp.Flasher.EasyPdkProg)
//                             needs it, and before anything else: on a chip with the factory's trim of the IHRC (the
//                             flash chips: "padauk.factoryIhrcTrim", call 0x7ed on the PFS154, a ret k that easypdkprog
//                             never erases; mov ihrcr, a) that trim, then the system clock CLKMD gives (padauk_clock.h:
//                             IHRC / 8, 2 MHz, for pfs154-bare; the IHRC and ILRC on and the watchdog off, which is on
//                             after reset), then at once the ten words of easypdkprog's calibration marker (Free-PDK's
//                             EASY_PDK_CALIBRATE_IHRC: and a, #k for 'R', 'C', 1, the system clock in hertz, 5000 mV
//                             and IHRCR's address), which it finds in the image and replaces, when it writes the
//                             program, with the IHRCR that makes the system clock exact. Without that (in a simulator,
//                             or written with --nocalibrate) they are ANDs that change nothing but A, and IHRCR keeps
//                             the trim, for 16 MHz. Then, on a chip with ROP (the code options: "ioRegisters.rop"), what
//                             "padauk.rop" gives (0: PA0's and PB0's interrupts, TM2 and TM3 on the IHRC's 16 MHz),
//                             after the marker, which easypdkprog wants at once after the clock. Returns 0: SDCC then
//                             sets the variables
//   chipsharp_chip_init       T16 counting microseconds for the delays, the clock and the timer event: the IHRC / 16,
//                             its interrupt (the clock's, once it is linked: padauk_clock.s) when bit 15 falls, as it
//                             goes round; every pin's digital input on (PADIER, PBDIER), so that Pin.Read reads it and
//                             its change can wake the chip: PADIER as the target's "padauk.padier" says (padauk_clock.h:
//                             0xff, or 0xf9 on the PMS150C, whose bits 2-1 are to stay 0)
//   chipsharp_before_halt     what the program's stop does first: no pin's change wakes the chip any more (PADIER,
//                             PBDIER off), so that stopsys stops it for good
//
// Sources: PFS154 datasheet V1.07: 5.4.3 (Table 3, CLKMD for each system clock), 5.5 (Timer16), 6.3 (CLKMD, 0x03:
// the same on every PDK14 chip), 6.6 (T16M), 6.8 (INTEGS), 6.9 and 6.10 (PADIER, PBDIER); the trim word and IHRCR
// (0x0b) from free-pdk's pdk-includes, device/pfs154.h. ROP (undocumented in the datasheets): free-pdk's
// device/periph/rop.h and its tutorial, "Code Options". The PMS150C's PADIER (bits 2-1 "keep 00"): PMS150C datasheet
// V1.13, 6.9 and 9.1.1.

#include "chipsharp_hardware.h"
#include "padauk_runtime.h"

unsigned char __sdcc_external_startup(void)
{
    __asm__(PADAUK_FACTORY_TRIM
            "mov a, #" PADAUK_CLKMD "\n"
            "mov.io 0x03, a\n"
            PADAUK_IHRC_CALIBRATION
            PADAUK_ROP);
    return 0;
}

void chipsharp_chip_init(void)
{
    T16M = T16M_CLOCK_IHRC | T16M_DIVIDER_DIV16 | T16M_INTERRUPT(7);
    INTEGS = INTEGS_T16_FALLING_MASK;
    PADIER = PADAUK_PADIER;
#ifdef PBDIER_ADDRESS
    PBDIER = 0xff;
#endif
    INTRQ = 0;
}

void chipsharp_before_halt(void)
{
    PADIER = 0;
#ifdef PBDIER_ADDRESS
    PBDIER = 0;
#endif
}
