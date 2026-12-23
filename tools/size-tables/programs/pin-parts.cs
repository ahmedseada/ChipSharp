// page: docs/components/pin-pwm-serial-parts.md, and docs/targets/uno.md for the servo sweep
// counts: flash
// rows: Button Encoder Relay over PinCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: Buzzer Servo Motor over PwmCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: Gps over UartCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: ServoSweep: uno
// held: Gps pico: | `Gps` | #
// held: Gps uno: | `Gps` | ... | #
// held: ServoSweep uno: | A servo sweep on D9; ... | # KB;
//
// The pin, PWM and serial parts: each made and its members used once. The programs of the *DriverSizeTests (PartSizes).

using System.Diagnostics;

#if ServoSweep
var sweep = new Servo(Board.Pwm);
for (var angle = 0; ; angle = angle < 180 ? angle + 1 : 0)
{
    sweep.Angle(angle);
    Timing.DelayMilliseconds(15);
}
#else
long total = Stopwatch.GetTimestamp() + Environment.TickCount;
Pin.Output(Board.A);
Pin.Write(Board.A, Pin.Read(Board.B));
Pin.Input(Board.B);
Pin.Input(Board.C, Pull.Up);
Timing.DelayMicroseconds(10);
Timing.DelayMilliseconds(1);
#if Buzzer || Servo || Motor || PwmCalls
Pwm.Output(Board.Pwm, 50);
Pwm.PulseMicroseconds(Board.Pwm, 1500);
Pwm.Stop(Board.Pwm);
#elif Gps || UartCalls
Uart.Open(Board.Port, Board.Tx, Board.Rx, 9600);
Uart.WriteByte(Board.Port, (byte)Uart.ReadByte(Board.Port));
#endif
#if Button
var button = new Button(Board.F);
if (button.Update() && button.Pressed) total++;
#elif Encoder
var knob = new Encoder(Board.F, Board.G);
total += knob.Update() + knob.Position;
#elif Relay
var relay = new Relay(Board.F);
relay.On();
relay.Toggle();
if (relay.IsOn) total++;
#elif Buzzer
var buzzer = new Buzzer(Board.Pwm);
buzzer.Play(Note.A4, 100);
buzzer.Tone(2000);
buzzer.Off();
#elif Servo
var arm = new Servo(Board.Pwm);
arm.Angle(45);
arm.Pulse(1500);
arm.Stop();
#elif Motor
var motor = new Motor(Board.Pwm, Board.F, Board.G);
motor.Speed(60);
motor.Brake();
motor.Coast();
#elif Gps
var gps = new Gps();
if (gps.Update(Board.Port) > 0 && gps.Fix) total += gps.Latitude + gps.Longitude + gps.Satellites;
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, total > 5);
#endif
