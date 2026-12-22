using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>
/// The flasher "easypdk-client": ChipSharp's own client of the Easy PDK programmer's protocol 1.3, with no easypdkprog. It
/// talks to the programmer on its serial port itself (<see cref="EasyPdkSession"/>), frame after frame, the frames
/// easypdkprog 1.3 sends, and writes a one-time programmable Padauk chip as its target's "programming" describes it
/// (<see cref="PdkProgramming"/>). Made for the PMS150G (pms150g-bare), which easypdkprog 1.3 cannot write (its words are
/// scrambled in the chip, and its write takes a VDD above every other chip's: free-pdk's development branch, fpdkicdata.c),
/// and written for any OTP chip whose target has a "programming" (the PMS150C's facts would do); the other Padauk targets
/// keep easypdkprog. The owner's programmer is PdkSharp (an ESP32, a Pico or an RP2350-Zero), which lets a PMS150G's write
/// alone have VDD up to 6.6 V; free-pdk's Easy PDK with its firmware 1.3 speaks the same protocol (it clamps VDD at its
/// own top, about 6.3 V).
/// <para>
/// What <c>chipsharp flash -t pms150g-bare</c> does, after the CLI's OTP check has run the program in chipsim
/// (OtpRunCheck), each step's failure stopping it with the supplies off ('Q') and a message that says what the chip holds:
/// </para>
/// <list type="number">
/// <item>'I': the programmer's version, which must speak protocol 1.3.</item>
/// <item>'P': what is in the socket, at the probe's low voltages: it must be the target's chip (its kind and id).</item>
/// <item>'R': the chip read whole, its words unscrambled, and compared with the program (<see cref="OtpProgram.Compare"/>):
/// a blank chip is written; one that holds this program, calibrated, is left as it is (the flash succeeds); anything else
/// is refused, and nothing is written.</item>
/// <item>'Z': the programmer's own blank check, the factory's words and the fuse left out.</item>
/// <item>'S', 'W', 'V': each calibration marker replaced by the calibration loop (<see cref="PdkCalibrationLoop"/>), the
/// words scrambled as the chip keeps them, put into the programmer's buffer, written at the chip's write voltages and
/// verified at its read voltages.</item>
/// <item>'C' for each calibration: the programmer runs the chip and tunes its trim register to the program's clock (within
/// 10 %, as easypdkprog asks); then the loop's words are written again as the trim (bits only cleared), only their blocks.</item>
/// <item>'R': the chip read back whole and compared with the program again: it must hold this program, calibrated.</item>
/// </list>
/// The fuse is never written (no ChipSharp program has one): the chip runs with its blank fuse.
/// </summary>
public sealed class EasyPdkClientFlasher : IFlasher
{
    /// <summary>The flasher's name, a target's "flasher".</summary>
    public const string FlasherName = "easypdk-client";

    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly Func<string, SerialQuestion, SerialReply> _ask;
    private readonly Func<string, bool, IEasyPdkLink> _open;

    public EasyPdkClientFlasher()
        : this(SerialPorts.List, SerialQuery.Ask, (port, linesOn) => SerialEasyPdkLink.Open(port, linesOn))
    {
    }

    /// <summary>
    /// For tests and simulators: lists the serial ports with <paramref name="ports"/>, asks a port for the programmer's
    /// version with <paramref name="ask"/> (to find it), and opens the programmer's link with <paramref name="open"/> (the
    /// port, and whether DTR and RTS go on): a simulated programmer's UART instead of a serial port.
    /// </summary>
    internal EasyPdkClientFlasher(Func<IReadOnlyList<SerialPortInfo>> ports, Func<string, SerialQuestion, SerialReply> ask,
        Func<string, bool, IEasyPdkLink> open)
    {
        _ports = ports;
        _ask = ask;
        _open = open;
    }

    public string Name => FlasherName;

    public Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(() => Flash(imagePath, target, options, progress, cancellationToken), cancellationToken);
    }

    /// <summary><see cref="FlashAsync"/>, on the caller's thread.</summary>
    public void Flash(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        // everything about the chip and the program before the programmer is even looked for
        var chip = PdkProgramming.Of(target);
        var core = PdkWords.Of(target);
        if (!chip.IsOtp)
        {
            throw new ChipSharpException($"Target '{target.Name}': its chip, the {chip.Ic}, is a flash chip ({chip.TypeName}); " +
                "ChipSharp's client of the Easy PDK protocol writes one-time programmable chips so far. Flash it with " +
                "easypdkprog (\"flasher\": \"easypdkprog\").");
        }

        if (!OtpProgram.IsOneTimeProgrammable(target) || chip.DataBits != core.Core)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"Target '{target.Name}': its \"programming\" ({chip.TypeName}, {chip.DataBits}-bit words) does not match its " +
                $"chip (\"memory.program.otp\" {OtpProgram.IsOneTimeProgrammable(target).ToString().ToLowerInvariant()}, " +
                $"\"pdk.core\" {core.Core})."));
        }

        var program = OtpProgram.Read(imagePath, target);
        var port = string.IsNullOrWhiteSpace(options.Port)
            ? ProgrammerPorts.Choose(_ports(), _ask, progress)
              ?? throw new ChipSharpException("No serial port's USB ids are known here, so ChipSharp cannot tell which is the " +
                  $"programmer's: give it with --port, e.g. --port {SerialPorts.Example}.")
            : options.Port.Trim();
        var info = _ports().FirstOrDefault(candidate => string.Equals(candidate.Name, port, StringComparison.OrdinalIgnoreCase));
        var linesOn = info is null || ProgrammerPorts.LinesOn(info) is not false;

        IEasyPdkLink link;
        try
        {
            link = _open(port, linesOn);
        }
        catch (IOException e)
        {
            var why = e.Message.TrimEnd();
            throw new ChipSharpException($"The programmer's port could not be opened: {why}" +
                (why.EndsWith('.') || why.EndsWith('?') ? "" : "."), e);
        }

        using (link)
        {
            var session = new EasyPdkSession(link);
            try
            {
                Run(session, chip, core, program, target, progress, cancellationToken);
            }
            catch
            {
                // whatever failed, everything off before it is reported (the programmer has switched the supplies off
                // after its last command already: this is the second time)
                session.Stop();
                throw;
            }
        }
    }

    private static void Run(EasyPdkSession session, PdkProgramming chip, PdkWords core, OtpProgram program,
        TargetDescription target, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        var where = session.Where;
        void Report(string text, double fraction) => progress?.Report(new FlashProgress($"{where}: {text}", fraction));
        string Hex(int value, int digits) => "0x" + value.ToString("x" + digits.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
        string Volts(int millivolts) => (millivolts / 1000.0).ToString("0.0#", CultureInfo.InvariantCulture) + " V";
        const string Burnt = "A one-time programmable chip is written once, for good: it cannot be erased or written again.";
        var newChip = $"Put a new, blank {chip.Ic} in the socket and flash again.";

        // 1. the programmer
        var version = session.Version();
        Report(version.IsPdkSharp
            ? $"PdkSharp programmer ({version.Text})"
            : $"an Easy PDK programmer ({version.Text}), not PdkSharp: its firmware 1.3 clamps VDD at its own top (about " +
              $"6.3 V) where the {chip.Ic}'s write asks {Volts(chip.Write.VddOperation)}", 0);

        // 2. the chip in the socket
        cancellationToken.ThrowIfCancellationRequested();
        var probe = session.Probe();
        if (probe.Failed)
        {
            throw new ChipSharpException($"The programmer on {where} could not probe its socket: " +
                $"{EasyPdkSession.ResultError((ushort)probe.Response)}. Is its +15 V there? Nothing was written.");
        }

        if (!probe.Found)
        {
            throw new ChipSharpException($"Nothing answered in the programmer's socket on {where}: put a blank {chip.Ic} in it " +
                "(an SOP8 or DIP8 with its pin 1 at the socket's pin 5, as docs/targets/pms150g.md shows), with every LED " +
                "dark, and flash again. Nothing was written.");
        }

        if (probe.Type != chip.Type || probe.Id(chip.DataBits) != chip.Id)
        {
            throw new ChipSharpException($"The programmer's socket on {where} holds {Describe(probe)}, not the {chip.Ic} " +
                $"({chip.TypeName}, id {Hex(chip.Id, 3)}) the target '{target.Name}' is for. Check the chip, and that it sits " +
                "the right way round. Nothing was written.");
        }

        Report($"the socket holds a {chip.Ic} ({chip.TypeName}, id {Hex(chip.Id, 3)})", 0.05);

        // 3. what it holds, against the program
        cancellationToken.ThrowIfCancellationRequested();
        Report($"the {chip.Ic} is one-time programmable, so it is read first ({chip.Words} words at VDD " +
            $"{Volts(chip.Read.VddOperation)}, VPP {Volts(chip.Read.VppOperation)})", 0.1);
        var comparison = program.Compare(ReadChip(session, chip, "read", "first"));
        var socket = $"The {chip.Ic} in the programmer on {where}";
        switch (comparison.State)
        {
            case OtpChipState.Blank:
                Report($"the {chip.Ic} is blank: writing it, once and for good", 0.2);
                break;
            case OtpChipState.ThisProgram:
                var calibrated = comparison.Detail.Length == 0 ? "" : $" ({comparison.Detail})";
                Report($"the {chip.Ic} already holds this program{calibrated}, so nothing was written; the {target.Name} " +
                    "runs it out of the programmer's socket (in it: easypdkprog start)", 1);
                return;
            case OtpChipState.ThisProgramUncalibrated:
                throw new ChipSharpException($"{socket} already holds this program, but not its calibrated clock: " +
                    $"{comparison.Detail} (its calibration failed). {Burnt} {newChip} Nothing was written.");
            default:
                throw new ChipSharpException($"{socket} already holds a program, and not this one: {comparison.Detail}. " +
                    $"{Burnt} {newChip} Nothing was written.");
        }

        // 4. the programmer's own blank check (the words past the program memory too, but the factory's and the fuse)
        cancellationToken.ThrowIfCancellationRequested();
        var blank = session.BlankCheck(chip);
        if (blank != chip.Id)
        {
            throw new ChipSharpException(blank == 0xFFFA
                ? $"{socket} is not blank, though its program memory read blank: a word past it (the chip's last words) " +
                  $"was written before. {Burnt} {newChip} Nothing was written."
                : $"The programmer on {where} could not blank-check the {chip.Ic}: {EasyPdkSession.ResultError(blank)}. " +
                  "Nothing was written.");
        }

        // 5. the words, each calibration marker replaced by its loop, scrambled, into the buffer; written; verified
        var words = program.WordsToWrite();
        var calibrations = new List<(int At, int Kind, uint Hertz, int Millivolts, int Register)>();
        foreach (var at in program.Calibrations)
        {
            var (kind, hertz, millivolts, register) = PdkCalibrationLoop.Marker(words, at);
            if (kind is not (1 or 2))
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"The program's calibration marker at word {Hex(at, 3)} asks for calibration {kind}, which ChipSharp's " +
                    $"client does not know (1 the IHRC, 2 the ILRC). Nothing was written."));
            }

            PdkCalibrationLoop.Loop(core.Core, at, register).CopyTo(words, at);
            calibrations.Add((at, kind, hertz, millivolts, register));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Upload(session, chip, words, 0, words.Length);
        Report($"writing {words.Length} words at VDD {Volts(chip.Write.VddOperation)}, VPP {Volts(chip.Write.VppOperation)}" +
            (chip.Scramble is null ? "" : ", scrambled as the chip keeps them"), 0.3);
        var written = session.Write(chip, 0, words.Length);
        if (written != chip.Id)
        {
            throw new ChipSharpException(WriteFailure(chip, written, before: true) + (written == 0xFFFD
                ? $" The {chip.Ic}'s write asks VDD {Volts(chip.Write.VddOperation)}: PdkSharp lets this chip alone have up to " +
                  "6.6 V (an older PdkSharp firmware refuses anything above 6.0 V: flash the programmer again), and the Pico's " +
                  "and the RP2350-Zero's VDD stage tops out at about 6.3 V: use the ESP32 programmer."
                : ""));
        }

        var verified = session.Verify(chip, words.Length);
        if (verified != chip.Id)
        {
            throw new ChipSharpException($"{socket} does not hold what was written ('V': " +
                $"{EasyPdkSession.ResultError(verified)}). {Burnt} Check that it sits well in the socket; {newChip}");
        }

        Report($"written and verified ({words.Length} words)", 0.6);

        // 6. each calibration: the programmer times the loop and tunes the trim; the loop's words become the trim
        foreach (var calibration in calibrations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var oscillator = calibration.Kind == 1 ? "IHRC" : "ILRC";
            Report(string.Create(CultureInfo.InvariantCulture,
                $"calibrating the {oscillator} for a system clock of {calibration.Hertz} Hz at {Volts(calibration.Millivolts)}"), 0.7);
            var result = session.Calibrate(calibration.Kind, calibration.Millivolts, calibration.Hertz, PdkCalibrationLoop.Cycles)
                ?? throw new ChipSharpException($"The programmer on {where} could not calibrate the {chip.Ic}'s {oscillator} " +
                    $"(it answered 'C' with an error frame). The chip holds the program with the calibration loop in it, its " +
                    $"clock not trimmed. {Burnt} {newChip}");
            var off = Math.Abs((long)result.Hertz - calibration.Hertz);
            if (off > calibration.Hertz / 10)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"The {chip.Ic}'s {oscillator} calibration reached {result.Hertz} Hz for {calibration.Hertz} Hz (trim " +
                    $"{Hex(result.Trim, 2)}), more than 10 % off. The chip holds the program with the calibration loop in it. " +
                    $"{Burnt} {newChip}"));
            }

            PdkCalibrationLoop.Trimmed(core.Core, calibration.Register, result.Trim).CopyTo(words, calibration.At);
            var first = calibration.At / chip.BlockWords * chip.BlockWords;
            var end = Math.Min(words.Length,
                (calibration.At + PdkCalibrationLoop.Words + chip.BlockWords - 1) / chip.BlockWords * chip.BlockWords);
            Upload(session, chip, words, first, end - first);
            var trimmed = session.Write(chip, first, end - first);
            if (trimmed != chip.Id)
            {
                throw new ChipSharpException(WriteFailure(chip, trimmed, before: false) +
                    " The chip holds the program with the calibration loop in it.");
            }

            Report(string.Create(CultureInfo.InvariantCulture,
                $"{oscillator} calibrated: {result.Hertz} Hz for {calibration.Hertz} Hz at {Volts(calibration.Millivolts)} " +
                $"({oscillator}R {Hex(result.Trim, 2)})"), 0.85);
        }

        // 7. the chip read back whole: this program, calibrated
        cancellationToken.ThrowIfCancellationRequested();
        var after = program.Compare(ReadChip(session, chip, "read back", "after the write"));
        if (after.State != OtpChipState.ThisProgram)
        {
            throw new ChipSharpException($"{socket} does not hold this program after the write, read back whole: " +
                $"{after.Detail}. {Burnt} Check that it sits well in the socket; {newChip}");
        }

        Report($"written, verified and read back{(after.Detail.Length == 0 ? "" : $" ({after.Detail})")}; the " +
            $"{target.Name} runs it out of the programmer's socket (in it: easypdkprog start)", 1);
    }

    // the chip's words, read whole and unscrambled: at least the program memory's
    private static ushort[] ReadChip(EasyPdkSession session, PdkProgramming chip, string action, string when)
    {
        var (result, raw) = session.Read(chip, chip.Words);
        if (result != chip.Id)
        {
            throw new ChipSharpException($"The programmer on {session.Where} could not read the {chip.Ic} {when}: " +
                $"{EasyPdkSession.ResultError(result)}" + (action == "read" ? ". Nothing was written." : "."));
        }

        return chip.Scramble?.FromChip(raw) ?? raw;
    }

    // words [first, first + count) of the program's, scrambled as the chip keeps them, into the programmer's buffer at the
    // same word
    private static void Upload(EasyPdkSession session, PdkProgramming chip, ushort[] words, int first, int count)
    {
        var chipWords = chip.Scramble?.ToChip(words) ?? words;
        var bytes = new byte[2 * count];
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2 * i), chipWords[first + i]);
        }

        session.SetBuffer(2 * first, bytes);
    }

    private static string WriteFailure(PdkProgramming chip, ushort result, bool before) =>
        $"The programmer could not write the {chip.Ic}: {EasyPdkSession.ResultError(result)}" + (result is 0xFFFE or 0xFFFD or 0xFFFC
            ? before ? " (before it wrote a word: the chip is still blank)." : "."
            : $". The chip may hold part of the program: it cannot be written again.");

    // what the probe found, by the ids of the Padauk chips the protocol programs (free-pdk's fpdkicdata.c)
    private static string Describe(ProbeResult probe)
    {
        (byte Type, int Bits, int Id, string Name)[] known =
        [
            (0x12, 13, 0xA16, "PMS150C"), (0x12, 13, 0x639, "PMS150G"), (0x12, 14, 0xE06, "PMS154C"),
            (0x22, 14, 0xD36, "PMS171B"), (0x22, 14, 0xA27, "PMS152"), (0x21, 15, 0xC19, "PMS133"),
            (0xF0, 14, 0xAA1, "PFS154"), (0xF0, 15, 0xEA2, "PFS173"), (0xF0, 14, 0xCA6, "PFS172 or PFS122"),
        ];
        var kind = (probe.Type & 0xF0) == 0xF0 ? "a flash chip" : probe.Type switch
        {
            0x12 => "an OTP1_2 chip",
            0x22 => "an OTP2_2 chip",
            0x21 => "an OTP2_1 chip",
            0x31 => "an OTP3_1 chip",
            _ => "a chip",
        };
        foreach (var chip in known)
        {
            if ((chip.Type == probe.Type || (chip.Type == 0xF0 && (probe.Type & 0xF0) == 0xF0)) && probe.Id(chip.Bits) == chip.Id)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{kind} with id 0x{chip.Id:x3}, a {chip.Name}");
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{kind} that answered 0x{probe.Response:x}");
    }
}
