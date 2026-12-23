// chipsharp: the command line. It builds programs, and shows what they go through on the way:
//
//   chipsharp build <assembly.dll>   compiles the program for a target; prints the file it wrote (.exe, .uf2, ...)
//                                    and how much of the chip's flash and RAM the program takes
//   chipsharp flash <assembly.dll | image>
//                                    puts the program onto a board with its target's flasher (the Uno: ChipSharp's own
//                                    STK500 client, through its USB port; the Pico: a copy to its RPI-RP2 drive; the
//                                    PFS154: ChipSharp's own Easy PDK client, in a PdkSharp or Easy PDK programmer; an ESP32
//                                    board: ChipSharp's own ROM loader client; the Blue Pill: ChipSharp's own ST-LINK client;
//                                    the STM8S103: ChipSharp's own stlink-swim, through an ST-LINK; the CH32V003: ChipSharp's own wch-link,
//                                    through a WCH-LinkE); a .dll is built first, as build does, an image (.hex,
//                                    .uf2, .bin) is flashed as it is. A one-time programmable chip is checked first:
//                                    the program must run in chipsim (OtpRunCheck), and the chip is read (blank: written;
//                                    this program already: left as it is; anything else: refused)
//   chipsharp fuses -t <board> [--read] [--yes] [--port <port>] [--programmer usbasp]
//                                    writes the fuses the board file states ("fuses", by name) to an AVR chip flashed
//                                    through ISP (atmega328p-bare, atmega328p-bare-16mhz, attiny85), through ChipSharp's
//                                    own clients (ArduinoISP on --port, or a USBASP): says what changes and asks first
//                                    (--yes: without asking), then reads them back; with --read, says what the chip's
//                                    fuses are, by name. Never a board reached through a bootloader; never SPIEN off,
//                                    RSTDISBL on or DWEN on (src/ChipSharp.Flasher.Avrdude/Fuses)
//   chipsharp start -t <padauk board> [--port <port>] [--vdd <volts>]
//                                    runs the Padauk chip in the programmer's socket (easypdkprog's start): at 5.0 V, or
//                                    --vdd within the chip's datasheet's operating voltage; its serial port shown and
//                                    what is typed sent to it, until Ctrl+C, which switches the supplies off ('Q')
//   chipsharp run <assembly.dll | program.csbc> -t <board> [--live]
//                                    uploads the program's bytecode (a .dll compiled to it, as build --emit bytecode does) to the interpreter firmware on the board, over its
//                                    console's serial port (the live loader, src/ChipSharp.Live), runs it and shows its
//                                    console until Ctrl+C; with --live, each time the file changes (a build wrote it)
//                                    the new bytecode runs a moment later, without flashing the firmware
//   chipsharp check <assembly.dll>   whether ChipSharp can compile the program, and the methods it uses; if it
//                                    cannot, the C# features it uses that ChipSharp does not have yet, each with
//                                    where, when it is planned and what to do for now
//   chipsharp tir <assembly.dll>     the program's TIR, after the whole-program pass and the translation
//   chipsharp il <assembly.dll>      the IL of every method, ildasm style
//   chipsharp disasm <program.csbc>  a ChipSharp bytecode image (build --emit bytecode), as text
//   chipsharp run <program.csbc>     runs a bytecode image of the PC (host) in ChipSharp's reference VM
//   chipsharp targets list           every target
//   chipsharp targets show <name>    one target, with everything it inherits merged in
//   chipsharp setup -t <board> | --all
//                                    installs the tools the board needs to build and flash (its target file's "tools":
//                                    LLVM, Zig, avrdude, esptool, ...), each one that is not found where a build or a
//                                    flash looks, from setup\tools.json (next to chipsharp.exe): downloaded over https,
//                                    its SHA-256 checked, unpacked (never run) into the tools folder
//                                    (%LOCALAPPDATA%\ChipSharp\tools), where build and flash find it last; no PATH, no
//                                    registry, no installer; and says which drivers the board needs (setup installs none).
//                                    With --check it only says where each tool is, or that it is missing (exit code 1)
//   chipsharp --version              the version of chipsharp (its package's), and the commit it was built from
//
// Options: -t, --target <name>    with build: the target to build for (default: host); with flash, fuses and setup: the board (needed);
//                                with check and tir: check the program for it: what it has (a heap, a console) and its
//                                interrupts (with tir, put the handlers in them)
//          --port <port>          with flash: where the board is, a serial port (COM5) for an AVR or ESP board, the boot loader's
//                                 drive (E:\) for uf2-copy, the programmer's serial port (COM7) for a Padauk board, the
//                                 ST-LINK's serial number for stm8flash or stlink, the WCH-LinkE's serial number for wch-link
//                                 (its index too for wlink) (default: the one there is that looks like the board's); with run:
//                                 the serial port of the board's console; with fuses: ArduinoISP's serial port (needed without
//                                 --programmer usbasp)
//          --programmer usbasp    with flash: write a chip with no bootloader (an ISP target: attiny85, atmega328p-bare)
//                                 through a USBASP on USB in place of the target's own ISP programmer (an Uno running
//                                 ArduinoISP, on a serial port); avrdude -c usbasp, with no --port
//          --read                 with fuses: read the chip's fuses and say what they are, by name; write nothing
//          --yes                  with fuses: write without asking (for scripts)
//          --flasher <name>       with flash: another registered flasher in place of the one the target names: the
//                                 outside tool one of ChipSharp's own flashers replaced, such as wlink for the CH32V003
//                                 (whose target names wch-link); a name that is none lists those there are
//          --live                 with run: upload the program again each time its file changes, until Ctrl+C
//          --always               with run: upload the program even when the board runs it already
//          -o, --output <folder>  with build and flash: where to write the program (default: chipsharp-output\<target>)
//          --keep                 with build: also write the program's TIR and generated code (.ll) there
//          --verify-heap          with build: check the whole heap after every garbage collection, and stop the
//                                 program saying what is wrong when it is corrupted
//          --no-cache             with build: compile everything, not taking what was compiled before from the build
//                                 cache (%LOCALAPPDATA%\ChipSharp\cache, or $env:CHIPSHARP_CACHE), nor keeping it there
//          --engine <engine>      with build: native (the chip's own code) or interpreter (ChipSharp's bytecode, run by
//                                 the VM linked with the chip's runtime); default: the target's "engine", else native;
//                                 with check and tir, and -t: the program for a build with that engine
//          --backend own|sdcc     with build and check, on a Padauk target: ChipSharp's own code generator,
//                                 assembler and linker (own) or C and SDCC (sdcc); default: the target's
//                                 "padauk.backend" (own on the flash chips, sdcc on the OTP chips)
//          --live-loader          with build and --engine interpreter: a firmware for live upload (chipsharp run),
//                                 its VM for any program, with the chip's live loader
//          --quiet-notes          with build and check: leave out the notes (where .NET's text depends on the PC's
//                                 language settings and ChipSharp's does not; floats on a target that keeps SDCC's
//                                 own float routines, which are not IEEE 754's), which are written to standard error
//          --quiet-warnings       with build and check: leave out the warnings on pins the board allows with a caveat
//                                 (its file's "pinWarnings": a strapping pin, a microSD slot's line) and on arrays too
//                                 big for the stack the target reserves, which are written to standard error
//          --quiet-hints          with check: leave out the hints (a number the program passes that ChipSharp has a
//                                 name for: an I2C part's address, a colour, a Bluetooth company or UUID), which are
//                                 written to standard error
//          --details              with check: every place ChipSharp cannot compile on a line of its own, not by
//                                 feature, and every library method it can call, with its parameters; every note too
//          --method <name>        with il and tir: only the methods with this display name, e.g. Program.Main
//          --emit bytecode        with build: write the program as ChipSharp bytecode for the target (<program>.csbc),
//                                 the interpreter engine's, instead of the target's program; with check and tir, and
//                                 -t: the program for that bytecode, as with --engine interpreter
//          --all                  with setup: every board's tools
//          --check                with setup: only say where each tool is, or that it is missing, and the drivers
//          --with-emulators       with setup: the emulators' tools too (Arduino's AVR core for the AVR bootloader runs,
//                                 Raspberry Pi's RP2350 boot ROM for chipsim rp2350, Espressif's QEMU, Renode)
//          --with-wifi            with setup: what a program that uses Wifi, Ble, EspNow, ThreadNetwork, Zigbee or
//                                 Ethernet builds with too, on a board that builds one with ESP-IDF (ESP-IDF, its GCC,
//                                 CMake, Ninja and a Python: about 0.8 GB)
//          --with-fallback        with setup: the outside tools the board's own flasher replaced too (probe-rs where
//                                 the flasher is stlink), which flash --flasher <tool> runs instead
//          --tools-dir <folder>   with setup: where the tools go (default: $env:CHIPSHARP_TOOLS, then
//                                 %LOCALAPPDATA%\ChipSharp\tools)
//          --manifest <file>      with setup: the list of tools (default: setup\tools.json next to chipsharp.exe)
//          --targets <folder>     (default: $env:CHIPSHARP_TARGETS, then the targets folder next to chipsharp.exe)

using System.Globalization;
using System.Reflection;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Cli;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Flasher.Avrdude.Fuses;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Shared;
using ChipSharp.Ir;
using ChipSharp.Live;
using ChipSharp.Setup;
using ChipSharp.Targets;

try
{
    var rest = new List<string>(args);
    var folder = TakeOption(rest, "--targets")
        ?? Environment.GetEnvironmentVariable(TargetLoader.EnvironmentVariable)
        ?? Path.Combine(AppContext.BaseDirectory, "targets");
    var methodName = TakeOption(rest, "--method");
    var target = TakeOption(rest, "--target", "-t");
    var output = TakeOption(rest, "--output", "-o");
    var keep = TakeFlag(rest, "--keep");
    var verifyHeap = TakeFlag(rest, "--verify-heap");
    var details = TakeFlag(rest, "--details");
    var noCache = TakeFlag(rest, "--no-cache");
    var quietNotes = TakeFlag(rest, "--quiet-notes");
    var quietWarnings = TakeFlag(rest, "--quiet-warnings");
    var quietHints = TakeFlag(rest, "--quiet-hints");
    var port = TakeOption(rest, "--port");
    var programmer = TakeOption(rest, "--programmer");
    var flasherName = TakeOption(rest, "--flasher");
    var readFuses = TakeFlag(rest, "--read");
    var yes = TakeFlag(rest, "--yes");
    var vdd = TakeOption(rest, "--vdd");
    var engine = TakeOption(rest, "--engine");
    var backend = TakeOption(rest, PadaukBackends.Option);
    var liveLoader = TakeFlag(rest, "--live-loader");
    var live = TakeFlag(rest, "--live");
    var always = TakeFlag(rest, "--always");
    var everyBoard = TakeFlag(rest, "--all");
    var checkOnly = TakeFlag(rest, "--check");
    var withEmulators = TakeFlag(rest, "--with-emulators");
    var withWifi = TakeFlag(rest, "--with-wifi");
    var withFallback = TakeFlag(rest, "--with-fallback");
    var toolsDir = TakeOption(rest, "--tools-dir");
    var manifestPath = TakeOption(rest, "--manifest");
    var emit = TakeOption(rest, "--emit") switch
    {
        null or "native" => BuildEmit.Native,
        "bytecode" => BuildEmit.Bytecode,
        var other => throw new ChipSharpException($"--emit {other}: write --emit bytecode, or leave it out for the target's program."),
    };

    // build, and flash of a .dll: builds the program for the target, prints the file it wrote (and those kept) and how
    // much of the chip it takes; returns the file
    string Build(string path, string targetName)
    {
        var result = ChipSharpBuilder.Build(path, new BuildOptions
        {
            Target = targetName,
            TargetsFolder = folder,
            OutputFolder = output,
            KeepIntermediates = keep,
            VerifyHeap = verifyHeap,
            UseCache = !noCache,
            Engine = engine,
            Backend = backend,
            LiveLoader = liveLoader,
            Emit = emit,
        });
        if (!quietNotes)
        {
            WriteNotes(result.NoteGroups.Select(group => group.Line).Concat(result.ToolNotes));
        }

        if (!quietWarnings)
        {
            WriteWarnings(result.WarningGroups.Select(group => group.Line));
        }

        Console.WriteLine(result.OutputPath);
        foreach (var (variantPath, _) in result.Variants)
        {
            Console.WriteLine(variantPath);
        }

        foreach (var file in result.IntermediatePaths)
        {
            Console.WriteLine(file);
        }

        if (result.BuildLine is { } which)
        {
            Console.WriteLine(which);
        }

        Console.WriteLine(result.Memory.Text);
        if (result.Storage is { } storage)
        {
            Console.WriteLine(storage.Text);
            if (storage.Warning is { } warning)
            {
                Console.Error.WriteLine($"warning: {warning}");
            }
        }

        if (result.ImagesLine is { } images)
        {
            Console.WriteLine(images);
        }

        return result.FlashPath;
    }

    // run on a board: the program's bytecode for it, a .csbc as it is, a .dll compiled to bytecode for the board as
    // build --emit bytecode compiles it (into the output folder)
    byte[] Bytecode(string path, string targetName)
    {
        if (string.Equals(Path.GetExtension(path), ".csbc", StringComparison.OrdinalIgnoreCase))
        {
            return File.ReadAllBytes(path);
        }

        if (!string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException($"'{path}' is not a program chipsharp run takes: give its .dll, or its bytecode (a .csbc).");
        }

        var result = ChipSharpBuilder.Build(path, new BuildOptions
        {
            Target = targetName,
            TargetsFolder = folder,
            OutputFolder = output,
            UseCache = !noCache,
            Emit = BuildEmit.Bytecode,
        });
        return File.ReadAllBytes(result.OutputPath);
    }

    // check and tir: the engine of the build they look at the program for, found as build finds it (--emit bytecode,
    // or a target whose backend is the bytecode: the interpreter's; else --engine, else the target's "engine", else
    // native); null with no target, and then --engine and --emit bytecode are an error: they are a target's build's
    string? EngineFor(TargetDescription? forTarget, string command)
    {
        if (forTarget is null)
        {
            var option = emit == BuildEmit.Bytecode ? "--emit bytecode" : engine is null ? null : $"--engine {engine}";
            return option is null
                ? null
                : throw new ChipSharpException($"chipsharp {command} {option} looks at the program for a target's build: " +
                    "give the target too, with -t (e.g. -t pico).");
        }

        var named = Engines.Of(new BuildOptions { Target = forTarget.Name, Engine = engine }, forTarget);
        return emit == BuildEmit.Bytecode || string.Equals(forTarget.Backend, "bytecode", StringComparison.OrdinalIgnoreCase)
            ? Engines.Interpreter
            : named;
    }

    switch (rest)
    {
        case ["build", var path]:
        {
            Build(path, target ?? BuildOptions.DefaultTarget);
            return 0;
        }

        case ["flash", var path]:
        {
            // the board first: a target with no flasher fails before anything is built
            var targets = new TargetLoader(folder);
            if (target is null)
            {
                throw new ChipSharpException(
                    $"chipsharp flash needs the board to flash, with -t (e.g. -t uno): {ChipSharpFlasher.Boards(targets)}.");
            }

            var board = ChipSharpFlasher.LoadTarget(targets, target);
            var image = string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase)
                ? Build(path, board.Name)
                : path;
            // a one-time programmable chip is written once, for good: the program must fit it and run in its simulator
            // first (then the flasher reads the chip: a blank one is written, one with this program left as it is)
            if (OtpRunCheck.Run(image, board) is { } ran)
            {
                Console.WriteLine(ran);
            }

            await ChipSharpFlasher.FlashAsync(image, board, new FlashOptions(port, programmer, flasherName), new LinesProgress());
            return 0;
        }

        case ["fuses"]:
        {
            // an AVR chip flashed through ISP: its fuses as its board file states them, or read and said by name
            var targets = new TargetLoader(folder);
            if (target is null)
            {
                throw new ChipSharpException("chipsharp fuses needs the board whose chip's fuses to write or read, with -t " +
                    "(atmega328p-bare, atmega328p-bare-16mhz or attiny85).");
            }

            var board = ChipSharpFlasher.LoadTarget(targets, target);
            var options = new FlashOptions(port, programmer, flasherName);
            var fuses = new AvrFuseProgrammer();
            if (readFuses)
            {
                foreach (var line in fuses.Read(board, options, new LinesProgress()))
                {
                    Console.WriteLine(line);
                }

                return 0;
            }

            // what the board file asks, checked before anything is asked or opened
            AvrFuseProgrammer.Plan(board, options);
            if (!yes && Console.IsInputRedirected)
            {
                throw new ChipSharpException("chipsharp fuses asks before it writes, and nothing can answer here (the input " +
                    "is not a terminal): add --yes to write without asking. Nothing was read or written.");
            }

            fuses.Write(board, options, () =>
            {
                if (yes)
                {
                    return true;
                }

                Console.Write("Write them? [y/N] ");
                var answer = Console.ReadLine()?.Trim();
                return string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
            }, Console.WriteLine, new LinesProgress());
            return 0;
        }

        case ["start"]:
        {
            // a Padauk chip in a programmer's socket runs there, its serial port shown (easypdkprog's start)
            var targets = new TargetLoader(folder);
            if (target is null)
            {
                throw new ChipSharpException("chipsharp start needs the Padauk board whose chip is in the programmer's socket, " +
                    "with -t (e.g. -t pfs154-bare).");
            }

            var board = ChipSharpFlasher.LoadTarget(targets, target);
            if (!PdkStart.IsPadaukBoard(board))
            {
                throw new ChipSharpException($"chipsharp start runs a chip in a programmer's socket; a {board.Name} runs its " +
                    "program after chipsharp flash: open its port in a serial terminal.");
            }

            var chip = PdkProgramming.Of(board);
            var millivolts = PdkStart.Millivolts(chip, vdd, board.Name);
            using var cancel = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cancel.Cancel();
            };
            using var link = new EasyPdkClientFlasher().OpenProgrammer(port, new LinesProgress());
            PdkStart.Run(link, chip, millivolts, Console.OpenStandardOutput(), Console.OpenStandardInput(), Console.Error.WriteLine,
                cancel.Token);
            return 0;
        }

        case ["run", var path] when target is not null || live:
        {
            var targets = new TargetLoader(folder);
            if (target is null)
            {
                throw new ChipSharpException(
                    $"chipsharp run needs the board the interpreter firmware is on, with -t (e.g. -t pico): {LiveBoards(targets)}.");
            }

            var board = ChipSharpFlasher.LoadTarget(targets, target);
            if (DefaultComponents.LiveLoader(board.Runtime) is null)
            {
                throw new ChipSharpException(
                    $"Target '{board.Name}' has no live loader (its runtime, {board.Runtime}, has none): {LiveBoards(targets)}.");
            }

            using var cancel = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cancel.Cancel();
            };
            LiveRunner.Run(new LiveRunOptions { ProgramPath = path, Target = board, Port = port, Watch = live, Always = always },
                file => Bytecode(file, board.Name), name => SerialLiveLink.Open(name), SerialPorts.List, Console.Out, Console.Error,
                cancel.Token);
            return 0;
        }

        case ["tir", var path]:
        {
            var translatedFor = target is null ? null : PadaukBackends.Apply(new TargetLoader(folder).Load(target), backend);
            var module = ChipSharpBuilder.Translate(path, translatedFor, EngineFor(translatedFor, "tir"));
            if (methodName is null)
            {
                Console.Write(TirPrinter.Print(module));
                return 0;
            }

            var functions = module.Functions.Where(f => string.Equals(f.Name, methodName, StringComparison.Ordinal)).ToList();
            if (functions.Count == 0)
            {
                throw new ChipSharpException(IlAssembly.Load(path).FindMethods(methodName).Count > 0
                    ? $"'{methodName}' is in {path} but not in the program: the entry point never calls it, so it is not compiled."
                    : $"{path} has no method named '{methodName}' (write it as Type.Method, e.g. Program.Main).");
            }

            Console.Write(string.Join("\n", functions.Select(TirPrinter.Print)));
            return 0;
        }

        case ["disasm", var path]:
        {
            Console.Write(ChipSharp.Bytecode.Disassembler.Text(ReadImage(path)));
            return 0;
        }

        case ["run", var path] when target is null && !live:
        {
            var run = ChipSharp.Bytecode.Vm.ReferenceVm.Run(ReadImage(path).Bytes, new ChipSharp.Bytecode.Vm.VmOptions
            {
                InputReader = Console.In,
            });
            using (var stdout = Console.OpenStandardOutput())
            {
                stdout.Write(run.Output);
            }

            Console.Error.Write(run.Errors);
            return run.ExitCode;
        }

        case ["targets", "list"]:
        {
            foreach (var targetName in new TargetLoader(folder).Names)
            {
                Console.WriteLine(targetName);
            }

            return 0;
        }

        case ["targets", "show", var name]:
        {
            Print(new TargetLoader(folder).Load(name));
            return 0;
        }

        case ["setup"]:
        {
            var targets = new TargetLoader(folder);
            if (target is null == !everyBoard)
            {
                throw new ChipSharpException(target is null
                    ? "chipsharp setup needs the board to set up, with -t (e.g. -t uno), or --all for every board's tools " +
                      "(chipsharp targets list names the boards)."
                    : "chipsharp setup takes the board (-t) or --all, not both.");
            }

            List<TargetDescription> boards = everyBoard ? [.. targets.Names.Select(targets.Load)] : [targets.Load(target!)];
            var defaultRoot = InstalledTools.Root(Environment.GetEnvironmentVariable);
            var root = toolsDir is not null
                ? Path.GetFullPath(toolsDir)
                : defaultRoot ?? throw new ChipSharpException(
                    $"There is no tools folder: {(OperatingSystem.IsWindows() ? "LOCALAPPDATA" : "HOME")} is not set. Give one with " +
                    $"--tools-dir, or set {InstalledTools.RootVariable}.");

            // this run's finders look where the tools go (this process alone: nothing is set for any other)
            Environment.SetEnvironmentVariable(InstalledTools.RootVariable, root);
            var manifest = ToolManifest.Load(manifestPath ?? ToolManifest.DefaultPath(AppContext.BaseDirectory));
            var command = (everyBoard ? "chipsharp setup --all" : $"chipsharp setup -t {boards[0].Name}") +
                (withEmulators ? " --with-emulators" : "") + (withWifi ? " --with-wifi" : "") + (withFallback ? " --with-fallback" : "") +
                (toolsDir is null ? "" : $" --tools-dir {ChipSharpQuoted(root)}");
            var request = new SetupRequest
            {
                What = everyBoard ? "every board" : boards[0].Name,
                Command = command,
                Targets = boards,
                WithEmulators = withEmulators,
                WithWifi = withWifi,
                WithFallback = withFallback,
                Manifest = manifest,
                ToolsRoot = root,
                DefaultRoot = defaultRoot,
            };
            if (checkOnly)
            {
                return ChipSharpSetup.Check(request, new ToolLocator(), new DriverCheck(), Console.Out);
            }

            using var cancel = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cancel.Cancel();
            };
            using var downloads = new HttpsDownloadSource();
            try
            {
                return await ChipSharpSetup.InstallAsync(request, new ToolLocator(), new DriverCheck(), downloads, Console.Out,
                    DownloadProgress(), cancel.Token);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // Ctrl+C: the tool under way has let go of its lock and deleted what it had done (ToolInstaller's finally);
                // the exit code is a shell's for a program Ctrl+C stopped, 128 + SIGINT
                if (!Console.IsOutputRedirected)
                {
                    Console.Write($"\r{new string(' ', 40)}\r");
                }

                Console.Error.WriteLine($"stopped: {command} was stopped (Ctrl+C); the tools it installed stay, and what was " +
                    "half done is deleted: run it again to finish.");
                return 130;
            }
        }

        case ["--version"]:
        {
            Console.WriteLine($"chipsharp {ChipSharpVersion()}");
            return 0;
        }

        case ["il", var path]:
        {
            var assembly = IlAssembly.Load(path);
            if (methodName is null)
            {
                Console.Write(IlPrinter.Print(assembly));
                return 0;
            }

            var methods = assembly.FindMethods(methodName);
            if (methods.Count == 0)
            {
                throw new ChipSharpException($"{path} has no method named '{methodName}' (write it as Type.Method, e.g. Program.Main).");
            }

            Console.Write(IlPrinter.Print(methods));
            return 0;
        }

        case ["check", var path]:
        {
            var checkedFor = target is null ? null : PadaukBackends.Apply(new TargetLoader(folder).Load(target), backend);
            if (target is null && backend is not null)
            {
                throw new ChipSharpException($"{PadaukBackends.Option} {backend} goes with -t <padauk board>: it chooses a Padauk target's back end.");
            }

            // for the engine a build of the target would use: the interpreter does not have all of the native code's C#
            var analysis = WholeProgramPass.Check(IlAssembly.Load(path), checkedFor, EngineFor(checkedFor, "check"));
            if (!analysis.IsSupported)
            {
                throw new ChipSharpException(details ? analysis.Details : analysis.Summary);
            }

            var count = analysis.Methods.Count == 1
                ? "1 method"
                : string.Create(CultureInfo.InvariantCulture, $"{analysis.Methods.Count} methods");
            var forTarget = checkedFor is null ? "" : $" for target '{checkedFor.Name}'";
            Console.WriteLine($"{path}: ChipSharp compiles it{forTarget}. The program uses {count}, entry point first:");
            foreach (var method in analysis.Methods)
            {
                var handler = analysis.InterruptHandlers.FirstOrDefault(h => h.Method == method);
                var handles = handler is null ? "" : $" (handles the {handler.Event} event)";
                Console.WriteLine($"  {CSharpNames.Method(method)}{handles}");
            }

            if (!quietNotes)
            {
                WriteNotes(details ? analysis.Notes.Select(note => note.Line) : analysis.NoteGroups.Select(group => group.Line));
            }

            if (!quietWarnings)
            {
                WriteWarnings(details
                    ? analysis.Warnings.Select(warning => warning.Line)
                    : analysis.WarningGroups.Select(group => group.Line));
            }

            if (!quietHints)
            {
                WriteHints(details ? analysis.Hints.Select(hint => hint.Line) : analysis.HintGroups.Select(group => group.Line));
            }

            return 0;
        }

        default:
        {
            Console.WriteLine("""
                usage:
                  chipsharp build <assembly.dll> [-t|--target <name>] [-o|--output <folder>] [--keep] [--verify-heap]
                                  [--no-cache] [--quiet-notes] [--quiet-warnings] [--engine native|interpreter]
                                  [--backend own|sdcc] [--live-loader] [--emit bytecode]
                  chipsharp flash <assembly.dll | image.hex | image.uf2 | image.bin> -t|--target <board> [--port <port>]
                                  [--programmer usbasp] [--flasher <name>] [build's options, for a .dll]
                  chipsharp run <assembly.dll | program.csbc> -t|--target <board> [--live] [--port <port>] [--always]
                  chipsharp fuses -t|--target <board> [--read] [--yes] [--port <port>] [--programmer usbasp]
                  chipsharp start -t|--target <padauk board> [--port <port>] [--vdd <volts>]
                  chipsharp check <assembly.dll> [--details] [-t|--target <name>] [--engine native|interpreter]
                                  [--backend own|sdcc] [--emit bytecode] [--quiet-notes] [--quiet-warnings] [--quiet-hints]
                  chipsharp tir <assembly.dll> [--method <name>] [-t|--target <name>] [--engine native|interpreter]
                  chipsharp il <assembly.dll> [--method <name>]
                  chipsharp targets list
                  chipsharp targets show <name>
                  chipsharp setup -t|--target <board> | --all [--check] [--with-emulators] [--with-wifi]
                                  [--with-fallback] [--tools-dir <folder>] [--manifest <file>]
                  chipsharp disasm <program.csbc>
                  chipsharp run <program.csbc>
                  chipsharp --version
                options:
                  -t, --target <name>     build: the target to build for (default: host); flash, fuses: the board; check,
                                          tir: the target to check the program for: its heap, console and interrupts;
                                          setup: the board whose tools to install
                  --port <port>           flash: the board's serial port (an AVR or ESP board: COM5) or boot drive (uf2-copy:
                                          E:\), the programmer's port (a Padauk board: COM7), the ST-LINK's serial
                                          number (stm8flash, stlink), the WCH-LinkE's serial number (wch-link; its index
                                          too for wlink); by
                                          default the one there is that looks like the board's; run: the serial port
                                          of the board's console; fuses: ArduinoISP's port (needed, but with a USBASP)
                  --programmer usbasp     flash: write a chip with no bootloader (attiny85, atmega328p-bare,
                                          atmega328p-bare-16mhz) through a USBASP on USB, in place of the target's
                                          own ISP programmer (an Uno running ArduinoISP); no --port; fuses: the same
                  --read                  fuses: read the chip's fuses and say what they are, by name; write nothing
                  --yes                   fuses: write the board file's fuses without asking (for scripts)
                  --flasher <name>        flash: another flasher in place of the target's: the outside tool its own
                                          replaced (wlink for the CH32V003, whose target names wch-link)
                  --vdd <volts>           start: the supply the Padauk chip runs at (default 5.0 V), within its
                                          datasheet's operating voltage (the target's "programming.run")
                  --live                  run: upload the program again each time its file changes (a build wrote
                                          it): the new bytecode runs a moment later, without flashing the firmware
                  --always                run: upload the program even when the board runs it already
                  -o, --output <folder>   build, flash: where to write the program (default: chipsharp-output\<target>)
                  --keep                  build: also write the program's TIR (.tir) and generated code (.ll) there
                  --verify-heap           build: check the whole heap after every garbage collection
                  --no-cache              build: compile everything, without the build cache (%LOCALAPPDATA%\ChipSharp\cache,
                                          or set CHIPSHARP_CACHE)
                  --engine <engine>       build: native (the chip's own code) or interpreter (bytecode run by the
                                          VM); default: the target's "engine", else native; check, tir, with -t:
                                          the engine to look at the program for
                  --backend own|sdcc      build, check, on a Padauk target: ChipSharp's own code generator (own)
                                          or C and SDCC (sdcc); default: the target's "padauk.backend" (own on
                                          the flash chips, sdcc on the OTP chips)
                  --quiet-notes           build, check: leave out the notes on text that .NET reads, writes, compares
                                          or cases by the PC's language settings, and ChipSharp the same everywhere,
                                          and on floats in SDCC's own routines ("c": { "floatRoutines": "sdcc" })
                  --quiet-warnings        build, check: leave out the warnings on pins the board allows with a caveat
                                          (its file's "pinWarnings": a strapping pin, a microSD slot's line) and on
                                          arrays too big for the stack the target reserves
                  --quiet-hints           check: leave out the hints on numbers ChipSharp has a name for (an I2C
                                          part's address, a colour, a Bluetooth company or UUID)
                  --details               check: list every place ChipSharp cannot compile, not one line per C#
                                          feature, and every library method it can call; every note too
                  --method <name>         tir, il: only the methods with this display name, e.g. Program.Main
                  --emit bytecode         build: write ChipSharp bytecode for the target (<program>.csbc) instead;
                                          check, tir, with -t: the program for it (as --engine interpreter)
                  --all                   setup: every board's tools
                  --check                 setup: only say where each tool is, or that it is missing (exit code 1),
                                          and the drivers the board needs
                  --with-emulators        setup: the emulators' tools too (Arduino's AVR core, the RP2350's boot ROM,
                                          Espressif's QEMU, Renode)
                  --with-wifi             setup: what a program that uses Wifi, Ble, EspNow, ThreadNetwork,
                                          Zigbee or Ethernet builds with too, on a board that builds one with
                                          ESP-IDF (the ESP32 family's): ESP-IDF and its tools, about 0.8 GB
                  --with-fallback         setup: the outside tools the board's own flasher replaced too (esptool
                                          where it is esp-rom), for flash --flasher <tool>
                  --tools-dir <folder>    setup: where the tools go (default: %LOCALAPPDATA%\ChipSharp\tools, or set
                                          CHIPSHARP_TOOLS, which build and flash read too)
                  --manifest <file>       setup: the list of tools to download (default: setup\tools.json next to
                                          chipsharp.exe)
                  --targets <folder>      where the target files are (or set CHIPSHARP_TARGETS)
                chipsharp setup -t <board> installs what the board needs to build and flash (LLVM, Zig, avrdude, ...)
                into the tools folder, its SHA-256 checked, nothing run: build and flash look there after every other
                place below.
                build finds LLVM's clang in its install folder or on the PATH, or set CHIPSHARP_LLVM_BIN to its bin folder.
                For an AVR (the Arduino Uno: -t uno) it runs the clang inside Zig: set CHIPSHARP_ZIG to zig.exe.
                flash -t uno talks to the board's bootloader itself (avr-serial); --flasher avrdude runs avrdude: from
                the PATH, the Arduino IDE's, or set CHIPSHARP_AVRDUDE to avrdude.exe.
                flash -t pfs154-bare talks to the programmer itself (easypdk-client: PdkSharp, or free-pdk's Easy PDK
                firmware 1.3); --flasher easypdkprog runs easypdkprog: from the PATH, D:\Tools\easypdkprog, or set
                CHIPSHARP_EASYPDKPROG. Without --port, the port with ST's USB ids (0483:5740), else the USB serial port
                that answers its version request; chipsharp start -t pfs154-bare then runs the chip in the socket. A one-time
                programmable chip (its target's program memory has "otp": true) is written once, for good, so flash
                checks first: the program must run in ChipSharp's simulator, then the chip is read: a blank
                one is written, one that holds this program already is left as it is, any other is refused. flash -t
                stm8s103-board talks to the ST-LINK itself (stlink-swim); --flasher stm8flash runs stm8flash: from the
                PATH, D:\Tools\stm8flash, sduino's, or set CHIPSHARP_STM8FLASH. A CH32V003 board's flash talks to the
                WCH-LinkE itself (wch-link); --flasher wlink runs wlink: from the PATH, D:\Tools\wlink, Cargo's bin, or
                set CHIPSHARP_WLINK (--flasher minichlink: CHIPSHARP_MINICHLINK). The STM32 boards' flash talks to the
                ST-LINK itself (stlink; --flasher probe-rs, CHIPSHARP_PROBE_RS), the Digispark's to its bootloader
                (micronucleus-usb; --flasher micronucleus, CHIPSHARP_MICRONUCLEUS), and a USBASP is ChipSharp's own too
                (--programmer usbasp; --flasher avrdude). With CHIPSHARP_USB_TRACE=<file> those write every USB transfer
                to the file.
                """);
            return 2;
        }
    }
}
catch (ChipSharpException e)
{
    Console.Error.WriteLine($"error: {e.Message}");
    return 1;
}

// "the boards with the live loader: pico, uno": the complete targets whose runtime has one.
static string LiveBoards(TargetLoader targets)
{
    var boards = new List<string>();
    foreach (var name in targets.Names)
    {
        try
        {
            var board = targets.Load(name);
            if (board.IsComplete && !string.IsNullOrWhiteSpace(board.Flasher) && DefaultComponents.LiveLoader(board.Runtime) is not null)
            {
                boards.Add(board.Name);
            }
        }
        catch (ChipSharpException)
        {
            // a broken target file elsewhere is not this run's problem
        }
    }

    return boards.Count == 0 ? "no board has one" : $"the boards with the live loader: {string.Join(", ", boards)}";
}

// A path as a command line writes it: in quotes when it has a space.
static string ChipSharpQuoted(string path) => path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path;

// setup's download progress on a terminal: the share done, on one line written over (none when the output is redirected)
static Action<long, long?>? DownloadProgress()
{
    if (Console.IsOutputRedirected)
    {
        return null;
    }

    var shown = -1L;
    return (done, total) =>
    {
        var step = total is > 0 ? done * 100 / total.Value : done >> 20;
        if (step == shown)
        {
            return;
        }

        shown = step;
        var text = total is > 0
            ? string.Create(CultureInfo.InvariantCulture, $"    {step}% of {Sizes.Text(total.Value)}")
            : $"    {Sizes.Text(done)}";
        Console.Write($"\r{text,-40}");
        if (total is > 0 && done >= total.Value)
        {
            Console.Write($"\r{new string(' ', 40)}\r");
        }
    };
}

// The version of this chipsharp, its package's (0.1.0, or 0.1.0-dev.2612061200 for a local pack), and the
// commit it was built from when the build knew it: "0.1.0 (commit 945006a)".
static string ChipSharpVersion()
{
    var version = typeof(LinesProgress).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";
    var plus = version.IndexOf('+', StringComparison.Ordinal);
    if (plus < 0)
    {
        return version;
    }

    var commit = version[(plus + 1)..];
    return $"{version[..plus]} (commit {commit[..Math.Min(7, commit.Length)]})";
}

// Writes notes to standard error, as errors are: "note: " and the note, one a line. Notes do not stop anything.
static void WriteNotes(IEnumerable<string> notes)
{
    foreach (var note in notes)
    {
        Console.Error.WriteLine($"note: {note}");
    }
}

// Writes the warnings (the pins', the arrays' on the stack) to standard error, after the notes: "warning: " and the
// warning, one a line. Warnings do not stop anything.
static void WriteWarnings(IEnumerable<string> warnings)
{
    foreach (var warning in warnings)
    {
        Console.Error.WriteLine($"warning: {warning}");
    }
}

// Writes check's hints to standard error, after the warnings: "hint: " and the hint, one a line: a number the program
// passes that ChipSharp has a name for (an I2C part's address, a colour, a Bluetooth company or UUID). Hints do not stop
// anything, and build does not write them.
static void WriteHints(IEnumerable<string> hints)
{
    foreach (var hint in hints)
    {
        Console.Error.WriteLine($"hint: {hint}");
    }
}

// Removes an option and its value from args; names are its spellings, e.g. --target and -t.
// A bytecode image read from a file, checked; a file that is none says why.
static ChipSharp.Bytecode.BytecodeImage ReadImage(string path)
{
    try
    {
        return ChipSharp.Bytecode.BytecodeImage.Read(File.ReadAllBytes(path));
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
    {
        throw new ChipSharpException($"{path}: {e.Message}", e);
    }
}

static string? TakeOption(List<string> args, params string[] names)
{
    var i = args.FindIndex(a => names.Contains(a, StringComparer.OrdinalIgnoreCase));
    if (i < 0)
    {
        return null;
    }

    if (i == args.Count - 1)
    {
        throw new ChipSharpException($"{args[i]} needs a value.");
    }

    var value = args[i + 1];
    args.RemoveRange(i, 2);
    return value;
}

// Removes an option that takes no value, e.g. --keep, from args; true when it was there.
static bool TakeFlag(List<string> args, string name) =>
    args.RemoveAll(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) > 0;

static void Print(TargetDescription t)
{
    static void Row(string label, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            Console.WriteLine($"  {label,-13}{value}");
        }
    }

    static string Bytes(ulong n) => n switch
    {
        >= 1UL << 20 when n % (1UL << 20) == 0 => $"{n >> 20} MB",
        >= 1UL << 10 when n % (1UL << 10) == 0 => $"{n >> 10} KB",
        _ => $"{n} bytes",
    };

    Console.WriteLine($"Target {t.Name}   ({string.Join(" -> ", t.InheritanceChain)})");
    Row("backend", t.Backend);
    Row("toolchain", t.Toolchain);
    Row("runtime", t.Runtime);
    Row("triple", t.Triple);
    Row("cpu", t.Cpu);
    Row("march", t.Setting("march")); // a RISC-V chip's instruction set and ABI, for clang's -march and -mabi
    Row("mabi", t.Setting("mabi"));
    Row("pointer size", $"{t.PointerSize} bytes, {t.Endian.ToString().ToLowerInvariant()} endian");
    Row("image", t.Image);
    Row("flasher", t.Flasher);
    if (t.Memory.Count > 0)
    {
        Console.WriteLine("  memory");
        foreach (var (name, region) in t.Memory)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"    {name,-11}0x{region.Origin:X8}  {Bytes(region.Size)}"));
        }
    }

    Row("capabilities", string.Join(", ", t.Capabilities.Select(c => $"{c.Key}={c.Value}")));
    Row("pins", string.Join(", ", t.Pins.Select(p => $"{p.Key}={p.Value}")));
    Row("interrupts", string.Join(", ", Interrupts.ForTarget(t).Values.Select(i => $"{i.Event}=IRQ {i.Number}")));
    Row("incomplete", t.IsComplete
        ? null
        : $"{string.Join(", ", t.MissingValues)} (a target that inherits this one must set it; build a board instead)");
}

/// <summary>Writes each stage of a flash on a line of its own, as it comes (what runs, then what happened).</summary>
internal sealed class LinesProgress : IProgress<FlashProgress>
{
    public void Report(FlashProgress value) => Console.WriteLine(value.Stage);
}
