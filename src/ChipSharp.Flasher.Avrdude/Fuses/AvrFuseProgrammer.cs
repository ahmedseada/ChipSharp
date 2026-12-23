using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.UsbAsp;

namespace ChipSharp.Flasher.Avrdude.Fuses;

/// <summary>
/// <c>chipsharp fuses</c>: reads an AVR chip's fuses through an ISP programmer and says what they mean by name
/// (<see cref="Read"/>), or writes the fuses its board file states and reads them back (<see cref="Write"/>). Through
/// ChipSharp's own clients only: a USBASP (<c>--programmer usbasp</c>, <see cref="UsbAspFlasher.OpenIsp"/>) or an Arduino
/// Uno running ArduinoISP (the board's own programmer, <c>--port</c>, <see cref="ArduinoIspSession"/>). Never a board
/// reached through a bootloader, which can neither read nor write fuses; never SPIEN off, RSTDISBL on or DWEN on, which
/// lock a chip out of ISP (<see cref="AvrFuseLayout.CheckSafe"/>); no raw bytes in: only a board file's named fields.
/// </summary>
/// <remarks>
/// The instructions, the same on the ATmega328P and the ATtiny85 (their datasheets' "Serial Programming Instruction Set"
/// tables; Atmel's AVR910): Read Fuse bits 50 00 00 oo, Read Fuse High bits 58 08 00 oo, Read Extended Fuse Bits 50 08
/// 00 oo, the fuse byte answered as the fourth byte goes out; Write Fuse bits AC A0 00 ii, Write Fuse High bits AC A8 00
/// ii, Write Extended Fuse Bits AC A4 00 ii. A fuse write takes t_WD_FUSE, 4.5 ms on both chips, before the next
/// instruction (the datasheets' "Minimum Wait Delay Before Writing the Next Flash or EEPROM Location" tables; avrdude.conf
/// gives min_write_delay 4500 us for their fuses).
/// </remarks>
public sealed class AvrFuseProgrammer
{
    /// <summary>The wait after a fuse write, in milliseconds: t_WD_FUSE, 4.5 ms, rounded up.</summary>
    public const int FuseWriteMilliseconds = 5;

    private readonly UsbAspFlasher _usbAsp;
    private readonly Action<int> _wait;

    public AvrFuseProgrammer()
        : this(new UsbAspFlasher(), Thread.Sleep)
    {
    }

    internal AvrFuseProgrammer(UsbAspFlasher usbAsp, Action<int> wait)
    {
        _usbAsp = usbAsp;
        _wait = wait;
    }

    /// <summary>
    /// The fuses of <paramref name="board"/>'s chip, after each refusal that needs no programmer: a board reached through a
    /// bootloader, a chip whose fuses ChipSharp does not know, a programmer that is not one of ChipSharp's own ISP
    /// clients, ArduinoISP without its port.
    /// </summary>
    /// <exception cref="ChipSharpException">The refusal, and why.</exception>
    public static AvrFuseLayout LayoutOf(TargetDescription board, FlashOptions options)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(options);
        if (Bootloader(board) is { } bootloader)
        {
            throw new ChipSharpException($"The {board.Name} is flashed through its bootloader ({bootloader}), which can neither " +
                "read nor write fuses, and which starts only with the fuses it came with: ChipSharp leaves them as they are. " +
                "chipsharp fuses is for a chip flashed through an ISP programmer (a USBASP, or an Arduino Uno running " +
                "ArduinoISP): -t atmega328p-bare, atmega328p-bare-16mhz or attiny85. Nothing was read or written.");
        }

        var layout = AvrFuseLayout.Of(board) ?? throw new ChipSharpException(
            $"chipsharp fuses reads and writes an AVR chip's fuses; the {board.Name}'s chip has none ChipSharp knows (its " +
            "target file gives no \"fuseFields\"). Nothing was read or written.");
        if (options.Flasher is { } flasher && !Same(flasher, board.Flasher) && !Same(flasher, UsbAspFlasher.FlasherName))
        {
            throw new ChipSharpException($"chipsharp fuses --flasher {flasher}: chipsharp fuses goes through ChipSharp's own " +
                "ISP clients only, a USBASP (--programmer usbasp) or ArduinoISP (--port, the Uno's port); it never runs " +
                "another program. Nothing was read or written.");
        }

        if (options.Programmer is { } programmer && !Same(programmer, UsbAspFlasher.ProgrammerName))
        {
            throw new ChipSharpException($"chipsharp fuses --programmer {programmer}: the programmers chipsharp fuses knows are " +
                "a USBASP (--programmer usbasp) and an Arduino Uno running ArduinoISP (no --programmer, and its port with " +
                "--port). Nothing was read or written.");
        }

        if (!IsUsbAsp(options) && string.IsNullOrWhiteSpace(options.Port))
        {
            throw new ChipSharpException($"chipsharp fuses -t {board.Name} goes through an ISP programmer: an Arduino Uno " +
                "running the ArduinoISP sketch, whose serial port it must be given (--port COM5, or --port /dev/ttyACM0, as " +
                "the Arduino IDE shows it under Tools > Port), or a USBASP (--programmer usbasp, no port). ChipSharp never " +
                "guesses which serial port is the programmer. Nothing was read or written.");
        }

        return layout;
    }

    /// <summary>
    /// Reads the fuses of <paramref name="board"/>'s chip and returns what they mean: a line by name, a line of the bytes
    /// beside it, and whether they are what the board file wants.
    /// </summary>
    /// <exception cref="ChipSharpException">A refusal (<see cref="LayoutOf"/>), or the chip not reached, and why.</exception>
    public IReadOnlyList<string> Read(TargetDescription board, FlashOptions options, IProgress<FlashProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var layout = LayoutOf(board, options);
        var wanted = board.Settings["fuses"] is JsonObject ? layout.Wanted(board) : null;
        using var session = Open(board, options, progress, cancellationToken);
        var bytes = ReadBytes(session, layout);
        var codes = layout.Codes(bytes);
        var lines = new List<string>
        {
            $"{board.Name}: the {session.Chip}'s fuses, through {session.Programmer}: {layout.Describe(codes)}",
            $"  bytes: {layout.Show(bytes)}",
        };
        if (wanted is not null)
        {
            var changes = Changes(layout, codes, wanted);
            lines.Add(changes.Count == 0
                ? "  as the board file wants them"
                : $"  the board file wants {string.Join(", ", changes.Select(field => field.Describe(wanted[field.Key])))}: " +
                  $"chipsharp fuses -t {board.Name} writes them");
        }

        return lines;
    }

    /// <summary>
    /// Writes the fuses <paramref name="board"/>'s file states: reads what the chip has, says through
    /// <paramref name="output"/> what will change, asks <paramref name="confirm"/>, writes the bytes that change, reads them
    /// back and checks them. Returns true when it wrote (false: nothing to change, or not confirmed).
    /// </summary>
    /// <exception cref="ChipSharpException">A refusal (<see cref="LayoutOf"/>, a board with no fuses, a kept fuse asked to
    /// change), the chip not reached, or fuses that do not read back as written, and why.</exception>
    public bool Write(TargetDescription board, FlashOptions options, Func<bool> confirm, Action<string> output,
        IProgress<FlashProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(output);
        var (layout, wanted, target) = Plan(board, options);
        using var session = Open(board, options, progress, cancellationToken);
        var now = ReadBytes(session, layout);
        var codes = layout.Codes(now);
        output($"{board.Name}: the {session.Chip}'s fuses, through {session.Programmer}: {layout.Describe(codes)} " +
            $"({layout.Show(now)})");
        var changes = Changes(layout, codes, wanted);
        if (changes.Count == 0)
        {
            output("They are what the board file wants: nothing written.");
            return false;
        }

        var bytes = layout.Bytes.Where(fuse => ((now[fuse] ^ target[fuse]) & layout.Used(fuse)) != 0).ToList();
        output("chipsharp fuses writes:");
        foreach (var field in changes)
        {
            output($"  {field.Change(codes[field.Key], wanted[field.Key])}");
        }

        output($"  bytes: {string.Join(", ", bytes.Select(fuse => $"{Name(fuse)} 0x{now[fuse]:X2} -> 0x{target[fuse]:X2}"))}");
        var warnings = Warnings(changes, wanted);
        foreach (var warning in warnings)
        {
            output($"  then {warning}");
        }

        if (!confirm())
        {
            output("Nothing written.");
            return false;
        }

        layout.CheckSafe(target);
        foreach (var fuse in bytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (first, second) = WriteInstruction(fuse);
            session.Send(first, second, 0x00, target[fuse]);
            session.Wait(FuseWriteMilliseconds);
        }

        var back = ReadBytes(session, layout);
        var wrong = layout.Bytes.Where(fuse => ((back[fuse] ^ target[fuse]) & layout.Used(fuse)) != 0).ToList();
        if (wrong.Count > 0)
        {
            var backCodes = layout.Codes(back);
            var differ = layout.Fields.Where(field => backCodes[field.Key] != wanted[field.Key]).ToList();
            throw new ChipSharpException($"The {session.Chip}'s fuses do not read back as written: " +
                $"{string.Join(", ", differ.Select(field => $"{field.Describe(backCodes[field.Key])} where {field.Text(wanted[field.Key])} was written"))} " +
                $"({string.Join(", ", wrong.Select(fuse => $"{Name(fuse)} 0x{back[fuse]:X2}, not 0x{target[fuse]:X2}"))}). Check " +
                $"the wiring and the chip's power, then run chipsharp fuses -t {board.Name} --read.");
        }

        output($"Written and read back: {layout.Describe(layout.Codes(back))} ({layout.Show(back)})");
        foreach (var warning in warnings)
        {
            output($"From now on {warning}.");
        }

        return true;
    }

    /// <summary>
    /// What <see cref="Write"/> would write to <paramref name="board"/>'s chip, after each refusal that needs no programmer
    /// (<see cref="LayoutOf"/>, a board with no fuses, a kept fuse asked to change): the layout, a code for every field, and
    /// the bytes.
    /// </summary>
    /// <exception cref="ChipSharpException">The refusal, and why.</exception>
    public static (AvrFuseLayout Layout, IReadOnlyDictionary<string, int> Wanted, IReadOnlyDictionary<AvrFuseByte, byte> Bytes)
        Plan(TargetDescription board, FlashOptions options)
    {
        var layout = LayoutOf(board, options);
        var wanted = layout.Wanted(board);
        var bytes = layout.BytesOf(wanted);
        layout.CheckSafe(bytes);
        return (layout, wanted, bytes);
    }

    /// <summary>What reaches the board's chip, if a bootloader: "an STK500 bootloader, over serial".</summary>
    public static string? Bootloader(TargetDescription board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (Same(board.Flasher, "micronucleus-usb"))
        {
            return "Micronucleus, over USB";
        }

        if (!Same(board.Flasher, AvrSerialFlasher.FlasherName) || Same(board.Setting("avrdude.isp"), "true"))
        {
            return null;
        }

        return board.Setting("avrdude.programmer") switch
        {
            "arduino" => "an STK500 bootloader, over serial",
            "avr109" => "Caterina, over USB serial",
            _ => "a bootloader",
        };
    }

    private IAvrIspSession Open(TargetDescription board, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken) =>
        IsUsbAsp(options)
            ? _usbAsp.OpenIsp(board, options.Port, progress, cancellationToken)
            : ArduinoIspSession.Open(board, options.Port!, _wait);

    private static Dictionary<AvrFuseByte, byte> ReadBytes(IAvrIspSession session, AvrFuseLayout layout) =>
        layout.Bytes.ToDictionary(fuse => fuse, fuse =>
        {
            var (first, second) = ReadInstruction(fuse);
            return session.Send(first, second, 0x00, 0x00);
        });

    private static List<AvrFuseField> Changes(AvrFuseLayout layout, IReadOnlyDictionary<string, int> now,
        IReadOnlyDictionary<string, int> wanted) =>
        layout.Fields.Where(field => now[field.Key] != wanted[field.Key]).ToList();

    private static List<string> Warnings(IEnumerable<AvrFuseField> changes, IReadOnlyDictionary<string, int> wanted) =>
        changes.Select(field => field.ValueOf(wanted[field.Key])?.Warning).OfType<string>().ToList();

    private static (byte, byte) ReadInstruction(AvrFuseByte fuse) => fuse switch
    {
        AvrFuseByte.Low => (0x50, 0x00),
        AvrFuseByte.High => (0x58, 0x08),
        _ => (0x50, 0x08),
    };

    private static (byte, byte) WriteInstruction(AvrFuseByte fuse) => fuse switch
    {
        AvrFuseByte.Low => (0xAC, 0xA0),
        AvrFuseByte.High => (0xAC, 0xA8),
        _ => (0xAC, 0xA4),
    };

    private static string Name(AvrFuseByte fuse) => fuse.ToString().ToLowerInvariant();

    private static bool IsUsbAsp(FlashOptions options) =>
        Same(options.Programmer, UsbAspFlasher.ProgrammerName) || Same(options.Flasher, UsbAspFlasher.FlasherName);

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
