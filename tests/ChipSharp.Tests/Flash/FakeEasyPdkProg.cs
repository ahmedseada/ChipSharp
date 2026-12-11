namespace ChipSharp.Tests.Flash;

/// <summary>
/// A stand-in for easypdkprog with a chip in the programmer's socket, for the flash of a one-time programmable chip (no
/// test may run the real one: it would write whatever chip is in the socket). A batch file that keeps each run's
/// arguments (<see cref="Calls"/>), and as easypdkprog 1.3 does (easypdkprog.c): <c>read &lt;file&gt;</c> writes the chip
/// (<see cref="Chip"/>, an Intel HEX file) into the file, or fails as easypdkprog does with no chip that answers (exit
/// code -4) when there is none; <c>write &lt;file&gt;</c> keeps the file (<see cref="Written"/>) and prints what a write
/// and its calibration print, or fails as <see cref="WriteFails"/> says.
/// </summary>
internal sealed class FakeEasyPdkProg
{
    public FakeEasyPdkProg(string folder)
    {
        Directory.CreateDirectory(folder);
        Folder = folder;
        Path = System.IO.Path.Combine(folder, "easypdkprog.cmd");
        File.WriteAllText(Path, string.Join("\r\n",
            "@echo off",
            // its own folder, kept: shift moves %0 too
            "setlocal",
            "set \"here=%~dp0\"",
            ">>\"%here%calls.txt\" echo %*",
            ":next",
            "if \"%~1\"==\"\" exit /b 2",
            "if /i \"%~1\"==\"read\" goto read",
            "if /i \"%~1\"==\"write\" goto write",
            "shift",
            "goto next",
            ":read",
            "if not exist \"%here%chip.hex\" goto nochip",
            "copy /y \"%here%chip.hex\" \"%~2\" >nul",
            "echo Reading IC (2048 words)...done.",
            "exit /b 0",
            ":nochip",
            "echo Reading IC (2048 words)...FPDK_ERROR: command ack failed / wrong icid 1>&2",
            "exit /b -4",
            ":write",
            "if exist \"%here%write-fails.txt\" goto writefails",
            "copy /y \"%~2\" \"%here%written.hex\" >nul",
            "echo Writing IC (13 words)... done.",
            "echo Calibrating IC",
            "echo * IHRC SYSCLK=2000000Hz @ 5.00V ... calibration result: 1998750Hz (0x84)  done.",
            "exit /b 0",
            ":writefails",
            "type \"%here%write-fails.txt\" 1>&2",
            "exit /b -10") + "\r\n");
    }

    /// <summary>The folder the stand-in is in.</summary>
    public string Folder { get; }

    /// <summary>The batch file, to run as easypdkprog.</summary>
    public string Path { get; }

    /// <summary>The chip in the socket, as easypdkprog's read writes it (Intel HEX); null for none that answers.</summary>
    public string? Chip
    {
        get => File.Exists(ChipFile) ? File.ReadAllText(ChipFile) : null;
        set
        {
            if (value is null)
            {
                File.Delete(ChipFile);
            }
            else
            {
                File.WriteAllText(ChipFile, value);
            }
        }
    }

    /// <summary>Makes every write fail with these lines and exit code -10, as easypdkprog's blank check does.</summary>
    public void WriteFails(params string[] said) =>
        File.WriteAllLines(System.IO.Path.Combine(Folder, "write-fails.txt"), said);

    /// <summary>Each run's arguments, as cmd's %* has them (quoted where they were).</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            var calls = System.IO.Path.Combine(Folder, "calls.txt");
            return File.Exists(calls) ? [.. File.ReadAllLines(calls).Select(line => line.TrimEnd())] : [];
        }
    }

    /// <summary>The file the last successful write was given; null when none was.</summary>
    public string? Written => File.Exists(System.IO.Path.Combine(Folder, "written.hex"))
        ? File.ReadAllText(System.IO.Path.Combine(Folder, "written.hex"))
        : null;

    private string ChipFile => System.IO.Path.Combine(Folder, "chip.hex");
}
