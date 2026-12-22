namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// JavaScript's number operations, as the ported rp2040js and rp2350js code (and rp2040-sim's harness) needs them to give
/// the same results in C#: a JavaScript number is a double, and its bitwise operators first convert it to a 32-bit
/// integer (ECMAScript's ToInt32 and ToUint32: truncated toward zero, taken modulo 2^32; NaN and the infinities give 0).
/// Text of numbers (toFixed, String(number), Math.round for printing) is not here: chipsim's shared JsText has it.
/// </summary>
public static class Js
{
    private const double TwoTo32 = 4294967296.0;

    /// <summary>ECMAScript's ToUint32: <c>x &gt;&gt;&gt; 0</c>.</summary>
    public static uint ToUint32(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x))
        {
            return 0;
        }

        var truncated = Math.Truncate(x);
        // every double of 2^53 or less is exact, so a remainder by 2^32 is exact too
        var modulo = truncated % TwoTo32;
        if (modulo < 0)
        {
            modulo += TwoTo32;
        }

        return (uint)modulo;
    }

    /// <summary>ECMAScript's ToInt32: <c>x | 0</c>.</summary>
    public static int ToInt32(double x) => unchecked((int)ToUint32(x));

    /// <summary><c>x &gt;&gt;&gt; n</c>: the unsigned 32-bit value shifted right by n modulo 32.</summary>
    public static uint ShiftRightUnsigned(double x, double n) => ToUint32(x) >> (int)(ToUint32(n) & 31);

    /// <summary><c>x &gt;&gt; n</c>: the signed 32-bit value shifted right by n modulo 32.</summary>
    public static int ShiftRight(double x, double n) => ToInt32(x) >> (int)(ToUint32(n) & 31);

    /// <summary><c>x &lt;&lt; n</c>: the 32-bit value shifted left by n modulo 32, as a signed 32-bit result.</summary>
    public static int ShiftLeft(double x, double n) => ToInt32(x) << (int)(ToUint32(n) & 31);

    /// <summary><c>Math.imul(a, b)</c>: the low 32 bits of the product, signed.</summary>
    public static int Imul(double a, double b) => unchecked(ToInt32(a) * ToInt32(b));

    /// <summary><c>Math.fround(x)</c>: the nearest float (ties to even), back as a double.</summary>
    public static double Fround(double x) => (float)x;

    /// <summary><c>Math.clz32(x)</c>: the leading zero bits of the unsigned 32-bit value (32 for 0).</summary>
    public static int Clz32(double x) => System.Numerics.BitOperations.LeadingZeroCount(ToUint32(x));

    /// <summary>
    /// <c>Math.trunc(x)</c> and JavaScript's <c>%</c> on doubles are .NET's Math.Truncate and % (the remainder takes the
    /// dividend's sign in both); <c>Math.floor</c> is Math.Floor. This is here so that a port can say which it means.
    /// </summary>
    public static double Remainder(double a, double b) => a % b;
}
