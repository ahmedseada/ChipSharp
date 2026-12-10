// ChipSharp runtime for Xtensa chips without the windowed register option (the call0 ABI: the ESP8266's LX106): what
// happens when a program does something .NET throws an exception for, on a chip whose runtime does not say it another
// way. The windowed runtime's xtensa_failures.c, the same weak functions, with the call0 core's failure stop (below).
//
// ChipSharp has no exceptions yet, so the program stops the way a failure does (chipsharp_halt_failure): at a
// breakpoint, BREAK 1, 15, so that a debugger (or the simulator) stops there; without one, BREAK is a debug exception,
// whose vector (xtensa_call0_vectors.S, VECBASE + 0x10 on the LX106) sleeps for good. A chip with a console says what
// happened first: its runtime defines these functions again (the RP2040's do it in rp2040_failures.c, over UART0), and since these are
// weak, the linker takes the chip's. The functions are those of the armv6m runtime (armv6m_failures.c), with the same
// names and meanings:
//
//   ChipSharp_Runtime_IndexOutOfRange    an array index outside the array (IndexOutOfRangeException)
//   ChipSharp_Runtime_DivideByZero       a whole number divided by zero, x / 0 or x % 0 (DivideByZeroException): the
//                                        code generator checks before QUOS and friends (which would raise the
//                                        IntegerDivideByZero exception), and so does the runtime's 64-bit division
//                                        (riscv32_helpers.c, shared with the RISC-V runtime)
//   ChipSharp_Runtime_TimeSpan...        a TimeSpan too long, or NaN given to one (ChipSharp.Library's System.TimeSpan)
//   ChipSharp_Runtime_NegateOverflow     the negative of the smallest value, e.g. -TimeSpan.MinValue
//   ChipSharp_Runtime_NullReference      a field, element or method of null (NullReferenceException)
//   ChipSharp_Runtime_OutOfMemory        an object that does not fit in the heap (OutOfMemoryException)
//   ChipSharp_Runtime_Overflow           an array of a negative length, int.MinValue / -1 (OverflowException)
//   ChipSharp_Runtime_HeapInInterrupt    an interrupt handler that makes an object, which it never may
//   ChipSharp_Runtime_ArgumentOutOfRange, LengthOutOfRange, DestinationTooShort, DataMisaligned
//                                        a span's start or length outside it, too few bytes for MemoryMarshal.Read or
//                                        Write, a CopyTo a shorter span, a MemoryMarshal.Cast this chip cannot read
//   ChipSharp_Runtime_Unhandled          C#'s throw: an exception nothing catches, with its ToString()
//   ChipSharp_Runtime_InvalidCast        a cast to a type the object is not of (InvalidCastException)
//   ChipSharp_Runtime_EnumCompareType    IComparable's CompareTo of a boxed enum and a box of another type
//   ChipSharp_Runtime_ArrayNull, ...     the arguments of the methods of System.Array (Array.Copy, Fill, IndexOf, ...)
//   ChipSharp_Runtime_ArithmeticNaN, ...MinMax..., RoundingDigits, InvalidMidpointRounding
//                                        the methods of System.Math
//
// And the hardware contract's (chipsharp_hardware.h) failure output and stop, for code shared with the other chips:
//
//   chipsharp_failure_write              where a failure's message goes: nowhere here (weak; a chip's console)
//   chipsharp_halt_failure               the failure stop: chipsharp_before_halt, then BREAK (then WAITI forever)

#include "chipsharp_hardware.h"

__attribute__((noreturn)) static void fail(void)
{
    chipsharp_halt_failure();
}

__attribute__((weak, noreturn)) void ChipSharp_Runtime_IndexOutOfRange(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DivideByZero(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_TimeSpanOverflow(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_TimeSpanOutOfRange(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_TimeSpanNaN(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_TimeSpanNaNFactor(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_TimeSpanNaNDivisor(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_TimeSpanDurationOverflow(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_NegateOverflow(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_NullReference(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_OutOfMemory(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_Overflow(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_HeapInInterrupt(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_ArgumentOutOfRange(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_LengthOutOfRange(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DestinationTooShort(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DataMisaligned(void) { fail(); }

__attribute__((weak, noreturn)) void ChipSharp_Runtime_InvalidCast(const char *from, const char *to)
{
    (void)from;
    (void)to;
    fail();
}

__attribute__((weak, noreturn)) void chipsharp_fail(const char *message) { (void)message; fail(); }

__attribute__((weak, noreturn)) void ChipSharp_Runtime_EnumCompareType(const char *passed, const char *type)
{
    (void)passed;
    (void)type;
    fail();
}
__attribute__((weak, noreturn)) void ChipSharp_Runtime_ArrayNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_SourceArrayNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DestinationArrayNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_SourceArrayTooShort(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DestinationArrayTooShort(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_HugeSourceIndex(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_HugeDestinationIndex(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_HugeLength(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_HugeIndex(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_StartIndexPastEnd(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_StartIndexAtEnd(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_CountOutOfRange(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_NegativeIndex(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_NegativeLength(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_NegativeNewSize(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_InvalidOffsetLength(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_MatchNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_ActionNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_ConverterNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_ComparisonNull(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DelegateTypes(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_LengthBelowZero(int value) { (void)value; fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_SourceIndexBelowZero(int value) { (void)value; fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_DestinationIndexBelowZero(int value) { (void)value; fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_Unhandled(const void *text) { (void)text; fail(); }

// the methods of System.Math: Sign of NaN, Clamp given a min above its max, Round given too many digits or a
// MidpointRounding that is none of its five
__attribute__((weak, noreturn)) void ChipSharp_Runtime_ArithmeticNaN(void) { fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_MinMaxInt64(long long min, long long max)
{
    (void)min;
    (void)max;
    fail();
}

__attribute__((weak, noreturn)) void ChipSharp_Runtime_MinMaxUInt64(unsigned long long min, unsigned long long max)
{
    (void)min;
    (void)max;
    fail();
}

__attribute__((weak, noreturn)) void ChipSharp_Runtime_MinMaxFloat64(double min, double max)
{
    (void)min;
    (void)max;
    fail();
}

__attribute__((weak, noreturn)) void ChipSharp_Runtime_MinMaxFloat32(float min, float max)
{
    (void)min;
    (void)max;
    fail();
}

__attribute__((weak, noreturn)) void ChipSharp_Runtime_RoundingDigits(int maximum) { (void)maximum; fail(); }
__attribute__((weak, noreturn)) void ChipSharp_Runtime_InvalidMidpointRounding(int mode) { (void)mode; fail(); }

// ---- The stack, and fatal errors ----------------------------------------------------------------------------------
//
//   chipsharp_stack_overflow           a function that checks the stack found it below __chipsharp_stack_limit (the
//                                      code generator's check, LlvmStackChecks): it would soon run into the variables
//                                      or the heap. The stack pointer may be below the stack already, so this masks
//                                      the interrupts (nothing of the program runs again), puts the stack pointer back
//                                      at the top of the stack, and calls ChipSharp_Runtime_StackOverflow there
//                                      (xtensa_call0_startup.S)
//   ChipSharp_Runtime_StackOverflow    says so ("Stack overflow.", .NET's words, on a chip with a console) and stops
//   chipsharp_fatal                    a fatal error, the whole line given (the heap verifier's, chipsharp_heap.c)

// chipsharp_stack_overflow itself is in xtensa_call0_startup.S, with the reset handler it is like

__attribute__((weak, noreturn)) void ChipSharp_Runtime_StackOverflow(void) { fail(); }
__attribute__((weak, noreturn)) void chipsharp_fatal(const char *message) { (void)message; fail(); }

__attribute__((weak)) void chipsharp_failure_write(const char *text, unsigned int count)
{
    (void)text;
    (void)count;
}

// The failure stop. BREAK stops a debugger, or the simulator; on the chip alone it is a debug exception, whose vector
// sleeps for good (xtensa_call0_vectors.S): the loop is for a debugger that goes on. The interrupts are masked up to
// XCHAL_EXCM_LEVEL (1 on the LX106: every level-1 interrupt), below the debug level (2, XCHAL_DEBUGLEVEL), so that the
// core takes BREAK (a debug exception is taken only while PS.INTLEVEL is below the debug level).
#if __has_include("chipsharp_outputs_off.h")
// A program that drives PWM outputs (only its build has chipsharp_outputs_off.h): the failure stop masks the interrupts
// (the software PWM's FRC1 among them) and takes the outputs low first (esp8266_pwm.c), before chipsharp_before_halt
void chipsharp_outputs_off(void);
#endif

__attribute__((noreturn)) void chipsharp_halt_failure(void)
{
#if __has_include("chipsharp_outputs_off.h")
    unsigned int masked;
    __asm__ volatile("rsil %0, 1" : "=r"(masked) : : "memory");
    (void)masked;
    chipsharp_outputs_off();
#endif
    chipsharp_before_halt();
    unsigned int ps;
    __asm__ volatile("rsil %0, 1" : "=r"(ps) : : "memory");
    (void)ps;
    for (;;)
    {
        __asm__ volatile("break 1, 15\n\twaiti 1" ::: "memory");
    }
}
