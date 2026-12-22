// The air of a room on the Raspberry Pi Pico, every 5 seconds over the serial port (GPIO 0, 115200 baud), from whichever of
// four sensors are there: an SCD4x (CO2, temperature, humidity), an ENS160 and an SGP30 (volatile organic compounds) and a
// PMS5003 (dust). The board's LED is lit while the CO2 is 1000 ppm or more: time to open a window. Hobby sensors, not a safety
// alarm: they cannot warn of carbon monoxide, gas or a fire. Not yet tried on a real board.
//
//   CO2 500 ppm 25.0 C 37 %  ENS160 2 120 ppb  SGP30 125 ppb  PM2.5 23 PM10 30 ug/m3
//
// The three on I2C0, the dust sensor on UART1: README.md has the wiring. A sensor that still warms up says so. Build it with
// ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high

I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
Uart.Open(1, tx: 8, rx: 9, baud: 9600);
Pin.Output(Led);

var co2 = new Scd4x(bus: 0);
var air = new Ens160(bus: 0, Ens160Address.AddrHigh);     // most modules; new Ens160(bus: 0) with ADDR low
var gas = new Sgp30(bus: 0);
var dust = new Pms5003(port: 1);

// Open says whether a sensor is there. The SCD4x's readings come every 5 s, the others' need some time to be the room's
var hasCo2 = co2.Open();
var hasAir = air.Open();
var hasGas = gas.Open();
var hasDust = dust.Open();
if (!hasCo2 && !hasAir && !hasGas && !hasDust) Console.WriteLine("no sensor answers");

for (var second = 1; ; second++)
{
    Timing.DelayMilliseconds(1000);

    // the SGP30 wants to be asked every second; the others give what is new, and keep what they had
    if (hasCo2 && co2.Read())
    {
        // the air's warmth and water change what the other two read: they correct it once they know
        air.Climate(co2.CelsiusHundredths, co2.HumidityHundredths);
        gas.Humidity(co2.CelsiusHundredths, co2.HumidityHundredths);
        Pin.Write(Led, co2.Ppm >= 1000);
    }

    if (hasAir) air.Read();
    if (hasGas) gas.Read();
    if (hasDust) dust.Read();
    if (second % 5 != 0) continue;

    if (co2.Ppm > 0) Console.Write($"CO2 {co2.Ppm} ppm {co2.CelsiusHundredths / 100}.{Math.Abs(co2.CelsiusHundredths / 10 % 10)} C {co2.HumidityHundredths / 100} %  ");
    if (air.AirQuality > 0) Console.Write($"ENS160 {air.AirQuality} {air.Tvoc} ppb  ");
    else if (hasAir) Console.Write("ENS160 warms up  ");
    if (gas.EquivalentCo2 > 0) Console.Write($"SGP30 {gas.Tvoc} ppb  ");
    else if (hasGas) Console.Write("SGP30 warms up  ");
    if (dust.WarmingUp) Console.Write("PMS5003 warms up");
    else if (hasDust) Console.Write($"PM2.5 {dust.Pm25} PM10 {dust.Pm10} ug/m3");
    Console.WriteLine();
}
