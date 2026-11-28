using System.Globalization;
using System.Text;

namespace ChipSharp.Bytecode.Vm;

// chipsharp_string_heap.c: what makes strings. A new string is made with MakeString, which gives the canonical form the
// C's chosen width comes to (1 byte per char exactly when every char is below U+0100); a method that changes nothing gives
// back the string it was given (its address), as the C's do.
internal static partial class VmRuntimeText
{
    private const int FailureSize = 512;

    private static void AddHeap(Dictionary<string, VmFunction> f)
    {
        f.Add("ChipSharp_Runtime_StringConcat", (host, a) => VmResult.Of(Concat(host, a.Address(0), a.Int(1))));
        f.Add("ChipSharp_Runtime_StringJoin", (host, a) => VmResult.Of(Join(host, Str(host, a.Address(0)), a.Address(1), a.Int(2))));

        f.Add("ChipSharp_Runtime_StringSubstring", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            if (start < 0)
            {
                throw Negative(host, "startIndex", start);
            }

            if (start > s.Length)
            {
                throw Failure(host, OutOfRangeException + "startIndex cannot be larger than length of string. (Parameter 'startIndex')");
            }

            return VmResult.Of(Slice(host, s, start, s.Length - start));
        });
        f.Add("ChipSharp_Runtime_StringSubstringOf", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            int length = a.Int(2);
            if (start < 0)
            {
                throw Negative(host, "startIndex", start);
            }

            if (start > s.Length)
            {
                throw Failure(host, OutOfRangeException + "startIndex cannot be larger than length of string. (Parameter 'startIndex')");
            }

            if (length < 0)
            {
                throw Negative(host, "length", length);
            }

            if (start > s.Length - length)
            {
                throw Failure(host, OutOfRangeException + "Index and length must refer to a location within the string. (Parameter 'length')");
            }

            return VmResult.Of(Slice(host, s, start, length));
        });
        f.Add("ChipSharp_Runtime_StringReplaceChar", (host, a) => VmResult.Of(ReplaceChar(host, Str(host, a.Address(0)), a.Int(1), a.Int(2))));
        f.Add("ChipSharp_Runtime_StringReplace", (host, a) => VmResult.Of(Replace(host, Str(host, a.Address(0)), Str(host, a.Address(1)), Str(host, a.Address(2)))));

        // Trim: whitespace when the char is -1, else that char.
        f.Add("ChipSharp_Runtime_StringTrim", (host, a) => VmResult.Of(Trim(host, Str(host, a.Address(0)), -1, true, true)));
        f.Add("ChipSharp_Runtime_StringTrimStart", (host, a) => VmResult.Of(Trim(host, Str(host, a.Address(0)), -1, true, false)));
        f.Add("ChipSharp_Runtime_StringTrimEnd", (host, a) => VmResult.Of(Trim(host, Str(host, a.Address(0)), -1, false, true)));
        f.Add("ChipSharp_Runtime_StringTrimChar", (host, a) => VmResult.Of(Trim(host, Str(host, a.Address(0)), a.Int(1) & 0xFFFF, true, true)));
        f.Add("ChipSharp_Runtime_StringTrimStartChar", (host, a) => VmResult.Of(Trim(host, Str(host, a.Address(0)), a.Int(1) & 0xFFFF, true, false)));
        f.Add("ChipSharp_Runtime_StringTrimEndChar", (host, a) => VmResult.Of(Trim(host, Str(host, a.Address(0)), a.Int(1) & 0xFFFF, false, true)));

        f.Add("ChipSharp_Runtime_StringPadLeft", (host, a) => VmResult.Of(Pad(host, Str(host, a.Address(0)), a.Int(1), ' ', true)));
        f.Add("ChipSharp_Runtime_StringPadLeftWith", (host, a) => VmResult.Of(Pad(host, Str(host, a.Address(0)), a.Int(1), a.Int(2), true)));
        f.Add("ChipSharp_Runtime_StringPadRight", (host, a) => VmResult.Of(Pad(host, Str(host, a.Address(0)), a.Int(1), ' ', false)));
        f.Add("ChipSharp_Runtime_StringPadRightWith", (host, a) => VmResult.Of(Pad(host, Str(host, a.Address(0)), a.Int(1), a.Int(2), false)));

        f.Add("ChipSharp_Runtime_StringToUpper", (host, a) => VmResult.Of(ChangeCase(host, Str(host, a.Address(0)), upper: true)));
        f.Add("ChipSharp_Runtime_StringToLower", (host, a) => VmResult.Of(ChangeCase(host, Str(host, a.Address(0)), upper: false)));

        f.Add("ChipSharp_Runtime_StringInsert", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            var value = Str(host, a.Address(2));
            if (value.IsNull)
            {
                throw NullArgument(host, "value");
            }

            if ((uint)start > (uint)s.Length)
            {
                // .NET names the index as an unsigned number
                throw Above(host, "startIndex", (uint)start, s.Length);
            }

            if (value.Length == 0)
            {
                return VmResult.Of(s.Address);
            }

            if (s.Length == 0)
            {
                return VmResult.Of(value.Address);
            }

            string text = s.Text;
            return VmResult.Of(host.MakeString(string.Concat(text.AsSpan(0, start), value.Text, text.AsSpan(start))));
        });
        f.Add("ChipSharp_Runtime_StringRemove", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            if (start < 0)
            {
                throw Failure(host, OutOfRangeException + "StartIndex cannot be less than zero. (Parameter 'startIndex')");
            }

            if (start > s.Length)
            {
                throw Failure(host, OutOfRangeException + "startIndex cannot be larger than length of string. (Parameter 'startIndex')");
            }

            return VmResult.Of(Slice(host, s, 0, start));
        });
        f.Add("ChipSharp_Runtime_StringRemoveCount", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            int count = a.Int(2);
            if (start < 0)
            {
                throw Negative(host, "startIndex", start);
            }

            if (count < 0)
            {
                throw Negative(host, "count", count);
            }

            if (count > s.Length - start)
            {
                throw Above(host, "count", count, s.Length - start);
            }

            if (count == 0)
            {
                return VmResult.Of(s.Address);
            }

            string text = s.Text;
            return VmResult.Of(host.MakeString(string.Concat(text.AsSpan(0, start), text.AsSpan(start + count))));
        });

        // ---- New strings
        f.Add("ChipSharp_Runtime_StringRepeat", (host, a) => VmResult.Of(Repeat(host, a.Int(0), a.Int(1))));
        f.Add("ChipSharp_Runtime_StringOfChars", (host, a) => VmResult.Of(OfChars(host, a.Address(0), a.Int(1))));
        f.Add("ChipSharp_Runtime_StringOfChar", (host, a) => VmResult.Of(Repeat(host, a.Int(0), 1)));
        f.Add("ChipSharp_Runtime_StringWideChars", (host, a) => VmResult.Of(WideChars(host, Str(host, a.Address(0)))));
        f.Add("ChipSharp_Runtime_StringToCharArray", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int length = s.Length;
            long array = host.NewArray(a.Address(1), length);
            for (int i = 0; i < length; i++)
            {
                host.SetU16(array + host.ArrayDataOffset + 2L * i, (ushort)s.At(i));
            }

            return VmResult.Of(array);
        });
        f.Add("ChipSharp_Runtime_StringSplit", (host, a) => VmResult.Of(Split(host, Str(host, a.Address(0)), a.Int(1), a.Int(2), a.Address(3))));

        // ---- The text of values
        f.Add("ChipSharp_Runtime_StringOfInt64", (host, a) =>
        {
            long value = a.Long(0);
            return VmResult.Of(OfDecimal(host, value < 0 ? unchecked(0ul - (ulong)value) : (ulong)value, value < 0, a.Int(1)));
        });
        f.Add("ChipSharp_Runtime_StringOfUInt64", (host, a) => VmResult.Of(OfDecimal(host, unchecked((ulong)a.Long(0)), false, a.Int(1))));
        f.Add("ChipSharp_Runtime_StringOfHex", (host, a) => VmResult.Of(OfHex(host, unchecked((ulong)a.Long(0)), a.Int(1), a.Int(2) != 0)));
        // .NET's own shortest text (the C's chipsharp_float64_text and chipsharp_float32_text are the same by design)
        f.Add("ChipSharp_Runtime_StringOfFloat64", (host, a) => VmResult.Of(host.MakeString(a.Double(0).ToString(CultureInfo.InvariantCulture))));
        f.Add("ChipSharp_Runtime_StringOfFloat32", (host, a) => VmResult.Of(host.MakeString(a.Float(0).ToString(CultureInfo.InvariantCulture))));
        f.Add("ChipSharp_Runtime_StringOfBool", (host, a) => VmResult.Of(host.MakeString(a.Int(0) != 0 ? "True" : "False")));

        // Text (null as nothing) padded with spaces on the left to alignment chars, or on the right to -alignment.
        f.Add("ChipSharp_Runtime_StringAligned", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int alignment = a.Int(1);
            int width = alignment < 0 ? unchecked(-alignment) : alignment;
            int length = s.IsNull ? 0 : s.Length;
            if (width <= length)
            {
                return VmResult.Of(s.IsNull ? Repeat(host, ' ', 0) : s.Address);
            }

            if (s.IsNull)
            {
                return VmResult.Of(host.MakeString(new string(' ', width)));
            }

            return VmResult.Of(Pad(host, s, width, ' ', alignment > 0));
        });

        // ---- Spans of chars
        f.Add("ChipSharp_Runtime_StringSpanChars", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            CheckSpan(host, s, start, a.Int(2), a.Int(3) != 0);
            return VmResult.Of(s.IsNull ? 0 : WideChars(host, s) + 2L * start);
        });
        f.Add("ChipSharp_Runtime_StringSpanLength", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(1);
            int length = a.Int(2);
            bool hasLength = a.Int(3) != 0;
            CheckSpan(host, s, start, length, hasLength);
            return VmResult.Of(s.IsNull ? 0 : hasLength ? length : s.Length - start);
        });
        // new string(char[] value, int startIndex, int length), checked as .NET checks it.
        f.Add("ChipSharp_Runtime_StringOfCharRange", (host, a) =>
        {
            long chars = a.Address(0);
            int count = a.Int(1);
            int start = a.Int(2);
            int length = a.Int(3);
            if (start < 0)
            {
                throw Failure(host, OutOfRangeException + "StartIndex cannot be less than zero. (Parameter 'startIndex')");
            }

            if (length < 0)
            {
                throw Failure(host, OutOfRangeException + "Length cannot be less than zero. (Parameter 'length')");
            }

            if (start > count - length)
            {
                throw Failure(host, OutOfRangeException + "Index and length must refer to a location within the string. (Parameter 'startIndex')");
            }

            return VmResult.Of(OfChars(host, chars + 2L * start, length));
        });
        f.Add("ChipSharp_Runtime_StringOfName", (host, a) => VmResult.Of(OfName(host, a.Address(0))));

        // ---- Failures of the substitutes that build text (ChipSharp.Library's StringBuilder): .NET's argument exceptions, the
        // parameter's name and the message given as strings.
        f.Add("ChipSharp_Runtime_ArgumentOutOfRangeOf", (host, a) =>
        {
            var message = new List<byte>();
            AppendAscii(message, OutOfRangeException);
            AppendString(message, Str(host, a.Address(1)));
            AppendParameter(message, Str(host, a.Address(0)));
            throw Failure(host, TextOfBytes(message));
        });
        f.Add("ChipSharp_Runtime_ArgumentNegative", (host, a) =>
            throw ArgumentRule(host, Str(host, a.Address(0)), a.Int(1), "must be a non-negative value."));
        f.Add("ChipSharp_Runtime_ArgumentNotPositive", (host, a) =>
            throw ArgumentRule(host, Str(host, a.Address(0)), a.Int(1), "must be a non-negative and non-zero value."));
        f.Add("ChipSharp_Runtime_ArgumentNullOf", (host, a) =>
        {
            var message = new List<byte>();
            AppendAscii(message, "System.ArgumentNullException: Value cannot be null.");
            AppendParameter(message, Str(host, a.Address(0)));
            throw Failure(host, TextOfBytes(message));
        });
        f.Add("ChipSharp_Runtime_ArgumentInvalid", (host, a) =>
        {
            var parameter = Str(host, a.Address(1));
            var message = new List<byte>();
            AppendAscii(message, "System.ArgumentException: ");
            AppendString(message, Str(host, a.Address(0)));
            if (!parameter.IsNull)
            {
                AppendParameter(message, parameter);
            }

            throw Failure(host, TextOfBytes(message));
        });
    }

    // ---- Failures

    /// <summary>"name ('value') must be a non-negative value. (Parameter 'name')\r\nActual value was value."</summary>
    private static Exception Negative(IVmHost host, string name, long value) => Failure(host,
        $"{OutOfRangeException}{name} ('{Number(value)}') must be a non-negative value. (Parameter '{name}')\r\nActual value was {Number(value)}.");

    /// <summary>"name ('value') must be less than or equal to 'limit'. (Parameter 'name')\r\nActual value was value."</summary>
    private static Exception Above(IVmHost host, string name, long value, long limit) => Failure(host,
        $"{OutOfRangeException}{name} ('{Number(value)}') must be less than or equal to '{Number(limit)}'. (Parameter '{name}')\r\nActual value was {Number(value)}.");

    private static Exception NullArgument(IVmHost host, string name) =>
        Failure(host, $"System.ArgumentNullException: Value cannot be null. (Parameter '{name}')");

    // The C builds these messages as UTF-8 bytes in a buffer, which the failure reads up to the first NUL.

    private static void AppendAscii(List<byte> message, string text)
    {
        foreach (char c in text)
        {
            message.Add((byte)c);
        }
    }

    /// <summary>Appends the chars of s (null as nothing) as UTF-8, while there is room (a surrogate as the 3 bytes of its own, which UTF-8 does not allow).</summary>
    private static void AppendString(List<byte> message, VmString s)
    {
        for (int i = 0; !s.IsNull && i < s.Length && message.Count < FailureSize - 8; i++)
        {
            uint c = s.At(i);
            if (c < 0x80)
            {
                message.Add((byte)c);
            }
            else if (c < 0x800)
            {
                message.Add((byte)(0xC0 | (c >> 6)));
                message.Add((byte)(0x80 | (c & 0x3F)));
            }
            else
            {
                message.Add((byte)(0xE0 | (c >> 12)));
                message.Add((byte)(0x80 | ((c >> 6) & 0x3F)));
                message.Add((byte)(0x80 | (c & 0x3F)));
            }
        }
    }

    /// <summary>" (Parameter 'name')"</summary>
    private static void AppendParameter(List<byte> message, VmString parameter)
    {
        AppendAscii(message, " (Parameter '");
        AppendString(message, parameter);
        AppendAscii(message, "')");
    }

    /// <summary>"name ('value') rule (Parameter 'name')\r\nActual value was value."</summary>
    private static Exception ArgumentRule(IVmHost host, VmString parameter, int value, string rule)
    {
        var message = new List<byte>();
        AppendAscii(message, OutOfRangeException);
        AppendString(message, parameter);
        AppendAscii(message, " ('" + Number(value) + "') " + rule);
        AppendParameter(message, parameter);
        AppendAscii(message, "\r\nActual value was " + Number(value) + ".");
        return Failure(host, TextOfBytes(message));
    }

    // ---- Built text

    /// <summary>The chars of s from start, count of them, as a string: s itself when that is all of it.</summary>
    private static long Slice(IVmHost host, VmString s, int start, int count)
    {
        if (start == 0 && count == s.Length)
        {
            return s.Address;
        }

        return host.MakeString(s.Text.AsSpan(start, count));
    }

    /// <summary>The string with the part that is of s from the pointer at <paramref name="parts"/> (a null part is nothing).</summary>
    private static VmString Part(IVmHost host, long parts, int index) => Str(host, host.Pointer(parts + (long)index * host.PointerSize));

    private static long Concat(IVmHost host, long parts, int count)
    {
        int filled = 0;
        long only = 0;
        for (int i = 0; i < count; i++)
        {
            var part = Part(host, parts, i);
            if (!part.IsNull && part.Length != 0)
            {
                only = part.Address;
                filled++;
            }
        }

        // one part with text is the text itself
        if (filled == 1)
        {
            return only;
        }

        var result = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            var part = Part(host, parts, i);
            if (!part.IsNull)
            {
                result.Append(part.Text);
            }
        }

        return host.MakeString(result.ToString());
    }

    private static long Join(IVmHost host, VmString separator, long parts, int count)
    {
        if (parts == 0)
        {
            throw NullArgument(host, "value");
        }

        if (count == 1 && !Part(host, parts, 0).IsNull)
        {
            return Part(host, parts, 0).Address;
        }

        string separatorText = separator.IsNull ? "" : separator.Text;
        var result = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                result.Append(separatorText);
            }

            var part = Part(host, parts, i);
            if (!part.IsNull)
            {
                result.Append(part.Text);
            }
        }

        return host.MakeString(result.ToString());
    }

    private static long ReplaceChar(IVmHost host, VmString s, int oldChar, int newChar)
    {
        char from = (char)(oldChar & 0xFFFF);
        char to = (char)(newChar & 0xFFFF);
        string text = s.Text;
        if (text.IndexOf(from) < 0)
        {
            return s.Address;
        }

        return host.MakeString(text.Replace(from, to));
    }

    /// <summary>True when oldValue is in text at i.</summary>
    private static bool IsAt(string text, int i, string oldValue) =>
        i + oldValue.Length <= text.Length && text.AsSpan(i, oldValue.Length).SequenceEqual(oldValue);

    private static long Replace(IVmHost host, VmString s, VmString oldValue, VmString newValue)
    {
        if (oldValue.IsNull)
        {
            throw NullArgument(host, "oldValue");
        }

        if (oldValue.Length == 0)
        {
            throw Failure(host, "System.ArgumentException: The value cannot be an empty string. (Parameter 'oldValue')");
        }

        string text = s.Text;
        string old = oldValue.Text;
        int found = 0;
        for (int i = 0; i + old.Length <= text.Length;)
        {
            if (IsAt(text, i, old))
            {
                found++;
                i += old.Length;
            }
            else
            {
                i++;
            }
        }

        if (found == 0)
        {
            return s.Address;
        }

        string replacement = newValue.IsNull ? "" : newValue.Text;
        var result = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            if (IsAt(text, i, old))
            {
                result.Append(replacement);
                i += old.Length;
            }
            else
            {
                result.Append(text[i++]);
            }
        }

        return host.MakeString(result.ToString());
    }

    /// <summary>What trimming leaves: whitespace is trimmed when trimChar is -1, else that char.</summary>
    private static long Trim(IVmHost host, VmString s, int trimChar, bool atStart, bool atEnd)
    {
        int start = 0;
        int end = s.Length;
        if (atStart)
        {
            while (start < end && Trims(s.At(start), trimChar))
            {
                start++;
            }
        }

        if (atEnd)
        {
            while (end > start && Trims(s.At(end - 1), trimChar))
            {
                end--;
            }
        }

        return Slice(host, s, start, end - start);
    }

    private static bool Trims(uint c, int trimChar) => trimChar < 0 ? CharIsWhiteSpace((int)c) : c == (uint)trimChar;

    private static long Pad(IVmHost host, VmString s, int width, int c, bool left)
    {
        if (width < 0)
        {
            throw Negative(host, "totalWidth", width);
        }

        char padding = (char)(c & 0xFFFF);
        if (width <= s.Length)
        {
            return s.Address;
        }

        string text = s.Text;
        return host.MakeString(left ? text.PadLeft(width, padding) : text.PadRight(width, padding));
    }

    private static long ChangeCase(IVmHost host, VmString s, bool upper)
    {
        string text = s.Text;
        var result = new char[text.Length];
        bool changed = false;
        for (int i = 0; i < text.Length; i++)
        {
            int c = text[i];
            int to = upper ? CharToUpper(c) : CharToLower(c);
            changed |= to != c;
            result[i] = (char)to;
        }

        return changed ? host.MakeString(result) : s.Address;
    }

    private static long Repeat(IVmHost host, int c, int count)
    {
        if (count < 0)
        {
            throw Negative(host, "count", count);
        }

        return host.MakeString(new string((char)(c & 0xFFFF), count));
    }

    /// <summary>The string of the count UTF-16 chars at chars.</summary>
    private static long OfChars(IVmHost host, long chars, int count)
    {
        var text = new char[count];
        for (int i = 0; i < count; i++)
        {
            text[i] = (char)host.U16(chars + 2L * i);
        }

        return host.MakeString(text);
    }

    /// <summary>The UTF-16 chars of a string for a span of them: its own when it has 2 bytes per char, else those of a copy.</summary>
    private static long WideChars(IVmHost host, VmString s)
    {
        if (s.IsWide)
        {
            return s.Address + host.ArrayDataOffset;
        }

        int length = s.Length;
        long copy = host.NewArray(host.WideStringType, length);
        for (int i = 0; i < length; i++)
        {
            host.SetU16(copy + host.ArrayDataOffset + 2L * i, (ushort)s.At(i));
        }

        return copy + host.ArrayDataOffset;
    }

    /// <summary>Split(separator, options): None 0, RemoveEmptyEntries 1, TrimEntries 2 (both: 3), as .NET splits.</summary>
    private static long Split(IVmHost host, VmString s, int separator, int options, long stringArray)
    {
        uint split = (uint)separator & 0xFFFF;
        bool removeEmpty = (options & 1) != 0;
        bool trimEntries = (options & 2) != 0;

        // the parts first (the C counts them, then makes each), then the array and each
        var ranges = new List<(int From, int To)>();
        int start = 0;
        for (int i = 0; i <= s.Length; i++)
        {
            if (i < s.Length && s.At(i) != split)
            {
                continue;
            }

            int from = start;
            int to = i;
            start = i + 1;
            if (trimEntries)
            {
                while (from < to && CharIsWhiteSpace((int)s.At(from)))
                {
                    from++;
                }

                while (to > from && CharIsWhiteSpace((int)s.At(to - 1)))
                {
                    to--;
                }
            }

            if (removeEmpty && to == from)
            {
                continue;
            }

            ranges.Add((from, to));
        }

        long array = host.NewArray(stringArray, ranges.Count);
        for (int i = 0; i < ranges.Count; i++)
        {
            host.SetPointer(array + host.ArrayDataOffset + (long)i * host.PointerSize, Slice(host, s, ranges[i].From, ranges[i].To - ranges[i].From));
        }

        return array;
    }

    /// <summary>The magnitude in decimal, with at least precision digits (zeros after the minus sign).</summary>
    private static long OfDecimal(IVmHost host, ulong magnitude, bool negative, int precision)
    {
        string digits = magnitude.ToString(CultureInfo.InvariantCulture);
        int width = Math.Max(digits.Length, precision);
        return host.MakeString((negative ? "-" : "") + new string('0', width - digits.Length) + digits);
    }

    /// <summary>The hex digits of bits (as unsigned), at least precision of them.</summary>
    private static long OfHex(IVmHost host, ulong value, int precision, bool upper)
    {
        int count = 1;
        while (count < 16 && (value >> (4 * count)) != 0)
        {
            count++;
        }

        int width = Math.Max(count, precision);
        string digits = upper ? "0123456789ABCDEF" : "0123456789abcdef";
        var result = new char[width];
        for (int i = 0; i < width; i++)
        {
            int shift = 4 * (width - 1 - i);
            result[i] = shift >= 64 ? '0' : digits[(int)((value >> shift) & 15)];
        }

        return host.MakeString(result);
    }

    /// <summary>s.AsSpan(start) (no length) or s.AsSpan(start, length) checked as .NET checks them: null is the empty span when start (and length) are 0.</summary>
    private static void CheckSpan(IVmHost host, VmString s, int start, int length, bool hasLength)
    {
        const string message = OutOfRangeException + "Specified argument was out of the range of valid values. (Parameter 'start')";
        if (s.IsNull)
        {
            if (start != 0 || (hasLength && length != 0))
            {
                throw Failure(host, message);
            }

            return;
        }

        ulong end = (ulong)(uint)start + (hasLength ? (uint)length : 0u);
        if ((uint)start > (uint)s.Length || end > (ulong)(uint)s.Length)
        {
            throw Failure(host, message);
        }
    }

    /// <summary>A type's name, as its descriptor holds it (UTF-8 ending with a 0 byte), as a string: object's own ToString.</summary>
    private static long OfName(IVmHost host, long name)
    {
        // a byte that starts a UTF-8 sequence is a char (a 4-byte sequence two, a surrogate pair)
        var result = new StringBuilder();
        for (long c = name; host.U8(c) != 0;)
        {
            uint unit = host.U8(c++);
            if (unit >= 0xF0)
            {
                uint point = ((unit & 0x07) << 18) | ((host.U8(c) & 0x3Fu) << 12) | ((host.U8(c + 1) & 0x3Fu) << 6) | (host.U8(c + 2) & 0x3Fu);
                c += 3;
                point -= 0x10000;
                result.Append((char)(0xD800 + (point >> 10)));
                result.Append((char)(0xDC00 + (point & 0x3FF)));
                continue;
            }

            if (unit >= 0xE0)
            {
                unit = ((unit & 0x0F) << 12) | ((host.U8(c) & 0x3Fu) << 6) | (host.U8(c + 1) & 0x3Fu);
                c += 2;
            }
            else if (unit >= 0xC0)
            {
                unit = ((unit & 0x1F) << 6) | (host.U8(c) & 0x3Fu);
                c += 1;
            }

            result.Append((char)unit);
        }

        return host.MakeString(result.ToString());
    }
}
