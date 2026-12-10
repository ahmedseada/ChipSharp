// ChipSharp runtime, shared: the sign that the program drives PWM or DAC outputs (ChipSharp.Hardware.Pwm, Dac), which go
// off when it stops as a failure.
//
// Only the build of a program that calls Pwm.Output or Dac.Output has this file: the code generators add it to the code
// of such a program (ChipSharp.Abstractions' OutputsOffRuntime). It declares nothing. Each architecture's failure stop
// (its chipsharp_halt_failure) and the fault handlers that stop for good ask whether it is there, and when it is, turn
// the program's interrupts off and call the chip runtime's chipsharp_outputs_off first, before anything else:
//
//   #if __has_include("chipsharp_outputs_off.h")
//   void chipsharp_outputs_off(void);
//   #define CHIPSHARP_OUTPUTS_OFF 1
//   #endif
//   ...
//   #if defined(CHIPSHARP_OUTPUTS_OFF)
//       <the interrupts off: no handler of the program's runs again to start an output>
//       chipsharp_outputs_off();
//   #endif
//
// chipsharp_outputs_off, in the chip's PWM file (and DAC file), takes every PWM output low, a plain output of the pin
// driven low, its timer's channel off, and every DAC output to 0 V and then off, as Dac.Stop does. So a supply stage
// that a PWM output (through an RC filter) or a DAC drives is no longer driven when the program has failed: an exception
// nothing catches, a failure message, a stack overflow, a fault of the CPU the runtime traps.
//
// The build of a program without Pwm.Output and Dac.Output has no such file: its runtime is compiled exactly as it always
// was, and the program is the same, byte for byte.

#ifndef CHIPSHARP_OUTPUTS_OFF_H
#define CHIPSHARP_OUTPUTS_OFF_H
#endif
