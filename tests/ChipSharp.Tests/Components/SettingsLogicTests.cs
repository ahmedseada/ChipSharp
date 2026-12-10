using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Settings on .NET: its logic, SettingsCore, over a model of a storage area
/// (<see cref="StorageAreaModel"/>): a 64 KB flash of 4 KB sectors written a byte at a time (the RP2040's and the ESP32s'
/// kind), the H743's 128 KB sectors and 32-byte flash words, the CH32V003's 64-byte pages, a 1 KB EEPROM that reads 0x00
/// fresh (the STM8S103's) or 0xFF (the AVRs'). Values set read back, last one wins, removed ones are gone; a value set
/// again as it is writes nothing; a full unit moves the last values to the other one, again and again; a power cut in the
/// middle of that move or of a record loses nothing that was set before; the units sit at the area's end, so the area's
/// start can change.
/// </summary>
public sealed class SettingsLogicTests
{
    private static SettingsCore<FakeArea> Over(StorageAreaModel model) => new(new FakeArea(model));

    public static TheoryData<int, int, int, bool> Areas => new()
    {
        { 64 * 1024, 4096, 1, false },   // RP2040, RP2350, ESP32s
        { 4 * 128 * 1024, 128 * 1024, 32, false }, // STM32H743
        { 10 * 1024, 64, 2, false },     // CH32V003
        { 8 * 1024, 1024, 2, false },    // STM32F103
        { 1024, 1, 1, true },            // an EEPROM that reads 0x00 fresh (STM8S103)
        { 1024, 1, 1, false },           // an EEPROM that reads 0xFF fresh (AVRs)
    };

    [Theory]
    [MemberData(nameof(Areas))]
    public void A_value_set_reads_back_the_last_one_wins_and_a_removed_one_is_gone(int size, int erase, int write, bool eeprom)
    {
        var model = new StorageAreaModel(size, erase, write, eeprom);
        var settings = Over(model);
        Span<byte> buffer = stackalloc byte[Settings.MaxLength];

        Assert.Equal(-1, settings.Get(1, buffer));
        Assert.Equal(7, settings.GetInt(1, 7));
        Assert.True(settings.Set(1, "kitchen"u8));
        Assert.True(settings.SetInt(2, -123456));
        Assert.True(settings.Set(3, ReadOnlySpan<byte>.Empty));
        Assert.Equal(7, settings.Get(1, buffer));
        Assert.Equal("kitchen"u8.ToArray(), buffer[..7].ToArray());
        Assert.Equal(-123456, settings.GetInt(2));
        Assert.Equal(0, settings.Get(3, buffer));
        Assert.Equal(99, settings.GetInt(1, 99)); // 7 bytes: not an int

        Assert.True(settings.Set(1, "garden"u8));
        Assert.Equal(6, settings.Get(1, buffer));
        Assert.Equal("garden"u8.ToArray(), buffer[..6].ToArray());

        Assert.True(settings.Remove(1));
        Assert.Equal(-1, settings.Get(1, buffer));
        Assert.False(settings.Remove(1));
        Assert.False(settings.Remove(42));
        Assert.Equal(-123456, settings.GetInt(2));

        // a value too long, and a buffer too short (it gets what fits, and the whole length)
        Assert.False(settings.Set(4, new byte[Settings.MaxLength + 1]));
        Assert.True(settings.Set(4, new byte[Settings.MaxLength]));
        Span<byte> small = stackalloc byte[2];
        Assert.Equal(Settings.MaxLength, settings.Get(4, small));
    }

    [Fact]
    public void A_value_set_again_as_it_is_writes_nothing()
    {
        var model = new StorageAreaModel(64 * 1024, 4096, 1);
        var settings = Over(model);
        Assert.True(settings.SetInt(1, 5));
        var (writes, erases) = (model.Writes, model.Erases);

        Assert.True(settings.SetInt(1, 5));

        Assert.Equal((writes, erases), (model.Writes, model.Erases));
    }

    [Theory]
    [MemberData(nameof(Areas))]
    public void A_full_unit_moves_the_last_values_to_the_other_again_and_again(int size, int erase, int write, bool eeprom)
    {
        var model = new StorageAreaModel(size, erase, write, eeprom);
        var settings = Over(model);
        var unit = settings.UnitSize;
        Assert.True(unit > 0);
        Assert.Equal(size - 2 * unit, size - settings.Bytes);

        // enough sets to fill a unit several times over (the H743's 128 KB, one and a half: each set reads the log)
        var record = (12 + write - 1) / write * write;
        var sets = (unit / record) * (erase > 64 * 1024 ? 3 : 8) / 2;
        for (var i = 0; i < sets; i++)
        {
            Assert.True(settings.SetInt(i % 5, i), $"set {i}");
        }

        for (var key = 0; key < 5; key++)
        {
            var last = Enumerable.Range(0, sets).Last(i => i % 5 == key);
            Assert.Equal(last, settings.GetInt(key, -1));
        }

        Assert.True(model.Erases >= (erase > 64 * 1024 ? 2 : 4) * (erase == 1 ? 1 : unit / erase), $"{model.Erases} erases");
        // nothing outside the two units was touched
        Assert.All(model.Memory[..(size - 2 * unit)], b => Assert.Equal(eeprom ? 0x00 : 0xFF, b));
    }

    [Fact]
    public void A_power_cut_while_the_values_move_to_the_other_unit_loses_nothing_set_before()
    {
        for (var cut = 1; cut < 12; cut++)
        {
            var model = new StorageAreaModel(16 * 1024, 4096, 1);
            var settings = Over(model);
            Assert.True(settings.Set(100, "keep me"u8));
            var i = 0;
            // fill the unit until the next set would move the values
            while (Fits(model, settings))
            {
                Assert.True(settings.SetInt(1, i++));
            }

            model.WritesLeft = cut;
            settings.SetInt(1, 1_000_000);
            model.WritesLeft = null;

            var buffer = new byte[16];
            Assert.Equal(7, settings.Get(100, buffer));
            Assert.Equal("keep me"u8.ToArray(), buffer[..7].ToArray());
            var value = settings.GetInt(1, -1);
            Assert.True(value == i - 1 || value == 1_000_000, $"cut after {cut} writes: {value}");
            // and it goes on working
            Assert.True(settings.SetInt(1, 7));
            Assert.Equal(7, settings.GetInt(1));
            Assert.Equal(7, settings.Get(100, buffer));
        }
    }

    [Fact]
    public void A_record_cut_short_ends_the_log_and_the_next_set_moves_what_is_good()
    {
        var model = new StorageAreaModel(16 * 1024, 4096, 1);
        var settings = Over(model);
        Assert.True(settings.SetInt(1, 11));
        Assert.True(settings.SetInt(2, 22));

        model.WritesLeft = 1; // the record is cut in half
        Assert.False(settings.SetInt(3, 33));
        model.WritesLeft = null;

        Assert.Equal(11, settings.GetInt(1));
        Assert.Equal(22, settings.GetInt(2));
        Assert.Equal(-1, settings.GetInt(3, -1));
        var erases = model.Erases;
        Assert.True(settings.SetInt(3, 33));
        Assert.Equal(erases + 1, model.Erases); // moved to the other unit
        Assert.Equal((11, 22, 33), (settings.GetInt(1), settings.GetInt(2), settings.GetInt(3)));
    }

    [Fact]
    public void The_units_are_the_areas_end_so_its_start_can_change()
    {
        var model = new StorageAreaModel(64 * 1024, 4096, 1);
        Assert.True(Over(model).SetInt(1, 42));

        // a bigger program: the area starts 16 KB later, its end where it was
        var smaller = new StorageAreaModel(48 * 1024, 4096, 1);
        model.Memory.AsSpan(16 * 1024).CopyTo(smaller.Memory);

        Assert.Equal(42, Over(smaller).GetInt(1));
    }

    [Fact]
    public void An_area_too_small_for_two_units_keeps_nothing()
    {
        var settings = Over(new StorageAreaModel(4096, 4096, 1));

        Assert.Equal(0, settings.UnitSize);
        Assert.False(settings.SetInt(1, 1));
        Assert.Equal(-1, settings.GetInt(1, -1));
    }

    /// <summary>Whether one more int fits the unit in use (no move needed).</summary>
    private static bool Fits(StorageAreaModel model, SettingsCore<FakeArea> settings)
    {
        var unit = settings.UnitSize;
        var first = model.Memory.Length - 2 * unit;
        var active = model.Memory[first + 4] < model.Memory[first + unit + 4] && model.Memory[first + unit] == (byte)'C'
            || model.Memory[first] != (byte)'C' ? first + unit : first;
        // the log's end: the first record whose length reads 0xFFFF
        var at = active + 8;
        while (at + 12 <= active + unit && !(model.Memory[at + 4] == 0xFF && model.Memory[at + 5] == 0xFF))
        {
            at += 8 + (model.Memory[at + 4] | model.Memory[at + 5] << 8);
        }

        return at + 12 <= active + unit;
    }
}
