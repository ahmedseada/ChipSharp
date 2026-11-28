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
///  6  u16      flags (<see cref="BytecodeFlags"/>: the pointer size, the byte order, whether it uses the heap)
///  8  u32      total length of the image in bytes, the header included
/// 12  u32      CRC-32 (IEEE 802.3, as zlib computes it) of every byte after the header
/// 16  u16      the entry method: an index into the method table (C#'s Main, as chipsharp_entry runs it)
/// 18  u16      reserved, 0
/// </code>
/// </para>
/// <para>
/// <b>The info block</b> follows at <see cref="InfoOffset"/>: where each section is and how big (<see cref="Info"/> names
/// each field's offset). Its first field is its own size, so a later version can add fields at its end. Offsets are from
/// the start of the image; a section that is empty has offset 0 and size or count 0.
/// </para>
/// <para>
/// <b>The sections.</b>
/// <list type="bullet">
/// <item><b>Methods</b>: one entry of <see cref="MethodEntrySize"/> bytes per method, in index order
/// (<see cref="MethodEntry"/>): where its code starts, its parameter cells, its frame cells (parameters included), the
/// most cells its operand stack holds, its return cells and its flags.</item>
/// <item><b>Externals</b>: one entry of <see cref="ExternalEntrySize"/> bytes per external function the code calls
/// (CALL_EXT's index): its index in the stable list of externals (<see cref="BytecodeAbi.Externals"/>, of version
/// <see cref="Info.Abi"/>) or <see cref="NotInAbi"/>, its argument cells and its return cells. The emitter's
/// <see cref="BytecodeProgram.Externals"/> has each one's TIR name, C symbol and signature.</item>
/// <item><b>Data symbols</b>: one u16 per symbol of the runtime's data the image names (LD_SYM's index, SYMBOL
/// relocations): its index in <see cref="BytecodeAbi.DataSymbols"/> (e.g. chipsharp_string_type), or
/// <see cref="NotInAbi"/>.</item>
/// <item><b>Interrupts</b>: one entry of <see cref="InterruptEntrySize"/> bytes per handler the runtime calls: u16 the
/// method, u16 reserved, u32 the offset in the image of its symbol, NUL-terminated ASCII (e.g. <c>chipsharp_isr_irq1</c>,
/// the name a native build exports it under); the names follow the entries.</item>
/// <item><b>Relocations</b>: one u32 per pointer-sized field of the constant data that holds an address: bits 0 to 29 the
/// field's offset in the constant data (a multiple of the pointer size), bits 30 and 31 its kind
/// (<see cref="RelocationKind"/>). The field holds, in the target's byte order, what the kind says; the VM (or what
/// installs the image) writes the address in its place before the program runs.</item>
/// <item><b>Roots</b>: one entry of 8 bytes per run of refs in the statics, which the garbage collector reads as roots:
/// u32 the offset of the first in the statics, u32 how many follow one another.</item>
/// <item><b>Statics' initial values</b>: the first bytes of the statics (C#'s static fields, in RAM, 8-byte aligned,
/// <see cref="Info.StaticsSize"/> bytes), as they start; the rest start at zero. No address is ever among them.</item>
/// <item><b>The pool</b> (8-byte aligned): 8-byte constants (an i64 or f64, in the target's byte order) that LDK64 pushes.</item>
/// <item><b>The constant data</b> (8-byte aligned): constant globals, tables, string literals (constant objects) and type
/// descriptors, laid out for the target as <c>TirLayout</c> lays them out, read in place (flash on a chip). The data
/// without addresses comes first; from <see cref="Info.ConstRelocatedStart"/> on comes the data with relocations
/// (descriptors, constant objects, address tables), so a VM that cannot write its flash may copy only that part to RAM.</item>
/// <item><b>The code</b>: each method's instructions (see <see cref="Opcode"/>), one after another.</item>
/// <item><b>Signatures</b>: each external's, in the externals table's order, NUL-terminated ASCII: what it returns, then
/// each parameter, one letter each (see <see cref="ExternalSignature"/>), e.g. <c>vpi</c> for <c>void f(ptr, i32)</c>.
/// What a VM checks a runtime function against, and unpacks its arguments by.</item>
/// <item><b>Names</b> (only with <see cref="BytecodeFlags.HasNames"/>): NUL-terminated UTF-8, each method's name in
/// index order, then each external's C symbol, then each data symbol's, for the disassembler.</item>
/// </list>
/// </para>
/// <para>
/// <b>Running it.</b> The VM places the statics (8-byte aligned, the initial values, then zeros) and applies the
/// relocations; when the image uses the heap (<see cref="BytecodeFlags.UsesHeap"/>) it sets the heap up with the roots
/// (chipsharp_heap_initialize); then it runs the entry method, which takes nothing and returns an i32, the program's
/// exit code. A function word (LD_FN, METHOD relocations, what CALLI calls) is the VM's own encoding of a method index,
/// never a C function's address; the image only ever holds method indices.
/// </para>
/// </remarks>
public static class BytecodeFormat
{
    /// <summary>The magic, the first 4 bytes: "CSBC".</summary>
    public static ReadOnlySpan<byte> Magic => "CSBC"u8;

    /// <summary>The format version this emitter writes.</summary>
    public const int Version = 1;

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

    /// <summary>The bytes of a method table entry.</summary>
    public const int MethodEntrySize = 12;

    /// <summary>The bytes of an externals table entry.</summary>
    public const int ExternalEntrySize = 4;

    /// <summary>The bytes of a data-symbol table entry.</summary>
    public const int DataSymbolEntrySize = 2;

    /// <summary>The bytes of an interrupts table entry.</summary>
    public const int InterruptEntrySize = 8;

    /// <summary>The bytes of a relocation.</summary>
    public const int RelocationSize = 4;

    /// <summary>The bytes of a root entry.</summary>
    public const int RootEntrySize = 8;

    /// <summary>The bytes of a pool entry.</summary>
    public const int PoolEntrySize = 8;

    /// <summary>An external's or data symbol's index in the stable list when it is not in it (an embedded build only).</summary>
    public const int NotInAbi = 0xFFFF;

    /// <summary>The bits of a relocation that hold the offset of its field.</summary>
    public const uint RelocationOffsetMask = 0x3FFF_FFFF;

    /// <summary>Where a relocation's kind starts.</summary>
    public const int RelocationKindShift = 30;

    /// <summary>The fields of the info block: the offset of each in the image (the block starts at <see cref="InfoOffset"/>).</summary>
    public static class Info
    {
        /// <summary>u16: the bytes of the info block (<see cref="Size"/> in version 1).</summary>
        public const int InfoSize = InfoOffset + 0;

        /// <summary>u16: the version of the stable list of externals (<see cref="BytecodeAbi.Version"/>) the externals table indexes.</summary>
        public const int Abi = InfoOffset + 2;

        /// <summary>u8: the target's pointer size, 2, 4 or 8 (also in the flags).</summary>
        public const int PointerSize = InfoOffset + 4;

        /// <summary>u8: the most alignment of the layout (1 on an AVR); 0 when every type is aligned to its size.</summary>
        public const int MaxAlignment = InfoOffset + 5;

        /// <summary>u16: how many methods.</summary>
        public const int MethodCount = InfoOffset + 6;

        /// <summary>u16: how many externals.</summary>
        public const int ExternalCount = InfoOffset + 8;

        /// <summary>u16: how many data symbols.</summary>
        public const int DataSymbolCount = InfoOffset + 10;

        /// <summary>u16: how many interrupt handlers.</summary>
        public const int InterruptCount = InfoOffset + 12;

        /// <summary>u16: reserved, 0.</summary>
        public const int Reserved = InfoOffset + 14;

        /// <summary>u32: where the code starts.</summary>
        public const int CodeOffset = InfoOffset + 16;

        /// <summary>u32: the bytes of the code.</summary>
        public const int CodeSize = InfoOffset + 20;

        /// <summary>u32: where the constant data starts (a multiple of 8).</summary>
        public const int ConstOffset = InfoOffset + 24;

        /// <summary>u32: the bytes of the constant data.</summary>
        public const int ConstSize = InfoOffset + 28;

        /// <summary>u32: where in the constant data the part with relocations starts (the part before has no address).</summary>
        public const int ConstRelocatedStart = InfoOffset + 32;

        /// <summary>u32: where the pool starts (a multiple of 8).</summary>
        public const int PoolOffset = InfoOffset + 36;

        /// <summary>u32: how many 8-byte entries the pool has.</summary>
        public const int PoolCount = InfoOffset + 40;

        /// <summary>u32: the bytes of the statics, in RAM.</summary>
        public const int StaticsSize = InfoOffset + 44;

        /// <summary>u32: where the statics' initial values start.</summary>
        public const int StaticsInitOffset = InfoOffset + 48;

        /// <summary>u32: how many of the statics' first bytes have initial values (the rest start at zero).</summary>
        public const int StaticsInitSize = InfoOffset + 52;

        /// <summary>u32: where the relocations start.</summary>
        public const int RelocationOffset = InfoOffset + 56;

        /// <summary>u32: how many relocations.</summary>
        public const int RelocationCount = InfoOffset + 60;

        /// <summary>u32: where the roots start.</summary>
        public const int RootOffset = InfoOffset + 64;

        /// <summary>u32: how many root entries.</summary>
        public const int RootCount = InfoOffset + 68;

        /// <summary>u32: where the method table starts.</summary>
        public const int MethodOffset = InfoOffset + 72;

        /// <summary>u32: where the externals table starts.</summary>
        public const int ExternalOffset = InfoOffset + 76;

        /// <summary>u32: where the data-symbol table starts.</summary>
        public const int DataSymbolOffset = InfoOffset + 80;

        /// <summary>u32: where the interrupts table starts.</summary>
        public const int InterruptOffset = InfoOffset + 84;

        /// <summary>u32: where the names start; 0 without them.</summary>
        public const int NamesOffset = InfoOffset + 88;

        /// <summary>u32: the bytes of the names.</summary>
        public const int NamesSize = InfoOffset + 92;

        /// <summary>u32: where the externals' signatures start (see <see cref="ExternalSignature"/>); 0 without them.</summary>
        public const int SignaturesOffset = InfoOffset + 96;

        /// <summary>u32: the bytes of the signatures.</summary>
        public const int SignaturesSize = InfoOffset + 100;

        /// <summary>The bytes of the info block in version 1.</summary>
        public const int Size = 104;
    }

    /// <summary>The fields of a method table entry, by their offset in it.</summary>
    public static class MethodEntry
    {
        /// <summary>u32: where its code starts, from the start of the code.</summary>
        public const int CodeOffset = 0;

        /// <summary>u16: the cells of its parameters, which are the first cells of its frame.</summary>
        public const int ParameterCells = 4;

        /// <summary>u16: the cells of its frame: its parameters, slots and temporaries.</summary>
        public const int FrameCells = 6;

        /// <summary>u16: the most cells its operand stack holds (the VM checks once, when it starts, that they fit).</summary>
        public const int MaxStack = 8;

        /// <summary>u8: the cells of what it returns (0 for nothing).</summary>
        public const int ReturnCells = 10;

        /// <summary>u8: its flags (<see cref="MethodFlags"/>).</summary>
        public const int Flags = 11;
    }

    /// <summary>The fields of an externals table entry, by their offset in it.</summary>
    public static class ExternalEntry
    {
        /// <summary>u16: its index in <see cref="BytecodeAbi.Externals"/>, or <see cref="NotInAbi"/>.</summary>
        public const int AbiIndex = 0;

        /// <summary>u8: the cells of its arguments.</summary>
        public const int ArgumentCells = 2;

        /// <summary>u8: the cells of its result (0 for nothing).</summary>
        public const int ReturnCells = 3;
    }

    /// <summary>The fields of an interrupts table entry, by their offset in it.</summary>
    public static class InterruptEntry
    {
        /// <summary>u16: the method the runtime calls.</summary>
        public const int Method = 0;

        /// <summary>u16: reserved, 0.</summary>
        public const int Reserved = 2;

        /// <summary>u32: where its symbol (NUL-terminated ASCII) is in the image.</summary>
        public const int SymbolOffset = 4;
    }
}

/// <summary>The letters of an external's signature (the signatures section).</summary>
public static class ExternalSignature
{
    /// <summary>Nothing (a result only).</summary>
    public const char Void = 'v';

    /// <summary>An i32 (and bool, i8, i16): one cell.</summary>
    public const char Int32 = 'i';

    /// <summary>An i64: two cells.</summary>
    public const char Int64 = 'l';

    /// <summary>An f32: one cell.</summary>
    public const char Float32 = 'f';

    /// <summary>An f64: two cells.</summary>
    public const char Float64 = 'd';

    /// <summary>A ptr or ref: one cell, two with 8-byte pointers.</summary>
    public const char Pointer = 'p';

    /// <summary>A nint: one cell, two with 8-byte pointers.</summary>
    public const char NativeInt = 'n';

    /// <summary>A struct or array, its bytes in as many cells as hold them.</summary>
    public const char Aggregate = 'a';
}

/// <summary>The flags of the header (u16).</summary>
[Flags]
public enum BytecodeFlags
{
    None = 0,

    /// <summary>The pointer size, bits 0 and 1: 0 for 2 bytes, 1 for 4, 2 for 8 (see <see cref="BytecodeFlagsExtensions"/>).</summary>
    PointerSizeMask = 0x3,

    /// <summary>The target is big-endian: every value in the image, and in memory, has its high byte first.</summary>
    BigEndian = 0x4,

    /// <summary>The program uses the heap: the VM sets it up, with the roots, before the entry method runs.</summary>
    UsesHeap = 0x8,

    /// <summary>The image has the names section.</summary>
    HasNames = 0x10,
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

/// <summary>The flags of a method table entry (u8).</summary>
[Flags]
public enum MethodFlags
{
    None = 0,

    /// <summary>The runtime calls it: an interrupt handler's entry (the interrupts table names it).</summary>
    Exported = 0x1,
}

/// <summary>What a relocation's field holds, and what takes its place (bits 30 and 31 of a relocation).</summary>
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
