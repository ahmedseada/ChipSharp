using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>How a TIR value lives on the operand stack (see <see cref="Opcode"/>).</summary>
internal enum Rep
{
    /// <summary>Nothing (void).</summary>
    None,

    /// <summary>One cell, integer: bool, i8, i16, i32; nint and ptr with 2- or 4-byte pointers.</summary>
    W,

    /// <summary>Two cells, integer: i64; nint and ptr with 8-byte pointers.</summary>
    L,

    /// <summary>One cell, an f32.</summary>
    F,

    /// <summary>Two cells, an f64.</summary>
    D,

    /// <summary>An aggregate's cells.</summary>
    Agg,
}

/// <summary>
/// What the emitter knows of the whole program while it writes it: the target's layout, the methods, externals, data
/// symbols and type descriptors the program reaches (each with its index or place), and where each global is: in the
/// constant data (with the relocations of its addresses) or in the statics.
/// </summary>
internal sealed class EmitContext
{
    private readonly Dictionary<TirFunction, int> _callCounts = [];

    public EmitContext(TirModule module, TargetDescription target)
    {
        Module = module;
        Target = target;
        Layout = new TirLayout(target.PointerSize, target.PointerSize == 2 ? 1 : null);
        BigEndian = target.Endian == Endianness.Big;
    }

    public TirModule Module { get; }

    public TargetDescription Target { get; }

    public TirLayout Layout { get; }

    public int PointerSize => Layout.PointerSize;

    public bool BigEndian { get; }

    /// <summary>The defined functions the image has, by index (the most called first, so that CALL's u8 reaches them).</summary>
    public List<TirFunction> Methods { get; } = [];

    public Dictionary<TirFunction, int> MethodIndex { get; } = [];

    /// <summary>The external functions the code calls, by index.</summary>
    public List<TirFunction> Externals { get; } = [];

    public Dictionary<TirFunction, int> ExternalIndex { get; } = [];

    /// <summary>The runtime's data the image names (the descriptors it defines), by index.</summary>
    public List<string> DataSymbols { get; } = [];

    /// <summary>The type descriptors the program reaches, in the module's order.</summary>
    public List<TirTypeDescriptor> Types { get; } = [];

    /// <summary>The globals the program reaches, in the module's order.</summary>
    public List<TirGlobal> Globals { get; } = [];

    public BytecodeData Data { get; private set; } = null!;

    /// <summary>Finds what the program reaches from its entry and the functions the runtime calls (interrupt handlers).</summary>
    public void FindReachable()
    {
        var functions = new HashSet<TirFunction>();
        var types = new HashSet<TirTypeDescriptor>();
        var globals = new HashSet<TirGlobal>();
        var externals = new HashSet<TirFunction>();
        var work = new Queue<TirFunction>();

        void Function(TirFunction? function)
        {
            if (function is null)
            {
                return;
            }

            if (function.Kind == TirFunctionKind.External)
            {
                externals.Add(function);
            }
            else if (functions.Add(function))
            {
                work.Enqueue(function);
            }
        }

        void Type(TirTypeDescriptor type)
        {
            if (!types.Add(type))
            {
                return;
            }

            foreach (var method in type.VirtualMethods)
            {
                Function(method);
            }

            foreach (var entry in type.Interfaces)
            {
                Type(entry.Interface);
                foreach (var method in entry.Methods)
                {
                    Function(method);
                }
            }

            if (type.Base is { } baseType)
            {
                Type(baseType);
            }

            if (type.ElementDescriptor is { } element)
            {
                Type(element);
            }
        }

        void Global(TirGlobal global)
        {
            if (!globals.Add(global))
            {
                return;
            }

            if (global.Header is { } header)
            {
                Type(header);
            }

            if (global.ObjectType is { } objectType)
            {
                Type(objectType);
            }

            foreach (var value in global.FieldValues ?? [])
            {
                switch (value)
                {
                    case TirGlobalAddress address:
                        Global(address.Global);
                        break;
                    case TirTypeAddress address:
                        Type(address.TypeDescriptor);
                        break;
                }
            }
        }

        var entry = Module.EntryPoint ?? throw new ChipSharpException(
            $"The module {Module.Name} has no entry point: a program needs a Main to run.");
        if (entry.Kind != TirFunctionKind.Defined)
        {
            throw new ChipSharpException($"The entry point '{entry.Name}' is external; it must be a function of the program.");
        }

        Function(entry);
        foreach (var exported in Module.Functions.Where(f => f is { Kind: TirFunctionKind.Defined, ExportName: not null }))
        {
            Function(exported);
        }

        while (work.TryDequeue(out var function))
        {
            // (the blocks a branch on a constant never goes to are not written: nor what only they call or name)
            var blocks = TirConstantBranches.ReachableBlocks(function);
            foreach (var instruction in function.Blocks.Where(blocks.Contains).SelectMany(block => block.Instructions))
            {
                switch (instruction)
                {
                    case TirCall call when Replaced(call.Callee) is not null:
                        break;
                    case TirCall call:
                        Function(call.Callee);
                        _callCounts[call.Callee] = _callCounts.GetValueOrDefault(call.Callee) + 1;
                        break;
                    case TirFunctionAddress address:
                        Function(address.Function);
                        break;
                    case TirNewObject newObject:
                        Type(newObject.TypeDescriptor);
                        break;
                    case TirNewArray newArray:
                        Type(newArray.TypeDescriptor);
                        break;
                    case TirTypeAddress address:
                        Type(address.TypeDescriptor);
                        break;
                    case TirGlobalAddress address:
                        Global(address.Global);
                        break;
                }
            }
        }

        // the most called first: CALL's u8 reaches the first 256; the entry and handlers keep their place among them
        var order = Module.Functions.Select((function, i) => (function, i)).ToDictionary(pair => pair.function, pair => pair.i);
        Methods.AddRange(functions.OrderByDescending(f => _callCounts.GetValueOrDefault(f)).ThenBy(f => order[f]));
        for (var i = 0; i < Methods.Count; i++)
        {
            MethodIndex[Methods[i]] = i;
        }

        Externals.AddRange(externals.OrderByDescending(f => _callCounts.GetValueOrDefault(f)).ThenBy(f => order[f]));
        for (var i = 0; i < Externals.Count; i++)
        {
            ExternalIndex[Externals[i]] = i;
        }

        Types.AddRange(Module.TypeDescriptors.Where(types.Contains));
        foreach (var type in Types.Where(type => type.ExternalSymbol is not null))
        {
            DataSymbols.Add(type.ExternalSymbol!);
        }

        Globals.AddRange(Module.Globals.Where(globals.Contains));
    }

    /// <summary>Lays out the constant data, the statics and the roots.</summary>
    public void LayOutData() => Data = BytecodeData.Build(this);

    /// <summary>The index of the data symbol <paramref name="symbol"/> (a descriptor the runtime defines).</summary>
    public int DataSymbolIndex(string symbol) => DataSymbols.IndexOf(symbol) is var index and >= 0
        ? index
        : throw new InvalidOperationException($"The data symbol {symbol} was not found reachable.");

    /// <summary>How a value of <paramref name="type"/> lives on the operand stack.</summary>
    public Rep RepOf(TirType type) => type.Kind switch
    {
        TirTypeKind.Void => Rep.None,
        TirTypeKind.Bool or TirTypeKind.I8 or TirTypeKind.I16 or TirTypeKind.I32 => Rep.W,
        TirTypeKind.I64 => Rep.L,
        TirTypeKind.F32 => Rep.F,
        TirTypeKind.F64 => Rep.D,
        TirTypeKind.NativeInt or TirTypeKind.Ptr or TirTypeKind.Ref => PointerSize == 8 ? Rep.L : Rep.W,
        _ => Rep.Agg,
    };

    /// <summary>The cells a value of <paramref name="type"/> takes on the operand stack.</summary>
    public int CellsOf(TirType type) => RepOf(type) switch
    {
        Rep.None => 0,
        Rep.W or Rep.F => 1,
        Rep.L or Rep.D => 2,
        _ => checked((int)((Layout.SizeOf(type) + 3) / 4)),
    };

    /// <summary>
    /// The bits of an integer type as the operand stack keeps it: 8 or 16 for i8, i16 and a 2-byte nint (sign-extended),
    /// 32 for i32 and bool, 64; a ptr's or ref's width (a 2-byte one zero-extended).
    /// </summary>
    public int BitsOf(TirType type) => type.Kind switch
    {
        TirTypeKind.Bool => 32,
        TirTypeKind.I8 => 8,
        TirTypeKind.I16 => 16,
        TirTypeKind.I32 => 32,
        TirTypeKind.I64 => 64,
        TirTypeKind.NativeInt or TirTypeKind.Ptr or TirTypeKind.Ref => PointerSize * 8,
        _ => throw new InvalidOperationException($"{type} is not an integer."),
    };

    /// <summary>
    /// The opcodes a call of <paramref name="callee"/> becomes when it is one of ChipSharp.Frontend's helpers an opcode
    /// does the work of (none: the call is nothing at all); null for any other function. The divisions
    /// (<see cref="DivisionOpcode"/>); ChipSharp.Array's CheckIndex and CheckIndexOrNull of an i32 index and LengthOrNull
    /// (CHECK_INDEX, CHECK_INDEX_OR_NULL, LENGTH_OR_NULL); and Make, whose array value is its two arguments' cells as they
    /// lie (with a zero cell of padding after them with 8-byte pointers). With 2-byte pointers the array value is laid out
    /// unlike the cells, and only the divisions are replaced.
    /// </summary>
    public IReadOnlyList<Opcode>? Replaced(TirFunction callee)
    {
        if (DivisionOpcode(callee) is { } division)
        {
            return [division];
        }

        if (callee.Kind != TirFunctionKind.Defined || PointerSize == 2
            || !callee.Name.StartsWith("ChipSharp.Array.", StringComparison.Ordinal))
        {
            return null;
        }

        var parameters = callee.Parameters.Select(p => p.Type).ToList();
        var array = parameters.Count > 0 && IsArrayValue(parameters[0]);
        return callee.Name["ChipSharp.Array.".Length..] switch
        {
            "CheckIndex" when array && parameters is [_, var index] && index == TirType.I32 && callee.ReturnType == TirType.Void
                => [Opcode.CheckIndex],
            "CheckIndexOrNull" when array && parameters is [_, var index] && index == TirType.I32
                && callee.ReturnType == TirType.Void => [Opcode.CheckIndexOrNull],
            "LengthOrNull" when array && parameters.Count == 1 && callee.ReturnType == TirType.I32 => [Opcode.LengthOrNull],
            "Make" when parameters is [var data, var length] && data == TirType.Ptr && length == TirType.I32
                && IsArrayValue(callee.ReturnType) => PointerSize == 8 ? [Opcode.LdcI32] : [],
            _ => null,
        };
    }

    /// <summary>True for TIR's ChipSharp.Array, the array value { ptr data, i32 length } of ChipSharp.Frontend's StackArrays.</summary>
    private static bool IsArrayValue(TirType type) => type is TirStructType
    {
        Name: "ChipSharp.Array", Fields: [{ Name: "data", Type.Kind: TirTypeKind.Ptr }, { Name: "length", Type.Kind: TirTypeKind.I32 }],
    };

    /// <summary>
    /// The opcode a call of <paramref name="callee"/> becomes when it is one of ChipSharp.Frontend's DivisionFunctions
    /// (ChipSharp.Division.Div and the like) on 32 or 64 bits, whose checks the DIV and REM opcodes make; else null.
    /// </summary>
    public Opcode? DivisionOpcode(TirFunction callee)
    {
        if (callee.Kind != TirFunctionKind.Defined || !callee.Name.StartsWith("ChipSharp.Division.", StringComparison.Ordinal)
            || callee.Parameters.Count != 2 || callee.Parameters[0].Type != callee.ReturnType
            || callee.Parameters[1].Type != callee.ReturnType)
        {
            return null;
        }

        var wide = RepOf(callee.ReturnType) switch
        {
            Rep.W when BitsOf(callee.ReturnType) == 32 => false,
            Rep.L => true,
            _ => (bool?)null,
        };
        if (wide is null)
        {
            return null;
        }

        return callee.Name["ChipSharp.Division.".Length..] switch
        {
            "Div" => wide.Value ? Opcode.DivI64 : Opcode.DivI32,
            "DivUnsigned" => wide.Value ? Opcode.DivUI64 : Opcode.DivUI32,
            "Rem" => wide.Value ? Opcode.RemI64 : Opcode.RemI32,
            "RemUnsigned" => wide.Value ? Opcode.RemUI64 : Opcode.RemUI32,
            _ => null,
        };
    }

    /// <summary>The C symbol of an external function, as the C and llvm code generators name it.</summary>
    public static string Symbol(TirFunction function)
    {
        var name = new StringBuilder(function.Name.Length + 1);
        if (function.Name.Length > 0 && char.IsAsciiDigit(function.Name[0]))
        {
            name.Append('_');
        }

        foreach (var c in function.Name)
        {
            name.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return name.ToString();
    }

    /// <summary>Writes <paramref name="value"/> in <paramref name="size"/> bytes in the target's byte order.</summary>
    public void Write(Span<byte> to, long value, int size)
    {
        for (var i = 0; i < size; i++)
        {
            to[BigEndian ? size - 1 - i : i] = (byte)(value >> (8 * i));
        }
    }

    /// <summary>The bytes of a constant, as memory holds it on the target.</summary>
    public byte[] Bytes(TirConst constant)
    {
        var size = (int)Layout.SizeOf(constant.Type);
        var bytes = new byte[size];
        var bits = constant.Type.Kind switch
        {
            TirTypeKind.F32 => BitConverter.SingleToInt32Bits((float)constant.FloatValue),
            TirTypeKind.F64 => BitConverter.DoubleToInt64Bits(constant.FloatValue),
            _ => constant.IntegerValue,
        };
        Write(bytes, bits, size);
        return bytes;
    }
}
