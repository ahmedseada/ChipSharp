// ChipSharp's own (W6e P4): what tools/rp2040-sim/run.mjs and tools/rp2350-sim/run.mjs both write and read the same way
// (their milliseconds(), hex(), a Buffer's latin1 text, Node's fs error messages, JavaScript's Number of a text), for
// both runners (Rp2040Run and Rp2350Run), moved out of Rp2040Run.

using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Rp2;

/// <summary>The text helpers both run.mjs files have: numbers and bytes written and read as JavaScript does.</summary>
internal static partial class Rp2Text
{
    /// <summary>run.mjs's milliseconds(nanos): "[   12.000 ms]", toFixed's rounding.</summary>
    public static string Milliseconds(double nanos) => $"[{JsText.Fixed(nanos / 1e6, 3).PadLeft(10)} ms]";

    /// <summary>run.mjs's hex(value): "0x" and 8 hex digits.</summary>
    public static string Hex(uint value) => $"0x{value.ToString("x8", CultureInfo.InvariantCulture)}";

    /// <summary>value.toString(16) of an unsigned value.</summary>
    public static string JsHex(uint value) => value.ToString("x", CultureInfo.InvariantCulture);

    /// <summary>Buffer.from(bytes).toString('latin1').</summary>
    public static string Latin1(List<byte> bytes) => string.Create(bytes.Count, bytes, (span, list) =>
    {
        for (var i = 0; i < list.Count; i++)
        {
            span[i] = (char)list[i];
        }
    });

    /// <summary>.replace(/\r$/, '').</summary>
    public static string StripCr(string text) => text.EndsWith('\r') ? text[..^1] : text;

    /// <summary>String(value) of a value that may be undefined.</summary>
    public static string Str(string? value) => value ?? "undefined";

    /// <summary>Number.isInteger.</summary>
    public static bool IsInteger(double value) => double.IsFinite(value) && Math.Floor(value) == value;

    /// <summary>fs's error message for a file that cannot be read, as Node words it ("ENOENT: no such file or directory, open 'x'").</summary>
    public static string FsError(Exception e, string path) =>
        Directory.Exists(path) ? "EISDIR: illegal operation on a directory, read"
        : e is FileNotFoundException or DirectoryNotFoundException ? $"ENOENT: no such file or directory, open '{path}'"
        : e is UnauthorizedAccessException ? $"EACCES: permission denied, open '{path}'"
        : e.Message;

    /// <summary>
    /// JavaScript's Number(text) (ECMA-262 StringToNumber): the text without the white space around it, a decimal number
    /// (with a sign, a fraction, an exponent), Infinity, or 0x, 0o, 0b digits; 0 for nothing; NaN for anything else.
    /// </summary>
    public static double JsNumber(string text)
    {
        var s = text.AsSpan();
        var start = 0;
        var end = s.Length;
        while (start < end && IsJsSpace(s[start]))
        {
            start++;
        }

        while (end > start && IsJsSpace(s[end - 1]))
        {
            end--;
        }

        var trimmed = s[start..end].ToString();
        if (trimmed.Length == 0)
        {
            return 0;
        }

        if (trimmed.Length > 2 && trimmed[0] == '0' && trimmed[1] is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            var radix = trimmed[1] is 'x' or 'X' ? 16 : trimmed[1] is 'o' or 'O' ? 8 : 2;
            var value = BigInteger.Zero;
            foreach (var c in trimmed.AsSpan(2))
            {
                var digit = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : 99;
                if (digit >= radix)
                {
                    return double.NaN;
                }

                value = value * radix + digit;
            }

            // the nearest double, ties to even (as the decimal text's parse rounds it)
            return double.Parse(value.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        switch (trimmed)
        {
            case "Infinity":
            case "+Infinity":
                return double.PositiveInfinity;
            case "-Infinity":
                return double.NegativeInfinity;
        }

        return DecimalLiteralPattern().IsMatch(trimmed)
            ? double.Parse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture)
            : double.NaN;
    }

    // ECMA-262's WhiteSpace and LineTerminator
    private static bool IsJsSpace(char c) =>
        c is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or '\u00a0' or '\u1680' or '\u2028' or '\u2029' or '\u202f' or '\u205f'
            or '\u3000' or '\ufeff' || (c >= '\u2000' && c <= '\u200a');

    [GeneratedRegex(@"^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalLiteralPattern();
}
