// page: docs/components/timing-protocol-parts.md
// counts: flash
// rows: Ultrasonic Dht OneWire Ds18b20 Hx711 over TimingCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: IrNec Keypad over PinCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// held: IrNec pico: | `IrNec` (polled) ... | #
// held: IrNec uno: | `IrNec` (polled) ... | ... | #
//
// The parts whose protocol is in the pins' times. The programs of the *DriverSizeTests (PartSizes).

using System.Diagnostics;

long total = Stopwatch.GetTimestamp() + Environment.TickCount;
Pin.Output(Board.A);
Pin.Write(Board.A, Pin.Read(Board.B));
Pin.Input(Board.B);
Pin.Input(Board.C, Pull.Up);
Timing.DelayMicroseconds(10);
Timing.DelayMilliseconds(1);
#if !(IrNec || Keypad || PinCalls)
var state = Interrupts.Off();
Pin.Low(Board.D);
Pin.Release(Board.D);
Interrupts.Restore(state);
total += Pin.PulseIn(Board.E, true, 1000);
#endif
#if Ultrasonic
var sonar = new Ultrasonic(Board.F, Board.G);
total += sonar.Centimeters() + sonar.Millimeters(25);
#elif Dht
var air = new Dht(Board.F);
if (air.Read()) total += air.CelsiusTenths + air.HumidityTenths;
#elif OneWire || Ds18b20
var bus = new OneWire(Board.F);
var search = default(OneWireSearch);
while (bus.Search(ref search, out var rom)) total += OneWire.Family(rom);
#if OneWire
const byte ConvertTemperature = 68;
if (bus.Reset())
{
    bus.Skip();
    bus.Write(ConvertTemperature);
    total += bus.Read();
}
#else
var water = new Ds18b20(bus);
if (water.ConvertAndWait() && water.Read()) total += water.CelsiusHundredths;
#endif
#elif Hx711
var scale = new Hx711(Board.F, Board.G);
scale.CountsPerUnit = 420;
if (scale.Tare() && scale.Units(out var grams)) total += grams;
#elif IrNec
var remote = new IrNec(Board.F);
if (remote.Receive(out var address, out var command, out var repeat) && !repeat) total += address + command;
#elif Keypad
var keys = new Keypad(Board.A, Board.B, Board.C, Board.D, Board.E, Board.F, Board.G, Board.H);
total += keys.Read();
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, total > 5);
