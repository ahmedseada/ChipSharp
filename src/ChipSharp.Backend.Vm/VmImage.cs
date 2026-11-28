using ChipSharp.Abstractions;
using ChipSharp.Bytecode;

namespace ChipSharp.Backend.Vm;

/// <summary>
/// What the glue reads of a bytecode image (ChipSharp.Bytecode's <see cref="BytecodeImage"/>): the sizes the VM's RAM
/// must have for it (the statics, the constant data with addresses, the roots), its interrupt handlers, whether it is
/// SMALL, and the opcodes its code uses, so that the VM is built with only those.
/// </summary>
public sealed class VmImage
{
    private VmImage(BytecodeImage image)
    {
        Image = image;
    }

    /// <summary>The image, read.</summary>
    public BytecodeImage Image { get; }

    /// <summary>The image's bytes.</summary>
    public ReadOnlySpan<byte> Bytes => Image.Bytes;

    /// <summary>Whether the program uses the heap.</summary>
    public bool UsesHeap => Image.UsesHeap;

    /// <summary>Whether the image's tables are the small ones (CHIPSHARP_BC_FLAG_SMALL).</summary>
    public bool Small => Image.Small;

    /// <summary>How many externals the externals table lists.</summary>
    public int ExternalCount => Image.Externals.Count;

    /// <summary>How many data symbols the data-symbol table lists.</summary>
    public int DataSymbolCount => Image.DataSymbols.Count;

    /// <summary>The bytes of the statics, in RAM.</summary>
    public long StaticsSize => Image.StaticsSize;

    /// <summary>The bytes of the constant data that holds addresses, which the VM copies to RAM to write them in.</summary>
    public long RelocatedConstSize => Image.ConstSize - Image.ConstRelocatedStart;

    /// <summary>How many runs of references the statics have: the collector's roots.</summary>
    public long RootCount => Image.Roots.Count;

    /// <summary>The interrupt handlers: each one's method and the symbol the runtime calls (chipsharp_isr_irq&lt;n&gt;).</summary>
    public IReadOnlyList<VmInterrupt> Interrupts() =>
        [.. Image.Interrupts.Select(i => new VmInterrupt(i.Method, $"chipsharp_isr_irq{i.Interrupt}"))];

    /// <summary>Every opcode the code uses, read instruction by instruction with the opcode table (RET always).</summary>
    public IReadOnlySet<Opcode> UsedOpcodes()
    {
        var bytes = Image.Bytes;
        var used = new HashSet<Opcode> { Opcode.Ret };
        var end = Image.CodeOffset + Image.CodeSize;
        for (var at = Image.CodeOffset; at < end;)
        {
            var info = OpcodeTable.Find(bytes[at])
                ?? throw Broken($"the byte 0x{bytes[at]:X2} at {at} of its code is no opcode");
            used.Add(info.Opcode);
            at += info.Size;
        }

        return used;
    }

    /// <summary>Reads an image, checking it (the magic, the version, the length, the CRC-32 and its sections).</summary>
    /// <exception cref="ChipSharpException">It is not a whole image of this version.</exception>
    public static VmImage Read(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        try
        {
            return new VmImage(BytecodeImage.Read(image));
        }
        catch (InvalidDataException e)
        {
            throw Broken(e.Message);
        }
    }

    /// <summary>The CRC-32 of zlib (IEEE 802.3), as the VM computes it.</summary>
    public static uint Crc32(ReadOnlySpan<byte> bytes) => Bytecode.Crc32.Compute(bytes);

    private static ChipSharpException Broken(string what) =>
        new($"The bytecode image is broken, which is a bug in ChipSharp (please report it): {what}");
}
