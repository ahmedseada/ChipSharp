// Reads an MPU-6050 accelerometer and gyroscope over I2C, and prints what it measures over the serial port (GPIO 0,
// 115200 baud) twice a second, with no heap:
//
//   MPU-6050 at address 104, WHO_AM_I 104
//   acceleration (mg): x 500, y -250, z 1000; rotation (degrees/s): x 10.0, y -5.0, z 0.0; temperature 24.00 C
//   ...
//
// Wiring (diagram.json has it for Wokwi): the MPU-6050's SDA to GP4 (pin 6) and SCL to GP5 (pin 7), I2C0; VCC to
// 3V3, GND to GND, AD0 to GND or open, so that it answers at address 104. I2c.Open turns the Pico's pull-ups on,
// which is enough for short wires; longer ones want 4.7 kOhm resistors from SDA and SCL to 3V3.
//
// The MPU-6050 keeps its settings and measurements in 8-bit registers, numbered as its register map has them. To read
// one, the program writes the register's number and then reads from it on, both in one transfer with a repeated start
// between: I2c.ReadByte for one register, I2c.ReadRegisters for several; I2c.WriteByte writes one. The measurements
// are 16-bit values, most significant byte first, which BinaryPrimitives takes apart. Their buffer is a span of
// stackalloc: nothing allocates, so the program needs no heap.
//
// Build it with ChipSharp for the target "pico":
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\PicoI2cMpu6050.dll -t pico
// and run it in the simulator with a simulated MPU-6050 on I2C0:
//   node tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoI2cMpu6050.uf2 --i2c 0:104=mpu6050 --ms 1200

using System;
using System.Buffers.Binary;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;
const int Address = Mpu6050.Address;   // 104, with AD0 low (Mpu6050Address.Ad0High with it high)

// the registers, as InvenSense's register map (RM-MPU-6000A-00) numbers them
const int WhoAmI = 117;                // reads 104
const int PowerManagement = 107;       // 64 after power-up: asleep
const int Measurements = 59;           // acceleration X, Y, Z, temperature, rotation X, Y, Z: 14 bytes

I2c.Open(Bus, sda: 4, scl: 5, frequency: 400_000);

var identity = I2c.ReadByte(Bus, Address, WhoAmI);   // -1 when nothing answers
if (identity < 0)
{
    Console.WriteLine("No MPU-6050 answers at address 104: check its wiring.");
    return;
}

Console.WriteLine($"MPU-6050 at address {Address}, WHO_AM_I {identity}");

// wake it up: clear the SLEEP bit (the ranges stay the smallest: 2 g, 250 degrees per second)
I2c.WriteByte(Bus, Address, PowerManagement, 0);

Span<byte> data = stackalloc byte[14];
while (true)
{
    if (I2c.ReadRegisters(Bus, Address, Measurements, data))
    {
        Report(data);
    }
    else
    {
        Console.WriteLine("The MPU-6050 did not answer.");
    }

    Timing.DelayMilliseconds(500);
}

partial class Program
{
    // In the smallest ranges: 16384 per g, 131 per degree per second; and degrees Celsius = raw / 340 + 36.53.
    static void Report(ReadOnlySpan<byte> data)
    {
        int ax = BinaryPrimitives.ReadInt16BigEndian(data);
        int ay = BinaryPrimitives.ReadInt16BigEndian(data[2..]);
        int az = BinaryPrimitives.ReadInt16BigEndian(data[4..]);
        int temperature = BinaryPrimitives.ReadInt16BigEndian(data[6..]);
        int gx = BinaryPrimitives.ReadInt16BigEndian(data[8..]);
        int gy = BinaryPrimitives.ReadInt16BigEndian(data[10..]);
        int gz = BinaryPrimitives.ReadInt16BigEndian(data[12..]);

        Console.Write($"acceleration (mg): x {ax * 1000 / 16384}, y {ay * 1000 / 16384}, z {az * 1000 / 16384}");
        Console.Write("; rotation (degrees/s): x ");
        WriteTenths(gx * 10 / 131);
        Console.Write(", y ");
        WriteTenths(gy * 10 / 131);
        Console.Write(", z ");
        WriteTenths(gz * 10 / 131);

        // hundredths of a degree: (raw / 340 + 36.53) * 100
        int hundredths = (temperature * 100 + 1_242_020) / 340;
        Console.WriteLine($"; temperature {hundredths / 100}.{hundredths % 100:D2} C");
    }

    // A number of tenths with its one decimal, e.g. -50 as -5.0.
    static void WriteTenths(int tenths)
    {
        if (tenths < 0)
        {
            Console.Write('-');
            tenths = -tenths;
        }

        Console.Write($"{tenths / 10}.{tenths % 10}");
    }
}
