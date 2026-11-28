namespace ChipSharp.Bytecode;

/// <summary>
/// What follows an opcode in the code: a fixed number of bytes for each opcode, little-endian, read byte by byte (an
/// operand need not be aligned). A branch's offset counts from the end of the branch instruction (its operand included).
/// </summary>
public enum OperandFormat
{
    /// <summary>Nothing: the opcode is one byte.</summary>
    None,

    /// <summary>One unsigned byte.</summary>
    U8,

    /// <summary>Two bytes, unsigned.</summary>
    U16,

    /// <summary>Four bytes, unsigned.</summary>
    U32,

    /// <summary>One signed byte.</summary>
    I8,

    /// <summary>Two bytes, signed.</summary>
    I16,

    /// <summary>Four bytes, signed; also an f32's bits.</summary>
    I32,

    /// <summary>Eight bytes, signed; also an f64's bits.</summary>
    I64,

    /// <summary>An unsigned byte, then a signed byte (INC_L: the local, then what to add).</summary>
    U8I8,

    /// <summary>Two unsigned bytes (LD_LN: the first cell, then how many).</summary>
    U8U8,
}

/// <summary>
/// The opcodes of ChipSharp bytecode: one byte each, followed by the operand bytes its <see cref="OperandFormat"/>
/// says (see <see cref="OpcodeTable"/>, the single source of truth, which chipsharp_bytecode.h is written from).
/// </summary>
/// <remarks>
/// <para>
/// <b>The operand stack</b> holds 32-bit cells, with no tags: each opcode says how wide what it takes and gives is. In
/// the stack effects (<see cref="OpcodeInfo.Pops"/>, <see cref="OpcodeInfo.Pushes"/>):
/// <c>i</c> one cell, an i32, and also a bool (0 or 1), an i8 or an i16 (each sign-extended to 32 bits: the canonical
/// form every opcode keeps), nint where pointers have 2 or 4 bytes (a 2-byte nint as an i16), and a ptr or ref where
/// pointers have 2 or 4 bytes (a 2-byte one zero-extended); <c>l</c> two cells, an i64, and nint where pointers have
/// 8 bytes; <c>f</c> one cell, an f32; <c>d</c> two cells, an f64; <c>p</c> a ptr or ref, a real address of the
/// target's pointer size: one cell with 2- or 4-byte pointers, two with 8-byte ones; <c>a</c> an aggregate (a struct
/// or a fixed array, TIR's), its bytes in memory's layout in as many cells as hold them (the operand says how many
/// bytes); <c>...</c> what a call takes and gives (the method table says how many cells). A two-cell value is its
/// 8 bytes as memory holds them on the target (memcpy order), and so is a ptr or an aggregate.
/// </para>
/// <para>
/// <b>Locals.</b> A method's frame is a row of cells, 8-byte aligned: its parameters first, as the caller pushed them,
/// then its slots and temporaries, all zero when it starts. LD_L and ST_L read and write one cell, LD_LL and ST_LL two;
/// ADDR_L gives the address of a cell, through which a slot whose address is taken (or that holds an aggregate) is
/// read and written with the memory opcodes, at its own width.
/// </para>
/// <para>
/// <b>Memory</b> is the target's own: a ptr is a machine address, the statics (C#'s static fields, in RAM) and the
/// constant data (in flash) are where the VM put them, ADDR_G and ADDR_K give addresses in them. Every load and store
/// happens exactly once, in order, at its own width (so hardware registers work); the plain ones need an address
/// aligned for their width (TIR's rule), the LDU_ and STU_ ones do not.
/// </para>
/// </remarks>
public enum Opcode : byte
{
    // control and calls (0x00-0x1F)
    Nop = 0x00,
    Pop = 0x01,
    Pop2 = 0x02,
    PopN = 0x03,
    Dup = 0x04,
    Dup2 = 0x05,
    Ret = 0x06,
    Call = 0x07,
    CallW = 0x08,
    CallI = 0x09,
    CallExt = 0x0A,
    CallExtW = 0x0B,
    JmpS8 = 0x0C,
    JmpS16 = 0x0D,
    BrTrueS8 = 0x0E,
    BrTrueS16 = 0x0F,
    BrFalseS8 = 0x10,
    BrFalseS16 = 0x11,
    BeqS8 = 0x12,
    BneS8 = 0x13,
    BltS8 = 0x14,
    BleS8 = 0x15,
    BgtS8 = 0x16,
    BgeS8 = 0x17,
    BltUS8 = 0x18,
    BleUS8 = 0x19,
    BgtUS8 = 0x1A,
    BgeUS8 = 0x1B,
    NullChk = 0x1C,
    NewObj = 0x1D,
    NewArr = 0x1E,

    // constants and addresses (0x20-0x3F)
    LdcI32M1 = 0x20,
    LdcI32_0 = 0x21,
    LdcI32_1 = 0x22,
    LdcI32_2 = 0x23,
    LdcI32_3 = 0x24,
    LdcI32_4 = 0x25,
    LdcI32_5 = 0x26,
    LdcI32_6 = 0x27,
    LdcI32_7 = 0x28,
    LdcI32_8 = 0x29,
    LdcI32S8 = 0x2A,
    LdcI32S16 = 0x2B,
    LdcI32 = 0x2C,
    LdcI64S8 = 0x2D,
    LdcI64S32 = 0x2E,
    LdcI64 = 0x2F,
    LdcF32 = 0x30,
    LdcF64 = 0x31,
    Ldk64 = 0x32,
    Ldk64W = 0x33,
    LdNull = 0x34,
    ZeroN = 0x35,
    ZeroNW = 0x36,
    LdFn = 0x37,
    LdSym = 0x38,
    AddrK = 0x39,
    AddrKW = 0x3A,
    AddrG = 0x3B,
    AddrGW = 0x3C,
    AddrL = 0x3D,
    AddrLW = 0x3E,

    // locals and statics (0x40-0x5F)
    LdL0 = 0x40,
    LdL1 = 0x41,
    LdL2 = 0x42,
    LdL3 = 0x43,
    LdL4 = 0x44,
    LdL5 = 0x45,
    LdL6 = 0x46,
    LdL7 = 0x47,
    StL0 = 0x48,
    StL1 = 0x49,
    StL2 = 0x4A,
    StL3 = 0x4B,
    StL4 = 0x4C,
    StL5 = 0x4D,
    StL6 = 0x4E,
    StL7 = 0x4F,
    LdL = 0x50,
    LdLW = 0x51,
    StL = 0x52,
    StLW = 0x53,
    LdLL = 0x54,
    LdLLW = 0x55,
    StLL = 0x56,
    StLLW = 0x57,
    IncL = 0x58,
    LdGI32 = 0x59,
    StGI32 = 0x5A,
    LdLN = 0x5B,
    StLN = 0x5C,
    CheckIndex = 0x5D,
    CheckIndexOrNull = 0x5E,
    LengthOrNull = 0x5F,

    // memory (0x60-0x7F)
    LdI8 = 0x60,
    LdU8 = 0x61,
    LdI16 = 0x62,
    LdU16 = 0x63,
    LdI32 = 0x64,
    LdI64 = 0x65,
    LdP = 0x66,
    LdAgg = 0x67,
    LdAggW = 0x68,
    LdUI16 = 0x69,
    LdUI32 = 0x6A,
    LdUI64 = 0x6B,
    LdUP = 0x6C,
    StI8 = 0x6D,
    StI16 = 0x6E,
    StI32 = 0x6F,
    StI64 = 0x70,
    StP = 0x71,
    StAgg = 0x72,
    StAggW = 0x73,
    StUI16 = 0x74,
    StUI32 = 0x75,
    StUI64 = 0x76,
    StUP = 0x77,
    AddrOff = 0x78,
    AddrOffW = 0x79,
    AddrSub = 0x7A,
    AddrIdx = 0x7B,
    AddrIdxW = 0x7C,
    LdFI32 = 0x7D,
    LdFP = 0x7E,

    // i32 arithmetic (0x80-0x8F)
    AddI32 = 0x80,
    SubI32 = 0x81,
    MulI32 = 0x82,
    DivI32 = 0x83,
    DivUI32 = 0x84,
    RemI32 = 0x85,
    RemUI32 = 0x86,
    AndI32 = 0x87,
    OrI32 = 0x88,
    XorI32 = 0x89,
    ShlI32 = 0x8A,
    ShrI32 = 0x8B,
    ShrUI32 = 0x8C,
    AddI32S8 = 0x8D,
    EqzI32 = 0x8E,

    // i64 arithmetic (0x90-0x9F)
    AddI64 = 0x90,
    SubI64 = 0x91,
    MulI64 = 0x92,
    DivI64 = 0x93,
    DivUI64 = 0x94,
    RemI64 = 0x95,
    RemUI64 = 0x96,
    AndI64 = 0x97,
    OrI64 = 0x98,
    XorI64 = 0x99,
    ShlI64 = 0x9A,
    ShrI64 = 0x9B,
    ShrUI64 = 0x9C,

    // float arithmetic (0xA0-0xAF)
    AddF32 = 0xA0,
    SubF32 = 0xA1,
    MulF32 = 0xA2,
    DivF32 = 0xA3,
    RemF32 = 0xA4,
    AddF64 = 0xA5,
    SubF64 = 0xA6,
    MulF64 = 0xA7,
    DivF64 = 0xA8,
    RemF64 = 0xA9,

    // comparisons, each giving a bool (0xB0-0xCF)
    EqI32 = 0xB0,
    NeI32 = 0xB1,
    LtI32 = 0xB2,
    LeI32 = 0xB3,
    GtI32 = 0xB4,
    GeI32 = 0xB5,
    LtUI32 = 0xB6,
    LeUI32 = 0xB7,
    GtUI32 = 0xB8,
    GeUI32 = 0xB9,
    EqI64 = 0xBA,
    NeI64 = 0xBB,
    LtI64 = 0xBC,
    LeI64 = 0xBD,
    GtI64 = 0xBE,
    GeI64 = 0xBF,
    LtUI64 = 0xC0,
    LeUI64 = 0xC1,
    GtUI64 = 0xC2,
    GeUI64 = 0xC3,
    EqF32 = 0xC4,
    NeF32 = 0xC5,
    LtF32 = 0xC6,
    LeF32 = 0xC7,
    GtF32 = 0xC8,
    GeF32 = 0xC9,
    EqF64 = 0xCA,
    NeF64 = 0xCB,
    LtF64 = 0xCC,
    LeF64 = 0xCD,
    GtF64 = 0xCE,
    GeF64 = 0xCF,

    // conversions (0xD0-0xEF)
    Sext8 = 0xD0,
    Sext16 = 0xD1,
    Zext8 = 0xD2,
    Zext16 = 0xD3,
    I2L = 0xD4,
    U2L = 0xD5,
    L2I = 0xD6,
    I2F = 0xD7,
    U2F = 0xD8,
    L2F = 0xD9,
    UL2F = 0xDA,
    I2D = 0xDB,
    U2D = 0xDC,
    L2D = 0xDD,
    UL2D = 0xDE,
    F2I = 0xDF,
    F2U = 0xE0,
    F2L = 0xE1,
    F2UL = 0xE2,
    D2I = 0xE3,
    D2U = 0xE4,
    D2L = 0xE5,
    D2UL = 0xE6,
    F2D = 0xE7,
    D2F = 0xE8,
    SatI8 = 0xE9,
    SatU8 = 0xEA,
    SatI16 = 0xEB,
    SatU16 = 0xEC,

    // stores with the address on top (0xF0-0xFF): where TIR computes the address after the value
    StRI8 = 0xF0,
    StRI16 = 0xF1,
    StRI32 = 0xF2,
    StRI64 = 0xF3,
    StRP = 0xF4,
    StRAgg = 0xF5,
    StRAggW = 0xF6,
    StRFI32 = 0xF7,
    StRFP = 0xF8,
}

/// <summary>One opcode of <see cref="OpcodeTable"/>.</summary>
/// <param name="Opcode">Its byte.</param>
/// <param name="Name">Its name in chipsharp_bytecode.h and the disassembly, e.g. <c>ADD_I32</c>.</param>
/// <param name="Operands">What follows it in the code.</param>
/// <param name="Pops">What it takes from the operand stack, deepest first (see <see cref="Opcode"/>), e.g. <c>i i</c>.</param>
/// <param name="Pushes">What it leaves there, e.g. <c>i</c>.</param>
/// <param name="Serves">The TIR it is made of, e.g. <c>binary add i32</c>.</param>
/// <param name="Meaning">What it does, exactly.</param>
public sealed record OpcodeInfo(Opcode Opcode, string Name, OperandFormat Operands, string Pops, string Pushes, string Serves,
    string Meaning)
{
    /// <summary>The bytes of its operands.</summary>
    public int OperandBytes => OpcodeTable.SizeOf(Operands);

    /// <summary>The bytes the instruction takes in the code, the opcode included.</summary>
    public int Size => 1 + OperandBytes;

    /// <summary>True for a jump or branch (JMP_S8 to BGEU_S8): its operand is an offset from the end of the instruction.</summary>
    public bool IsBranch => Opcode is >= Opcode.JmpS8 and <= Opcode.BgeUS8;

    /// <summary>True when the method does not go on with the next instruction: RET, JMP.</summary>
    public bool EndsFlow => Opcode is Opcode.Ret or Opcode.JmpS8 or Opcode.JmpS16;
}

/// <summary>
/// The opcode table, the single source of truth of ChipSharp bytecode: each opcode's byte, name, operands, stack effect,
/// the TIR it serves and its meaning. The emitter writes from it, the reference VM and the disassembler read with it, and
/// <see cref="BytecodeHeader"/> writes chipsharp_bytecode.h from it for the C VM. Opcodes are only ever added (a VM
/// built for an older table refuses an image that uses an opcode it lacks); the numbers never change.
/// </summary>
public static class OpcodeTable
{
    private const string DivFailure = " A divisor of 0 stops the program with .NET's DivideByZeroException (the runtime's " +
        "ChipSharp_Runtime_DivideByZero)";

    /// <summary>How an array value (TIR's ChipSharp.Array) lies on the stack.</summary>
    private const string ArrayValue = "TIR's struct ChipSharp.Array { ptr data, i32 length }, its bytes as memory holds " +
        "them: two cells, four with 8-byte pointers";

    private const string SignedDivFailure = DivFailure + "; the smallest value divided by -1 with .NET's OverflowException " +
        "(ChipSharp_Runtime_Overflow).";

    private static readonly OpcodeInfo[] Table =
    [
        // control and calls
        new(Opcode.Nop, "NOP", OperandFormat.None, "", "", "", "Does nothing."),
        new(Opcode.Pop, "POP", OperandFormat.None, "i", "", "a result no one uses", "Drops one cell."),
        new(Opcode.Pop2, "POP2", OperandFormat.None, "l", "", "a result no one uses", "Drops two cells."),
        new(Opcode.PopN, "POPN", OperandFormat.U8, "a", "", "a result no one uses", "Drops u8 cells."),
        new(Opcode.Dup, "DUP", OperandFormat.None, "i", "i i", "a value used twice", "Copies the top cell."),
        new(Opcode.Dup2, "DUP2", OperandFormat.None, "l", "l l", "a value used twice", "Copies the top two cells."),
        new(Opcode.Ret, "RET", OperandFormat.None, "...", "", "return",
            "Returns from the method: its result (the method table's return cells, on top) goes to the caller's stack, " +
            "in place of the arguments."),
        new(Opcode.Call, "CALL", OperandFormat.U8, "...", "...", "call of a defined function",
            "Calls method u8 (an index into the method table): its parameter cells, on top, become the first cells of its " +
            "frame; its result is pushed when it returns."),
        new(Opcode.CallW, "CALL_W", OperandFormat.U16, "...", "...", "call of a defined function", "CALL of method u16."),
        new(Opcode.CallI, "CALLI", OperandFormat.U8, "p ...", "...", "call indirect",
            "Calls the method whose function word (LD_FN's, a method table's or a delegate's) is the p under the u8 cells " +
            "of arguments on top; the method table says what it returns. A word that is no method's stops the program."),
        new(Opcode.CallExt, "CALL_EXT", OperandFormat.U8, "...", "...", "call of an external function",
            "Calls external u8 (an index into the image's externals table: the runtime's C, the hardware contract): its " +
            "arguments, on top, as the externals table's signature says; pushes its result."),
        new(Opcode.CallExtW, "CALL_EXT_W", OperandFormat.U16, "...", "...", "call of an external function",
            "CALL_EXT of external u16."),
        new(Opcode.JmpS8, "JMP_S8", OperandFormat.I8, "", "", "jump", "Goes on at the end of the instruction plus i8."),
        new(Opcode.JmpS16, "JMP_S16", OperandFormat.I16, "", "", "jump", "JMP_S8 with an i16 offset."),
        new(Opcode.BrTrueS8, "BRTRUE_S8", OperandFormat.I8, "i", "", "branch",
            "Pops a cell; when it is not 0, goes on at the end of the instruction plus i8."),
        new(Opcode.BrTrueS16, "BRTRUE_S16", OperandFormat.I16, "i", "", "branch", "BRTRUE_S8 with an i16 offset."),
        new(Opcode.BrFalseS8, "BRFALSE_S8", OperandFormat.I8, "i", "", "branch",
            "Pops a cell; when it is 0, goes on at the end of the instruction plus i8."),
        new(Opcode.BrFalseS16, "BRFALSE_S16", OperandFormat.I16, "i", "", "branch", "BRFALSE_S8 with an i16 offset."),
        Branch(Opcode.BeqS8, "BEQ_S8", "eq"),
        Branch(Opcode.BneS8, "BNE_S8", "ne"),
        Branch(Opcode.BltS8, "BLT_S8", "lt"),
        Branch(Opcode.BleS8, "BLE_S8", "le"),
        Branch(Opcode.BgtS8, "BGT_S8", "gt"),
        Branch(Opcode.BgeS8, "BGE_S8", "ge"),
        Branch(Opcode.BltUS8, "BLTU_S8", "ltu"),
        Branch(Opcode.BleUS8, "BLEU_S8", "leu"),
        Branch(Opcode.BgtUS8, "BGTU_S8", "gtu"),
        Branch(Opcode.BgeUS8, "BGEU_S8", "geu"),
        new(Opcode.NullChk, "NULLCHK", OperandFormat.None, "p", "p", "nullcheck",
            "Looks at the ref on top, leaving it there: null stops the program with .NET's NullReferenceException " +
            "(ChipSharp_Runtime_NullReference)."),
        new(Opcode.NewObj, "NEWOBJ", OperandFormat.None, "p", "p", "newobject",
            "Pops a class's type descriptor; pushes a new object of it (chipsharp_new_object: zero but its header)."),
        new(Opcode.NewArr, "NEWARR", OperandFormat.None, "i p", "p", "newarray",
            "Pops an array type's descriptor (on top), then a length; pushes a new array object (chipsharp_new_array: a " +
            "negative length stops the program with .NET's OverflowException)."),

        // constants and addresses
        Constant(Opcode.LdcI32M1, "LDC_I32_M1", -1),
        Constant(Opcode.LdcI32_0, "LDC_I32_0", 0),
        Constant(Opcode.LdcI32_1, "LDC_I32_1", 1),
        Constant(Opcode.LdcI32_2, "LDC_I32_2", 2),
        Constant(Opcode.LdcI32_3, "LDC_I32_3", 3),
        Constant(Opcode.LdcI32_4, "LDC_I32_4", 4),
        Constant(Opcode.LdcI32_5, "LDC_I32_5", 5),
        Constant(Opcode.LdcI32_6, "LDC_I32_6", 6),
        Constant(Opcode.LdcI32_7, "LDC_I32_7", 7),
        Constant(Opcode.LdcI32_8, "LDC_I32_8", 8),
        new(Opcode.LdcI32S8, "LDC_I32_S8", OperandFormat.I8, "", "i", "const", "Pushes i8, sign-extended."),
        new(Opcode.LdcI32S16, "LDC_I32_S16", OperandFormat.I16, "", "i", "const", "Pushes i16, sign-extended."),
        new(Opcode.LdcI32, "LDC_I32", OperandFormat.I32, "", "i", "const", "Pushes i32."),
        new(Opcode.LdcI64S8, "LDC_I64_S8", OperandFormat.I8, "", "l", "const", "Pushes i8 as an i64, sign-extended."),
        new(Opcode.LdcI64S32, "LDC_I64_S32", OperandFormat.I32, "", "l", "const", "Pushes i32 as an i64, sign-extended."),
        new(Opcode.LdcI64, "LDC_I64", OperandFormat.I64, "", "l", "const", "Pushes i64."),
        new(Opcode.LdcF32, "LDC_F32", OperandFormat.I32, "", "f", "const", "Pushes the f32 whose bits are i32."),
        new(Opcode.LdcF64, "LDC_F64", OperandFormat.I64, "", "d", "const", "Pushes the f64 whose bits are i64."),
        new(Opcode.Ldk64, "LDK64", OperandFormat.U8, "", "l", "const",
            "Pushes the 8 bytes of entry u8 of the constant pool (an i64 or f64)."),
        new(Opcode.Ldk64W, "LDK64_W", OperandFormat.U16, "", "l", "const", "LDK64 of entry u16."),
        new(Opcode.LdNull, "LDNULL", OperandFormat.None, "", "p", "zero ptr, zero ref", "Pushes a null ptr."),
        new(Opcode.ZeroN, "ZERON", OperandFormat.U8, "", "a", "zero of an aggregate", "Pushes u8 cells of zero."),
        new(Opcode.ZeroNW, "ZERON_W", OperandFormat.U16, "", "a", "zero of an aggregate", "Pushes u16 cells of zero."),
        new(Opcode.LdFn, "LD_FN", OperandFormat.U16, "", "p", "funcaddr",
            "Pushes the function word of method u16: what CALLI calls (the VM's own, never a C function's address)."),
        new(Opcode.LdSym, "LD_SYM", OperandFormat.U8, "", "p", "typeaddr of a descriptor the runtime defines",
            "Pushes the address of data symbol u8 (an index into the image's data-symbol table, e.g. chipsharp_string_type)."),
        new(Opcode.AddrK, "ADDR_K", OperandFormat.U16, "", "p", "addr of a constant global, typeaddr",
            "Pushes the address of byte u16 of the constant data."),
        new(Opcode.AddrKW, "ADDR_K_W", OperandFormat.U32, "", "p", "addr of a constant global, typeaddr",
            "ADDR_K of byte u32."),
        new(Opcode.AddrG, "ADDR_G", OperandFormat.U16, "", "p", "addr of a global", "Pushes the address of byte u16 of the statics."),
        new(Opcode.AddrGW, "ADDR_G_W", OperandFormat.U32, "", "p", "addr of a global", "ADDR_G of byte u32."),
        new(Opcode.AddrL, "ADDR_L", OperandFormat.U8, "", "p", "addr of a slot", "Pushes the address of frame cell u8."),
        new(Opcode.AddrLW, "ADDR_L_W", OperandFormat.U16, "", "p", "addr of a slot", "ADDR_L of frame cell u16."),

        // locals and statics
        .. Enumerable.Range(0, 8).Select(n => new OpcodeInfo((Opcode)((int)Opcode.LdL0 + n), $"LD_L_{n}", OperandFormat.None,
            "", "i", "load of a slot, a parameter", $"Pushes frame cell {n}.")),
        .. Enumerable.Range(0, 8).Select(n => new OpcodeInfo((Opcode)((int)Opcode.StL0 + n), $"ST_L_{n}", OperandFormat.None,
            "i", "", "store to a slot", $"Pops a cell into frame cell {n}.")),
        new(Opcode.LdL, "LD_L", OperandFormat.U8, "", "i", "load of a slot, a parameter", "Pushes frame cell u8."),
        new(Opcode.LdLW, "LD_L_W", OperandFormat.U16, "", "i", "load of a slot, a parameter", "Pushes frame cell u16."),
        new(Opcode.StL, "ST_L", OperandFormat.U8, "i", "", "store to a slot", "Pops a cell into frame cell u8."),
        new(Opcode.StLW, "ST_L_W", OperandFormat.U16, "i", "", "store to a slot", "Pops a cell into frame cell u16."),
        new(Opcode.LdLL, "LD_LL", OperandFormat.U8, "", "l", "load of a slot, a parameter",
            "Pushes frame cells u8 and u8 + 1 (an i64, f64 or 8-byte ptr)."),
        new(Opcode.LdLLW, "LD_LL_W", OperandFormat.U16, "", "l", "load of a slot, a parameter", "LD_LL of frame cell u16."),
        new(Opcode.StLL, "ST_LL", OperandFormat.U8, "l", "", "store to a slot", "Pops two cells into frame cells u8 and u8 + 1."),
        new(Opcode.StLLW, "ST_LL_W", OperandFormat.U16, "l", "", "store to a slot", "ST_LL of frame cell u16."),
        new(Opcode.IncL, "INC_L", OperandFormat.U8I8, "", "", "load, add of a constant, store of an i32 slot",
            "Adds i8 to the i32 in frame cell u8 (wrapping)."),
        new(Opcode.LdGI32, "LD_G_I32", OperandFormat.U16, "", "i", "load i32 of a global",
            "Pushes the i32 at byte u16 of the statics."),
        new(Opcode.StGI32, "ST_G_I32", OperandFormat.U16, "i", "", "store i32 to a global",
            "Pops an i32 into byte u16 of the statics."),
        new(Opcode.LdLN, "LD_LN", OperandFormat.U8U8, "", "a", "load of a slot or parameter that holds a struct",
            "Pushes the second u8 cells of the frame from cell u8 on."),
        new(Opcode.StLN, "ST_LN", OperandFormat.U8U8, "a", "", "store to a slot that holds a struct",
            "Pops the second u8 cells into the frame from cell u8 on."),
        new(Opcode.CheckIndex, "CHECK_INDEX", OperandFormat.None, "a i", "", "call ChipSharp.Array.CheckIndex(array, i32)",
            "Pops an i32 index, then an array value (" + ArrayValue + "); stops the program with .NET's " +
            "IndexOutOfRangeException (ChipSharp_Runtime_IndexOutOfRange) unless the index is below the length, as unsigned."),
        new(Opcode.CheckIndexOrNull, "CHECK_INDEX_OR_NULL", OperandFormat.None, "a i", "",
            "call ChipSharp.Array.CheckIndexOrNull(array, i32)",
            "CHECK_INDEX, but an index not below the length of an array whose data pointer is null stops the program with " +
            ".NET's NullReferenceException (ChipSharp_Runtime_NullReference)."),
        new(Opcode.LengthOrNull, "LENGTH_OR_NULL", OperandFormat.None, "a", "i", "call ChipSharp.Array.LengthOrNull(array)",
            "Pops an array value (" + ArrayValue + "); pushes its length, or stops the program with .NET's " +
            "NullReferenceException (ChipSharp_Runtime_NullReference) when its data pointer is null."),

        // memory
        Load(Opcode.LdI8, "LD_I8", "i", "i8", "1 byte, sign-extended"),
        Load(Opcode.LdU8, "LD_U8", "i", "bool", "1 byte, zero-extended"),
        Load(Opcode.LdI16, "LD_I16", "i", "i16", "2 bytes, sign-extended"),
        Load(Opcode.LdU16, "LD_U16", "i", "i16 read unsigned", "2 bytes, zero-extended"),
        Load(Opcode.LdI32, "LD_I32", "i", "i32, f32, 4-byte nint", "4 bytes"),
        Load(Opcode.LdI64, "LD_I64", "l", "i64, f64, 8-byte nint", "8 bytes"),
        Load(Opcode.LdP, "LD_P", "p", "ptr, ref", "a pointer (2, 4 or 8 bytes)"),
        new(Opcode.LdAgg, "LD_AGG", OperandFormat.U8, "p", "a", "load of a struct or array",
            "Pops an address; pushes the u8 bytes there (as many cells as hold them, the rest of the last zero)."),
        new(Opcode.LdAggW, "LD_AGG_W", OperandFormat.U16, "p", "a", "load of a struct or array", "LD_AGG of u16 bytes."),
        Load(Opcode.LdUI16, "LDU_I16", "i", "load unaligned i16", "2 bytes at any address, sign-extended"),
        Load(Opcode.LdUI32, "LDU_I32", "i", "load unaligned i32, f32", "4 bytes at any address"),
        Load(Opcode.LdUI64, "LDU_I64", "l", "load unaligned i64, f64", "8 bytes at any address"),
        Load(Opcode.LdUP, "LDU_P", "p", "load unaligned ptr, nint", "a pointer at any address"),
        Store(Opcode.StI8, "ST_I8", "i", "bool, i8", "the low byte"),
        Store(Opcode.StI16, "ST_I16", "i", "i16", "the low 2 bytes"),
        Store(Opcode.StI32, "ST_I32", "i", "i32, f32, 4-byte nint", "4 bytes"),
        Store(Opcode.StI64, "ST_I64", "l", "i64, f64, 8-byte nint", "8 bytes"),
        Store(Opcode.StP, "ST_P", "p", "ptr, ref", "a pointer"),
        new(Opcode.StAgg, "ST_AGG", OperandFormat.U8, "p a", "", "store of a struct or array",
            "Pops u8 bytes (in as many cells as hold them) and an address; writes the bytes there."),
        new(Opcode.StAggW, "ST_AGG_W", OperandFormat.U16, "p a", "", "store of a struct or array", "ST_AGG of u16 bytes."),
        Store(Opcode.StUI16, "STU_I16", "i", "store unaligned i16", "2 bytes at any address"),
        Store(Opcode.StUI32, "STU_I32", "i", "store unaligned i32, f32", "4 bytes at any address"),
        Store(Opcode.StUI64, "STU_I64", "l", "store unaligned i64, f64", "8 bytes at any address"),
        Store(Opcode.StUP, "STU_P", "p", "store unaligned ptr, nint", "a pointer at any address"),
        new(Opcode.AddrOff, "ADDR_OFF", OperandFormat.U8, "p", "p", "fieldaddr, arraydata",
            "Adds u8 to the address on top."),
        new(Opcode.AddrOffW, "ADDR_OFF_W", OperandFormat.U16, "p", "p", "fieldaddr, arraydata", "Adds u16 to the address on top."),
        new(Opcode.AddrSub, "ADDR_SUB", OperandFormat.U8, "p", "p", "arrayobject", "Takes u8 from the address on top."),
        new(Opcode.AddrIdx, "ADDR_IDX", OperandFormat.U8, "p i", "p", "elementaddr",
            "Pops an address and an i32 index (signed); pushes the address plus the index times u8 (the element's size)."),
        new(Opcode.AddrIdxW, "ADDR_IDX_W", OperandFormat.U16, "p i", "p", "elementaddr", "ADDR_IDX with an element of u16 bytes."),
        new(Opcode.LdFI32, "LD_F_I32", OperandFormat.U8, "p", "i", "fieldaddr then load i32, arraylength",
            "Pops an address; pushes the i32 at it plus u8."),
        new(Opcode.LdFP, "LD_F_P", OperandFormat.U8, "p", "p", "fieldaddr then load ptr, typeof",
            "Pops an address; pushes the pointer at it plus u8."),

        // i32 arithmetic
        Binary(Opcode.AddI32, "ADD_I32", "i", "add", "Adds, wrapping."),
        Binary(Opcode.SubI32, "SUB_I32", "i", "sub", "Subtracts, wrapping."),
        Binary(Opcode.MulI32, "MUL_I32", "i", "mul", "Multiplies, wrapping (the low 32 bits)."),
        Binary(Opcode.DivI32, "DIV_I32", "i", "div, ChipSharp.Division.Div", "Divides as signed, rounding toward zero." + SignedDivFailure),
        Binary(Opcode.DivUI32, "DIVU_I32", "i", "udiv, ChipSharp.Division.DivUnsigned", "Divides as unsigned." + DivFailure + "."),
        Binary(Opcode.RemI32, "REM_I32", "i", "rem, ChipSharp.Division.Rem",
            "The remainder of the signed division, with the left operand's sign." + SignedDivFailure),
        Binary(Opcode.RemUI32, "REMU_I32", "i", "urem, ChipSharp.Division.RemUnsigned", "The remainder of the unsigned division." + DivFailure + "."),
        Binary(Opcode.AndI32, "AND_I32", "i", "and", "Bitwise and."),
        Binary(Opcode.OrI32, "OR_I32", "i", "or", "Bitwise or."),
        Binary(Opcode.XorI32, "XOR_I32", "i", "xor", "Bitwise exclusive or."),
        Binary(Opcode.ShlI32, "SHL_I32", "i", "shl", "Shifts left by the right operand (taken modulo 32)."),
        Binary(Opcode.ShrI32, "SHR_I32", "i", "shr", "Shifts right copying the sign bit, by the right operand modulo 32."),
        Binary(Opcode.ShrUI32, "SHRU_I32", "i", "ushr", "Shifts right filling with zeros, by the right operand modulo 32."),
        new(Opcode.AddI32S8, "ADD_I32_S8", OperandFormat.I8, "i", "i", "add of a constant", "Adds i8 (sign-extended), wrapping."),
        new(Opcode.EqzI32, "EQZ_I32", OperandFormat.None, "i", "i", "eq with 0, the float comparisons that are true for NaN",
            "1 when the cell is 0, else 0."),

        // i64 arithmetic
        Binary(Opcode.AddI64, "ADD_I64", "l", "add i64", "Adds, wrapping."),
        Binary(Opcode.SubI64, "SUB_I64", "l", "sub i64", "Subtracts, wrapping."),
        Binary(Opcode.MulI64, "MUL_I64", "l", "mul i64", "Multiplies, wrapping (the low 64 bits)."),
        Binary(Opcode.DivI64, "DIV_I64", "l", "div i64, ChipSharp.Division.Div", "Divides as signed, rounding toward zero." + SignedDivFailure),
        Binary(Opcode.DivUI64, "DIVU_I64", "l", "udiv i64, ChipSharp.Division.DivUnsigned", "Divides as unsigned." + DivFailure + "."),
        Binary(Opcode.RemI64, "REM_I64", "l", "rem i64, ChipSharp.Division.Rem",
            "The remainder of the signed division, with the left operand's sign." + SignedDivFailure),
        Binary(Opcode.RemUI64, "REMU_I64", "l", "urem i64, ChipSharp.Division.RemUnsigned", "The remainder of the unsigned division." + DivFailure + "."),
        Binary(Opcode.AndI64, "AND_I64", "l", "and i64", "Bitwise and."),
        Binary(Opcode.OrI64, "OR_I64", "l", "or i64", "Bitwise or."),
        Binary(Opcode.XorI64, "XOR_I64", "l", "xor i64", "Bitwise exclusive or."),
        Binary(Opcode.ShlI64, "SHL_I64", "l", "shl i64", "Shifts left by the right operand (an i64, taken modulo 64)."),
        Binary(Opcode.ShrI64, "SHR_I64", "l", "shr i64", "Shifts right copying the sign bit, by the right operand modulo 64."),
        Binary(Opcode.ShrUI64, "SHRU_I64", "l", "ushr i64", "Shifts right filling with zeros, by the right operand modulo 64."),

        // float arithmetic: IEEE 754, rounded to nearest, each operation rounded once (never fused)
        Binary(Opcode.AddF32, "ADD_F32", "f", "add f32", "Adds."),
        Binary(Opcode.SubF32, "SUB_F32", "f", "sub f32", "Subtracts."),
        Binary(Opcode.MulF32, "MUL_F32", "f", "mul f32", "Multiplies."),
        Binary(Opcode.DivF32, "DIV_F32", "f", "div f32", "Divides."),
        Binary(Opcode.RemF32, "REM_F32", "f", "rem f32", "C#'s %: C's fmodf."),
        Binary(Opcode.AddF64, "ADD_F64", "d", "add f64", "Adds."),
        Binary(Opcode.SubF64, "SUB_F64", "d", "sub f64", "Subtracts."),
        Binary(Opcode.MulF64, "MUL_F64", "d", "mul f64", "Multiplies."),
        Binary(Opcode.DivF64, "DIV_F64", "d", "div f64", "Divides."),
        Binary(Opcode.RemF64, "REM_F64", "d", "rem f64", "C#'s %: C's fmod."),

        // comparisons
        .. Comparisons("I32", "i", Opcode.EqI32, unsigned: true, floats: false),
        .. Comparisons("I64", "l", Opcode.EqI64, unsigned: true, floats: false),
        .. Comparisons("F32", "f", Opcode.EqF32, unsigned: false, floats: true),
        .. Comparisons("F64", "d", Opcode.EqF64, unsigned: false, floats: true),

        // conversions
        Convert(Opcode.Sext8, "SEXT8", "i", "i", "convert to i8, the canonical i8", "Sign-extends the low byte."),
        Convert(Opcode.Sext16, "SEXT16", "i", "i", "convert to i16, ptrtoint to i16", "Sign-extends the low 2 bytes."),
        Convert(Opcode.Zext8, "ZEXT8", "i", "i", "uconvert from i8", "Zero-extends the low byte."),
        Convert(Opcode.Zext16, "ZEXT16", "i", "i", "uconvert from i16, inttoptr to a 2-byte ptr", "Zero-extends the low 2 bytes."),
        Convert(Opcode.I2L, "I2L", "i", "l", "convert i32 to i64", "Sign-extends."),
        Convert(Opcode.U2L, "U2L", "i", "l", "uconvert i32 to i64, ptrtoint, inttoptr", "Zero-extends."),
        Convert(Opcode.L2I, "L2I", "l", "i", "convert i64 to i32, ptrtoint, inttoptr", "Keeps the low 32 bits."),
        Convert(Opcode.I2F, "I2F", "i", "f", "convert i32 to f32", "Signed, rounded to nearest (ties to even)."),
        Convert(Opcode.U2F, "U2F", "i", "f", "uconvert i32 to f32", "Unsigned, rounded to nearest."),
        Convert(Opcode.L2F, "L2F", "l", "f", "convert i64 to f32", "Signed, rounded to nearest."),
        Convert(Opcode.UL2F, "UL2F", "l", "f", "uconvert i64 to f32", "Unsigned, rounded to nearest."),
        Convert(Opcode.I2D, "I2D", "i", "d", "convert i32 to f64", "Signed (exact)."),
        Convert(Opcode.U2D, "U2D", "i", "d", "uconvert i32 to f64", "Unsigned (exact)."),
        Convert(Opcode.L2D, "L2D", "l", "d", "convert i64 to f64", "Signed, rounded to nearest."),
        Convert(Opcode.UL2D, "UL2D", "l", "d", "uconvert i64 to f64", "Unsigned, rounded to nearest."),
        Convert(Opcode.F2I, "F2I", "f", "i", "convert f32 to i32 (and to i8 and i16, with SAT_)", Saturates("int")),
        Convert(Opcode.F2U, "F2U", "f", "i", "uconvert f32 to i32", Saturates("uint")),
        Convert(Opcode.F2L, "F2L", "f", "l", "convert f32 to i64", Saturates("long")),
        Convert(Opcode.F2UL, "F2UL", "f", "l", "uconvert f32 to i64", Saturates("ulong")),
        Convert(Opcode.D2I, "D2I", "d", "i", "convert f64 to i32 (and to i8 and i16, with SAT_)", Saturates("int")),
        Convert(Opcode.D2U, "D2U", "d", "i", "uconvert f64 to i32", Saturates("uint")),
        Convert(Opcode.D2L, "D2L", "d", "l", "convert f64 to i64", Saturates("long")),
        Convert(Opcode.D2UL, "D2UL", "d", "l", "uconvert f64 to i64", Saturates("ulong")),
        Convert(Opcode.F2D, "F2D", "f", "d", "convert f32 to f64", "Exact."),
        Convert(Opcode.D2F, "D2F", "d", "f", "convert f64 to f32", "Rounded to nearest (ties to even)."),
        Convert(Opcode.SatI8, "SAT_I8", "i", "i", "convert of a float to i8, after F2I or D2I", "Clamps to -128..127."),
        Convert(Opcode.SatU8, "SAT_U8", "i", "i", "uconvert of a float to i8, after F2I or D2I",
            "Clamps to 0..255, then sign-extends the low byte (the canonical i8)."),
        Convert(Opcode.SatI16, "SAT_I16", "i", "i", "convert of a float to i16, after F2I or D2I", "Clamps to -32768..32767."),
        Convert(Opcode.SatU16, "SAT_U16", "i", "i", "uconvert of a float to i16, after F2I or D2I",
            "Clamps to 0..65535, then sign-extends the low 2 bytes (the canonical i16)."),

        // stores with the address on top
        StoreReversed(Opcode.StRI8, "STR_I8", "i", "bool, i8", "the low byte"),
        StoreReversed(Opcode.StRI16, "STR_I16", "i", "i16", "the low 2 bytes"),
        StoreReversed(Opcode.StRI32, "STR_I32", "i", "i32, f32, 4-byte nint", "4 bytes"),
        StoreReversed(Opcode.StRI64, "STR_I64", "l", "i64, f64, 8-byte nint", "8 bytes"),
        StoreReversed(Opcode.StRP, "STR_P", "p", "ptr, ref", "a pointer"),
        new(Opcode.StRAgg, "STR_AGG", OperandFormat.U8, "a p", "", "store of a struct or array",
            "Pops an address, then u8 bytes (in as many cells as hold them); writes the bytes there."),
        new(Opcode.StRAggW, "STR_AGG_W", OperandFormat.U16, "a p", "", "store of a struct or array", "STR_AGG of u16 bytes."),
        new(Opcode.StRFI32, "STR_F_I32", OperandFormat.U8, "i p", "", "fieldaddr then store i32",
            "Pops an address, then an i32; writes the i32 at the address plus u8."),
        new(Opcode.StRFP, "STR_F_P", OperandFormat.U8, "p p", "", "fieldaddr then store ptr",
            "Pops an address, then a pointer; writes the pointer at the address plus u8."),
    ];

    private static readonly Dictionary<Opcode, OpcodeInfo> ByOpcode = Table.ToDictionary(info => info.Opcode);

    private static readonly Dictionary<string, OpcodeInfo> ByName = Table.ToDictionary(info => info.Name, StringComparer.Ordinal);

    /// <summary>Every opcode, by its byte.</summary>
    public static IReadOnlyList<OpcodeInfo> All { get; } = [.. Table.OrderBy(info => (int)info.Opcode)];

    /// <summary>The opcode's entry.</summary>
    public static OpcodeInfo Of(Opcode opcode) =>
        ByOpcode.TryGetValue(opcode, out var info) ? info : throw new ArgumentOutOfRangeException(nameof(opcode), opcode, null);

    /// <summary>The entry of the byte <paramref name="value"/>; null for a byte that is no opcode.</summary>
    public static OpcodeInfo? Find(byte value) => ByOpcode.GetValueOrDefault((Opcode)value);

    /// <summary>The entry named <paramref name="name"/> (e.g. <c>ADD_I32</c>); null for none.</summary>
    public static OpcodeInfo? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>The bytes of an operand of <paramref name="format"/>.</summary>
    public static int SizeOf(OperandFormat format) => format switch
    {
        OperandFormat.None => 0,
        OperandFormat.U8 or OperandFormat.I8 => 1,
        OperandFormat.U16 or OperandFormat.I16 or OperandFormat.U8I8 or OperandFormat.U8U8 => 2,
        OperandFormat.U32 or OperandFormat.I32 => 4,
        OperandFormat.I64 => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    /// <summary>The compare-and-branch opcode of an i32 comparison, by TIR's name of it (eq, ne, lt, ..., geu).</summary>
    private static OpcodeInfo Branch(Opcode opcode, string name, string comparison) => new(opcode, name, OperandFormat.I8,
        "i i", "", $"{comparison} i32, then branch",
        $"Pops two i32 cells; when the first is {comparison} the second (u: as unsigned), goes on at the end of the " +
        "instruction plus i8.");

    private static OpcodeInfo Constant(Opcode opcode, string name, int value) =>
        new(opcode, name, OperandFormat.None, "", "i", "const", $"Pushes the i32 {value}.");

    private static OpcodeInfo Load(Opcode opcode, string name, string pushes, string serves, string what) =>
        new(opcode, name, OperandFormat.None, "p", pushes, "load " + serves, $"Pops an address; pushes {what} read there.");

    private static OpcodeInfo Store(Opcode opcode, string name, string value, string serves, string what) =>
        new(opcode, name, OperandFormat.None, "p " + value, "", "store " + serves,
            $"Pops a value and an address; writes {what} of the value there.");

    private static OpcodeInfo StoreReversed(Opcode opcode, string name, string value, string serves, string what) =>
        new(opcode, name, OperandFormat.None, value + " p", "", "store " + serves,
            $"Pops an address, then a value; writes {what} of the value there.");

    private static OpcodeInfo Binary(Opcode opcode, string name, string kind, string serves, string meaning) =>
        new(opcode, name, OperandFormat.None, $"{kind} {kind}", kind, serves, meaning);

    private static OpcodeInfo Convert(Opcode opcode, string name, string from, string to, string serves, string meaning) =>
        new(opcode, name, OperandFormat.None, from, to, serves, meaning);

    private static string Saturates(string type) =>
        $"Rounds toward zero and saturates as .NET does: beyond {type}'s range its smallest or largest value, NaN 0.";

    private static IEnumerable<OpcodeInfo> Comparisons(string suffix, string kind, Opcode first, bool unsigned, bool floats)
    {
        string[] names = unsigned ? ["EQ", "NE", "LT", "LE", "GT", "GE", "LTU", "LEU", "GTU", "GEU"] : ["EQ", "NE", "LT", "LE", "GT", "GE"];
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            var meaning = floats
                ? name == "NE"
                    ? "1 when the two differ or either is NaN (C#'s !=), else 0."
                    : $"1 when the first is {name.ToLowerInvariant()} the second (false when either is NaN), else 0. " +
                      "TIR's unordered comparisons are the opposite ordered one, then EQZ_I32."
                : $"1 when the first is {name.ToLowerInvariant()} the second{(name.EndsWith('U') ? " (as unsigned)" : "")}, else 0.";
            yield return new OpcodeInfo((Opcode)((int)first + i), $"{name}_{suffix}", OperandFormat.None, $"{kind} {kind}", "i",
                $"{name.ToLowerInvariant()} {suffix.ToLowerInvariant()}" + (suffix is "I32" or "I64" && !floats ? ", ptr, ref" : ""),
                meaning);
        }
    }
}
