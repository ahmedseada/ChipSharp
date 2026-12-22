namespace ChipSharp.Flasher.Avrdude.Serial;

/// <summary>
/// What ChipSharp's own clients of the AVR bootloaders and of ArduinoISP need to know of a chip: its signature (the
/// three bytes the chip, or its bootloader, answers with), its flash's size and page size, its EEPROM's size (which an
/// STK500 programmer is told), the STK500 device code and the chip erase time. From avrdude 8.3's avrdude.conf (parts
/// "m328p" with its parent "m328", "m32u4", "t85") and the datasheets (ATmega328P DS40002061B 27.8.1, Table 28-11: 64
/// words a page; ATmega32U4 Atmel-7766J Table 28-11: 64 words; ATtiny85 Atmel-2586Q Table 20-1: 32 words).
/// </summary>
/// <param name="Part">The chip as a target's "mmcu" (and avrdude's -p) names it: "atmega328p".</param>
/// <param name="Signature">Its signature bytes, in order (byte 0 first).</param>
/// <param name="FlashBytes">The flash's size.</param>
/// <param name="PageBytes">The flash's page size: what the chip writes at once.</param>
/// <param name="EepromBytes">The EEPROM's size.</param>
/// <param name="Stk500DeviceCode">avrdude.conf's stk500_devcode (0 when it has none), for STK500's SET_DEVICE.</param>
/// <param name="ChipErase">How long a chip erase through ISP takes (avrdude.conf's chip_erase_delay).</param>
public sealed record AvrChip(string Part, byte[] Signature, int FlashBytes, int PageBytes, int EepromBytes,
    byte Stk500DeviceCode, TimeSpan ChipErase)
{
    /// <summary>The Uno's, the Nano's and the ATmega328P on its own.</summary>
    public static AvrChip Atmega328p { get; } =
        new("atmega328p", [0x1E, 0x95, 0x0F], 32 * 1024, 128, 1024, 0x86, TimeSpan.FromMilliseconds(9));

    /// <summary>The Pro Micro's (and the Leonardo's).</summary>
    public static AvrChip Atmega32u4 { get; } =
        new("atmega32u4", [0x1E, 0x95, 0x87], 32 * 1024, 128, 1024, 0, TimeSpan.FromMilliseconds(9));

    /// <summary>The ATtiny85 on its own.</summary>
    public static AvrChip Attiny85 { get; } =
        new("attiny85", [0x1E, 0x93, 0x0B], 8 * 1024, 64, 512, 0, TimeSpan.FromMilliseconds(4.5));

    /// <summary>The chips this knows.</summary>
    public static IReadOnlyList<AvrChip> All { get; } = [Atmega328p, Atmega32u4, Attiny85];

    /// <summary>The chip <paramref name="part"/> names (as "mmcu" does, or avrdude's short ids: m328p, m32u4, t85); else null.</summary>
    public static AvrChip? Named(string part) => part.Trim().ToLowerInvariant() switch
    {
        "atmega328p" or "m328p" => Atmega328p,
        "atmega32u4" or "m32u4" => Atmega32u4,
        "attiny85" or "t85" => Attiny85,
        _ => null,
    };

    /// <summary>The signature as the messages show it: "1E 95 0F".</summary>
    public static string Show(ReadOnlySpan<byte> signature) => Convert.ToHexString(signature) switch
    {
        { Length: 6 } text => $"{text[..2]} {text[2..4]} {text[4..]}",
        var text => text,
    };
}
