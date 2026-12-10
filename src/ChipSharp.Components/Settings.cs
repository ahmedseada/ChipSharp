using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// Values a program keeps when the power goes, each under a number of the program's choice (its key): the chip's own
/// storage area (ChipSharp.Hardware's <see cref="Storage"/>), with no erase or offset to think of.
/// <code>
/// const int Boots = 1, Name = 2;
/// var boots = Settings.GetInt(Boots) + 1;         // 0 the first time
/// Settings.SetInt(Boots, boots);
/// Span&lt;byte&gt; name = stackalloc byte[16];
/// var length = Settings.Get(Name, name);          // -1: never set
/// if (length &lt; 0)
/// {
///     Settings.Set(Name, "kitchen"u8);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Where: the end of the storage area, so a bigger program flashed later leaves the values where they are (it takes the
/// area's start; see Storage). Two units of it, each an erase unit or more (at least 256 bytes: the RP2040's, the
/// RP2350's, the ESP32s' and the nRF52840's two 4 KB sectors, the Blue Pill's two 1 KB pages, the CH32V003's eight 64-byte
/// pages, the STM32F411's and the H743's two 128 KB sectors), or on an EEPROM its two halves (the Uno's 1 KB, 512 bytes
/// each). <see cref="StorageBlocks"/> keeps clear of them.
/// </para>
/// <para>
/// How: a log. Each <see cref="Set"/> adds a record (the key, the value's length, the value, a CRC-16) after the last
/// one, in place that is still erased; a <see cref="Get"/> finds the key's last record. Nothing is written twice in the
/// same place, so the flash wears slowly, and setting a value it already has writes nothing. When the unit is full, the
/// last value of each key is copied to the other unit, which then takes over: its header (a number one more than the
/// old one's) is written last, so a power cut in the middle leaves the old unit as it was, and one during a record leaves
/// a record whose CRC is wrong, which ends the log there (the next <see cref="Set"/> copies what is good to the other
/// unit).
/// </para>
/// <para>
/// Limits: a value has 0 to <see cref="MaxLength"/> bytes; a key is any int. All the keys' last values together must fit
/// one unit with their records' 8 bytes each (and on the H743 each record a multiple of 32 bytes): a few hundred values
/// in a 4 KB sector. A unit fills up with old values in between; copying it to the other then takes an erase (on the
/// STM32F411 and the H743 a 128 KB sector: one or two seconds). The first value ever set erases the units first. The
/// methods wait as Storage's do; an interrupt handler cannot call them.
/// </para>
/// <para>
/// Plain C# over Storage, through <see cref="SettingsCore{TArea}"/>, which runs on .NET over a model of an area in the
/// tests. Nothing allocates. On a target without Storage, <c>chipsharp check</c> refuses a program that uses it.
/// </para>
/// </remarks>
public static class Settings
{
    /// <summary>The most bytes a value has: 64.</summary>
    public const int MaxLength = SettingsCore<StorageArea>.MaxLength;

    /// <summary>
    /// Copies the last value set for <paramref name="key"/> into <paramref name="value"/> (as much of it as fits) and gives
    /// its length; -1 when the key has none (never set, or removed).
    /// </summary>
    public static int Get(int key, Span<byte> value) => new SettingsCore<StorageArea>(default).Get(key, value);

    /// <summary>
    /// Keeps <paramref name="value"/> (0 to <see cref="MaxLength"/> bytes) for <paramref name="key"/>. True once it is in
    /// the storage area (or was already); false for a longer value, when the area is too small, when the values do not
    /// fit, or when the memory failed.
    /// </summary>
    public static bool Set(int key, ReadOnlySpan<byte> value) => new SettingsCore<StorageArea>(default).Set(key, value);

    /// <summary>
    /// Forgets <paramref name="key"/>'s value. True when it had one and has none now; false when it had none, or the
    /// memory failed.
    /// </summary>
    public static bool Remove(int key) => new SettingsCore<StorageArea>(default).Remove(key);

    /// <summary>
    /// The int set for <paramref name="key"/> with <see cref="SetInt"/> (a value of 4 bytes, the lowest first);
    /// <paramref name="fallback"/> when it has none, or a value of another length.
    /// </summary>
    public static int GetInt(int key, int fallback = 0) => new SettingsCore<StorageArea>(default).GetInt(key, fallback);

    /// <summary>Keeps <paramref name="value"/> for <paramref name="key"/>, as <see cref="Set"/> does: its 4 bytes, the lowest first.</summary>
    public static bool SetInt(int key, int value) => new SettingsCore<StorageArea>(default).SetInt(key, value);
}

/// <summary>
/// The logic of <see cref="Settings"/> over any <see cref="IStorageArea"/>: the two units at the area's end, their
/// headers and the log of records in them. <see cref="Settings"/> runs it over the chip's <see cref="StorageArea"/>; a test
/// on .NET runs it over a model of a flash or an EEPROM. It keeps nothing between calls: each finds the unit in use by
/// the headers.
/// </summary>
/// <remarks>
/// A unit's header: "CSet" and the unit's number (4 bytes, the lowest first), padded with 0xFF to a write unit. A record:
/// the key (4 bytes), the value's length (2 bytes: 0xFFFE for a removal, 0xFFFF where nothing was written yet), a CRC-16
/// (CCITT, 0xFFFF first) of those 6 bytes and the value's, then the value, padded with 0xFF to a write unit. Every number
/// is the lowest byte first.
/// </remarks>
public readonly struct SettingsCore<TArea> where TArea : struct, IStorageArea
{
    /// <summary>The most bytes a value has.</summary>
    public const int MaxLength = 64;

    private const int RecordHeader = 8;
    private const int HeaderBytes = 8;
    private const int Removed = 0xFFFE;
    private const int Unwritten = 0xFFFF;
    private const int Smallest = 256;

    private readonly TArea _area;

    /// <summary>The settings in <paramref name="area"/>.</summary>
    public SettingsCore(TArea area) => _area = area;

    /// <summary>
    /// The bytes of each of the two units: on an EEPROM (an erase unit of 1 byte) half the area, in whole write units; on
    /// flash the fewest whole erase units of at least 256 bytes; 0 when two do not fit the area.
    /// </summary>
    public int UnitSize
    {
        get
        {
            int size = _area.Size, erase = _area.EraseSize, write = _area.WriteSize;
            if (erase <= 0 || write <= 0)
            {
                return 0;
            }

            var unit = erase == 1 ? size / 2 / write * write : (Smallest + erase - 1) / erase * erase;
            return unit > 0 && 2 * unit <= size && unit >= Round(HeaderBytes, write) + Round(RecordHeader + MaxLength, write)
                ? unit
                : 0;
        }
    }

    /// <summary>The bytes the two units take at the end of the area: what <see cref="StorageBlocks"/> keeps clear of.</summary>
    public int Bytes => 2 * UnitSize;

    /// <inheritdoc cref="Settings.Get"/>
    public int Get(int key, Span<byte> value)
    {
        var unit = UnitSize;
        if (unit == 0 || Active(unit) is not { } active)
        {
            return -1;
        }

        var (found, length, _) = Last(active, unit, key);
        if (found < 0 || length == Removed)
        {
            return -1;
        }

        var take = length < value.Length ? length : value.Length;
        return take == 0 || _area.Read(found + RecordHeader, value.Slice(0, take)) ? length : -1;
    }

    /// <inheritdoc cref="Settings.Set"/>
    public bool Set(int key, ReadOnlySpan<byte> value) => value.Length <= MaxLength && Put(key, value, value.Length);

    /// <inheritdoc cref="Settings.Remove"/>
    public bool Remove(int key)
    {
        var unit = UnitSize;
        if (unit == 0 || Active(unit) is not { } active)
        {
            return false;
        }

        var (found, length, _) = Last(active, unit, key);
        return found >= 0 && length != Removed && Put(key, default, Removed);
    }

    /// <inheritdoc cref="Settings.GetInt"/>
    public int GetInt(int key, int fallback = 0)
    {
        Span<byte> bytes = stackalloc byte[4];
        return Get(key, bytes) == 4 ? bytes[0] | bytes[1] << 8 | bytes[2] << 16 | bytes[3] << 24 : fallback;
    }

    /// <inheritdoc cref="Settings.SetInt"/>
    public bool SetInt(int key, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = (byte)value;
        bytes[1] = (byte)(value >> 8);
        bytes[2] = (byte)(value >> 16);
        bytes[3] = (byte)(value >> 24);
        return Set(key, bytes);
    }

    /// <summary>
    /// A record for <paramref name="key"/>: <paramref name="value"/> and its <paramref name="length"/>, or a removal
    /// (<see cref="Removed"/>, no value), after the log of the unit in use, or in the other unit with the last value of
    /// every other key when it does not fit there; the units made first when neither is in use.
    /// </summary>
    private bool Put(int key, ReadOnlySpan<byte> value, int length)
    {
        var unit = UnitSize;
        if (unit == 0)
        {
            return false;
        }

        var write = _area.WriteSize;
        var size = Round(RecordHeader + (length == Removed ? 0 : length), write);
        if (Active(unit) is not { } active)
        {
            // nothing in use yet: unit 0 made, the record its first
            var first = Base(unit);
            return _area.Erase(first, unit) && WriteRecord(first + Round(HeaderBytes, write), key, value, length)
                && WriteHeader(first, 1);
        }

        var (found, foundLength, end) = Last(active, unit, key);
        if (found >= 0 && foundLength == length && (length == Removed || Holds(found, value)))
        {
            return true; // it has that already
        }

        if (end + size <= active + unit)
        {
            return WriteRecord(end, key, value, length);
        }

        // full: the other unit takes the last value of each key but this one, then the new record, then its header
        var other = active == Base(unit) ? Base(unit) + unit : Base(unit);
        if (!_area.Erase(other, unit))
        {
            return false;
        }

        var to = other + Round(HeaderBytes, write);
        Span<byte> bytes = stackalloc byte[MaxLength];
        for (var at = active + Round(HeaderBytes, write); at < active + unit;)
        {
            if (Record(at, active + unit) is not { } record)
            {
                break;
            }

            var (recordKey, recordLength, recordSize) = record;
            var (last, _, _) = Last(active, unit, recordKey);
            if (recordKey != key && last == at && recordLength != Removed)
            {
                var copy = Round(RecordHeader + recordLength, write);
                if (to + copy > other + unit || !_area.Read(at + RecordHeader, bytes.Slice(0, recordLength))
                    || !WriteRecord(to, recordKey, bytes.Slice(0, recordLength), recordLength))
                {
                    return false;
                }

                to += copy;
            }

            at += recordSize;
        }

        if (length != Removed)
        {
            if (to + size > other + unit || !WriteRecord(to, key, value, length))
            {
                return false;
            }
        }

        return WriteHeader(other, Number(active) + 1);
    }

    /// <summary>
    /// The unit in use: the one of the two with a header, the higher number when both have one (unit numbers count up,
    /// and wrap round); null when neither has.
    /// </summary>
    private int? Active(int unit)
    {
        var first = Base(unit);
        var second = first + unit;
        var (a, b) = (Header(first), Header(second));
        return a is { } x && b is { } y ? (y - x > 0 ? second : first) : a is not null ? first : b is not null ? second : null;
    }

    /// <summary>The first unit's offset in the area: the two units are its last bytes.</summary>
    private int Base(int unit) => _area.Size - 2 * unit;

    /// <summary>The unit's number when the unit at <paramref name="at"/> has a header; null when it has none.</summary>
    private int? Header(int at)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        return _area.Read(at, header) && header[0] == (byte)'C' && header[1] == (byte)'S' && header[2] == (byte)'e'
            && header[3] == (byte)'t'
            ? header[4] | header[5] << 8 | header[6] << 16 | header[7] << 24
            : null;
    }

    private int Number(int at) => Header(at) ?? 0;

    /// <summary>
    /// The last record of <paramref name="key"/> in the unit at <paramref name="active"/>, its value's length, and where
    /// the log ends (where the next record goes): -1 for the record when the key has none.
    /// </summary>
    private (int Found, int Length, int End) Last(int active, int unit, int key)
    {
        var (found, length) = (-1, 0);
        var at = active + Round(HeaderBytes, _area.WriteSize);
        while (at < active + unit && Record(at, active + unit) is { } record)
        {
            if (record.Key == key)
            {
                (found, length) = (at, record.Length);
            }

            at += record.Size;
        }

        // a record that does not read whole ends the log: nothing goes after it (the unit counts as full)
        return (found, length, at < active + unit && !NothingAt(at) ? active + unit : at);
    }

    /// <summary>
    /// The record at <paramref name="at"/>: its key, its value's length and its bytes in the unit; null at the log's end
    /// (nothing written there), or for a record cut short or whose CRC is wrong.
    /// </summary>
    private (int Key, int Length, int Size)? Record(int at, int end)
    {
        Span<byte> header = stackalloc byte[RecordHeader];
        if (at + RecordHeader > end || !_area.Read(at, header))
        {
            return null;
        }

        var length = header[4] | header[5] << 8;
        if (length == Unwritten || (length > MaxLength && length != Removed))
        {
            return null;
        }

        var value = length == Removed ? 0 : length;
        var size = Round(RecordHeader + value, _area.WriteSize);
        Span<byte> bytes = stackalloc byte[MaxLength];
        if (at + size > end || !_area.Read(at + RecordHeader, bytes.Slice(0, value))
            || (header[6] | header[7] << 8) != Crc(header.Slice(0, 6), bytes.Slice(0, value)))
        {
            return null;
        }

        return (header[0] | header[1] << 8 | header[2] << 16 | header[3] << 24, length, size);
    }

    /// <summary>True when nothing was written at <paramref name="at"/>: its length's bytes read 0xFF.</summary>
    private bool NothingAt(int at)
    {
        Span<byte> header = stackalloc byte[RecordHeader];
        return _area.Read(at, header) && header[4] == 0xFF && header[5] == 0xFF;
    }

    /// <summary>True when the record at <paramref name="at"/> holds <paramref name="value"/>.</summary>
    private bool Holds(int at, ReadOnlySpan<byte> value)
    {
        Span<byte> bytes = stackalloc byte[MaxLength];
        if (!_area.Read(at + RecordHeader, bytes.Slice(0, value.Length)))
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            if (bytes[i] != value[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A record at <paramref name="at"/>, in one write: its header, the value, 0xFF to a whole write unit.</summary>
    private bool WriteRecord(int at, int key, ReadOnlySpan<byte> value, int length)
    {
        var count = length == Removed ? 0 : length;
        var size = Round(RecordHeader + count, _area.WriteSize);
        Span<byte> record = stackalloc byte[RecordHeader + MaxLength + 32];
        var bytes = record.Slice(0, size);
        bytes.Fill(0xFF);
        bytes[0] = (byte)key;
        bytes[1] = (byte)(key >> 8);
        bytes[2] = (byte)(key >> 16);
        bytes[3] = (byte)(key >> 24);
        bytes[4] = (byte)length;
        bytes[5] = (byte)(length >> 8);
        for (var i = 0; i < count; i++)
        {
            bytes[RecordHeader + i] = value[i];
        }

        var crc = Crc(bytes.Slice(0, 6), bytes.Slice(RecordHeader, count));
        bytes[6] = (byte)crc;
        bytes[7] = (byte)(crc >> 8);
        return _area.Write(at, bytes);
    }

    /// <summary>The header of the unit at <paramref name="at"/>, with its <paramref name="number"/>: written last.</summary>
    private bool WriteHeader(int at, int number)
    {
        Span<byte> buffer = stackalloc byte[32 + HeaderBytes];
        var header = buffer.Slice(0, Round(HeaderBytes, _area.WriteSize));
        header.Fill(0xFF);
        header[0] = (byte)'C';
        header[1] = (byte)'S';
        header[2] = (byte)'e';
        header[3] = (byte)'t';
        header[4] = (byte)number;
        header[5] = (byte)(number >> 8);
        header[6] = (byte)(number >> 16);
        header[7] = (byte)(number >> 24);
        return _area.Write(at, header);
    }

    /// <summary>CRC-16/CCITT-FALSE (0x1021, from 0xFFFF) of <paramref name="first"/>, then <paramref name="second"/>.</summary>
    private static int Crc(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var crc = 0xFFFF;
        for (var i = 0; i < first.Length + second.Length; i++)
        {
            crc ^= (i < first.Length ? first[i] : second[i - first.Length]) << 8;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1 & 0xFFFF;
            }
        }

        return crc;
    }

    /// <summary><paramref name="value"/> rounded up to a multiple of <paramref name="unit"/> (a power of two).</summary>
    private static int Round(int value, int unit) => (value + unit - 1) & ~(unit - 1);
}
