using System; using ChipSharp.Hardware;
Console.WriteLine("ready");
while (true) { if (Console.KeyAvailable) Console.WriteLine(Console.Read()); Timing.DelayMilliseconds(10); }
