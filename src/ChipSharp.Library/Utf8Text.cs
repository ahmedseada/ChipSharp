namespace ChipSharp.Library;

/// <summary>
/// Text in UTF-8 into a span on the stack, for the substitutes that hand the runtime a name (<see cref="Ble"/>,
/// <see cref="BleSerial"/>), so nothing allocates.
/// </summary>
internal static class Utf8Text
{
    /// <summary>
    /// <paramref name="text"/> in UTF-8 into <paramref name="bytes"/>, as .NET's Encoding.UTF8 writes it (a surrogate
    /// without its other half as U+FFFD): how many bytes it took, or -1 when they do not fit.
    /// </summary>
    public static int Encode(string text, Span<byte> bytes)
    {
        var count = 0;
        for (var i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c >= 0xD800 && c <= 0xDBFF && i + 1 < text.Length && text[i + 1] >= 0xDC00 && text[i + 1] <= 0xDFFF)
            {
                c = 0x10000 + ((c - 0xD800) << 10) + (text[i + 1] - 0xDC00);
                i++;
            }
            else if (c >= 0xD800 && c <= 0xDFFF)
            {
                c = 0xFFFD;
            }

            var size = c < 0x80 ? 1 : c < 0x800 ? 2 : c < 0x10000 ? 3 : 4;
            if (count + size > bytes.Length)
            {
                return -1;
            }

            if (size == 1)
            {
                bytes[count] = (byte)c;
            }
            else if (size == 2)
            {
                bytes[count] = (byte)(0xC0 | c >> 6);
                bytes[count + 1] = (byte)(0x80 | (c & 0x3F));
            }
            else if (size == 3)
            {
                bytes[count] = (byte)(0xE0 | c >> 12);
                bytes[count + 1] = (byte)(0x80 | (c >> 6 & 0x3F));
                bytes[count + 2] = (byte)(0x80 | (c & 0x3F));
            }
            else
            {
                bytes[count] = (byte)(0xF0 | c >> 18);
                bytes[count + 1] = (byte)(0x80 | (c >> 12 & 0x3F));
                bytes[count + 2] = (byte)(0x80 | (c >> 6 & 0x3F));
                bytes[count + 3] = (byte)(0x80 | (c & 0x3F));
            }

            count += size;
        }

        return count;
    }
}
