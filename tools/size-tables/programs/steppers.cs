// page: docs/components/pin-pwm-serial-parts.md
// counts: flash
// rows: Stepper StepDir StepDirAll over PinCalls: uno pico ch32v003-evt
// held: StepDirAll uno: | Every member, a ramped ... | #
// held: StepDirAll pico: | Every member, a ramped ... | ... | #
//
// The stepper motors' two parts: the 28BYJ-48's four coils, and STEP and DIR without a ramp and with every member.

using System.Diagnostics;

#if Stepper
var motor = new Stepper(in1: Board.A, in2: Board.B, in3: Board.C, in4: Board.D);
motor.Step(Values.Number);
motor.Move(Values.Number, stepsPerSecond: Values.Number);
while (motor.Moving) motor.Update();
motor.Release();
#elif StepDir
var axis = new StepDir(step: Board.A, dir: Board.B, enable: Board.C);
axis.Step(Values.Number, stepsPerSecond: Values.Number);
axis.Enable(false);
#elif StepDirAll
StepDir.Microsteps(Board.D, Board.E, Board.F, StepDir.A4988Mode(Values.Number));
StepDir.Microsteps(Board.D, Board.E, Board.F, StepDir.Drv8825Mode(Values.Number));
var axis = new StepDir(step: Board.A, dir: Board.B, enable: Board.C);
axis.Step(Values.Number, stepsPerSecond: Values.Number, acceleration: Values.Number);
axis.Move(Values.Number, stepsPerSecond: Values.Number, acceleration: Values.Number);
while (axis.Moving) axis.Update();
axis.Enable(false);
#elif PinCalls
Pin.Output(Board.A);
Pin.Output(Board.B);
Pin.Output(Board.C);
Pin.Output(Board.D);
Pin.Write(Board.A, Values.Number > 5);
Pin.Write(Board.B, Stopwatch.GetTimestamp() > Values.Number);
Timing.DelayMicroseconds(2);
#endif

/// <summary>A number the compiler cannot work out before the program runs.</summary>
static class Values
{
    static volatile int number = 42;
    public static int Number => number;
}
