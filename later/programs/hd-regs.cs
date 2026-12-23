// Registers in Renode: a buffer in the AXI SRAM written and read back by address, a GPIO register read and changed, the LED (PE3) through them, a delay between
using ChipSharp.Hardware;

const uint Buffer = 603_979_776, Words = 64;               // the AXI SRAM: free, as the program makes no object
const uint PortE = 1_476_530_176, Output = PortE + 20, SetReset = PortE + 24;

Pin.Output(67);                                            // PE3
for (uint i = 0; i < Words; i++)
{
    Registers.Write(Buffer + 4 * i, i * i + 7);
}

uint sum = 0;
for (uint i = 0; i < Words; i++)
{
    sum += Registers.Read(Buffer + 4 * i);
}

Console.WriteLine(sum);
for (var i = 0; i < 3; i++)
{
    Registers.Write(SetReset, 8);
    var on = Registers.Read(Output) & 8;
    Timing.DelayMilliseconds(5);
    Registers.Write(SetReset, 8u << 16);
    var off = Registers.Read(Output) & 8;
    Console.WriteLine($"{on} {off}");
}

Console.WriteLine("end");
