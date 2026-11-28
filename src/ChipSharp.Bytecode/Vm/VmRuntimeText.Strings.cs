using System.Text;

namespace ChipSharp.Bytecode.Vm;

// chipsharp_string.c: strings and chars, what reads them without making new ones.
internal static partial class VmRuntimeText
{
    private const string IndexOutOfRangeMessage = "System.IndexOutOfRangeException: Index was outside the bounds of the array.";

    // The messages of searching (with and without a StringComparison).
    private const string StartIndexLessOrEqual = OutOfRangeException
        + "Index was out of range. Must be non-negative and less than or equal to the size of the collection. (Parameter 'startIndex')";

    private const string StartIndexLess = OutOfRangeException
        + "Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'startIndex')";

    private const string CountRange = OutOfRangeException
        + "Count must be positive and count must refer to a location within the string/array/collection. (Parameter 'count')";

    private const string NullValue = "System.ArgumentNullException: Value cannot be null. (Parameter 'value')";

    private const string ComparisonType = "System.ArgumentException: The string comparison type passed in is currently not supported. (Parameter 'comparisonType')";

    // The kinds of whole numbers, by how parse checks the range (the even ones are signed).
    private const int KindSByte = 0;
    private const int KindByte = 1;
    private const int KindInt16 = 2;
    private const int KindUInt16 = 3;
    private const int KindInt32 = 4;
    private const int KindUInt32 = 5;
    private const int KindInt64 = 6;
    private const int KindUInt64 = 7;

    /// <summary>How many chars of the input a failure to parse quotes (the C's QUOTED).</summary>
    private const int Quoted = 200;

    private static VmString Str(IVmHost host, long address) => new(host, address);

    private static void AddStrings(Dictionary<string, VmFunction> f)
    {
        f.Add("ChipSharp_Runtime_StringChar", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int index = a.Int(1);
            if ((uint)index >= (uint)s.Length)
            {
                throw Failure(host, IndexOutOfRangeMessage);
            }

            return VmResult.Of((int)s.At(index));
        });
        f.Add("ChipSharp_Runtime_StringEquals", (host, a) => VmResult.Of(StringEquals(Str(host, a.Address(0)), Str(host, a.Address(1)))));
        f.Add("ChipSharp_Runtime_StringNotEquals", (host, a) => VmResult.Of(!StringEquals(Str(host, a.Address(0)), Str(host, a.Address(1)))));
        f.Add("ChipSharp_Runtime_StringEqualsObject", (host, a) =>
        {
            long other = a.Address(1);
            return VmResult.Of(other != 0 && IsString(host, other) && StringEquals(Str(host, a.Address(0)), Str(host, other)));
        });
        f.Add("ChipSharp_Runtime_StringCompareOrdinal", (host, a) => VmResult.Of(CompareNullFirst(Str(host, a.Address(0)), Str(host, a.Address(1)), ordinal: true, ignoreCase: false)));
        f.Add("ChipSharp_Runtime_StringCompare", (host, a) => VmResult.Of(CompareNullFirst(Str(host, a.Address(0)), Str(host, a.Address(1)), ordinal: false, ignoreCase: false)));
        f.Add("ChipSharp_Runtime_StringHash", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            uint hash = 2166136261u;
            for (int i = 0; i < s.Length; i++)
            {
                hash = unchecked((hash ^ s.At(i)) * 16777619u);
            }

            return VmResult.Of(unchecked((int)hash));
        });

        // ---- Chars
        f.Add("ChipSharp_Runtime_CharIsWhiteSpace", (_, a) => VmResult.Of(CharIsWhiteSpace(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharIsDigit", (_, a) => VmResult.Of(CharIsDigit(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharIsUpper", (_, a) => VmResult.Of(CharIsUpper(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharIsLower", (_, a) => VmResult.Of(CharIsLower(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharIsLetter", (_, a) => VmResult.Of(CharIsLetter(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharIsLetterOrDigit", (_, a) => VmResult.Of(CharIsLetter(a.Int(0)) || CharIsDigit(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharToUpper", (_, a) => VmResult.Of(CharToUpper(a.Int(0))));
        f.Add("ChipSharp_Runtime_CharToLower", (_, a) => VmResult.Of(CharToLower(a.Int(0))));

        // ---- Searching
        f.Add("ChipSharp_Runtime_StringIndexOfChar", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            return VmResult.Of(FindChar(s, (uint)a.Int(1) & 0xFFFF, 0, s.Length));
        });
        f.Add("ChipSharp_Runtime_StringIndexOfCharFrom", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(2);
            if ((uint)start > (uint)s.Length)
            {
                throw Failure(host, StartIndexLessOrEqual);
            }

            return VmResult.Of(FindChar(s, (uint)a.Int(1) & 0xFFFF, start, s.Length - start));
        });
        f.Add("ChipSharp_Runtime_StringIndexOfCharIn", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            int start = a.Int(2);
            int count = a.Int(3);
            if ((uint)start > (uint)s.Length)
            {
                throw Failure(host, StartIndexLessOrEqual);
            }

            if ((uint)count > (uint)(s.Length - start))
            {
                throw Failure(host, CountRange);
            }

            return VmResult.Of(FindChar(s, (uint)a.Int(1) & 0xFFFF, start, count));
        });
        f.Add("ChipSharp_Runtime_StringIndexOf", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            return VmResult.Of(Find(s, value, 0, s.Length));
        });
        f.Add("ChipSharp_Runtime_StringIndexOfFrom", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            int start = a.Int(2);
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            if ((uint)start > (uint)s.Length)
            {
                throw Failure(host, StartIndexLessOrEqual);
            }

            return VmResult.Of(Find(s, value, start, s.Length - start));
        });
        f.Add("ChipSharp_Runtime_StringLastIndexOfChar", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            uint c = (uint)a.Int(1) & 0xFFFF;
            for (int i = s.Length - 1; i >= 0; i--)
            {
                if (s.At(i) == c)
                {
                    return VmResult.Of(i);
                }
            }

            return VmResult.Of(-1);
        });
        f.Add("ChipSharp_Runtime_StringLastIndexOfCharFrom", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            uint c = (uint)a.Int(1) & 0xFFFF;
            int start = a.Int(2);
            if (s.Length == 0)
            {
                return VmResult.Of(-1);
            }

            if ((uint)start >= (uint)s.Length)
            {
                throw Failure(host, StartIndexLess);
            }

            for (int i = start; i >= 0; i--)
            {
                if (s.At(i) == c)
                {
                    return VmResult.Of(i);
                }
            }

            return VmResult.Of(-1);
        });
        // .NET finds the empty string at the end, at the string's length.
        f.Add("ChipSharp_Runtime_StringLastIndexOf", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            for (int i = s.Length - value.Length; i >= 0; i--)
            {
                if (SameChars(s, i, value, value.Length))
                {
                    return VmResult.Of(i);
                }
            }

            return VmResult.Of(-1);
        });
        f.Add("ChipSharp_Runtime_StringContains", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            return VmResult.Of(Find(s, value, 0, s.Length) >= 0);
        });
        f.Add("ChipSharp_Runtime_StringContainsChar", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            return VmResult.Of(FindChar(s, (uint)a.Int(1) & 0xFFFF, 0, s.Length) >= 0);
        });
        f.Add("ChipSharp_Runtime_StringStartsWith", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            return VmResult.Of(value.Length <= s.Length && SameChars(s, 0, value, value.Length));
        });
        f.Add("ChipSharp_Runtime_StringEndsWith", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            return VmResult.Of(value.Length <= s.Length && SameChars(s, s.Length - value.Length, value, value.Length));
        });
        f.Add("ChipSharp_Runtime_StringStartsWithChar", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            return VmResult.Of(s.Length != 0 && s.At(0) == ((uint)a.Int(1) & 0xFFFF));
        });
        f.Add("ChipSharp_Runtime_StringEndsWithChar", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            return VmResult.Of(s.Length != 0 && s.At(s.Length - 1) == ((uint)a.Int(1) & 0xFFFF));
        });

        // ---- With a StringComparison: char by char for every value, as .NET compares in its invariant mode. CurrentCulture
        // (0), InvariantCulture (2) and Ordinal (4) compare the chars themselves, their IgnoreCase forms (1, 3, 5) the upper
        // case of each char; another value fails as in .NET.
        f.Add("ChipSharp_Runtime_StringCompareUsing", (host, a) =>
        {
            var x = Str(host, a.Address(0));
            var y = Str(host, a.Address(1));
            int comparison = a.Int(2);
            bool ignoreCase = IgnoresCase(host, comparison);
            return VmResult.Of(CompareNullFirst(x, y, ordinal: comparison == 4, ignoreCase));
        });
        f.Add("ChipSharp_Runtime_StringEqualsUsing", (host, a) =>
        {
            var x = Str(host, a.Address(0));
            var y = Str(host, a.Address(1));
            bool ignoreCase = IgnoresCase(host, a.Int(2));
            if (x.Address == y.Address)
            {
                return VmResult.Of(true);
            }

            return VmResult.Of(!x.IsNull && !y.IsNull && x.Length == y.Length && SameCharsAs(x, 0, y, x.Length, ignoreCase));
        });
        f.Add("ChipSharp_Runtime_StringStartsWithUsing", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            bool ignoreCase = IgnoresCase(host, a.Int(2));
            return VmResult.Of(value.Length <= s.Length && SameCharsAs(s, 0, value, value.Length, ignoreCase));
        });
        f.Add("ChipSharp_Runtime_StringEndsWithUsing", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            bool ignoreCase = IgnoresCase(host, a.Int(2));
            return VmResult.Of(value.Length <= s.Length && SameCharsAs(s, s.Length - value.Length, value, value.Length, ignoreCase));
        });
        f.Add("ChipSharp_Runtime_StringIndexOfFromUsing", (host, a) =>
            VmResult.Of(IndexOfFromUsing(host, Str(host, a.Address(0)), Str(host, a.Address(1)), a.Int(2), a.Int(3))));
        f.Add("ChipSharp_Runtime_StringIndexOfUsing", (host, a) =>
            VmResult.Of(IndexOfFromUsing(host, Str(host, a.Address(0)), Str(host, a.Address(1)), 0, a.Int(2))));
        f.Add("ChipSharp_Runtime_StringContainsUsing", (host, a) =>
            VmResult.Of(IndexOfFromUsing(host, Str(host, a.Address(0)), Str(host, a.Address(1)), 0, a.Int(2)) >= 0));
        // As .NET: an empty string, or an empty value, is found before the comparison is looked at; the empty value at the end.
        f.Add("ChipSharp_Runtime_StringLastIndexOfUsing", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            var value = Str(host, a.Address(1));
            if (value.IsNull)
            {
                throw Failure(host, NullValue);
            }

            if (s.Length == 0 || value.Length == 0)
            {
                return VmResult.Of(value.Length == 0 ? s.Length : -1);
            }

            bool ignoreCase = IgnoresCase(host, a.Int(2));
            for (int i = s.Length - value.Length; i >= 0; i--)
            {
                if (SameCharsAs(s, i, value, value.Length, ignoreCase))
                {
                    return VmResult.Of(i);
                }
            }

            return VmResult.Of(-1);
        });

        f.Add("ChipSharp_Runtime_StringIsNullOrEmpty", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            return VmResult.Of(s.IsNull || s.Length == 0);
        });
        f.Add("ChipSharp_Runtime_StringIsNullOrWhiteSpace", (host, a) =>
        {
            var s = Str(host, a.Address(0));
            if (!s.IsNull)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    if (!CharIsWhiteSpace((int)s.At(i)))
                    {
                        return VmResult.Of(false);
                    }
                }
            }

            return VmResult.Of(true);
        });

        // ---- Parsing
        f.Add("ChipSharp_Runtime_ParseSByte", (host, a) => VmResult.Of((int)unchecked((sbyte)ParseOrFail(host, Str(host, a.Address(0)), KindSByte))));
        f.Add("ChipSharp_Runtime_ParseByte", (host, a) => VmResult.Of((int)unchecked((byte)ParseOrFail(host, Str(host, a.Address(0)), KindByte))));
        f.Add("ChipSharp_Runtime_ParseInt16", (host, a) => VmResult.Of((int)unchecked((short)ParseOrFail(host, Str(host, a.Address(0)), KindInt16))));
        f.Add("ChipSharp_Runtime_ParseUInt16", (host, a) => VmResult.Of((int)unchecked((ushort)ParseOrFail(host, Str(host, a.Address(0)), KindUInt16))));
        f.Add("ChipSharp_Runtime_ParseInt32", (host, a) => VmResult.Of(unchecked((int)ParseOrFail(host, Str(host, a.Address(0)), KindInt32))));
        f.Add("ChipSharp_Runtime_ParseUInt32", (host, a) => VmResult.Of(unchecked((int)(uint)ParseOrFail(host, Str(host, a.Address(0)), KindUInt32))));
        f.Add("ChipSharp_Runtime_ParseInt64", (host, a) => VmResult.Of(unchecked((long)ParseOrFail(host, Str(host, a.Address(0)), KindInt64))));
        f.Add("ChipSharp_Runtime_ParseUInt64", (host, a) => VmResult.Of(unchecked((long)ParseOrFail(host, Str(host, a.Address(0)), KindUInt64))));

        // TryParse writes the value (0 when it fails) at the width of its C type, and returns whether it parsed.
        f.Add("ChipSharp_Runtime_TryParseSByte", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindSByte, out ulong result);
            host.SetU8(a.Address(1), unchecked((byte)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseByte", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindByte, out ulong result);
            host.SetU8(a.Address(1), unchecked((byte)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseInt16", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindInt16, out ulong result);
            host.SetU16(a.Address(1), unchecked((ushort)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseUInt16", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindUInt16, out ulong result);
            host.SetU16(a.Address(1), unchecked((ushort)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseInt32", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindInt32, out ulong result);
            host.SetI32(a.Address(1), unchecked((int)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseUInt32", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindUInt32, out ulong result);
            host.SetI32(a.Address(1), unchecked((int)(uint)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseInt64", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindInt64, out ulong result);
            host.SetI64(a.Address(1), unchecked((long)result));
            return VmResult.Of(parsed);
        });
        f.Add("ChipSharp_Runtime_TryParseUInt64", (host, a) =>
        {
            int parsed = TryParse(Str(host, a.Address(0)), KindUInt64, out ulong result);
            host.SetI64(a.Address(1), unchecked((long)result));
            return VmResult.Of(parsed);
        });
    }

    // ---- Comparing

    /// <summary>True when the chars of a from start, count of them, are those of b from 0.</summary>
    private static bool SameChars(VmString a, int start, VmString b, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (a.At(start + i) != b.At(i))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Like <see cref="SameChars"/>, comparing the upper case of each char when ignoreCase is set.</summary>
    private static bool SameCharsAs(VmString a, int start, VmString b, int count, bool ignoreCase)
    {
        for (int i = 0; i < count; i++)
        {
            if (CharAs(a, start + i, ignoreCase) != CharAs(b, i, ignoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The char at i as a comparison reads it: its upper case when ignoreCase is set.</summary>
    private static uint CharAs(VmString s, int i, bool ignoreCase)
    {
        uint c = s.At(i);
        return ignoreCase ? (uint)CharToUpper((int)c) : c;
    }

    private static bool StringEquals(VmString a, VmString b)
    {
        if (a.Address == b.Address)
        {
            return true;
        }

        if (a.IsNull || b.IsNull || a.Length != b.Length || a.IsWide != b.IsWide)
        {
            return false;
        }

        return SameChars(a, 0, b, a.Length);
    }

    /// <summary>True for a string object: its header is one of the two descriptors.</summary>
    private static bool IsString(IVmHost host, long address)
    {
        long type = host.Pointer(address);
        return type == host.StringType || type == host.WideStringType;
    }

    /// <summary>The difference of the first chars that differ (the upper case of each with ignoreCase), else of the lengths.</summary>
    private static int CompareChars(VmString a, VmString b, bool ignoreCase)
    {
        int count = Math.Min(a.Length, b.Length);
        for (int i = 0; i < count; i++)
        {
            int difference = (int)CharAs(a, i, ignoreCase) - (int)CharAs(b, i, ignoreCase);
            if (difference != 0)
            {
                return difference;
            }
        }

        return a.Length - b.Length;
    }

    /// <summary>
    /// As <see cref="CompareChars"/>, but where one string starts with the other, as .NET's ordinal comparison ends: it
    /// compares two chars at a time from the third, so where the shorter has fewer than two chars or an odd number of them
    /// it reads the 0 that ends a string in .NET and gives the difference of the longer one's next char and 0 ("apple" and
    /// "app": 108, the 'l'), else the difference of the lengths ("apple" and "ap": 3).
    /// </summary>
    private static int CompareOrdinal(VmString a, VmString b)
    {
        int count = Math.Min(a.Length, b.Length);
        for (int i = 0; i < count; i++)
        {
            int difference = (int)a.At(i) - (int)b.At(i);
            if (difference != 0)
            {
                return difference;
            }
        }

        if (a.Length != b.Length && (count <= 1 || (count & 1) == 1))
        {
            return a.Length > count ? (int)a.At(count) : -(int)b.At(count);
        }

        return a.Length - b.Length;
    }

    /// <summary>string.Compare and CompareOrdinal: null first, then the chars (the comparison is already checked).</summary>
    private static int CompareNullFirst(VmString a, VmString b, bool ordinal, bool ignoreCase)
    {
        if (a.Address == b.Address)
        {
            return 0;
        }

        if (a.IsNull || b.IsNull)
        {
            return a.IsNull ? -1 : 1;
        }

        return ordinal ? CompareOrdinal(a, b) : CompareChars(a, b, ignoreCase);
    }

    /// <summary>1 when the comparison ignores case; fails for a value that is no StringComparison.</summary>
    private static bool IgnoresCase(IVmHost host, int comparison)
    {
        if ((uint)comparison > 5)
        {
            throw Failure(host, ComparisonType);
        }

        return (comparison & 1) != 0;
    }

    // ---- Chars (Latin-1 as .NET has them; from U+0100 on a char is no letter, digit, upper or lower case letter)

    private static bool CharIsWhiteSpace(int c) =>
        (c >= 0x09 && c <= 0x0D) || c == 0x20 || c == 0x85 || c == 0xA0 || c == 0x1680 || (c >= 0x2000 && c <= 0x200A)
        || c == 0x2028 || c == 0x2029 || c == 0x202F || c == 0x205F || c == 0x3000;

    private static bool CharIsDigit(int c) => c >= '0' && c <= '9';

    private static bool CharIsUpper(int c) => (c >= 'A' && c <= 'Z') || (c >= 0xC0 && c <= 0xDE && c != 0xD7);

    private static bool CharIsLower(int c) => (c >= 'a' && c <= 'z') || c == 0xB5 || (c >= 0xDF && c <= 0xFF && c != 0xF7);

    private static bool CharIsLetter(int c) => CharIsUpper(c) || CharIsLower(c) || c == 0xAA || c == 0xBA;

    /// <summary>The upper case: U+00FF goes to U+0178 and U+00B5 to U+039C, nothing from U+0100 on changes.</summary>
    private static int CharToUpper(int c)
    {
        if ((c >= 'a' && c <= 'z') || (c >= 0xE0 && c <= 0xFE && c != 0xF7))
        {
            return c - 0x20;
        }

        return c == 0xFF ? 0x178 : c == 0xB5 ? 0x39C : c;
    }

    private static int CharToLower(int c) =>
        (c >= 'A' && c <= 'Z') || (c >= 0xC0 && c <= 0xDE && c != 0xD7) ? c + 0x20 : c;

    // ---- Searching

    /// <summary>Where c is first in s from start, count chars at most; -1 when it is not there.</summary>
    private static int FindChar(VmString s, uint c, int start, int count)
    {
        for (int i = start; i < start + count; i++)
        {
            if (s.At(i) == c)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Where value is first in s from start in count chars at most (the whole value inside them); -1 when it is not there.</summary>
    private static int Find(VmString s, VmString value, int start, int count)
    {
        for (int i = start; i + value.Length <= start + count; i++)
        {
            if (SameChars(s, i, value, value.Length))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Like Find, comparing the upper case of each char when ignoreCase is set.</summary>
    private static int FindAs(VmString s, VmString value, int start, int count, bool ignoreCase)
    {
        for (int i = start; i + value.Length <= start + count; i++)
        {
            if (SameCharsAs(s, i, value, value.Length, ignoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>.NET looks at the comparison first here, and says a null value is null whatever it is.</summary>
    private static int IndexOfFromUsing(IVmHost host, VmString s, VmString value, int start, int comparison)
    {
        if (value.IsNull)
        {
            throw Failure(host, NullValue);
        }

        bool ignoreCase = IgnoresCase(host, comparison);
        if ((uint)start > (uint)s.Length)
        {
            throw Failure(host, StartIndexLessOrEqual);
        }

        return FindAs(s, value, start, s.Length - start, ignoreCase);
    }

    // ---- Parsing

    /// <summary>The text of a failure: a prefix, the string's first <see cref="Quoted"/> chars, a suffix (a surrogate is U+FFFD, a NUL ends the C string).</summary>
    private static string QuotedMessage(string prefix, VmString s, string suffix)
    {
        var message = new StringBuilder(prefix);
        for (int i = 0; i < s.Length && i < Quoted; i++)
        {
            uint c = s.At(i);
            message.Append(c >= 0xD800 && c <= 0xDFFF ? '\U0000FFFD' : (char)c);
        }

        message.Append(suffix);
        string text = message.ToString();
        int nul = text.IndexOf('\0');
        return nul < 0 ? text : text[..nul];
    }

    private static bool IsParseSpace(uint c) => (c >= 0x09 && c <= 0x0D) || c == 0x20;

    /// <summary>
    /// Reads a whole number from s as .NET's NumberStyles.Integer does: spaces, a sign, digits, spaces (and zeros, the char
    /// '\0', at the very end). 1 with the magnitude and the sign set; 0 when it is not one; -1 when it does not fit in 64 bits.
    /// </summary>
    private static int ReadInteger(VmString s, out ulong magnitude, out bool negative)
    {
        magnitude = 0;
        negative = false;
        int i = 0;
        int end = s.Length;
        while (end > 0 && s.At(end - 1) == 0)
        {
            end--;
        }

        while (i < end && IsParseSpace(s.At(i)))
        {
            i++;
        }

        while (end > i && IsParseSpace(s.At(end - 1)))
        {
            end--;
        }

        if (i < end && (s.At(i) == '-' || s.At(i) == '+'))
        {
            negative = s.At(i) == '-';
            i++;
        }

        if (i == end)
        {
            return 0;
        }

        ulong value = 0;
        bool overflow = false;
        for (; i < end; i++)
        {
            uint c = s.At(i);
            if (c < '0' || c > '9')
            {
                return 0;
            }

            ulong digit = c - (uint)'0';
            if (value > (ulong.MaxValue - digit) / 10)
            {
                overflow = true;
            }
            else
            {
                value = value * 10 + digit;
            }
        }

        magnitude = value;
        return overflow ? -1 : 1;
    }

    /// <summary>The message of a whole number too large or too small for its kind.</summary>
    private static string OverflowMessage(int kind) => "System.OverflowException: Value was either too large or too small for "
        + kind switch
        {
            KindSByte => "a signed byte.",
            KindByte => "an unsigned byte.",
            KindInt16 => "an Int16.",
            KindUInt16 => "a UInt16.",
            KindInt32 => "an Int32.",
            KindUInt32 => "a UInt32.",
            KindInt64 => "an Int64.",
            _ => "a UInt64.",
        };

    /// <summary>The largest value of the kind: of 8, 16, 32 or 64 bits, signed (the even kinds) or not.</summary>
    private static ulong Largest(int kind)
    {
        int bits = 8 << (kind / 2);
        ulong all = bits == 64 ? ~0ul : (1ul << bits) - 1;
        return kind % 2 == 0 ? all >> 1 : all;
    }

    /// <summary>1 with the result set (as the bits of the number), 0 when s is no number, -1 when the number is out of the kind's range.</summary>
    private static int Parse(VmString s, int kind, out ulong result)
    {
        result = 0;
        int read = ReadInteger(s, out ulong magnitude, out bool negative);
        if (read <= 0)
        {
            return read;
        }

        bool isSigned = kind % 2 == 0;
        if (negative)
        {
            // a whole number below zero: -0 is 0 for the unsigned kinds too
            if (magnitude == 0)
            {
                return 1;
            }

            if (!isSigned || magnitude > Largest(kind) + 1)
            {
                return -1;
            }

            result = unchecked(0ul - magnitude);
            return 1;
        }

        if (magnitude > Largest(kind))
        {
            return -1;
        }

        result = magnitude;
        return 1;
    }

    private static ulong ParseOrFail(IVmHost host, VmString s, int kind)
    {
        if (s.IsNull)
        {
            throw Failure(host, "System.ArgumentNullException: Value cannot be null. (Parameter 's')");
        }

        int parsed = Parse(s, kind, out ulong result);
        if (parsed == 0)
        {
            throw Failure(host, QuotedMessage("System.FormatException: The input string '", s, "' was not in a correct format."));
        }

        if (parsed < 0)
        {
            throw Failure(host, OverflowMessage(kind));
        }

        return result;
    }

    /// <summary>1 with the result set when s is a number of the kind, else 0 and the result 0.</summary>
    private static int TryParse(VmString s, int kind, out ulong result)
    {
        result = 0;
        if (s.IsNull || Parse(s, kind, out result) <= 0)
        {
            result = 0;
            return 0;
        }

        return 1;
    }
}
