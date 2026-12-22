// Ported to C# from wokwi/rp2040js src/peripherals/rtc.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values);
// SETUP_0, SETUP_1 and CTRL are kept as their 32 bits (uints: every use of them is a bitwise operator or a read); the
// baseline, a JavaScript Date, is its time value (milliseconds since 1970 UTC, a double: Date's getTime()), and the
// Date operations it uses (new Date(year, month, day, hours, minutes, seconds), new Date(time), getFullYear, getMonth,
// getDate, getDay, getHours, getMinutes, getSeconds) are worked out here as ECMA-262 defines them (MakeDay, MakeTime,
// MakeDate, TimeClip, LocalTime and UTC, in the host's time zone: TimeZoneInfo.Local, as Node takes the TZ's; a local
// time a transition skips or repeats takes the offset before it, as V8 does). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// rp2040js's real-time clock (RTC): the date and time SETUP_0 and SETUP_1 load, running from the simulated time since
/// they were loaded, read in RTC_1 and RTC_0; 2021-01-01 00:00:00 (local time) until a program loads one.
/// </summary>
public sealed class RP2040RTC : BasePeripheral
{
    private const uint RTC_SETUP0 = 0x04;
    private const uint RTC_SETUP1 = 0x08;
    private const uint RTC_CTRL = 0x0c;
    private const uint IRQ_SETUP_0 = 0x10;
    private const uint RTC_RTC1 = 0x18;
    private const uint RTC_RTC0 = 0x1c;

    private const uint RTC_ENABLE_BITS = 0x01;
    private const uint RTC_ACTIVE_BITS = 0x2;
    private const uint RTC_LOAD_BITS = 0x10;

    private const int SETUP_0_YEAR_SHIFT = 12;
    private const uint SETUP_0_YEAR_MASK = 0xfff;
    private const int SETUP_0_MONTH_SHIFT = 8;
    private const uint SETUP_0_MONTH_MASK = 0xf;
    private const int SETUP_0_DAY_SHIFT = 0;
    private const uint SETUP_0_DAY_MASK = 0x1f;

    private const int SETUP_1_DOTW_SHIFT = 24;
    private const uint SETUP_1_DOTW_MASK = 0x7;
    private const int SETUP_1_HOUR_SHIFT = 16;
    private const uint SETUP_1_HOUR_MASK = 0x1f;
    private const int SETUP_1_MIN_SHIFT = 8;
    private const uint SETUP_1_MIN_MASK = 0x3f;
    private const int SETUP_1_SEC_SHIFT = 0;
    private const uint SETUP_1_SEC_MASK = 0x3f;

    private const int RTC_0_YEAR_SHIFT = 12;
    private const int RTC_0_YEAR_MASK = 0xfff;
    private const int RTC_0_MONTH_SHIFT = 8;
    private const int RTC_0_MONTH_MASK = 0xf;
    private const int RTC_0_DAY_SHIFT = 0;
    private const int RTC_0_DAY_MASK = 0x1f;

    private const int RTC_1_DOTW_SHIFT = 24;
    private const int RTC_1_DOTW_MASK = 0x7;
    private const int RTC_1_HOUR_SHIFT = 16;
    private const int RTC_1_HOUR_MASK = 0x1f;
    private const int RTC_1_MIN_SHIFT = 8;
    private const int RTC_1_MIN_MASK = 0x3f;
    private const int RTC_1_SEC_SHIFT = 0;
    private const int RTC_1_SEC_MASK = 0x3f;

    public RP2040RTC(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
    }

    public uint Setup0 { get; set; }

    public uint Setup1 { get; set; }

    public uint Ctrl { get; set; }

    /// <summary>The date loaded last, as its time value (Date's getTime()): new Date(2021, 0, 1) to begin with.</summary>
    public double Baseline { get; set; } = JsDate.Local(2021, 0, 1, 0, 0, 0);

    public double BaselineNanos { get; set; }

    public override uint ReadUint32(uint offset)
    {
        var date = JsDate.FromTime(Baseline + (Rp2040.Clock.Nanos - BaselineNanos) / 1_000_000);
        switch (offset)
        {
            case RTC_SETUP0:
                return Setup0;
            case RTC_SETUP1:
                return Setup1;
            case RTC_CTRL:
                return Ctrl;
            case IRQ_SETUP_0:
                // kept from rp2040js: the alarm (IRQ_SETUP_0 and _1) is not modelled: it reads 0 and never interrupts
                return 0;
            case RTC_RTC1:
                return (uint)(
                    ((JsDate.Bits(JsDate.GetFullYear(date)) & RTC_0_YEAR_MASK) << RTC_0_YEAR_SHIFT) |
                    ((JsDate.Bits(JsDate.GetMonth(date) + 1) & RTC_0_MONTH_MASK) << RTC_0_MONTH_SHIFT) |
                    ((JsDate.Bits(JsDate.GetDate(date)) & RTC_0_DAY_MASK) << RTC_0_DAY_SHIFT));
            case RTC_RTC0:
                return (uint)(
                    ((JsDate.Bits(JsDate.GetDay(date)) & RTC_1_DOTW_MASK) << RTC_1_DOTW_SHIFT) |
                    ((JsDate.Bits(JsDate.GetHours(date)) & RTC_1_HOUR_MASK) << RTC_1_HOUR_SHIFT) |
                    ((JsDate.Bits(JsDate.GetMinutes(date)) & RTC_1_MIN_MASK) << RTC_1_MIN_SHIFT) |
                    ((JsDate.Bits(JsDate.GetSeconds(date)) & RTC_1_SEC_MASK) << RTC_1_SEC_SHIFT));
            default:
                break;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case RTC_SETUP0:
                Setup0 = bits;
                break;
            case RTC_SETUP1:
                Setup1 = bits;
                break;
            case RTC_CTRL:
                // Though RTC_LOAD_BITS is type SC and should be cleared on next cycle, pico-sdk write
                // RTC_LOAD_BITS & RTC_ENABLE_BITS seperatly.
                // https://github.com/raspberrypi/pico-sdk/blob/master/src/rp2_common/hardware_rtc/rtc.c#L76-L80
                if ((bits & RTC_LOAD_BITS) != 0)
                {
                    Ctrl |= RTC_LOAD_BITS;
                }

                if ((bits & RTC_ENABLE_BITS) != 0)
                {
                    Ctrl |= RTC_ENABLE_BITS;
                    Ctrl |= RTC_ACTIVE_BITS;
                    if ((Ctrl & RTC_LOAD_BITS) != 0)
                    {
                        var year = (Setup0 >> SETUP_0_YEAR_SHIFT) & SETUP_0_YEAR_MASK;
                        var month = (Setup0 >> SETUP_0_MONTH_SHIFT) & SETUP_0_MONTH_MASK;
                        var day = (Setup0 >> SETUP_0_DAY_SHIFT) & SETUP_0_DAY_MASK;
                        var hour = (Setup1 >> SETUP_1_HOUR_SHIFT) & SETUP_1_HOUR_MASK;
                        var min = (Setup1 >> SETUP_1_MIN_SHIFT) & SETUP_1_MIN_MASK;
                        var sec = (Setup1 >> SETUP_1_SEC_SHIFT) & SETUP_1_SEC_MASK;
                        Baseline = JsDate.Local(year, (double)month - 1, day, hour, min, sec);
                        BaselineNanos = Rp2040.Clock.Nanos;
                        Ctrl &= ~RTC_LOAD_BITS;
                    }
                }
                else
                {
                    Ctrl &= ~RTC_ENABLE_BITS;
                    Ctrl &= ~RTC_ACTIVE_BITS;
                }

                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }

    /// <summary>
    /// What the RTC uses of JavaScript's Date (ECMA-262, 21.4), on time values: milliseconds since 1970-01-01 UTC as
    /// doubles, NaN for an invalid date; local time in the host's time zone.
    /// </summary>
    private static class JsDate
    {
        private const double MsPerDay = 86400000;
        private const double MsPerHour = 3600000;
        private const double MsPerMinute = 60000;
        private const double MsPerSecond = 1000;

        /// <summary>new Date(year, month, day, hours, minutes, seconds): a local date and time's time value.</summary>
        public static double Local(double year, double month, double day, double hours, double minutes, double seconds)
        {
            // a year from 0 to 99 is 1900 plus it (the Date constructor)
            var yr = !double.IsNaN(year) && Math.Truncate(year) >= 0 && Math.Truncate(year) <= 99 ? 1900 + Math.Truncate(year) : year;
            var finalDate = MakeDate(MakeDay(yr, month, day), MakeTime(hours, minutes, seconds, 0));
            return TimeClip(Utc(finalDate));
        }

        /// <summary>new Date(time): the time value, clipped.</summary>
        public static double FromTime(double time) => TimeClip(time);

        public static double GetFullYear(double t) => double.IsNaN(t) ? double.NaN : YearFromTime(LocalTime(t));

        public static double GetMonth(double t) => double.IsNaN(t) ? double.NaN : MonthFromTime(LocalTime(t));

        public static double GetDate(double t) => double.IsNaN(t) ? double.NaN : DateFromTime(LocalTime(t));

        public static double GetDay(double t) => double.IsNaN(t) ? double.NaN : WeekDay(LocalTime(t));

        public static double GetHours(double t) => double.IsNaN(t) ? double.NaN : Modulo(Math.Floor(LocalTime(t) / MsPerHour), 24);

        public static double GetMinutes(double t) => double.IsNaN(t) ? double.NaN : Modulo(Math.Floor(LocalTime(t) / MsPerMinute), 60);

        public static double GetSeconds(double t) => double.IsNaN(t) ? double.NaN : Modulo(Math.Floor(LocalTime(t) / MsPerSecond), 60);

        /// <summary>The number as a bitwise operator takes it (ToInt32: NaN gives 0).</summary>
        public static int Bits(double value) => Rp2.Js.ToInt32(value);

        private static double Modulo(double x, double y)
        {
            var r = x % y;
            return r < 0 ? r + y : r;
        }

        private static double Day(double t) => Math.Floor(t / MsPerDay);

        private static double WeekDay(double t) => Modulo(Day(t) + 4, 7);

        // days from 1970-01-01 to the first day of a month of the proleptic Gregorian calendar (month 1 to 12)
        private static double DaysFromCivil(double year, double month)
        {
            var y = month <= 2 ? year - 1 : year;
            var era = Math.Floor(y / 400);
            var yoe = y - era * 400;
            var mp = (month + 9) % 12;
            var doy = Math.Floor((153 * mp + 2) / 5);
            var doe = yoe * 365 + Math.Floor(yoe / 4) - Math.Floor(yoe / 100) + doy;
            return era * 146097 + doe - 719468;
        }

        // the year, month (0 to 11) and day (1 to 31) of a day number
        private static (double Year, double Month, double Date) CivilFromDays(double days)
        {
            var z = days + 719468;
            var era = Math.Floor(z / 146097);
            var doe = z - era * 146097;
            var yoe = Math.Floor((doe - Math.Floor(doe / 1460) + Math.Floor(doe / 36524) - Math.Floor(doe / 146096)) / 365);
            var doy = doe - (365 * yoe + Math.Floor(yoe / 4) - Math.Floor(yoe / 100));
            var mp = Math.Floor((5 * doy + 2) / 153);
            var d = doy - Math.Floor((153 * mp + 2) / 5) + 1;
            var m = mp < 10 ? mp + 3 : mp - 9;
            var y = yoe + era * 400 + (m <= 2 ? 1 : 0);
            return (y, m - 1, d);
        }

        private static double YearFromTime(double t) => CivilFromDays(Day(t)).Year;

        private static double MonthFromTime(double t) => CivilFromDays(Day(t)).Month;

        private static double DateFromTime(double t) => CivilFromDays(Day(t)).Date;

        private static double ToIntegerOrInfinity(double value) => double.IsNaN(value) ? 0 : Math.Truncate(value);

        private static double MakeTime(double hour, double min, double sec, double ms)
        {
            if (!double.IsFinite(hour) || !double.IsFinite(min) || !double.IsFinite(sec) || !double.IsFinite(ms))
            {
                return double.NaN;
            }

            var h = ToIntegerOrInfinity(hour);
            var m = ToIntegerOrInfinity(min);
            var s = ToIntegerOrInfinity(sec);
            var milli = ToIntegerOrInfinity(ms);
            return ((h * MsPerHour + m * MsPerMinute) + s * MsPerSecond) + milli;
        }

        private static double MakeDay(double year, double month, double date)
        {
            if (!double.IsFinite(year) || !double.IsFinite(month) || !double.IsFinite(date))
            {
                return double.NaN;
            }

            var y = ToIntegerOrInfinity(year);
            var m = ToIntegerOrInfinity(month);
            var dt = ToIntegerOrInfinity(date);
            var ym = y + Math.Floor(m / 12);
            if (!double.IsFinite(ym) || Math.Abs(ym) > 400000)
            {
                return double.NaN;
            }

            var mn = Modulo(m, 12);
            return DaysFromCivil(ym, mn + 1) + dt - 1;
        }

        private static double MakeDate(double day, double time)
        {
            if (!double.IsFinite(day) || !double.IsFinite(time))
            {
                return double.NaN;
            }

            var tv = day * MsPerDay + time;
            return double.IsFinite(tv) ? tv : double.NaN;
        }

        private static double TimeClip(double time)
        {
            if (!double.IsFinite(time) || Math.Abs(time) > 8.64e15)
            {
                return double.NaN;
            }

            return ToIntegerOrInfinity(time) + 0; // no -0
        }

        // the host's offset from UTC at an instant, in milliseconds
        private static double OffsetAt(double t)
        {
            var zone = TimeZoneInfo.Local;
            var ms = Math.Floor(t);
            if (double.IsNaN(ms) || ms < -62135596800000 || ms > 253402300799999)
            {
                return zone.BaseUtcOffset.TotalMilliseconds;
            }

            return zone.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds((long)ms)).TotalMilliseconds;
        }

        private static double LocalTime(double t) => t + OffsetAt(t);

        // UTC(t) of a local time: the offset that holds at it; for a local time a transition skips or repeats, the
        // offset before the transition (V8: ICU's getOffsetFromLocal with UCAL_TZ_LOCAL_FORMER)
        private static double Utc(double t)
        {
            if (!double.IsFinite(t))
            {
                return double.NaN;
            }

            var before = OffsetAt(t - MsPerDay);
            var after = OffsetAt(t + MsPerDay);
            if (OffsetAt(t - before) == before)
            {
                return t - before;
            }

            if (OffsetAt(t - after) == after)
            {
                return t - after;
            }

            return t - before;
        }
    }
}
