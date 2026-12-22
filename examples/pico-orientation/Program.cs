// How a board lies in the room, on the Raspberry Pi Pico, five times a second over the serial port (GPIO 0, 115200 baud): the
// heading, roll and pitch from a BNO055, which works them out itself; or, without one, what an MPU-9250 measures, its
// acceleration, rotation and the direction of north for a board held flat. The LED is lit once the BNO055 is calibrated. Not
// yet tried on a real board.
//
//   heading 123.3 roll 1.5 pitch -2.0  calibrated 0300
//   99 -201 973 mg  10 -20 5 deg/s  north 306.3
//
// Either on I2C0: README.md has the wiring. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high

I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
Pin.Output(Led);
var pose = new Bno055(bus: 0);
var motion = new Mpu9250(bus: 0);

// one that is not there takes a second to say so (the BNO055 is that slow to start), so it is asked only here
var hasPose = pose.Open();
if (!hasPose && !motion.Open()) Console.WriteLine("no BNO055 and no MPU-9250");

while (true)
{
    // Read says false until Open has found the sensor, and when it has gone: then Open looks for it again
    if (hasPose && (pose.Read() || pose.Open() && pose.Read()))
    {
        Console.Write("heading ");
        Print(pose.HeadingTenths);
        Console.Write(" roll ");
        Print(pose.RollTenths);
        Console.Write(" pitch ");
        Print(pose.PitchTenths);

        // the whole, the gyroscope, the accelerometer, the magnetometer: 3 is done
        Console.WriteLine($"  calibrated {pose.SystemCalibration}{pose.GyroCalibration}{pose.AccelCalibration}{pose.MagnetometerCalibration}");
        Pin.Write(Led, pose.Calibrated);
    }
    else if (!hasPose && (motion.Read() || motion.Open() && motion.Read()))
    {
        Console.Write($"{motion.MilliG(motion.AccelX)} {motion.MilliG(motion.AccelY)} {motion.MilliG(motion.AccelZ)} mg  ");
        Console.Write($"{motion.MilliDegreesPerSecond(motion.GyroX) / 1000} {motion.MilliDegreesPerSecond(motion.GyroY) / 1000} {motion.MilliDegreesPerSecond(motion.GyroZ) / 1000} deg/s");
        if (motion.MagneticValid)
        {
            Console.Write("  north ");
            Print(motion.HeadingTenths);
        }

        Console.WriteLine();
    }

    Timing.DelayMilliseconds(200);
}

// Tenths with a point: -5 is -0.5.
static void Print(int tenths)
{
    var size = tenths < 0 ? -tenths : tenths;
    Console.Write($"{(tenths < 0 ? "-" : "")}{size / 10}.{size % 10}");
}
