namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.SdBus"/>: the numbers every chip has alike checked here (a command's
/// 0 to 63, 1 or 4 data lines, a word 0 to 3, a block of 512 bytes; a mistake stops the program with an
/// ArgumentOutOfRangeException), then the chip runtime's functions (stm32f411_sdio.c, stm32h743_sdmmc.c, ...), which
/// check the pins and the clock and stop a program that has not opened the bus. A block is handed over as its first byte
/// and its length.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.SdBus))]
internal static class SdBus
{
    private const int Block = 512;

    public static void Open(int clock, int command, int data0, int data1, int data2, int data3) =>
        ChipRuntime.SdBusOpen(clock, command, data0, data1, data2, data3);

    public static void Close() => ChipRuntime.SdBusClose();

    public static int Clock(int hertz) => ChipRuntime.SdBusClock(hertz);

    public static void Width(int lines)
    {
        if (lines != 1 && lines != 4)
        {
            Runtime.ThrowValue("The SD bus has 1 or 4 data lines.", "lines", lines);
        }

        ChipRuntime.SdBusWidth(lines);
    }

    public static SdBusResult Command(int index, uint argument, SdResponse response)
    {
        CheckIndex(index);
        if ((uint)response > (uint)SdResponse.Long)
        {
            Runtime.ThrowValue("The answer must be one SdResponse names.", "response", (int)response);
        }

        return (SdBusResult)ChipRuntime.SdBusCommand(index, argument, (int)response);
    }

    public static uint Response(int word)
    {
        if ((uint)word > 3)
        {
            Runtime.ThrowValue("An answer on the SD bus has the words 0 to 3.", "word", word);
        }

        return ChipRuntime.SdBusResponse(word);
    }

    public static SdBusResult Read(int index, uint argument, Span<byte> block)
    {
        CheckIndex(index);
        CheckBlock(block.Length);
        return (SdBusResult)ChipRuntime.SdBusRead(index, argument, ref block[0], block.Length);
    }

    public static SdBusResult Write(int index, uint argument, ReadOnlySpan<byte> block)
    {
        CheckIndex(index);
        CheckBlock(block.Length);
        return (SdBusResult)ChipRuntime.SdBusWrite(index, argument, in block[0], block.Length);
    }

    /// <summary>Stops the program when <paramref name="index"/> is no command's number: they have 6 bits.</summary>
    private static void CheckIndex(int index)
    {
        if ((uint)index > 63)
        {
            Runtime.ThrowValue("A command on the SD bus is 0 to 63.", "index", index);
        }
    }

    /// <summary>Stops the program when a block is not 512 bytes long.</summary>
    private static void CheckBlock(int length)
    {
        if (length != Block)
        {
            Runtime.ThrowValue("A block on the SD bus is SdBus.BlockSize bytes, 512.", "block", length);
        }
    }
}

/// <summary><see cref="ChipSharp.Hardware.SdResponse"/>, with its values: the answer a command has, as the runtime takes it.</summary>
[Substitute(typeof(ChipSharp.Hardware.SdResponse))]
internal enum SdResponse
{
    None = 0,
    Short = 1,
    ShortBusy = 2,
    ShortNoCrc = 3,
    Long = 4,
}

/// <summary><see cref="ChipSharp.Hardware.SdBusResult"/>, with its values: how it went, as the runtime says it.</summary>
[Substitute(typeof(ChipSharp.Hardware.SdBusResult))]
internal enum SdBusResult
{
    Done = 0,
    NoResponse = 1,
    ResponseCrc = 2,
    DataTimeout = 3,
    DataCrc = 4,
    Busy = 5,
    Controller = 6,
}
