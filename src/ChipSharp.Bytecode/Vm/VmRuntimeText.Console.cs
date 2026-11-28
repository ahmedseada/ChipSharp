using System.Globalization;

namespace ChipSharp.Bytecode.Vm;

// chipsharp_console.c: Console.Write and Console.WriteLine. Lines end with "\r\n", as .NET ends them on Windows. The host's
// Write takes UTF-16 and does what the C does with it itself (UTF-8 as .NET's console writes it: a lone surrogate is U+FFFD,
// a high surrogate at the end of one write waits for the low one of the next, and anything else written first ends the
// wait), so the chars go through as they are.
internal static partial class VmRuntimeText
{
    private const string LineEnd = "\r\n";

    private static void AddConsole(Dictionary<string, VmFunction> f)
    {
        f.Add("ChipSharp_Runtime_WriteLine", (host, _) =>
        {
            host.Write(LineEnd);
            return 0;
        });
        f.Add("ChipSharp_Runtime_WriteString", (host, a) =>
        {
            WriteString(host, Str(host, a.Address(0)));
            return 0;
        });
        f.Add("ChipSharp_Runtime_WriteLineString", (host, a) =>
        {
            WriteString(host, Str(host, a.Address(0)));
            host.Write(LineEnd);
            return 0;
        });

        // A char arrives as an int holding its UTF-16 code unit.
        f.Add("ChipSharp_Runtime_WriteChar", (host, a) =>
        {
            WriteChar(host, a.Int(0));
            return 0;
        });
        f.Add("ChipSharp_Runtime_WriteLineChar", (host, a) =>
        {
            WriteChar(host, a.Int(0));
            host.Write(LineEnd);
            return 0;
        });

        // The count UTF-16 chars from chars on (e.g. a DateTime's text), written with no string made.
        f.Add("ChipSharp_Runtime_WriteChars", (host, a) =>
        {
            long chars = a.Address(0);
            int count = a.Int(1);
            if (count > 0)
            {
                var text = new char[count];
                for (int i = 0; i < count; i++)
                {
                    text[i] = (char)host.U16(chars + 2L * i);
                }

                host.Write(text);
            }

            return 0;
        });

        f.Add("ChipSharp_Runtime_WriteInt32", (host, a) => WriteText(host, Number(a.Int(0)), false));
        f.Add("ChipSharp_Runtime_WriteLineInt32", (host, a) => WriteText(host, Number(a.Int(0)), true));
        f.Add("ChipSharp_Runtime_WriteUInt32", (host, a) => WriteText(host, Number((uint)a.Int(0)), false));
        f.Add("ChipSharp_Runtime_WriteLineUInt32", (host, a) => WriteText(host, Number((uint)a.Int(0)), true));
        f.Add("ChipSharp_Runtime_WriteInt64", (host, a) => WriteText(host, Number(a.Long(0)), false));
        f.Add("ChipSharp_Runtime_WriteLineInt64", (host, a) => WriteText(host, Number(a.Long(0)), true));
        f.Add("ChipSharp_Runtime_WriteUInt64", (host, a) => WriteText(host, ((ulong)a.Long(0)).ToString(CultureInfo.InvariantCulture), false));
        f.Add("ChipSharp_Runtime_WriteLineUInt64", (host, a) => WriteText(host, ((ulong)a.Long(0)).ToString(CultureInfo.InvariantCulture), true));

        // The last count hex digits of a number, for printed text's X and x formats (at most 16).
        f.Add("ChipSharp_Runtime_WriteHexDigits", (host, a) =>
        {
            ulong bits = (ulong)a.Long(0);
            int count = a.Int(1);
            string digits = a.Int(2) != 0 ? "0123456789ABCDEF" : "0123456789abcdef";
            var text = new char[Math.Clamp(count, 0, 16)];
            for (int i = 0; i < text.Length; i++)
            {
                // a digit above the 64 bits (a count over 16 asks for one) is 0
                int shift = 4 * (count - 1 - i);
                text[i] = digits[shift >= 64 ? 0 : (int)((bits >> shift) & 15)];
            }

            host.Write(text);
            return 0;
        });

        // A bool arrives as an int; like .NET, anything but 0 is True.
        f.Add("ChipSharp_Runtime_WriteBool", (host, a) => WriteText(host, a.Int(0) != 0 ? "True" : "False", false));
        f.Add("ChipSharp_Runtime_WriteLineBool", (host, a) => WriteText(host, a.Int(0) != 0 ? "True" : "False", true));

        // The shortest text that reads back as the same value, as .NET writes it.
        f.Add("ChipSharp_Runtime_WriteFloat32", (host, a) => WriteText(host, a.Float(0).ToString(CultureInfo.InvariantCulture), false));
        f.Add("ChipSharp_Runtime_WriteLineFloat32", (host, a) => WriteText(host, a.Float(0).ToString(CultureInfo.InvariantCulture), true));
        f.Add("ChipSharp_Runtime_WriteFloat64", (host, a) => WriteText(host, a.Double(0).ToString(CultureInfo.InvariantCulture), false));
        f.Add("ChipSharp_Runtime_WriteLineFloat64", (host, a) => WriteText(host, a.Double(0).ToString(CultureInfo.InvariantCulture), true));
    }

    /// <summary>The text of a string, null (and empty) as nothing.</summary>
    private static void WriteString(IVmHost host, VmString s)
    {
        if (!s.IsNull && s.Length > 0)
        {
            host.Write(s.Text);
        }
    }

    private static void WriteChar(IVmHost host, int value)
    {
        char unit = (char)(ushort)value;
        host.Write(new ReadOnlySpan<char>(in unit));
    }

    /// <summary>Writes the text of a number or a bool in one piece, with the line end after it when line is set.</summary>
    private static long WriteText(IVmHost host, string text, bool line)
    {
        host.Write(line ? text + LineEnd : text);
        return 0;
    }
}
