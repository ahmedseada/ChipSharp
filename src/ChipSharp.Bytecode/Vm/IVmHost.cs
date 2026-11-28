using System.Diagnostics.CodeAnalysis;

namespace ChipSharp.Bytecode.Vm;

/// <summary>
/// The reference VM as the runtime's functions (in C#, <see cref="VmRuntime"/>) see it: its memory, whose addresses are
/// the image's (the target's layout: a string is an array object, its header the address of chipsharp_string_type or
/// chipsharp_wide_string_type, its length an i32 at <see cref="ArrayLengthOffset"/>, its chars from
/// <see cref="ArrayDataOffset"/> on, 1 byte each or 2), its heap, its console and its failures. Memory is little-endian.
/// </summary>
public interface IVmHost
{
    /// <summary>The image's pointer size: 2, 4 or 8 bytes.</summary>
    int PointerSize { get; }

    /// <summary>Where an array object's length (an i32) is: right after its header.</summary>
    int ArrayLengthOffset { get; }

    /// <summary>Where an array object's element 0 is.</summary>
    int ArrayDataOffset { get; }

    /// <summary>The address of chipsharp_string_type, the descriptor of strings of 1 byte per char.</summary>
    long StringType { get; }

    /// <summary>The address of chipsharp_wide_string_type, the descriptor of strings of 2 bytes per char (UTF-16).</summary>
    long WideStringType { get; }

    byte U8(long address);

    ushort U16(long address);

    int I32(long address);

    long I64(long address);

    /// <summary>A pointer-sized value, zero-extended.</summary>
    long Pointer(long address);

    void SetU8(long address, byte value);

    void SetU16(long address, ushort value);

    void SetI32(long address, int value);

    void SetI64(long address, long value);

    void SetPointer(long address, long value);

    /// <summary>A new array object of the descriptor at <paramref name="descriptor"/>: its header and length set, its elements zero.</summary>
    long NewArray(long descriptor, int length);

    /// <summary>A new object of the class whose descriptor is at <paramref name="descriptor"/>: zero but its header.</summary>
    long NewObject(long descriptor);

    /// <summary>The string object at <paramref name="address"/> as .NET text; null for 0.</summary>
    string? ReadString(long address);

    /// <summary>A new string object of <paramref name="text"/>, in the canonical form: 1 byte per char when every char is below U+0100.</summary>
    long MakeString(ReadOnlySpan<char> text);

    /// <summary>The NUL-terminated UTF-8 text at <paramref name="address"/> (a type's name, a runtime message).</summary>
    string CString(long address);

    /// <summary>The name a type descriptor holds (.NET's, e.g. <c>Program+Node</c>).</summary>
    string TypeName(long descriptor);

    /// <summary>Writes UTF-16 text to the console (which writes it as UTF-8, as .NET's does).</summary>
    void Write(ReadOnlySpan<char> text);

    /// <summary>Console.Read: the next char of the console's input, -1 at its end.</summary>
    int ReadConsole();

    /// <summary>
    /// Stops the program as .NET stops one with an exception nothing catches: "Unhandled exception. " and
    /// <paramref name="message"/> (e.g. <c>System.FormatException: The input string 'x' was not in a correct format.</c>)
    /// on standard error, exit code 1.
    /// </summary>
    [DoesNotReturn]
    void Fail(string message);
}

/// <summary>
/// The arguments of a call of a runtime function, each as the VM passes it: an i32 (a C# int, uint, char or bool) as
/// <see cref="Int"/>, an i64 as <see cref="Long"/>, an f32 or f64 as <see cref="Float"/> or <see cref="Double"/>, a ptr
/// or ref as <see cref="Address"/> (0 for null).
/// </summary>
public readonly ref struct VmArgs(ReadOnlySpan<long> values)
{
    private readonly ReadOnlySpan<long> _values = values;

    public int Count => _values.Length;

    public int Int(int index) => (int)_values[index];

    public long Long(int index) => _values[index];

    public long Address(int index) => _values[index];

    public float Float(int index) => BitConverter.Int32BitsToSingle((int)_values[index]);

    public double Double(int index) => BitConverter.Int64BitsToDouble(_values[index]);
}

/// <summary>What a runtime function returns, as the VM takes it back: the bits of its value (nothing: 0).</summary>
public static class VmResult
{
    public static long Of(int value) => value;

    public static long Of(bool value) => value ? 1 : 0;

    public static long Of(long value) => value;

    public static long Of(float value) => BitConverter.SingleToInt32Bits(value);

    public static long Of(double value) => BitConverter.DoubleToInt64Bits(value);
}

/// <summary>A runtime function in C#: given the VM and the arguments, the bits of its result.</summary>
public delegate long VmFunction(IVmHost host, VmArgs args);
