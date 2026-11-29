using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Gps on .NET, where its parser runs as it does on a chip, fed char by char: u-blox's own example
/// sentences (GPS.G6-SW-10018) and others, south and west, before a fix, from a GN talker, with lower-case hex; what
/// it refuses and leaves as it was (a wrong checksum, a sentence cut by a '$', one longer than 82 chars, one with no
/// checksum, other types); degrees x 10^7 from ddmm.mmmmm; the date and time; and a struct made with default that is an
/// empty parser. Each sentence's checksum here is checked against its own XOR, so the sentences are right.
/// </summary>
public sealed class GpsParserTests
{
    // u-blox 6's examples (protocol specification, RMC and GGA)
    private const string UbloxRmc = "$GPRMC,083559.00,A,4717.11437,N,00833.91522,E,0.004,77.52,091202,,,A*57";
    private const string UbloxGga = "$GPGGA,092725.00,4717.11399,N,00833.91590,E,1,08,1.01,499.6,M,48.0,M,,*5B";

    // more: a GN talker (a newer module), no fix yet, south and west
    private const string GnRmc = "$GNRMC,123519.00,A,4807.03800,N,01131.00000,E,0.022,,291126,,,A*6E";
    private const string NoFixRmc = "$GPRMC,235959.00,V,,,,,,,291126,,,N*73";
    private const string SouthWestGga = "$GPGGA,123519.00,4807.03800,S,01131.00000,W,1,08,0.9,545.4,M,46.9,M,,*66";

    [Fact]
    public void The_sentences_here_have_the_checksums_their_chars_make()
    {
        foreach (var sentence in new[] { UbloxRmc, UbloxGga, GnRmc, NoFixRmc, SouthWestGga })
        {
            var star = sentence.IndexOf('*', StringComparison.Ordinal);
            Assert.Equal(int.Parse(sentence[(star + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                Gps.ChecksumOf(Encoding.ASCII.GetBytes(sentence[1..star])));
        }
    }

    [Fact]
    public void An_RMC_gives_the_time_the_date_the_position_the_speed_and_the_course()
    {
        var gps = new Gps();

        Assert.Equal([UbloxRmc.Length + 1], Feed(ref gps, UbloxRmc + "\r\n"));
        Assert.True(gps.Fix);
        Assert.Equal(83559, gps.Time);
        Assert.Equal(91202, gps.Date);
        Assert.Equal(472852395, gps.Latitude);          // 47 degrees 17.11437 minutes north
        Assert.Equal(85652536, gps.Longitude);          // 8 degrees 33.91522 minutes east
        Assert.Equal(0, gps.SpeedKnots100);             // 0.004 knots
        Assert.Equal(7752, gps.Course100);
        Assert.Equal(new DateTime(2002, 12, 9, 8, 35, 59), gps.When);
        Assert.Equal(1, gps.Sentences);
        Assert.Equal(0, gps.BadChecksums);
        Assert.Equal(47.2852395, gps.LatitudeDegrees, 7);
        Assert.Equal(8.5652536, gps.LongitudeDegrees, 7);
    }

    [Fact]
    public void A_GGA_gives_the_satellites_the_HDOP_the_altitude_and_the_position()
    {
        var gps = new Gps();

        Assert.Single(Feed(ref gps, UbloxGga + "\r\n"));
        Assert.True(gps.Fix);
        Assert.Equal(92725, gps.Time);
        Assert.Equal(472852331, gps.Latitude);          // 4717.11399
        Assert.Equal(85652650, gps.Longitude);          // 00833.91590
        Assert.Equal(8, gps.Satellites);
        Assert.Equal(101, gps.Hdop100);
        Assert.Equal(49960, gps.AltitudeCentimeters);
        Assert.Equal(0, gps.Date);                      // a GGA has none
        Assert.Equal(default, gps.When);
    }

    [Fact]
    public void South_and_west_are_negative_and_a_GN_talker_and_lower_case_hex_are_taken()
    {
        var gps = new Gps();

        Feed(ref gps, GnRmc.Replace("*6E", "*6e", StringComparison.Ordinal) + "\r\n" + SouthWestGga + "\r\n");

        Assert.Equal(2, gps.Sentences);
        Assert.Equal(-481173000, gps.Latitude);         // 48 degrees 7.038 minutes south
        Assert.Equal(-115166666, gps.Longitude);        // 11 degrees 31 minutes west
        Assert.Equal(90, gps.Hdop100);
        Assert.Equal(54540, gps.AltitudeCentimeters);
        Assert.Equal(2, gps.SpeedKnots100);             // from the RMC: 0.022 knots
        Assert.Equal(0, gps.Course100);                 // its course empty: as it was
        Assert.Equal(new DateTime(2026, 11, 29, 12, 35, 19), gps.When);
    }

    [Fact]
    public void Before_a_fix_the_time_and_date_count_and_the_position_stays_as_it_was()
    {
        var gps = new Gps();
        Feed(ref gps, GnRmc + "\r\n");

        Feed(ref gps, NoFixRmc + "\r\n");

        Assert.False(gps.Fix);
        Assert.Equal(235959, gps.Time);
        Assert.Equal(291126, gps.Date);
        Assert.Equal(481173000, gps.Latitude);
        Assert.Equal(115166666, gps.Longitude);
        Assert.Equal(new DateTime(2026, 11, 29, 23, 59, 59), gps.When);

        // a GGA with quality 0: its satellites, no position
        var lost = Sentence("GPGGA,000001.00,,,,,0,03,9.9,,,,,,");
        Feed(ref gps, lost + "\r\n");
        Assert.False(gps.Fix);
        Assert.Equal(1, gps.Time);
        Assert.Equal(3, gps.Satellites);
        Assert.Equal(990, gps.Hdop100);
        Assert.Equal(481173000, gps.Latitude);
        Assert.Equal(3, gps.Sentences);
    }

    [Fact]
    public void A_wrong_checksum_changes_nothing_and_counts_and_so_does_a_wrong_one_of_a_type_it_skips()
    {
        var gps = new Gps();
        Feed(ref gps, GnRmc + "\r\n");

        Assert.Empty(Feed(ref gps, Wrong(UbloxRmc) + "\r\n"));
        Assert.Equal(481173000, gps.Latitude);
        Assert.Equal(123519, gps.Time);
        Assert.Equal(1, gps.BadChecksums);

        // a GSV with its checksum right is skipped; with it wrong it counts
        var gsv = Sentence("GPGSV,3,1,11,03,03,111,00,04,15,270,00,06,01,010,00,13,06,292,00");
        Assert.Empty(Feed(ref gps, gsv + "\r\n"));
        Assert.Empty(Feed(ref gps, Wrong(gsv) + "\r\n"));
        Assert.Equal(1, gps.Sentences);
        Assert.Equal(2, gps.BadChecksums);
    }

    [Fact]
    public void A_sentence_cut_by_a_dollar_one_too_long_and_one_with_no_checksum_are_dropped()
    {
        var gps = new Gps();

        // cut: the RMC's start, then a whole GGA
        Assert.Single(Feed(ref gps, UbloxRmc[..30] + UbloxGga + "\r\n"));
        Assert.Equal(92725, gps.Time);
        Assert.Equal(0, gps.Date);

        // 83 chars with the CR LF: one too many, its checksum right all the same
        var tooLong = Sentence("GPRMC,083559.00,A,4717.11437,N,00833.91522,E,0.004,77.52,091202,,,A,ABCDEFGHI");
        Assert.Equal(81, tooLong.Length);
        Assert.Empty(Feed(ref gps, tooLong + "\r\n"));
        var longest = Sentence("GPRMC,083559.00,A,4717.11437,N,00833.91522,E,0.004,77.52,091202,,,A,ABCDEFGH");
        Assert.Equal(80, longest.Length);
        Assert.Single(Feed(ref gps, longest + "\r\n"));

        // no checksum; a checksum of one digit
        Assert.Empty(Feed(ref gps, UbloxGga[..UbloxGga.IndexOf('*', StringComparison.Ordinal)] + "\r\n"));
        Assert.Empty(Feed(ref gps, UbloxGga[..^1] + "\r\n"));
        Assert.Equal(2, gps.Sentences);
        Assert.Equal(0, gps.BadChecksums);
    }

    [Fact]
    public void A_line_ends_at_a_CR_or_an_LF_and_what_comes_between_sentences_is_skipped()
    {
        var gps = new Gps();

        var taken = Feed(ref gps, "garbage\r\n" + UbloxRmc + "\n" + "*12,$\r" + UbloxGga + "\r" + GnRmc + "\r\n\r\n");

        Assert.Equal(3, taken.Count);
        Assert.Equal(3, gps.Sentences);
        Assert.Equal(123519, gps.Time);
        Assert.Equal(0, gps.BadChecksums);
    }

    [Fact]
    public void Digits_past_the_fifth_decimal_are_dropped_and_too_many_leave_the_field_as_it_was()
    {
        var gps = new Gps();
        Feed(ref gps, Sentence("GPRMC,083559.123,A,4807.0380099,N,01131.0000099,E,1.23456,359.999,291126,,,A") + "\r\n");

        Assert.Equal(83559, gps.Time);
        Assert.Equal(481173000, gps.Latitude);
        Assert.Equal(115166666, gps.Longitude);
        Assert.Equal(123, gps.SpeedKnots100);
        Assert.Equal(35999, gps.Course100);

        Feed(ref gps, Sentence("GPGGA,123519.00,4807.03800,N,01131.00000,E,1,08,0.9,99999999999.9,M,,M,,") + "\r\n");
        Assert.Equal(0, gps.AltitudeCentimeters);
        Assert.Equal(8, gps.Satellites);
    }

    [Fact]
    public void Degrees_are_dd_times_10_to_the_7_and_the_minutes_over_60_rounded_down()
    {
        Assert.Equal(481173000, Gps.Degrees(480703800));         // 4807.03800
        Assert.Equal(115166666, Gps.Degrees(113100000));         // 01131.00000
        Assert.Equal(472852395, Gps.Degrees(471711437));         // 4717.11437
        Assert.Equal(85652536, Gps.Degrees(83391522));           // 00833.91522
        Assert.Equal(1799999998, Gps.Degrees(1795999999));       // 17959.99999: the largest, in an int
        Assert.Equal(0, Gps.Degrees(0));
    }

    [Fact]
    public void A_Gps_made_with_default_is_an_empty_parser_with_nothing_found()
    {
        var gps = default(Gps);

        Assert.False(gps.Fix);
        Assert.Equal(0, gps.Latitude + gps.Longitude + gps.Satellites + gps.Hdop100 + gps.AltitudeCentimeters
            + gps.SpeedKnots100 + gps.Course100 + gps.Time + gps.Date + gps.Sentences + gps.BadChecksums);
        Assert.Equal(default, gps.When);
        Assert.Single(Feed(ref gps, UbloxRmc + "\r\n"));
        Assert.StartsWith("ChipSharp.Hardware.Uart.ReadByte runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Gps().Update(1)).Message);
        Assert.InRange(Unsafe.SizeOf<Gps>(), 90, 104);
    }

    /// <summary>A sentence of <paramref name="body"/> (from the talker on): '$', the body, '*' and its checksum.</summary>
    private static string Sentence(string body) =>
        $"${body}*{Gps.ChecksumOf(Encoding.ASCII.GetBytes(body)):X2}";

    /// <summary><paramref name="sentence"/> with its checksum's lowest bit turned round: wrong by one.</summary>
    private static string Wrong(string sentence) =>
        $"{sentence[..^2]}{int.Parse(sentence[^2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture) ^ 1:X2}";

    /// <summary>Feeds <paramref name="text"/> char by char; the places (1 on) where Feed said true.</summary>
    private static List<int> Feed(ref Gps gps, string text)
    {
        var taken = new List<int>();
        var bytes = Encoding.ASCII.GetBytes(text);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (gps.Feed(bytes[i]))
            {
                taken.Add(i + 1);
            }
        }

        return taken;
    }
}
