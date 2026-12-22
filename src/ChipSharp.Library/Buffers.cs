using System.Runtime.CompilerServices;

namespace ChipSharp.Library;

// ChipSharp's ChipSharp.Hardware.Bytes8 to Bytes256, Text16 and Text32: inline arrays of the same length and element,
// which is all a struct substitute needs (its fields are the program's struct's: src/ChipSharp.Frontend/InlineArrays.cs
// lays [InlineArray(N)] out as N elements in a row). C# reaches the elements through the helpers of the program's
// <PrivateImplementationDetails>, which are compiler intrinsics, so there is no member to stand for.

#pragma warning disable CS0169 // the element field: C# repeats it N times, and reads it only through the helpers

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Bytes8"/>: 8 bytes in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Bytes8))]
[InlineArray(8)]
internal struct Bytes8
{
    private byte _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Bytes16"/>: 16 bytes in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Bytes16))]
[InlineArray(16)]
internal struct Bytes16
{
    private byte _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Bytes32"/>: 32 bytes in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Bytes32))]
[InlineArray(32)]
internal struct Bytes32
{
    private byte _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Bytes64"/>: 64 bytes in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Bytes64))]
[InlineArray(64)]
internal struct Bytes64
{
    private byte _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Bytes128"/>: 128 bytes in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Bytes128))]
[InlineArray(128)]
internal struct Bytes128
{
    private byte _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Bytes256"/>: 256 bytes in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Bytes256))]
[InlineArray(256)]
internal struct Bytes256
{
    private byte _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Text16"/>: 16 chars in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Text16))]
[InlineArray(16)]
internal struct Text16
{
    private char _element0;
}

/// <summary>ChipSharp's <see cref="ChipSharp.Hardware.Text32"/>: 32 chars in a row.</summary>
[Substitute(typeof(ChipSharp.Hardware.Text32))]
[InlineArray(32)]
internal struct Text32
{
    private char _element0;
}
