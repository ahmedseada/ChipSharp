using ChipSharp.Hardware;
Timing.EveryMilliseconds(1);
for (var i = 0; i < 4; i++)
{
    data[0] = 11; ready = 1;            // the handler may read data[0] from here
    while (ready == 1) { }              // until it has
    data[0] = 22; ready = 3; ready = 2;
    Console.WriteLine(seen);
}
data[0] = 5; ready = 1; data[0] = 6; ready = 1; while (ready == 1) { }
Console.WriteLine("end");
partial class Program {
    static readonly int[] data = new int[1]; static volatile int ready; static volatile int seen;
    [Interrupt(Event.Timer)] static void Tick() { if (ready == 1) { seen = data[0]; ready = 0; } }
}
