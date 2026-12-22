namespace ChipSharp.Components;

/// <summary>
/// DMX512's numbers, for <see cref="DmxSender"/> and <see cref="DmxReceiver"/>: open the port with them,
/// <c>Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two)</c>.
/// </summary>
/// <remarks>
/// <para>
/// DMX512-A is ANSI E1.11, which ESTA sells: it was not read for this. The numbers here are what two documents that are
/// free to read say of it. Microchip's application note AN1659, "DMX512A" (DS00001659A, 2014,
/// https://ww1.microchip.com/downloads/en/AppNotes/00001659A.pdf), "The data packet": 250 kbit/s, a start bit, eight data
/// bits and two stop bits, the least significant bit first; a break longer than 92 us, a mark after it longer than 12 us
/// and shorter than a second, a start code (0 for levels) and up to 512 bytes. The Open Lighting project's DMX page
/// (https://wiki.openlighting.org/index.php/DMX, its timing table, which it says matches the 2004 standard): a receiver
/// takes breaks from 88 us and marks from 8 us; the marks between two bytes, and before a break, shorter than a second;
/// two breaks 1204 us to 1 s apart as sent, 1196 us to 1.25 s as received; a frame with start code 0 at least once a
/// second.
/// </para>
/// </remarks>
public static class Dmx
{
    /// <summary>The speed, in bits per second: 250000, a slot every 44 microseconds. The frame format is 8N2.</summary>
    public const int Baud = 250_000;

    /// <summary>The slots a frame has at most, after its start code: 512, a "universe".</summary>
    public const int MaxSlots = 512;

    /// <summary>The start code of a frame of levels, for dimmers and lamps: 0.</summary>
    public const byte Levels = 0;

    /// <summary>The least time from one break's start to the next one's, as sent.</summary>
    internal const int ShortestFrameMicroseconds = 1204;

    /// <summary>After so long without a frame of levels, the signal is lost.</summary>
    internal const int SignalLostMicroseconds = 1_250_000;
}
