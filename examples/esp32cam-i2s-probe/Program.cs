// Does the ESP32's I2S clock run, and at the right speed? The first thing to run on a new ESP32-CAM, before I2S audio or
// the camera: both take their clock from the chip's 160 MHz PLL, which ChipSharp starts itself, and which no ChipSharp
// program has started on a real board yet. It needs no parts and no wires.
//
// It opens the I2S bus as for a microphone and counts the samples that arrive in a second, by the chip's own clock (which
// runs from the crystal, not from the PLL). What the data pin reads does not matter: samples arrive as fast as the I2S
// clock makes them, with or without a microphone. Two rates, 16000 and 48000 a second, then a line that says PASSED or
// which check FAILED, on the console (115200 baud), again and again. README.md says what each line means.
//
//   check 1   samples arrive at all: if not, the I2S clock does not run
//   check 2   they keep arriving
//   check 3   there are as many a second as were asked for, within 1%
//
// The pins: the clocks go out on GPIO 14 and 13, header pins that are no strapping pins and touch neither the camera, the
// PSRAM nor the flash LED; they are the microSD slot's CLK and D3, so take a card out first. The data comes in on GPIO 33,
// the red LED's, which is only read.
//
// Not yet tried on a real board: this program is how that is found out (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32CamI2sProbe.dll -t esp32-cam
// Flash:     chipsharp flash bin\Release\net10.0\Esp32CamI2sProbe.dll -t esp32-cam (see README.md)

using System.Diagnostics;
using ChipSharp.Hardware;

const int Clock = 14;        // the bit clock out (SCK): the microSD slot's CLK, on the header as IO14
const int WordSelect = 13;   // the word select out (WS): the slot's D3, on the header as IO13
const int Data = 33;         // the data in: the red LED's pin, on no header, read only

Span<int> samples = stackalloc int[64];
while (true)
{
    Console.WriteLine("I2S clock probe");
    var slow = Check(16_000, samples);
    var fast = Check(48_000, samples);
    Console.WriteLine(slow && fast
        ? "PASSED: the I2S clock runs at the right speed"
        : "FAILED: see the checks above");
    Console.WriteLine();
    Timing.DelayMilliseconds(3000);
}

// Counts the samples of a second at rate, and says what it found; true when all three checks passed.
static bool Check(int rate, Span<int> samples)
{
    // Available and never a plain Read: Read waits for samples, and would wait for good if the clock did not run
    I2s.Open(0, Clock, WordSelect, Data, dataOut: -1, rate, bits: 32, I2sChannels.Left);
    var good = Count(rate, samples);
    I2s.Close(0);
    return good;
}

static bool Count(int rate, Span<int> samples)
{
    // from just after a block of samples has arrived...
    if (!Next(samples, out _))
    {
        Console.WriteLine($"  {rate} a second: FAILED check 1: no sample came in 500 ms. The I2S clock does not run:");
        Console.WriteLine("    the chip's PLL did not start, or the I2S bus does not get its clock");
        return false;
    }

    // ...to just after the first one that comes a second or more later
    var start = Stopwatch.GetTimestamp();
    var count = 0;
    var elapsed = TimeSpan.Zero;
    while (elapsed.Ticks < TimeSpan.TicksPerSecond)
    {
        if (!Next(samples, out var came))
        {
            Console.WriteLine($"  {rate} a second: FAILED check 2: {count} samples came, then none for 500 ms");
            return false;
        }

        count += came;
        elapsed = Stopwatch.GetElapsedTime(start);
    }

    var measured = (int)((long)count * TimeSpan.TicksPerSecond / elapsed.Ticks);
    if (Math.Abs(measured - rate) <= rate / 100)
    {
        Console.WriteLine($"  {rate} a second: {measured} came, right");
        return true;
    }

    // every rate is the I2S bus's 160 MHz divided, so what came says how fast that clock is instead
    Console.WriteLine($"  {rate} a second: FAILED check 3: {measured} came. The I2S clock runs, at the wrong speed:");
    Console.WriteLine($"    about {(int)(160L * measured / rate)} MHz instead of 160");
    return false;
}

// Waits until samples have arrived, 500 ms at most, and takes them all; how many, or false when none came.
static bool Next(Span<int> samples, out int came)
{
    came = 0;
    var start = Stopwatch.GetTimestamp();
    var waiting = I2s.Available(0);
    while (waiting == 0)
    {
        if (Stopwatch.GetElapsedTime(start).Ticks > 500 * TimeSpan.TicksPerMillisecond)
        {
            return false;
        }

        waiting = I2s.Available(0);
    }

    while (waiting > 0)
    {
        var part = Math.Min(waiting, samples.Length);
        I2s.Read(0, samples[..part]);   // they have arrived already: this does not wait
        came += part;
        waiting -= part;
    }

    return true;
}
