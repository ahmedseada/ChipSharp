namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.ExternalFlash"/>: the arguments checked here, the same way on every
/// board (an offset or length below 0, a range past the flash's end, an Erase not in whole sectors stop the program with
/// an ArgumentOutOfRangeException, which needs no heap to say), then the runtime's functions (on the STM32H743,
/// stm32h743_external_flash.c), the bytes handed over as their first byte and their length. An empty span or a length
/// of 0 does nothing and gives true. Every SPI flash erases 4096-byte sectors and writes single bytes.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.ExternalFlash))]
internal static class ExternalFlash
{
    private const int Sector = 4096;

    public static int Size => ChipRuntime.ExternalFlashSize();

    public static int EraseSize => Sector;

    public static int WriteSize => 1;

    public static uint Address => ChipRuntime.ExternalFlashAddress();

    public static bool Read(int offset, Span<byte> buffer)
    {
        CheckRange(offset, buffer.Length);
        return buffer.IsEmpty || ChipRuntime.ExternalFlashRead(offset, ref buffer[0], buffer.Length);
    }

    public static bool Write(int offset, ReadOnlySpan<byte> data)
    {
        CheckRange(offset, data.Length);
        return data.IsEmpty || ChipRuntime.ExternalFlashWrite(offset, in data[0], data.Length);
    }

    public static bool Erase(int offset, int length)
    {
        if (length < 0)
        {
            Runtime.ThrowValue("The length to erase must not be negative.", "length", length);
        }

        CheckRange(offset, length);
        if ((offset & (Sector - 1)) != 0)
        {
            Runtime.ThrowValue(
                "ExternalFlash.Erase takes whole sectors: the offset must be a multiple of ExternalFlash.EraseSize.",
                "offset", offset);
        }

        if ((length & (Sector - 1)) != 0)
        {
            Runtime.ThrowValue(
                "ExternalFlash.Erase takes whole sectors: the length must be a multiple of ExternalFlash.EraseSize.",
                "length", length);
        }

        return length == 0 || ChipRuntime.ExternalFlashErase(offset, length);
    }

    /// <summary>
    /// Stops the program when <paramref name="offset"/> is outside the flash (0 to its size, the end included for 0
    /// bytes), or when <paramref name="length"/> bytes from it run past its end.
    /// </summary>
    private static void CheckRange(int offset, int length)
    {
        var size = ChipRuntime.ExternalFlashSize();
        if (offset < 0 || offset > size)
        {
            Runtime.ThrowValue("The offset must be inside the external flash: 0 to ExternalFlash.Size.", "offset", offset);
        }

        if (length > size - offset)
        {
            Runtime.ThrowValue("The range runs past the end of the external flash (ExternalFlash.Size bytes from offset 0).",
                "length", length);
        }
    }
}
