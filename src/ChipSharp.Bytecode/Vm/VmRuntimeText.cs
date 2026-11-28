using System.Globalization;
using System.Text;

namespace ChipSharp.Bytecode.Vm;

/// <summary>
/// The text functions of the runtime, in C# for the reference VM: every <c>ChipSharp_Runtime_*</c> function of
/// chipsharp_string.c (compare, search, hash, chars, parsing), chipsharp_string_heap.c (what makes strings, and the
/// argument failures) and chipsharp_console.c (Console.Write and WriteLine), with the C's results and failure messages.
/// A string is the array object the C reads (header, i32 length at <see cref="IVmHost.ArrayLengthOffset"/>, chars from
/// <see cref="IVmHost.ArrayDataOffset"/>, 1 byte each under <see cref="IVmHost.StringType"/> and 2 under
/// <see cref="IVmHost.WideStringType"/>); the text of a float or a double is .NET's own. The partial files are one for
/// each C file: VmRuntimeText.Strings.cs, VmRuntimeText.Heap.cs and VmRuntimeText.Console.cs.
/// </summary>
internal static partial class VmRuntimeText
{
    /// <summary>The runtime's text functions by their C symbol (<c>ChipSharp_Runtime_StringConcat</c> and so on).</summary>
    public static IReadOnlyDictionary<string, VmFunction> Functions { get; } = Create();

    private const string OutOfRangeException = "System.ArgumentOutOfRangeException: ";

    private static Dictionary<string, VmFunction> Create()
    {
        var functions = new Dictionary<string, VmFunction>(StringComparer.Ordinal);
        AddStrings(functions);
        AddHeap(functions);
        AddConsole(functions);
        return functions;
    }

    /// <summary>Stops the program with the message (chipsharp_fail); written <c>throw Failure(...)</c> where the compiler wants a value or an end.</summary>
    private static Exception Failure(IVmHost host, string message)
    {
        host.Fail(message);
        return new InvalidOperationException(message);
    }

    /// <summary>A C string made of bytes ends at its first NUL: a failure's text goes no further.</summary>
    private static string TextOfBytes(List<byte> bytes)
    {
        int end = bytes.IndexOf(0);
        int count = end < 0 ? bytes.Count : end;
        return new UTF8Encoding(false, false).GetString(bytes.GetRange(0, count).ToArray());
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A string object of the VM's memory, as the C's <c>string *</c>: 0 is null.</summary>
internal readonly struct VmString
{
    private readonly IVmHost _host;
    private readonly bool _wide;

    public VmString(IVmHost host, long address)
    {
        _host = host;
        Address = address;
        _wide = address != 0 && host.Pointer(address) == host.WideStringType;
    }

    public long Address { get; }

    public bool IsNull => Address == 0;

    /// <summary>The length in UTF-16 code units (what the C's <c>s->length</c> reads: a null string is a fault there too).</summary>
    public int Length => _host.I32(Address + _host.ArrayLengthOffset);

    /// <summary>True for 2 bytes per char (chipsharp_wide_string_type).</summary>
    public bool IsWide => _wide;

    /// <summary>The char at <paramref name="index"/> (not checked, as the C's <c>at</c>).</summary>
    public uint At(int index) => _wide
        ? _host.U16(Address + _host.ArrayDataOffset + 2L * index)
        : _host.U8(Address + _host.ArrayDataOffset + index);

    /// <summary>The chars as .NET text.</summary>
    public string Text => _host.ReadString(Address) ?? throw new NullReferenceException("A string is null.");
}
