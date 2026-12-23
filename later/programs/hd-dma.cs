// the doc's example: a DMA copies a buffer the program fills (no object: the AXI SRAM is free)
using ChipSharp.Hardware;

for (uint i = 0; i < Dma.Words; i++)
{
    Registers.Write(Dma.Source + 4 * i, i * 3);
}

Registers.Write(Dma.ClockEnable, Registers.Read(Dma.ClockEnable) | Dma.Dma2Clock);
Registers.Write(Dma.StreamCount, Dma.Words);
Registers.Write(Dma.StreamFrom, Dma.Source);
Registers.Write(Dma.StreamTo, Dma.Target);
Registers.Write(Dma.StreamControl, Dma.MemoryToMemory | Dma.WholeWords | Dma.Enable);

while ((Registers.Read(Dma.Status) & Dma.Complete) == 0)
{
}

Console.WriteLine(Registers.Read(Dma.Target + 4 * 5));

static class Dma
{
    public const uint Words = 64, Source = 603_979_776, Target = Source + 1024;
    public const uint ClockEnable = 1_476_543_704, Dma2Clock = 2;
    public const uint Status = 1_073_873_920, Complete = 32;
    public const uint StreamControl = Status + 16, StreamCount = Status + 20, StreamFrom = Status + 24, StreamTo = Status + 28;
    public const uint MemoryToMemory = 128, WholeWords = 22_016, Enable = 1;
}
