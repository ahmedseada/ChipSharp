using System.Globalization;
using System.Numerics;
using System.Text;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Numbers written as JavaScript writes them, for the lines the devices print: the devices are tools/rp2040-sim/devices'
/// in C#, and their lines must read the same in both simulators. .NET's own formats differ in two places: "F" rounds a
/// value exactly halfway to the even digit (0.125 with two digits is "0.12"; JavaScript's toFixed gives "0.13", ECMA-262
/// Number.prototype.toFixed), and the shortest form switches to an exponent elsewhere ("1E-07"; JavaScript "1e-7",
/// ECMA-262 Number::toString).
/// </summary>
internal static class JsText
{
    /// <summary>The number as String(value) gives it: 25.75, 0.000001, 1e-7, 1.5e+21.</summary>
    public static string Number(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "Infinity" : "-Infinity";
        }

        if (value == 0)
        {
            return "0"; // -0 too
        }

        // the shortest digits that read back as the value, and n: the value is 0.digits times 10 to the n
        var shortest = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        var (digits, n) = Digits(shortest);
        var k = digits.Length;
        var result = new StringBuilder(value < 0 ? "-" : "");
        if (k <= n && n <= 21)
        {
            result.Append(digits).Append('0', n - k);
        }
        else if (n > 0 && n <= 21)
        {
            result.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
        }
        else if (n > -6 && n <= 0)
        {
            result.Append("0.").Append('0', -n).Append(digits);
        }
        else
        {
            result.Append(digits[0]);
            if (k > 1)
            {
                result.Append('.').Append(digits, 1, k - 1);
            }

            result.Append('e').Append(n - 1 >= 0 ? '+' : '-')
                .Append(Math.Abs(n - 1).ToString(CultureInfo.InvariantCulture));
        }

        return result.ToString();
    }

    /// <summary>The value with that many digits after the point, as value.toFixed(digits) gives it.</summary>
    public static string Fixed(double value, int digits)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) >= 1e21)
        {
            return Number(value);
        }

        // toFixed takes the exact value of the double (its mantissa times a power of 2) and, of the two nearest numbers
        // with that many digits, the larger (ECMA-262: "If there are two such n, pick the larger n"), on the magnitude,
        // the sign put back after (-0 has none)
        var bits = BitConverter.DoubleToInt64Bits(Math.Abs(value));
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = new BigInteger(bits & 0xFFFFFFFFFFFFFL);
        if (exponent == 0)
        {
            exponent = 1;
        }
        else
        {
            mantissa += BigInteger.One << 52;
        }

        exponent -= 1075; // the magnitude is mantissa times 2 to this
        var scaled = mantissa * BigInteger.Pow(10, digits);
        BigInteger units;
        if (exponent >= 0)
        {
            units = scaled << exponent;
        }
        else
        {
            var denominator = BigInteger.One << -exponent;
            units = BigInteger.DivRem(scaled, denominator, out var remainder);
            if (remainder * 2 >= denominator)
            {
                units += 1;
            }
        }

        var text = units.ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
        if (digits > 0)
        {
            text = text[..^digits] + "." + text[^digits..];
        }

        return value < 0 ? "-" + text : text;
    }

    /// <summary>
    /// Math.round: the nearest whole number, one exactly halfway going up (2.5 to 3, -2.5 to -2); a value from -0.5 to just
    /// below 0 rounds to -0, as JavaScript's does (ECMA-262: "If x is less than +0 but greater than or equal to -0.5,
    /// return -0"), which shows only where the sign is read later (1/x, Math.sign).
    /// </summary>
    public static double Round(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return value;
        }

        var floor = Math.Floor(value);
        var rounded = value - floor >= 0.5 ? floor + 1 : floor;
        return rounded == 0 && (value < 0 || double.IsNegative(value)) ? -0.0 : rounded;
    }

    /// <summary>A byte in two hex digits, as value.toString(16).padStart(2, '0').</summary>
    public static string Hex(int value, int digits = 2) =>
        value.ToString("x" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>"6c 6f": bytes in hex, a space between each.</summary>
    public static string Bytes(IEnumerable<byte> bytes) => string.Join(' ', bytes.Select(value => Hex(value)));

    // "1.2345E+21" or "123.45" (from "R"): the digits without leading or trailing zeros, and n, where the point goes
    private static (string Digits, int N) Digits(string shortest)
    {
        var exponent = 0;
        var mantissa = shortest;
        var e = shortest.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(shortest.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mantissa = shortest[..e];
        }

        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? mantissa : mantissa[..point];
        var fraction = point < 0 ? "" : mantissa[(point + 1)..];
        var all = whole + fraction;
        var n = whole.Length + exponent;
        var leading = all.Length - all.TrimStart('0').Length;
        all = all.TrimStart('0');
        n -= leading;
        all = all.TrimEnd('0');
        return (all.Length == 0 ? "0" : all, n);
    }
}
