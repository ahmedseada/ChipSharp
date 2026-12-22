using System.Runtime.CompilerServices;

namespace ChipSharp.Hardware;

// Ready-made buffers of a fixed size, for the stack: each is an inline array ([InlineArray(N)], C# 12: "Inline arrays",
// https://learn.microsoft.com/dotnet/csharp/language-reference/proposals/csharp-12.0/inline-arrays), N elements in a row
// in the variable itself, so a local of one lives on the stack of its method, with no heap and no stackalloc. C# indexes
// one (buffer[3], buffer[^1]), slices it (buffer[..length]), runs foreach over it, and passes it where a span is wanted
// (Span<byte>, ReadOnlySpan<byte>), as a variable:
//
//     Bytes16 reply = default;
//     I2c.Read(bus, address, reply);
//     Text16 line = default;
//     now.TryFormat(line, out var written, "HH:mm:ss");
//     Lcd.Line(0, line[..written]);
//
// They work on .NET too. ChipSharp compiles them for the native code generators (llvm and c): docs/language/what-compiles.md,
// "Stack buffers".

#pragma warning disable CS0169 // the element field: C# repeats it N times and reaches it through the indexer and spans

/// <summary>
/// 8 bytes in a row, in the variable itself: a buffer on the stack, with no heap. Index it, slice it, or pass it where a
/// <see cref="Span{T}"/> or <see cref="ReadOnlySpan{T}"/> of bytes is wanted (<c>I2c.Read(bus, address, reply)</c>).
/// <c>default</c> is all zeros.
/// </summary>
[InlineArray(8)]
public struct Bytes8
{
    /// <summary>How many bytes it holds.</summary>
    public const int Length = 8;

    private byte _element0;
}

/// <summary>16 bytes in a row, in the variable itself: a buffer on the stack, with no heap (see <see cref="Bytes8"/>).</summary>
[InlineArray(16)]
public struct Bytes16
{
    /// <summary>How many bytes it holds.</summary>
    public const int Length = 16;

    private byte _element0;
}

/// <summary>32 bytes in a row, in the variable itself: a buffer on the stack, with no heap (see <see cref="Bytes8"/>).</summary>
[InlineArray(32)]
public struct Bytes32
{
    /// <summary>How many bytes it holds.</summary>
    public const int Length = 32;

    private byte _element0;
}

/// <summary>64 bytes in a row, in the variable itself: a buffer on the stack, with no heap (see <see cref="Bytes8"/>).</summary>
[InlineArray(64)]
public struct Bytes64
{
    /// <summary>How many bytes it holds.</summary>
    public const int Length = 64;

    private byte _element0;
}

/// <summary>
/// 128 bytes in a row, in the variable itself: a buffer on the stack, with no heap (see <see cref="Bytes8"/>). On a chip
/// with little RAM (the Uno's 2 KB) keep such a buffer in one method at a time, or in a static field.
/// </summary>
[InlineArray(128)]
public struct Bytes128
{
    /// <summary>How many bytes it holds.</summary>
    public const int Length = 128;

    private byte _element0;
}

/// <summary>
/// 256 bytes in a row, in the variable itself: a buffer on the stack, with no heap (see <see cref="Bytes8"/>), as big as
/// a page of most flash chips. On a chip with little RAM (the Uno's 2 KB) keep it in a static field instead of a local.
/// </summary>
[InlineArray(256)]
public struct Bytes256
{
    /// <summary>How many bytes it holds.</summary>
    public const int Length = 256;

    private byte _element0;
}

/// <summary>
/// 16 characters in a row, in the variable itself: text built on the stack, with no heap, as wide as a line of a 16x2
/// LCD. Pass it where a <see cref="Span{T}"/> of chars is written into (<c>now.TryFormat(line, out var written)</c>), and
/// the part written where a <see cref="ReadOnlySpan{T}"/> of chars is read (<c>Lcd.Line(0, line[..written])</c>).
/// </summary>
[InlineArray(16)]
public struct Text16
{
    /// <summary>How many characters it holds.</summary>
    public const int Length = 16;

    private char _element0;
}

/// <summary>32 characters in a row, in the variable itself: text built on the stack, with no heap (see <see cref="Text16"/>).</summary>
[InlineArray(32)]
public struct Text32
{
    /// <summary>How many characters it holds.</summary>
    public const int Length = 32;

    private char _element0;
}
