namespace ChipSharp.Bytecode;

/// <summary>
/// The layout of a ChipSharp bytecode image (a <c>.csbc</c> file): what the emitter writes, the C VM and the reference VM
/// read, and live upload sends as one blob. Every number is little-endian and read byte by byte (no field needs to be
/// aligned), but the image itself starts at an address that is a multiple of 8, so that the sections the VM uses in
/// place (the constant data, the pool) are aligned there. chipsharp_bytecode.h has every number here (see
/// <see cref="BytecodeHeader"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>The header</b>, 20 bytes, fixed for every version:
/// <code>
///  0  4 bytes  magic "CSBC"
///  4  u16      format version (<see cref="Version"/>)
///  6  u16      flags (<see cref="BytecodeFlags"/>: the pointer size, the byte order, the heap, the names, SMALL)
///  8  u32      total length of the image in bytes, the header included
/// 12  u32      CRC-32 (IEEE 802.3, as zlib computes it) of every byte after the header
/// 16  u16      the entry method: an index into the method table (C#'s Main, as chipsharp_entry runs it)
/// 18  u16      reserved, 0
/// </code>
/// </para>
/// <para>
/// <b>Two widths.</b> An image with <see cref="BytecodeFlags.Small"/> (one under 64 KB whose methods each have at most
/// 255 parameter, frame and operand stack cells and 127 return cells, and whose constant data's addresses lie in its
/// first 16384 pointer-sized words) writes its info block, method entries, relocations and roots with 16-bit fields;
/// any other with 32-bit ones (<see cref="FieldSize"/>). The emitter takes the small form whenever it can.
/// </para>
/// <para>
/// <b>The info block</b> follows at <see cref="InfoOffset"/>: <see cref="InfoFieldCount"/> fields, each u16 (small) or
/// u32 (wide), in the order of <see cref="InfoField"/>: the counts and sizes of the sections.
/// </para>
/// <para>
/// <b>The sections</b> follow the info block one after another, in this order, each right after the one before, but for
/// the pool and the constant data, which start at the next multiple of 8 (the bytes in between are 0):
/// <list type="number">
/// <item><b>Methods</b>: one entry per method, in index order. Small, 6 bytes: u16 where its code starts (from the start
/// of the code), u8 its parameter cells, u8 its frame cells (parameters included), u8 the most cells its operand stack
/// holds, u8 its return cells in bits 0 to 6 and, in bit 7, whether the runtime calls it (an interrupt handler). Wide, 12
/// bytes: u32 code offset, u16 parameter cells, u16 frame cells, u16 stack cells, u8 return cells, u8 flags
/// (<see cref="MethodFlags"/>).</item>
/// <item><b>Externals</b>: 6 bytes per external function the code calls (CALL_EXT's index): u16 its index in the stable
/// list (<see cref="BytecodeAbi.Externals"/>, of version <see cref="InfoField.Abi"/>) or <see cref="NotInAbi"/>; u32 its
/// signature, 3 bits a value (<see cref="ExternalSignature"/>): bits 0 to 2 what it returns, then each parameter's, in
/// order, until a 0 (at most 9 parameters). <see cref="BytecodeProgram.Externals"/> has each one's TIR name, C symbol and
/// TIR types.</item>
/// <item><b>Data symbols</b>: a u16 per symbol of the runtime's data the image names (LD_SYM's index, SYMBOL
/// relocations): its index in <see cref="BytecodeAbi.DataSymbols"/> (e.g. chipsharp_string_type), or
/// <see cref="NotInAbi"/>.</item>
/// <item><b>Interrupts</b>: 4 bytes per handler the runtime calls: u16 the method, u16 the number of its interrupt
/// (the handler a native build exports as <c>chipsharp_isr_irq&lt;number&gt;</c>).</item>
/// <item><b>Relocations</b>: one per pointer-sized field of the constant data that holds an address, in the order of
/// their fields. Small, a u16: bits 0 to 13 the field's offset in the constant data divided by the pointer's size, or in
/// bytes where a pointer has 2 (<see cref="SmallRelocationUnit"/>: the layout aligns nothing there, as on an AVR and the
/// STM8, whose fields start at any byte), bits 14
/// and 15 its kind (<see cref="RelocationKind"/>). Wide, a u32: bits 0 to 29 the field's offset in bytes, bits 30 and 31
/// its kind. The field holds, in the target's byte order, what the kind says; the VM (or what installs the image)
/// writes the address in its place before the program runs.</item>
/// <item><b>Roots</b>: one per run of refs in the statics, which the garbage collector reads as roots: the offset of
/// the first in the statics, then how many follow one another, each a u16 (small) or u32 (wide).</item>
/// <item><b>Statics' initial values</b>: the first bytes of the statics (C#'s static fields, in RAM, 8-byte aligned,
/// <see cref="InfoField.StaticsSize"/> bytes), as they start; the rest start at zero. No address is among them.</item>
/// <item><b>The pool</b> (8-byte aligned): 8-byte constants (an i64 or f64, in the target's byte order) that LDK64
/// pushes.</item>
/// <item><b>The constant data</b> (8-byte aligned): constant globals, tables, string literals (constant objects) and type
/// descriptors, laid out for the target as <c>TirLayout</c> lays them out, read in place (flash on a chip). The data
/// without addresses comes first; from <see cref="InfoField.ConstRelocatedStart"/> on comes the data with relocations
/// (descriptors, constant objects, address tables), so a VM that cannot write its flash may copy only that part to
/// RAM.</item>
/// <item><b>The code</b>: each method's instructions (see <see cref="Opcode"/>), one after another.</item>
/// <item><b>Names</b> (with <see cref="BytecodeFlags.HasNames"/>, else 0 bytes): NUL-terminated UTF-8, each method's
/// name in index order, then each external's C symbol, then each data symbol's, for the disassembler.</item>
/// </list>
/// </para>
/// <para>
/// <b>Running it.</b> The VM places the statics (8-byte aligned, the initial values, then zeros) and applies the
/// relocations; when the image uses the heap (<see cref="BytecodeFlags.UsesHeap"/>) it sets the heap up with the roots
/// (chipsharp_heap_initialize); then it runs the entry method, which takes nothing and returns an i32 (the program's exit
/// code) or nothing (0). A function word (LD_FN, METHOD relocations, what CALLI calls) is the VM's own encoding of a
/// method index, never a C function's address; the image only ever holds method indices.
/// </para>
/// </remarks>
public static class BytecodeFormat
{
    /// <summary>The magic, the first 4 bytes: "CSBC".</summary>
    public static ReadOnlySpan<byte> Magic => "CSBC"u8;

    /// <summary>The format version this emitter writes.</summary>
    public const int Version = 2;

    /// <summary>The bytes of the header.</summary>
    public const int HeaderSize = 20;

    /// <summary>Where the magic is in the header.</summary>
    public const int MagicOffset = 0;

    /// <summary>Where the format version (u16) is in the header.</summary>
    public const int VersionOffset = 4;

    /// <summary>Where the flags (u16) are in the header.</summary>
    public const int FlagsOffset = 6;

    /// <summary>Where the total length (u32) is in the header.</summary>
    public const int LengthOffset = 8;

    /// <summary>Where the CRC-32 (u32) of everything after the header is.</summary>
    public const int CrcOffset = 12;

    /// <summary>Where the entry method's index (u16) is in the header.</summary>
    public const int EntryOffset = 16;

    /// <summary>Where the reserved u16 is in the header.</summary>
    public const int ReservedOffset = 18;

    /// <summary>Where the info block starts: right after the header.</summary>
    public const int InfoOffset = HeaderSize;

    /// <summary>How many fields the info block has (<see cref="InfoField"/>).</summary>
    public const int InfoFieldCount = 15;

    /// <summary>The bytes of a small method entry.</summary>
    public const int SmallMethodEntrySize = 6;

    /// <summary>The bytes of a wide method entry.</summary>
    public const int WideMethodEntrySize = 12;

    /// <summary>The bytes of an externals table entry.</summary>
    public const int ExternalEntrySize = 6;

    /// <summary>The bytes of a data-symbol table entry.</summary>
    public const int DataSymbolEntrySize = 2;

    /// <summary>The bytes of an interrupts table entry.</summary>
    public const int InterruptEntrySize = 4;

    /// <summary>The bytes of a pool entry.</summary>
    public const int PoolEntrySize = 8;

    /// <summary>An external's or data symbol's index in the stable list when it is not in it (an embedded build only).</summary>
    public const int NotInAbi = 0xFFFF;

    /// <summary>The most parameters an external's signature holds.</summary>
    public const int MostSignatureParameters = 9;

    /// <summary>The bits of a wide relocation that hold the offset of its field (in bytes).</summary>
    public const uint WideRelocationOffsetMask = 0x3FFF_FFFF;

    /// <summary>Where a wide relocation's kind starts.</summary>
    public const int WideRelocationKindShift = 30;

    /// <summary>The bits of a small relocation that hold the offset of its field (in <see cref="SmallRelocationUnit"/>s).</summary>
    public const int SmallRelocationOffsetMask = 0x3FFF;

    /// <summary>
    /// What a small relocation's offset counts, in bytes: a byte where pointers have 2 (the layouts of those chips, an
    /// AVR's and the STM8's, align nothing, so a field holding an address may start at any byte, an odd one too), else
    /// the pointer's size. An image whose field is not at a multiple of it takes the wide form.
    /// </summary>
    public static int SmallRelocationUnit(int pointerSize) => pointerSize == 2 ? 1 : pointerSize;

    /// <summary>Where a small relocation's kind starts.</summary>
    public const int SmallRelocationKindShift = 14;

    /// <summary>The bit of a small method entry's last byte that says the runtime calls it.</summary>
    public const int SmallMethodExported = 0x80;

    /// <summary>The bytes of each field of the info block, of each half of a root, and of a relocation: 2 small, 4 wide.</summary>
    public static int FieldSize(bool small) => small ? 2 : 4;

    /// <summary>The fields of the info block, in order: field i is at <see cref="InfoOffset"/> + i times the field size.</summary>
    public static class InfoField
    {
        /// <summary>The version of the stable list of externals (<see cref="BytecodeAbi.Version"/>) the externals table indexes.</summary>
        public const int Abi = 0;

        /// <summary>The most alignment of the layout (1 on an AVR); 0 when every type is aligned to its size.</summary>
        public const int MaxAlignment = 1;

        /// <summary>How many methods.</summary>
        public const int MethodCount = 2;

        /// <summary>How many externals.</summary>
        public const int ExternalCount = 3;

        /// <summary>How many data symbols.</summary>
        public const int DataSymbolCount = 4;

        /// <summary>How many interrupt handlers.</summary>
        public const int InterruptCount = 5;

        /// <summary>How many relocations.</summary>
        public const int RelocationCount = 6;

        /// <summary>How many root runs.</summary>
        public const int RootCount = 7;

        /// <summary>How many 8-byte entries the pool has.</summary>
        public const int PoolCount = 8;

        /// <summary>The bytes of the statics, in RAM.</summary>
        public const int StaticsSize = 9;

        /// <summary>How many of the statics' first bytes have initial values (the rest start at zero).</summary>
        public const int StaticsInitSize = 10;

        /// <summary>The bytes of the constant data.</summary>
        public const int ConstSize = 11;

        /// <summary>Where in the constant data the part with relocations starts (the part before has no address).</summary>
        public const int ConstRelocatedStart = 12;

        /// <summary>The bytes of the code.</summary>
        public const int CodeSize = 13;

        /// <summary>The bytes of the names (0 without them).</summary>
        public const int NamesSize = 14;
    }
}

/// <summary>The flags of the header (u16).</summary>
[Flags]
public enum BytecodeFlags
{
    None = 0,

    /// <summary>The pointer size, bits 0 and 1: 0 for 2 bytes, 1 for 4, 2 for 8 (see <see cref="BytecodeFlagsExtensions"/>).</summary>
    PointerSizeMask = 0x3,

    /// <summary>The target is big-endian: every value in the constant data, the pool, the statics and memory has its high byte first.</summary>
    BigEndian = 0x4,

    /// <summary>The program uses the heap: the VM sets it up, with the roots, before the entry method runs.</summary>
    UsesHeap = 0x8,

    /// <summary>The image has the names section.</summary>
    HasNames = 0x10,

    /// <summary>The info block, the method entries, the relocations and the roots have 16-bit fields (see <see cref="BytecodeFormat"/>).</summary>
    Small = 0x20,
}

/// <summary>The pointer size in <see cref="BytecodeFlags"/>.</summary>
public static class BytecodeFlagsExtensions
{
    /// <summary>The flags' pointer size: 2, 4 or 8 bytes.</summary>
    public static int PointerSize(this BytecodeFlags flags) => ((int)flags & 3) switch
    {
        0 => 2,
        1 => 4,
        2 => 8,
        _ => throw new InvalidDataException("The image's flags give no pointer size (bits 0 and 1 are both set)."),
    };

    /// <summary>The flags' bits for a pointer size of <paramref name="bytes"/>.</summary>
    public static BytecodeFlags ForPointerSize(int bytes) => bytes switch
    {
        2 => 0,
        4 => (BytecodeFlags)1,
        8 => (BytecodeFlags)2,
        _ => throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "Pointers have 2, 4 or 8 bytes."),
    };
}

/// <summary>The flags of a wide method entry (u8); a small one has the first in bit 7 of its last byte.</summary>
[Flags]
public enum MethodFlags
{
    None = 0,

    /// <summary>The runtime calls it: an interrupt handler's entry (the interrupts table names it).</summary>
    Exported = 0x1,
}

/// <summary>What a relocation's field holds, and what takes its place (a relocation's top 2 bits).</summary>
public enum RelocationKind
{
    /// <summary>An offset in the constant data: the constant data's address is added.</summary>
    Const = 0,

    /// <summary>An offset in the statics: the statics' address is added.</summary>
    Statics = 1,

    /// <summary>The index of a data symbol (the data-symbol table's): the symbol's address takes its place.</summary>
    Symbol = 2,

    /// <summary>A method's index: its function word takes its place (a method table's slot, a constant delegate's method).</summary>
    Method = 3,
}

/// <summary>The 3-bit values of an external's signature (see <see cref="BytecodeFormat"/>'s externals), and their letters.</summary>
public enum ExternalSignature
{
    /// <summary>Nothing: what a function of no result returns; the end of the parameters.</summary>
    Void = 0,

    /// <summary>An i32 (and bool, i8, i16): one cell.</summary>
    Int32 = 1,

    /// <summary>An i64: two cells.</summary>
    Int64 = 2,

    /// <summary>An f32: one cell.</summary>
    Float32 = 3,

    /// <summary>An f64: two cells.</summary>
    Float64 = 4,

    /// <summary>A ptr or ref: one cell, two with 8-byte pointers.</summary>
    Pointer = 5,

    /// <summary>A nint: one cell, two with 8-byte pointers.</summary>
    NativeInt = 6,

    /// <summary>A struct or array, its bytes in as many cells as hold them.</summary>
    Aggregate = 7,
}

/// <summary>Signatures packed and unpacked: 3 bits a value, the result first.</summary>
public static class ExternalSignatures
{
    /// <summary>The u32 of a signature.</summary>
    public static uint Pack(ExternalSignature returns, IReadOnlyList<ExternalSignature> parameters)
    {
        if (parameters.Count > BytecodeFormat.MostSignatureParameters || parameters.Any(p => p == ExternalSignature.Void))
        {
            throw new ArgumentException($"A signature holds at most {BytecodeFormat.MostSignatureParameters} parameters, none void.",
                nameof(parameters));
        }

        var bits = (uint)returns;
        for (var i = 0; i < parameters.Count; i++)
        {
            bits |= (uint)parameters[i] << (3 * (i + 1));
        }

        return bits;
    }

    /// <summary>What a signature returns, and its parameters.</summary>
    public static (ExternalSignature Returns, IReadOnlyList<ExternalSignature> Parameters) Unpack(uint bits)
    {
        var parameters = new List<ExternalSignature>();
        for (var i = 1; i <= BytecodeFormat.MostSignatureParameters && ((bits >> (3 * i)) & 7) != 0; i++)
        {
            parameters.Add((ExternalSignature)((bits >> (3 * i)) & 7));
        }

        return ((ExternalSignature)(bits & 7), parameters);
    }

    /// <summary>A signature as letters, its result first: <c>vpi</c> for <c>void f(ptr, i32)</c>.</summary>
    public static string Text(uint bits)
    {
        var (returns, parameters) = Unpack(bits);
        return string.Concat(parameters.Prepend(returns).Select(value => "vilfdpna"[(int)value]));
    }
}
