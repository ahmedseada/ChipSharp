using System.Globalization;
using System.Text;
using ChipSharp.Bytecode;
using ChipSharp.Ir;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// One program of many checks of the VM's opcodes: each check pushes its operands, runs the opcode and prints the result
/// with the runtime's Console.WriteLine of its type, and says what .NET prints for the same C#. The whole program runs
/// once; its output must be every check's text, in order.
/// </summary>
internal sealed class VmOpcodeChecks
{
    private readonly StringBuilder _expected = new();
    private readonly int _int32;
    private readonly int _uint32;
    private readonly int _int64;
    private readonly int _uint64;
    private readonly int _float32;
    private readonly int _float64;
    private int _labels;

    public VmOpcodeChecks(VmAssembler vm, VmAssembler.Code code)
    {
        Vm = vm;
        Code = code;
        _int32 = vm.External("ChipSharp_Runtime_WriteLineInt32", TirType.Void, TirType.I32);
        _uint32 = vm.External("ChipSharp_Runtime_WriteLineUInt32", TirType.Void, TirType.I32);
        _int64 = vm.External("ChipSharp_Runtime_WriteLineInt64", TirType.Void, TirType.I64);
        _uint64 = vm.External("ChipSharp_Runtime_WriteLineUInt64", TirType.Void, TirType.I64);
        _float32 = vm.External("ChipSharp_Runtime_WriteLineFloat32", TirType.Void, TirType.F32);
        _float64 = vm.External("ChipSharp_Runtime_WriteLineFloat64", TirType.Void, TirType.F64);
    }

    public VmAssembler Vm { get; }

    public VmAssembler.Code Code { get; }

    /// <summary>What the program prints when every check passes.</summary>
    public string Expected => _expected.ToString();

    /// <summary>Whether the i64 comparisons take extreme values too (not on the simulated Pico: see
    /// docs/contributing/tests.md).</summary>
    public bool ExtremeLongComparisons { get; set; } = true;

    public string Label() => "L" + (_labels++).ToString(CultureInfo.InvariantCulture);

    public void Int32(Action<VmAssembler.Code> emit, int expected) => Print(emit, _int32, expected.ToString(CultureInfo.InvariantCulture));

    public void UInt32(Action<VmAssembler.Code> emit, uint expected) => Print(emit, _uint32, expected.ToString(CultureInfo.InvariantCulture));

    public void Int64(Action<VmAssembler.Code> emit, long expected) => Print(emit, _int64, expected.ToString(CultureInfo.InvariantCulture));

    public void UInt64(Action<VmAssembler.Code> emit, ulong expected) => Print(emit, _uint64, expected.ToString(CultureInfo.InvariantCulture));

    public void Float32(Action<VmAssembler.Code> emit, float expected) => Print(emit, _float32, expected.ToString(CultureInfo.InvariantCulture));

    public void Float64(Action<VmAssembler.Code> emit, double expected) => Print(emit, _float64, expected.ToString(CultureInfo.InvariantCulture));

    /// <summary>The program's output is every check's line: else the first that differs, with the check's instructions.</summary>
    public void AssertOutput(string actual)
    {
        var want = Expected.Split("\r\n");
        var got = actual.Split("\r\n");
        for (var i = 0; i < Math.Min(want.Length, got.Length); i++)
        {
            Assert.True(want[i] == got[i], $"check {i + 1} ({(i < Descriptions.Count ? Descriptions[i] : "")}): expected " +
                $"'{want[i]}', got '{got[i]}'");
        }

        Assert.True(want.Length == got.Length, $"{got.Length - 1} lines printed, not {want.Length - 1}");
    }

    /// <summary>Each check's instructions, as a failure names them (line n of the output is check n).</summary>
    public List<string> Descriptions { get; } = [];

    private void Print(Action<VmAssembler.Code> emit, int external, string text)
    {
        var start = Code.Bytes.Length;
        emit(Code);
        Descriptions.Add(Disassemble(Code.Bytes.AsSpan(start)));
        Code.Op8(Opcode.CallExt, external);
        _expected.Append(text).Append("\r\n");
    }

    /// <summary>"LDC_I64 -9223372036854775808, LDC_I32_3, LT_I64": the opcodes and their operands.</summary>
    public static string Disassemble(ReadOnlySpan<byte> code)
    {
        var parts = new List<string>();
        for (var at = 0; at < code.Length;)
        {
            var info = OpcodeTable.Find(code[at])!;
            var operand = code.Slice(at + 1, info.OperandBytes);
            parts.Add(info.OperandBytes switch
            {
                0 => info.Name,
                1 => $"{info.Name} {(sbyte)operand[0]}",
                2 => $"{info.Name} {System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(operand)}",
                4 => $"{info.Name} {System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(operand)}",
                _ => $"{info.Name} {System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(operand)}",
            });
            at += info.Size;
        }

        return string.Join(", ", parts);
    }

    /// <summary>The checks of every opcode that computes: whole numbers, then floats.</summary>
    public void AddArithmetic()
    {
        AddWholeNumbers();
        AddFloats();
    }

    /// <summary>The checks of whole numbers: constants, the stack, i32 and i64 arithmetic, comparisons, branches, conversions.</summary>
    public void AddWholeNumbers()
    {
        // constants
        Opcode[] small = [Opcode.LdcI32M1, Opcode.LdcI32_0, Opcode.LdcI32_1, Opcode.LdcI32_2, Opcode.LdcI32_3,
            Opcode.LdcI32_4, Opcode.LdcI32_5, Opcode.LdcI32_6, Opcode.LdcI32_7, Opcode.LdcI32_8];
        for (var i = 0; i < small.Length; i++)
        {
            var opcode = small[i];
            Int32(c => c.Op(opcode), i - 1);
        }

        Int32(c => c.Op8(Opcode.LdcI32S8, -100), -100);
        Int32(c => c.Op16(Opcode.LdcI32S16, -30000), -30000);
        Int32(c => c.I32(int.MinValue), int.MinValue);
        Int64(c => c.Op8(Opcode.LdcI64S8, -5), -5);
        Int64(c => c.Op32(Opcode.LdcI64S32, int.MinValue), int.MinValue);
        Int64(c => c.I64(long.MinValue + 7), long.MinValue + 7);
        var pooled = Vm.Pool(0x0123456789ABCDEF);
        Int64(c => c.Op8(Opcode.Ldk64, pooled), 0x0123456789ABCDEF);

        // the stack
        Int32(c => c.Op8(Opcode.LdcI32S8, 9).Op8(Opcode.LdcI32S8, 4).Op(Opcode.Pop), 9);
        Int32(c => c.Op8(Opcode.LdcI32S8, 9).I64(1).Op(Opcode.Pop2), 9);
        Int32(c => c.Op8(Opcode.LdcI32S8, 9).Op8(Opcode.ZeroN, 3).Op8(Opcode.PopN, 3), 9);
        Int32(c => c.Op8(Opcode.LdcI32S8, 9).Op(Opcode.Dup).Op(Opcode.MulI32), 81);
        Int64(c => c.I64(3_000_000_000).Op(Opcode.Dup2).Op(Opcode.AddI64), 6_000_000_000);
        Int32(c => c.Op8(Opcode.LdcI32S8, 9).Op(Opcode.Nop), 9);

        // i32
        (int A, int B)[] pairs32 = [(7, 3), (-7, 3), (7, -3), (int.MaxValue, 1), (int.MinValue, 3), (-1, 31), (12345678, 40)];
        foreach (var (a, b) in pairs32)
        {
            Int32(c => c.I32(a).I32(b).Op(Opcode.AddI32), unchecked(a + b));
            Int32(c => c.I32(a).I32(b).Op(Opcode.SubI32), unchecked(a - b));
            Int32(c => c.I32(a).I32(b).Op(Opcode.MulI32), unchecked(a * b));
            Int32(c => c.I32(a).I32(b).Op(Opcode.DivI32), a / b);
            UInt32(c => c.I32(a).I32(b).Op(Opcode.DivUI32), (uint)a / (uint)b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.RemI32), a % b);
            UInt32(c => c.I32(a).I32(b).Op(Opcode.RemUI32), (uint)a % (uint)b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.AndI32), a & b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.OrI32), a | b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.XorI32), a ^ b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.ShlI32), a << b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.ShrI32), a >> b);
            UInt32(c => c.I32(a).I32(b).Op(Opcode.ShrUI32), (uint)a >> b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.EqI32), a == b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.NeI32), a != b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.LtI32), a < b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.LeI32), a <= b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.GtI32), a > b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.GeI32), a >= b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.LtUI32), (uint)a < (uint)b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.LeUI32), (uint)a <= (uint)b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.GtUI32), (uint)a > (uint)b ? 1 : 0);
            Int32(c => c.I32(a).I32(b).Op(Opcode.GeUI32), (uint)a >= (uint)b ? 1 : 0);
            Branches(a, b);
        }

        Int32(c => c.I32(int.MaxValue).Op8(Opcode.AddI32S8, 1), int.MinValue);
        Int32(c => c.I32(0).Op(Opcode.EqzI32), 1);
        Int32(c => c.I32(-5).Op(Opcode.EqzI32), 0);

        // i64
        (long A, long B)[] pairs64 = [(7, 3), (-7, 3), (long.MaxValue, 2), (long.MinValue, 3), (-1, 63), (0x1234_5678_9ABC, 70),
            (3_000_000_000, -3_000_000_001)];
        foreach (var (a, b) in pairs64)
        {
            Int64(c => c.I64(a).I64(b).Op(Opcode.AddI64), unchecked(a + b));
            Int64(c => c.I64(a).I64(b).Op(Opcode.SubI64), unchecked(a - b));
            Int64(c => c.I64(a).I64(b).Op(Opcode.MulI64), unchecked(a * b));
            Int64(c => c.I64(a).I64(b).Op(Opcode.DivI64), a / b);
            UInt64(c => c.I64(a).I64(b).Op(Opcode.DivUI64), (ulong)a / (ulong)b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.RemI64), a % b);
            UInt64(c => c.I64(a).I64(b).Op(Opcode.RemUI64), (ulong)a % (ulong)b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.AndI64), a & b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.OrI64), a | b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.XorI64), a ^ b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.ShlI64), a << (int)b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.ShrI64), a >> (int)b);
            UInt64(c => c.I64(a).I64(b).Op(Opcode.ShrUI64), (ulong)a >> (int)b);
            if (!ExtremeLongComparisons && (a is long.MinValue or long.MaxValue || b is long.MinValue or long.MaxValue))
            {
                continue;
            }

            Int32(c => c.I64(a).I64(b).Op(Opcode.EqI64), a == b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.NeI64), a != b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.LtI64), a < b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.LeI64), a <= b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.GtI64), a > b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.GeI64), a >= b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.LtUI64), (ulong)a < (ulong)b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.LeUI64), (ulong)a <= (ulong)b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.GtUI64), (ulong)a > (ulong)b ? 1 : 0);
            Int32(c => c.I64(a).I64(b).Op(Opcode.GeUI64), (ulong)a >= (ulong)b ? 1 : 0);
        }


        // conversions between whole numbers
        foreach (var a in new[] { 0, 1, -1, 127, 128, 255, 256, 32767, 32768, 65535, 65536, int.MaxValue, int.MinValue })
        {
            Int32(c => c.I32(a).Op(Opcode.Sext8), (sbyte)a);
            Int32(c => c.I32(a).Op(Opcode.Sext16), (short)a);
            Int32(c => c.I32(a).Op(Opcode.Zext8), (byte)a);
            Int32(c => c.I32(a).Op(Opcode.Zext16), (ushort)a);
            Int64(c => c.I32(a).Op(Opcode.I2L), a);
            Int64(c => c.I32(a).Op(Opcode.U2L), (uint)a);
            Int32(c => c.I32(a).Op(Opcode.SatI8), Math.Clamp(a, sbyte.MinValue, sbyte.MaxValue));
            Int32(c => c.I32(a).Op(Opcode.SatU8), (sbyte)(byte)Math.Clamp(a, 0, 255));
            Int32(c => c.I32(a).Op(Opcode.SatI16), Math.Clamp(a, short.MinValue, short.MaxValue));
            Int32(c => c.I32(a).Op(Opcode.SatU16), (short)(ushort)Math.Clamp(a, 0, 65535));
        }

        foreach (var a in new[] { 0L, -1L, long.MaxValue, long.MinValue, 0x1_0000_0001L })
        {
            Int32(c => c.I64(a).Op(Opcode.L2I), (int)a);
        }
    }

    /// <summary>A few checks of i32 and i64, for a chip with 16 KB of flash.</summary>
    public void AddSome()
    {
        foreach (var (a, b) in new[] { (7, 3), (-7, 3), (int.MinValue, 3) })
        {
            Int32(c => c.I32(a).I32(b).Op(Opcode.AddI32), unchecked(a + b));
            Int32(c => c.I32(a).I32(b).Op(Opcode.MulI32), unchecked(a * b));
            Int32(c => c.I32(a).I32(b).Op(Opcode.DivI32), a / b);
            UInt32(c => c.I32(a).I32(b).Op(Opcode.RemUI32), (uint)a % (uint)b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.ShrI32), a >> b);
            Int32(c => c.I32(a).I32(b).Op(Opcode.LtUI32), (uint)a < (uint)b ? 1 : 0);
            Branches(a, b);
        }

        foreach (var (a, b) in new[] { (7L, 3L), (-3_000_000_000L, 70L) })
        {
            Int64(c => c.I64(a).I64(b).Op(Opcode.MulI64), unchecked(a * b));
            Int64(c => c.I64(a).I64(b).Op(Opcode.DivI64), a / b);
            UInt64(c => c.I64(a).I64(b).Op(Opcode.RemUI64), (ulong)a % (ulong)b);
            Int64(c => c.I64(a).I64(b).Op(Opcode.ShlI64), a << (int)b);
            Int32(c => c.I64(a).I64(b).Op(Opcode.LtI64), a < b ? 1 : 0);
        }
    }

    /// <summary>The checks of floats: constants, f32 and f64 arithmetic and comparisons, conversions.</summary>
    public void AddFloats()
    {
        Float32(c => c.F32(-1.25e-3f), -1.25e-3f);
        Float64(c => c.F64(Math.PI), Math.PI);
        var pooledDouble = Vm.Pool(BitConverter.DoubleToInt64Bits(-2.5e300));
        Float64(c => c.Op16(Opcode.Ldk64W, pooledDouble), -2.5e300);


        // floats
        (float A, float B)[] pairsF = [(1.5f, 0.1f), (-0.0f, 0.0f), (float.NaN, 1f), (1e38f, 10f), (7f, -2.5f), (float.PositiveInfinity, float.NegativeInfinity)];
        foreach (var (a, b) in pairsF)
        {
            Float32(c => c.F32(a).F32(b).Op(Opcode.AddF32), a + b);
            Float32(c => c.F32(a).F32(b).Op(Opcode.SubF32), a - b);
            Float32(c => c.F32(a).F32(b).Op(Opcode.MulF32), a * b);
            Float32(c => c.F32(a).F32(b).Op(Opcode.DivF32), a / b);
            Float32(c => c.F32(a).F32(b).Op(Opcode.RemF32), a % b);
            Int32(c => c.F32(a).F32(b).Op(Opcode.EqF32), a == b ? 1 : 0);
            Int32(c => c.F32(a).F32(b).Op(Opcode.NeF32), a != b ? 1 : 0);
            Int32(c => c.F32(a).F32(b).Op(Opcode.LtF32), a < b ? 1 : 0);
            Int32(c => c.F32(a).F32(b).Op(Opcode.LeF32), a <= b ? 1 : 0);
            Int32(c => c.F32(a).F32(b).Op(Opcode.GtF32), a > b ? 1 : 0);
            Int32(c => c.F32(a).F32(b).Op(Opcode.GeF32), a >= b ? 1 : 0);
        }

        (double A, double B)[] pairsD = [(1.5, 0.1), (-0.0, 0.0), (double.NaN, 1), (1e308, 10), (7, -2.5), (5e-324, 0.5)];
        foreach (var (a, b) in pairsD)
        {
            Float64(c => c.F64(a).F64(b).Op(Opcode.AddF64), a + b);
            Float64(c => c.F64(a).F64(b).Op(Opcode.SubF64), a - b);
            Float64(c => c.F64(a).F64(b).Op(Opcode.MulF64), a * b);
            Float64(c => c.F64(a).F64(b).Op(Opcode.DivF64), a / b);
            Float64(c => c.F64(a).F64(b).Op(Opcode.RemF64), a % b);
            Int32(c => c.F64(a).F64(b).Op(Opcode.EqF64), a == b ? 1 : 0);
            Int32(c => c.F64(a).F64(b).Op(Opcode.NeF64), a != b ? 1 : 0);
            Int32(c => c.F64(a).F64(b).Op(Opcode.LtF64), a < b ? 1 : 0);
            Int32(c => c.F64(a).F64(b).Op(Opcode.LeF64), a <= b ? 1 : 0);
            Int32(c => c.F64(a).F64(b).Op(Opcode.GtF64), a > b ? 1 : 0);
            Int32(c => c.F64(a).F64(b).Op(Opcode.GeF64), a >= b ? 1 : 0);
        }

        // conversions to and from floats
        foreach (var a in new[] { 0, 1, -1, 127, 16777217, int.MaxValue, int.MinValue })
        {
            Float32(c => c.I32(a).Op(Opcode.I2F), a);
            Float32(c => c.I32(a).Op(Opcode.U2F), (uint)a);
            Float64(c => c.I32(a).Op(Opcode.I2D), a);
            Float64(c => c.I32(a).Op(Opcode.U2D), (uint)a);
        }

        foreach (var a in new[] { 0L, -1L, long.MaxValue, long.MinValue, 0x1_0000_0001L, 9_007_199_254_740_993L })
        {
            Float32(c => c.I64(a).Op(Opcode.L2F), a);
            Float32(c => c.I64(a).Op(Opcode.UL2F), (ulong)a);
            Float64(c => c.I64(a).Op(Opcode.L2D), a);
            Float64(c => c.I64(a).Op(Opcode.UL2D), (ulong)a);
        }

        foreach (var a in new[] { 0f, -0.5f, 1.99f, -1.99f, 3e9f, -3e9f, 2e19f, -1e19f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            Int32(c => c.F32(a).Op(Opcode.F2I), (int)a);
            UInt32(c => c.F32(a).Op(Opcode.F2U), (uint)a);
            Int64(c => c.F32(a).Op(Opcode.F2L), (long)a);
            UInt64(c => c.F32(a).Op(Opcode.F2UL), (ulong)a);
            Float64(c => c.F32(a).Op(Opcode.F2D), a);
        }

        foreach (var a in new[] { 0.0, -0.5, 1.99, -1.99, 3e9, -3e9, 2e19, -1e19, double.NaN, double.PositiveInfinity, 1e300, 0.1 })
        {
            Int32(c => c.F64(a).Op(Opcode.D2I), (int)a);
            UInt32(c => c.F64(a).Op(Opcode.D2U), (uint)a);
            Int64(c => c.F64(a).Op(Opcode.D2L), (long)a);
            UInt64(c => c.F64(a).Op(Opcode.D2UL), (ulong)a);
            Float32(c => c.F64(a).Op(Opcode.D2F), (float)a);
        }
    }

    /// <summary>
    /// The checks of locals, memory, statics, constant data and its relocations, and calls. The method's frame needs 24
    /// cells; <paramref name="square"/> is a method that squares an int, <paramref name="factorial"/> one that computes
    /// n! of an int recursively (CALL_W).
    /// </summary>
    public void AddMemory(int square, int factorial)
    {
        var p = Vm.PointerCells;
        Opcode[] stores = [Opcode.StL0, Opcode.StL1, Opcode.StL2, Opcode.StL3, Opcode.StL4, Opcode.StL5, Opcode.StL6, Opcode.StL7];
        Opcode[] loads = [Opcode.LdL0, Opcode.LdL1, Opcode.LdL2, Opcode.LdL3, Opcode.LdL4, Opcode.LdL5, Opcode.LdL6, Opcode.LdL7];
        for (var i = 0; i < 8; i++)
        {
            var (store, load, value) = (stores[i], loads[i], 1000 + i);
            Int32(c => c.I32(value).Op(store).Op(load), value);
        }

        Int32(c => c.I32(77).Op8(Opcode.StL, 9).Op8(Opcode.LdL, 9), 77);
        Int32(c => c.I32(78).Op16(Opcode.StLW, 10).Op16(Opcode.LdLW, 10), 78);
        Int64(c => c.I64(-5_000_000_000).Op8(Opcode.StLL, 12).Op8(Opcode.LdLL, 12), -5_000_000_000);
        Int64(c => c.I64(6_000_000_000).Op16(Opcode.StLLW, 14).Op16(Opcode.LdLLW, 14), 6_000_000_000);
        Int32(c => c.I32(10).Op8(Opcode.StL, 9).Op(Opcode.IncL, 9, unchecked((byte)-3)).Op8(Opcode.LdL, 9), 7);

        // memory at a slot's address, at each width
        Int32(c => c.Op8(Opcode.AddrL, 16).I32(0x1FF).Op(Opcode.StI8).Op8(Opcode.AddrL, 16).Op(Opcode.LdI8), -1);
        Int32(c => c.Op8(Opcode.AddrL, 16).Op(Opcode.LdU8), 255);
        Int32(c => c.Op8(Opcode.AddrL, 16).I32(0x18000).Op(Opcode.StI16).Op8(Opcode.AddrL, 16).Op(Opcode.LdI16), -32768);
        Int32(c => c.Op8(Opcode.AddrL, 16).Op(Opcode.LdU16), 32768);
        Int32(c => c.Op8(Opcode.AddrL, 16).I32(-123456).Op(Opcode.StI32).Op16(Opcode.AddrLW, 16).Op(Opcode.LdI32), -123456);
        Int64(c => c.Op8(Opcode.AddrL, 16).I64(long.MinValue + 1).Op(Opcode.StI64).Op8(Opcode.AddrL, 16).Op(Opcode.LdI64), long.MinValue + 1);
        // a pointer stored and loaded: the address of slot 20, through slot 18
        Int32(c => c.I32(4242).Op8(Opcode.StL, 20).Op8(Opcode.AddrL, 18).Op8(Opcode.AddrL, 20).Op(Opcode.StP)
            .Op8(Opcode.AddrL, 18).Op(Opcode.LdP).Op(Opcode.LdI32), 4242);
        Int32(c => c.Op8(Opcode.AddrL, 18).Op8(Opcode.LdFP, 0).Op8(Opcode.LdFI32, 0), 4242);
        // unaligned: one byte into slot 16
        Int32(c => c.Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 1).I32(-2).Op(Opcode.StUI16)
            .Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 1).Op(Opcode.LdUI16), -2);
        Int32(c => c.Op8(Opcode.AddrL, 16).Op16(Opcode.AddrOffW, 1).I32(0x12345678).Op(Opcode.StUI32)
            .Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 1).Op(Opcode.LdUI32), 0x12345678);
        Int64(c => c.Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 3).I64(0x0102030405060708).Op(Opcode.StUI64)
            .Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 3).Op(Opcode.LdUI64), 0x0102030405060708);
        Int32(c => c.Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 1).Op8(Opcode.AddrL, 20).Op(Opcode.StUP)
            .Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 1).Op(Opcode.LdUP).Op(Opcode.LdI32), 4242);
        // an aggregate of 6 bytes copied from slot 16 to slot 22, then read back
        Int32(c => c.Op8(Opcode.AddrL, 16).I32(0x11223344).Op(Opcode.StI32).Op8(Opcode.AddrL, 16).Op8(Opcode.AddrOff, 4)
            .I32(0x5566).Op(Opcode.StI16)
            .Op8(Opcode.AddrL, 22).Op8(Opcode.AddrL, 16).Op8(Opcode.LdAgg, 6).Op8(Opcode.StAgg, 6)
            .Op8(Opcode.AddrL, 22).Op16(Opcode.LdAggW, 6).Op(Opcode.Pop).Op8(Opcode.AddrL, 22).Op8(Opcode.AddrOff, 4).Op(Opcode.LdU16)
            .Op(Opcode.AddI32), 0x11223344 + 0x5566);
        // element addresses, and back: slot 16 + 3 * 2 - 6 is slot 16; - 1 * 4 is slot 15
        var equalPointers = p == 2 ? Opcode.EqI64 : Opcode.EqI32;
        Int32(c => c.Op8(Opcode.AddrL, 16).Op8(Opcode.LdcI32S8, 3).Op8(Opcode.AddrIdx, 2).Op8(Opcode.AddrSub, 6)
            .Op8(Opcode.AddrL, 16).Op(equalPointers), 1);
        Int32(c => c.Op8(Opcode.AddrL, 16).Op(Opcode.LdcI32M1).Op16(Opcode.AddrIdxW, 4)
            .Op8(Opcode.AddrL, 15).Op(equalPointers), 1);
        Int32(c => c.Op(Opcode.LdNull).Op8(Opcode.AddrL, 15).Op(equalPointers), 0);
        Int32(c => c.Op8(Opcode.AddrL, 20).Op(Opcode.NullChk).Op(Opcode.LdI32), 4242);

        // statics: 8 bytes of starting values, then zeros
        Vm.Statics(0x78, 0x56, 0x34, 0x12, 1, 0, 0, 0);
        Vm.StaticsSize = 64;
        Int32(c => c.Op16(Opcode.LdGI32, 0), 0x12345678);
        Int32(c => c.Op16(Opcode.LdGI32, 4), 1);
        Int32(c => c.Op16(Opcode.LdGI32, 60), 0);
        Int32(c => c.I32(99).Op16(Opcode.StGI32, 60).Op16(Opcode.AddrG, 60).Op(Opcode.LdI32), 99);
        Int32(c => c.Op32(Opcode.AddrGW, 60).Op(Opcode.LdI32), 99);

        // constant data: a table, read in place; then the part with addresses (in RAM), relocated
        var table = Vm.Constant([10, 0, 0, 0, 20, 0, 0, 0, 30, 0, 0, 0]);
        Int32(c => c.Op16(Opcode.AddrK, table).Op(Opcode.LdcI32_2).Op8(Opcode.AddrIdx, 4).Op(Opcode.LdI32), 30);
        Int32(c => c.Op32(Opcode.AddrKW, table + 4).Op(Opcode.LdI32), 20);
        var relocated = Vm.Constant(new byte[4 * Vm.PointerSize]);
        Vm.ConstRelocatedStart = relocated;
        Vm.Relocation(relocated, RelocationKind.Const, table + 8);
        Vm.Relocation(relocated + Vm.PointerSize, RelocationKind.Statics, 4);
        Vm.Relocation(relocated + 2 * Vm.PointerSize, RelocationKind.Method, square);
        Vm.Relocation(relocated + 3 * Vm.PointerSize, RelocationKind.Symbol, Vm.DataSymbol("chipsharp_string_type"));
        Int32(c => c.Op16(Opcode.AddrK, relocated).Op(Opcode.LdP).Op(Opcode.LdI32), 30);
        Int32(c => c.Op16(Opcode.AddrK, relocated).Op8(Opcode.LdFP, Vm.PointerSize).Op(Opcode.LdI32), 1);
        Int32(c => c.Op16(Opcode.AddrK, relocated).Op8(Opcode.LdFP, 2 * Vm.PointerSize).I32(12).Op8(Opcode.CallI, 1), 144);
        Int32(c => c.Op16(Opcode.AddrK, relocated).Op8(Opcode.LdFP, 3 * Vm.PointerSize)
            .Op8(Opcode.LdSym, 0).Op(equalPointers), 1);

        // calls
        Int32(c => c.Op16(Opcode.LdFn, square).Op8(Opcode.LdcI32S8, -9).Op8(Opcode.CallI, 1), 81);
        Int32(c => c.Op8(Opcode.LdcI32S8, 10).Op16(Opcode.CallW, factorial), 3628800);
        Int32(c => c.Op8(Opcode.LdcI32S8, 5).Op8(Opcode.Call, square), 25);
    }

    /// <summary>Each branch on the pair: 1 when it is taken, else 0.</summary>
    private void Branches(int a, int b)
    {
        (Opcode Opcode, bool Taken)[] branches =
        [
            (Opcode.BeqS8, a == b), (Opcode.BneS8, a != b), (Opcode.BltS8, a < b), (Opcode.BleS8, a <= b),
            (Opcode.BgtS8, a > b), (Opcode.BgeS8, a >= b), (Opcode.BltUS8, (uint)a < (uint)b),
            (Opcode.BleUS8, (uint)a <= (uint)b), (Opcode.BgtUS8, (uint)a > (uint)b), (Opcode.BgeUS8, (uint)a >= (uint)b),
        ];
        foreach (var (opcode, taken) in branches)
        {
            Int32(c => Taken(c, (x, yes) => x.I32(a).I32(b).Branch(opcode, yes)), taken ? 1 : 0);
        }

        Int32(c => Taken(c, (x, yes) => x.I32(a - b).Branch(Opcode.BrTrueS8, yes)), a != b ? 1 : 0);
        Int32(c => Taken(c, (x, yes) => x.I32(a - b).Branch(Opcode.BrFalseS16, yes)), a == b ? 1 : 0);
    }

    /// <summary>Pushes 1 when the branch <paramref name="emit"/> writes (to the label it is given) is taken, else 0.</summary>
    private void Taken(VmAssembler.Code code, Action<VmAssembler.Code, string> emit)
    {
        var yes = Label();
        var done = Label();
        emit(code, yes);
        code.Op(Opcode.LdcI32_0).Branch(Opcode.JmpS8, done).Label(yes).Op(Opcode.LdcI32_1).Label(done);
    }
}
