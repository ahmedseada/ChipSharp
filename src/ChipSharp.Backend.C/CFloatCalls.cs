using System.Globalization;
using ChipSharp.Ir;

namespace ChipSharp.Backend.C;

/// <summary>
/// Float arithmetic, comparisons and conversions as calls, for a target built with SDCC whose floats are IEEE 754's
/// (<see cref="CSettings.FloatCalls"/>: <c>"c": { "floatRoutines": "ieee" }</c>, the default): the toolchain links
/// ChipSharp's IEEE 754 routines under the names SDCC calls for C's float operators (ChipSharp.Toolchain.Sdcc's
/// sdcc_float.c), and the C calls them by name, as SDCC simplifies float expressions as IEEE 754 does not: it makes
/// <c>x * 0.0f</c> and <c>x - x</c> 0, <c>x != x</c> false and <c>x + 0.0f</c> x, and writes <c>a &lt;= b</c> as
/// <c>!(b &lt; a)</c>, which a NaN makes true. So <c>a + b</c> is <c>__fsadd(a, b)</c>, a comparison tests a bit of
/// <c>chipsharp_float_compare(a, b)</c> (<c>(chipsharp_float_compare(a, b) &amp; 3) != 0</c> for a &lt;= b), a float
/// made an int is <c>__fs2slong(x)</c> (saturated as .NET does it, NaN 0: no helper of the file's), an int made a float
/// <c>__slong2fs(i)</c>. C#'s <c>-x</c> (TIR's <c>-0.0 - x</c>) is C's <c>-x</c>, which flips the sign bit as .NET's
/// does, NaN's too; a NaN constant has its own bits.
/// </summary>
internal static class CFloatCalls
{
    /// <summary>The function that orders two floats: 1 less, 2 equal, 4 greater, 8 unordered.</summary>
    public const string Compare = "chipsharp_float_compare";

    private const int Less = 1, Equal = 2, Greater = 4, Unordered = 8;

    /// <summary>Every routine the C may call, with its declaration as the toolchain's file defines it.</summary>
    public static IReadOnlyDictionary<string, string> Declarations { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["__fsadd"] = "float __fsadd(float a, float b);",
        ["__fssub"] = "float __fssub(float a, float b);",
        ["__fsmul"] = "float __fsmul(float a, float b);",
        ["__fsdiv"] = "float __fsdiv(float a, float b);",
        [Compare] = "uint8_t chipsharp_float_compare(float a, float b);",
        ["__fs2schar"] = "signed char __fs2schar(float value);",
        ["__fs2uchar"] = "unsigned char __fs2uchar(float value);",
        ["__fs2sint"] = "signed int __fs2sint(float value);",
        ["__fs2uint"] = "unsigned int __fs2uint(float value);",
        ["__fs2slong"] = "signed long __fs2slong(float value);",
        ["__fs2ulong"] = "unsigned long __fs2ulong(float value);",
        ["__fs2slonglong"] = "signed long long __fs2slonglong(float value);",
        ["__fs2ulonglong"] = "unsigned long long __fs2ulonglong(float value);",
        ["__schar2fs"] = "float __schar2fs(signed char value);",
        ["__uchar2fs"] = "float __uchar2fs(unsigned char value);",
        ["__sint2fs"] = "float __sint2fs(signed int value);",
        ["__uint2fs"] = "float __uint2fs(unsigned int value);",
        ["__slong2fs"] = "float __slong2fs(signed long value);",
        ["__ulong2fs"] = "float __ulong2fs(unsigned long value);",
        ["__slonglong2fs"] = "float __slonglong2fs(signed long long value);",
        ["__ulonglong2fs"] = "float __ulonglong2fs(unsigned long long value);",
    };

    /// <summary>The routine of an arithmetic operation on two floats: __fsadd, __fssub, __fsmul, __fsdiv.</summary>
    public static string Arithmetic(TirBinaryOp op) => op switch
    {
        TirBinaryOp.Add => "__fsadd",
        TirBinaryOp.Sub => "__fssub",
        TirBinaryOp.Mul => "__fsmul",
        TirBinaryOp.Div => "__fsdiv",
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "not a float operation of SDCC's routines"),
    };

    /// <summary>
    /// The bits of <see cref="Compare"/>'s result for which the comparison holds, e.g. 3 (less or equal) for
    /// <see cref="TirCompareOp.Le"/>; the unsigned comparisons are unordered, true when either is NaN too.
    /// </summary>
    public static string Mask(TirCompareOp op) => (op switch
    {
        TirCompareOp.Eq => Equal,
        TirCompareOp.Ne => Less | Greater | Unordered,
        TirCompareOp.Lt => Less,
        TirCompareOp.Le => Less | Equal,
        TirCompareOp.Gt => Greater,
        TirCompareOp.Ge => Greater | Equal,
        TirCompareOp.LtUnsigned => Less | Unordered,
        TirCompareOp.LeUnsigned => Less | Equal | Unordered,
        TirCompareOp.GtUnsigned => Greater | Unordered,
        TirCompareOp.GeUnsigned => Greater | Equal | Unordered,
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "not a comparison"),
    }).ToString(CultureInfo.InvariantCulture);

    /// <summary>The routine that makes a float an integer of <paramref name="bits"/> bits, saturated: __fs2slong, ...</summary>
    public static string ToInteger(int bits, bool unsigned) => "__fs2" + (unsigned ? "u" : "s") + IntegerName(bits);

    /// <summary>The routine that makes an integer of <paramref name="bits"/> bits a float: __slong2fs, ...</summary>
    public static string FromInteger(int bits, bool unsigned) => "__" + (unsigned ? "u" : "s") + IntegerName(bits) + "2fs";

    /// <summary>
    /// True when <paramref name="value"/> is TIR's <c>-0.0</c>, what <c>-0.0 - x</c> (C#'s <c>-x</c>) subtracts from.
    /// </summary>
    public static bool IsNegativeZero(TirValue value) =>
        value is TirConst { Type.IsFloat: true } constant && constant.FloatValue == 0 && double.IsNegative(constant.FloatValue);

    private static string IntegerName(int bits) => bits switch
    {
        <= 8 => "char",
        16 => "int",
        32 => "long",
        _ => "longlong",
    };
}
