// ChipSharp runtime for STM8 chips: how a program stops.
//
// How a program stops, for a simulator to tell (as on the other chips: a breakpoint is a failure, a CPU asleep for good
// the end): break means it failed, and a debugger (SWIM) stops there; halt with nothing left to wake the chip means it
// has finished. halt stops the CPU and every clock until an external interrupt (a pin's, EXTI) or the auto wake-up
// (AWU) comes; it turns interrupts on itself (I1:I0 to 10), so the chip runtime's chipsharp_before_halt turns off every
// interrupt that could wake it. Without a debugger break does nothing (it is a NOP), and the loop around halt keeps the
// chip there.
//
//   chipsharp_halt           the program has ended: chipsharp_before_halt, interrupts off, then halt forever
//   chipsharp_halt_failure   the program failed (stm8_failures.c, chipsharp_hardware_failure): chipsharp_before_halt,
//                            interrupts off, break, then halt forever

#include "chipsharp_hardware.h"

void chipsharp_halt(void)
{
    chipsharp_before_halt();
    __asm__("sim");
    for (;;)
    {
        __asm__("halt");
    }
}

#if __has_include("chipsharp_outputs_off.h")
// A program that drives PWM outputs (only its build has chipsharp_outputs_off.h): the failure stop turns interrupts off
// and the outputs low first (stm8s103f3_pwm.c), before chipsharp_before_halt: halt stops TIM2's clock, which would hold
// each output at the level it had
void chipsharp_outputs_off(void);
#endif

void chipsharp_halt_failure(void)
{
#if __has_include("chipsharp_outputs_off.h")
    __asm__("sim");
    chipsharp_outputs_off();
#endif
    chipsharp_before_halt();
    __asm__("sim");
    __asm__("break");
    for (;;)
    {
        __asm__("halt");
    }
}
