# Date and time

`DateTime`, `DateOnly`, `TimeOnly`, `DayOfWeek` and `DateTimeKind` are .NET 10's own code, ported to
ChipSharp.Library: structs of 8 and 4 bytes, with no heap on any chip, and .NET's results bit for bit (its date
arithmetic, its text, its exceptions' messages). A clock that `DateTime.Now` reads, and a counter of uptime for
measuring, come from the chip's timer:

```csharp
Clock.Start(new DateTime(2026, 11, 27, 18, 0, 0));      // ChipSharp.Hardware: DateTime.Now counts from this date
Console.WriteLine($"{DateTime.Now:HH:mm:ss}");            // 18:00:00, printed straight away: no string made
Span<char> text = stackalloc char[16];
if (DateTime.Now.TryFormat(text, out int n, "ddd dd MMM")) Lcd.Line(0, text[..n]);   // "Fri 27 Nov" on an LCD
long start = Stopwatch.GetTimestamp();                    // the timer: microseconds on a chip
TimeSpan took = Stopwatch.GetElapsedTime(start);          // since then
```

**The types.** The constructors (to the microsecond, with a Kind; of a DateOnly and a TimeOnly), `Year`, `Month`,
`Day`, `Hour`, `Minute`, `Second`, `Millisecond`, `Microsecond`, `Nanosecond`, `DayOfWeek`, `DayOfYear`, `Date`,
`TimeOfDay`, `Ticks`, `Kind`; `Add`, `AddYears`, `AddMonths`, `AddDays` ... `AddMicroseconds`, `AddTicks`, `Subtract`,
`-` of two dates (a `TimeSpan`), `+` and `-` of a `TimeSpan`, `==`, `<`, ..., `Compare`, `CompareTo`, `Equals`,
`GetHashCode` (.NET's, the same in every run), `DaysInMonth`, `IsLeapYear`, `SpecifyKind`, `Deconstruct`, `MinValue`,
`MaxValue`, `UnixEpoch`; DateOnly's and TimeOnly's own (`FromDateTime`, `FromDayNumber`, `DayNumber`, `ToDateTime`,
`AddDays`, `Add(span, out wrappedDays)`, `IsBetween`, `-`, ...). 31 February, a date past 9999, a bad format: the
program stops with .NET's message, `Unhandled exception. System.ArgumentOutOfRangeException: Year, Month, and Day
parameters describe an un-representable DateTime.`, also on a chip without a heap.

**Text.** As .NET's invariant culture writes it (ChipSharp has no other: see [differences](differences-and-gaps.md#where-a-program-behaves-differently)),
every standard and custom format; three ways, of which only the last needs a heap:

| Way | Example | Heap |
|---|---|---|
| Printed straight away | `$"{now:HH:mm:ss}"`, `$"{today,12:d}"`, `Console.WriteLine(now.ToString("yyyy-MM-dd"))`, `Console.WriteLine(now)`, `Console.WriteLine("{0:t}", now)`, `"at " + now.ToShortTimeString()` | none: the text goes to the console 24 chars at a time |
| Into a span | `now.TryFormat(buffer, out int written, "HH:mm")`, `date.TryFormat(...)`: false (and 0) when it does not fit | none |
| Kept | `string s = now.ToString("D");`, `string t = $"{now:t}";` | a string |

| Format | 2026-11-27 18:05:09.123 (UTC) | Format | |
|---|---|---|---|
| (none), `G` | `11/27/2026 18:05:09` | `o` | `2026-11-27T18:05:09.1230000Z` |
| `d`, `D` | `11/27/2026`, `Friday, 27 November 2026` | `r` | `Fri, 27 Nov 2026 18:05:09 GMT` |
| `f`, `F` | `Friday, 27 November 2026 18:05`, `... 18:05:09` | `s`, `u` | `2026-11-27T18:05:09`, `2026-11-27 18:05:09Z` |
| `g` | `11/27/2026 18:05` | `t`, `T` | `18:05`, `18:05:09` |
| `m`, `y` | `November 27`, `2026 November` | `U` | `Friday, 27 November 2026 18:05:09` |

Custom formats: `yyyy`, `yy`, `y`, `MMMM`, `MMM`, `MM`, `M`, `dddd`, `ddd`, `dd`, `d`, `HH`, `H`, `hh`, `h`, `mm`, `ss`,
`f` to `fffffff`, `F` to `FFFFFFF` (which take a `.` before them back when they write nothing), `tt`, `t`, `z`, `zz`,
`zzz`, `K`, `g`, `:` and `/`, text in quotes, `\` before a char, `%` before a lone one. A DateOnly takes `d D m o r y`
and custom formats without a time, a TimeOnly `t T o r` and ones without a date. A program that writes its dates in one
format has only that one's code: the default, `d`, `g`, `G`, `t`, `T`, `s`, `u` or `o` costs 2 to 3 KB of flash on the
Pico (`Console.WriteLine(DateTime.Now)` is 4.8 KB, one that prints a number 2.4 KB; on the Uno 6.0 KB and 1.5 KB), a
custom one about 8 KB (`$"{now:HH:mm:ss}"` is 10.3 KB, and `$"{now:T}"`, which prints the same, 4.3 KB). With several it
has them all. A program that writes no date as text pays nothing; dates themselves, their parts and arithmetic, add next
to nothing.

**The clock.** `DateTime.Now`, `UtcNow` and `Today` read the target's clock (`"clock": true` in its file):

- On a chip, a software clock: a date, and the microseconds the timer has counted since (on the RP2040 its 64-bit
  timer, which counts from start-up and will not wrap for 584,000 years). `Clock.Start(date)` sets it, at any time,
  with interrupts off for the moment it takes; until then it starts at 1 January 2000 0:00. A chip has no time zones:
  `Now` is the same time as `UtcNow` (Kind Local and Kind Utc), its offset `+00:00`. It is as exact as the chip's
  crystal (the Pico's: some 30 ppm, 2.6 s a day); a real-time clock chip keeps the time while the power is off: read
  it at start-up, `Clock.Start(Ds1307.Read())` (see [below](../components/ds1307.md)), and again now and then.
- On the PC, Windows' clock (`GetSystemTimePreciseAsFileTime`, as .NET reads it), `Now` with the time zone's offset
  now (`GetTimeZoneInformation`); after `Clock.Start`, a software clock as on a chip, so the same program shows the
  same time on both.

An interrupt handler may read the clock (it does not wait). On a target without a clock, `chipsharp check` names each
place: `System.DateTime.get_Now() needs a clock, and the target 'tiny' has none: ...`.

**Measuring.** `Stopwatch.GetTimestamp()`, `Stopwatch.Frequency` (1,000,000 on a chip, a
constant of its target's file; the performance counter's on a PC, 10 MHz), `Stopwatch.IsHighResolution`, `Stopwatch.GetElapsedTime(start)` and `GetElapsedTime(start, end)` (a
`TimeSpan`), `Environment.TickCount` and `TickCount64` (milliseconds since start-up; on a PC since Windows started, as
in .NET) need no heap; a `Stopwatch` object (`Stopwatch.StartNew()`, `Elapsed`, `ElapsedMilliseconds`, `Restart()`)
is a class, which needs one. Timing a pulse on a pin, such as an HC-SR04's echo:

```csharp
while (!Pin.Read(15)) { }                                 // the echo starts
long rise = Stopwatch.GetTimestamp();
while (Pin.Read(15)) { }                                  // and ends
double centimetres = Stopwatch.GetElapsedTime(rise).TotalMicroseconds / 58;
```
