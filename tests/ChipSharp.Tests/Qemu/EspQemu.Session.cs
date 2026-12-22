using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Tests.Qemu;

internal static partial class EspQemu
{
    /// <summary>One run: the QEMU process, its sockets, and the state of the run.</summary>
    private sealed class Session(QemuOptions options, ElfFile? elf, string folder) : IAsyncDisposable
    {
        /// <summary>The polls in a row with the instruction count standing still that make the CPUs asleep for good.</summary>
        private const int StillPolls = 5;

        /// <summary>The size of TCG's buffer of translated code, in MB (-accel tcg,tb-size).</summary>
        private const int TranslationBufferMegabytes = 64;

        private readonly List<string> _notes = [];
        private readonly List<TcpListener> _listeners = [];
        private readonly List<Socket> _uarts = [];
        private readonly List<(MemoryStream Bytes, Task Drain)> _received = [];
        private readonly Stopwatch _wall = new();
        private Process? _process;
        private Task<string>? _errors;
        private bool _appCpuAtReset;
        private int _appCpuRan;
        private GdbRemote? _gdb;
        private QmpClient? _qmp;

        private string UartFile(int uart) => Path.Combine(folder, $"uart{uart}.log");

        private string LogFile => Path.Combine(folder, "qemu.log");

        private QemuMachine Machine => options.Machine;

        public async Task<QemuRun> RunAsync()
        {
            var riscV = Machine.Architecture == QemuArchitecture.RiscV32;
            var halts = elf is null ? []
                : options.EspIdf ? Entry(elf, options.HaltFunction)
                : riscV ? RiscVStops.Halts(elf, options.HaltFunction) : XtensaStops.Halts(elf, options.HaltFunction);
            var failures = elf is null ? []
                : options.EspIdf ? Entry(elf, options.FailureFunction)
                : riscV ? RiscVStops.Failures(elf, options.FailureFunction) : XtensaStops.Failures(elf, options.FailureFunction);
            if (elf is null)
            {
                _notes.Add("no ELF: the run sees no entry and no stop, and UART0 is all the program's.");
            }
            else if (halts.Count == 0)
            {
                _notes.Add(options.EspIdf
                    ? $"the ELF has no {options.HaltFunction}: the program's end is not seen."
                    : $"no {(riscV ? "wfi" : "WAITI")} was found in {options.HaltFunction} (or what it calls): the program's end is not seen.");
            }

            if (elf is not null && failures.Count == 0)
            {
                _notes.Add(options.EspIdf
                    ? $"the ELF has no {options.FailureFunction}: its failure stop is not seen."
                    : $"no {(riscV ? "ebreak" : "BREAK")} was found in {options.FailureFunction} (or what it calls): its failure stop is not seen.");
            }

            await StartAsync();
            var gdb = _gdb!;
            _wall.Start();
            if (options.Kernel is not null)
            {
                await ParkAppCpuAsync();
            }

            long bootIcount = 0;
            var marks = new long[UartCount];
            if (elf is not null)
            {
                // the ROM's boot (or none, from an ELF): up to the program's entry, where its output starts
                await gdb.BreakAtAsync(elf.Entry, Reply);
                await gdb.SendAsync("c");
                var boot = await WaitAsync(0, options.BootMilliseconds, null, _wall);
                if (boot.Gone)
                {
                    return await EndAsync(null, "", null, 0, 0, 0, null, null);
                }

                bootIcount = await IcountAsync();
                if (boot.End is not null || await PcAsync() != elf.Entry)
                {
                    var why = boot.End switch
                    {
                        End.Said => $"the console said {Said()}",
                        End.Asleep => "the CPUs sleep with nothing to wake them",
                        End.WallClock => $"the wall clock ran out ({options.WallClock.TotalSeconds} s)",
                        _ => $"{options.BootMilliseconds} ms passed",
                    };
                    return await EndAsync(boot.End == End.Said ? QemuStop.Said : QemuStop.TimeUp,
                        $"the program never started: {why} before its entry 0x{elf.Entry:x8}", null, bootIcount, bootIcount,
                        bootIcount, null, null);
                }

                // where each UART's output starts: what its file holds now
                marks = [.. Enumerable.Range(0, UartCount).Select(uart => (long)Logged(UartFile(uart)).Length)];
                if (options.Flash is not null && !options.EspIdf)
                {
                    await ParkAppCpuAsync();
                }

                // whether the parked APP CPU has still to run its one WAITI (see EndAsync); an ESP-IDF app parks none
                _appCpuAtReset = !options.EspIdf && await AppCpuAtResetAsync();
                await gdb.ClearBreakAsync(elf.Entry, Reply);
            }

            foreach (var stop in halts.Concat(failures))
            {
                await gdb.BreakAtAsync(stop.Address, Reply);
            }

            var sends = options.Sends.OrderBy(send => send.AtMilliseconds ?? 0).ToList();
            await SendDueAsync(sends, 0, false);
            var runClock = Stopwatch.StartNew();
            CpuStop? halted = null;
            for (var unexpected = 0; ; )
            {
                await gdb.SendAsync("c");
                var waited = await WaitAsync(bootIcount, options.Milliseconds, sends, runClock);
                if (waited.Gone)
                {
                    return await EndAsync(null, "", null, bootIcount, bootIcount, bootIcount, marks, runClock);
                }

                var pc = await PcAsync();
                if (options.EspIdf && waited.Breakpoint && halts.FirstOrDefault(s => s.Address == pc) is { } reached)
                {
                    // an ESP-IDF app's glue has reached its halt: the program has ended (its task's last step)
                    return await EndAsync(QemuStop.Finished, $"the program has finished: {reached}", reached, bootIcount,
                        bootIcount, await IcountAsync(), marks, runClock);
                }

                if (riscV && waited.Breakpoint && halts.FirstOrDefault(s => s.Address == pc) is { } wfi)
                {
                    // a RISC-V core's wfi with interrupts on: its events may run on, so the end is the CPU asleep there with
                    // no timer to wake it (or interrupts off: nothing wakes it either)
                    halted = wfi;
                    _notes.Add($"{wfi}: the program has reached its halt; it has finished once nothing can wake the CPU.");
                    await gdb.ClearBreakAsync(pc, Reply);
                }
                else if (waited.Breakpoint && halts.FirstOrDefault(s => s.Address == pc) is { } halt)
                {
                    // the end when nothing can wake the CPU from this WAITI: its level masks every interrupt, or none is
                    // enabled; else events may run on, and the end is the CPUs asleep there with no timer to wake them
                    var code = await gdb.ReadMemoryAsync(pc, 3, Reply);
                    var level = XtensaStops.IsWaiti(code, out var operand) ? operand : -1;
                    var enabled = level < 0 ? 0 : await gdb.ReadRegisterAsync(Machine.IntEnableRegister, Reply);
                    if (level >= QemuMachine.MaskableLevel || (level >= 0 && enabled == 0))
                    {
                        return await EndAsync(QemuStop.Finished, $"the program has finished: {halt with { Operand = level }}, " +
                            (level >= QemuMachine.MaskableLevel ? "the interrupts masked" : "no interrupt enabled"),
                            halt with { Operand = level }, bootIcount, bootIcount, await IcountAsync(), marks, runClock);
                    }

                    if (level >= 0)
                    {
                        halted = halt with { Operand = level };
                    }

                    _notes.Add(level < 0
                        ? $"the WAITI at 0x{pc:x8} is not in memory ({Convert.ToHexString(code)}): no end there."
                        : $"{halted} with INTENABLE 0x{enabled:x8}: an interrupt may wake the CPU, the program's events run on.");
                    await gdb.ClearBreakAsync(pc, Reply);
                }
                else if (waited.End == End.Asleep && halted is { } sleeping && pc == sleeping.Address + (riscV ? RiscVStops.WaitLength : 3))
                {
                    return await EndAsync(QemuStop.Finished, $"the program has finished: {sleeping}, and nothing is left to " +
                        "wake the CPU (no timer is set)", sleeping, bootIcount, bootIcount, await IcountAsync(), marks, runClock);
                }
                else if (riscV && waited.Breakpoint && failures.FirstOrDefault(s => s.Address == pc) is { } ebreak)
                {
                    return await EndAsync(QemuStop.Failed, $"the program failed: {ebreak}", ebreak, bootIcount,
                        bootIcount, await IcountAsync(), marks, runClock);
                }
                else if (waited.Breakpoint && failures.FirstOrDefault(s => s.Address == pc) is { } failure)
                {
                    var intlevel = (int)(await gdb.ReadRegisterAsync(QemuMachine.PsRegister, Reply) & 0xF);
                    if (intlevel < QemuMachine.DebugLevel)
                    {
                        return await EndAsync(QemuStop.Failed, $"the program failed: {failure}", failure, bootIcount,
                            bootIcount, await IcountAsync(), marks, runClock);
                    }

                    _notes.Add($"{failure} is passed over: PS.INTLEVEL is {intlevel}, which masks the debug exception " +
                        $"(level {QemuMachine.DebugLevel}), so the CPU does nothing there (as the chip does).");
                    await gdb.ClearBreakAsync(pc, Reply);
                }
                else if (waited.End == End.Said)
                {
                    return await EndAsync(QemuStop.Said, $"the console said {Said()}", null, bootIcount, bootIcount,
                        await IcountAsync(), marks, runClock);
                }
                else if (waited.End is { } end)
                {
                    var why = end switch
                    {
                        End.WallClock => $"the wall clock ran out ({options.WallClock.TotalSeconds} s) at 0x{pc:x8}",
                        End.Asleep => "the CPUs sleep with nothing to wake them (no timer is set: QEMU's time stands still), " +
                            $"at 0x{pc:x8}",
                        _ => $"the time ran out ({options.Milliseconds} ms) with the program running, at 0x{pc:x8}",
                    };
                    return await EndAsync(QemuStop.TimeUp, why, null, bootIcount, bootIcount, await IcountAsync(), marks,
                        runClock);
                }
                else if (++unexpected > 10)
                {
                    return await EndAsync(QemuStop.TimeUp, $"QEMU stopped the CPU at 0x{pc:x8} again and again ({waited.Packet})",
                        null, bootIcount, bootIcount, await IcountAsync(), marks, runClock);
                }
                else
                {
                    _notes.Add($"QEMU stopped the CPU at 0x{pc:x8} ({waited.Packet}); it goes on.");
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_process is { HasExited: false } process)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
                {
                }
            }

            if (_gdb is not null)
            {
                await _gdb.DisposeAsync();
            }

            if (_qmp is not null)
            {
                await _qmp.DisposeAsync();
            }

            foreach (var uart in _uarts)
            {
                uart.Dispose();
            }

            foreach (var listener in _listeners)
            {
                listener.Stop();
            }

            _process?.Dispose();
        }

        private async Task StartAsync()
        {
            TcpListener Listen()
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                _listeners.Add(listener);
                return listener;
            }

            string Socket(string id, TcpListener listener) =>
                $"socket,id={id},host=127.0.0.1,port={((IPEndPoint)listener.LocalEndpoint).Port}";

            var uarts = Enumerable.Range(0, UartCount).Select(_ => Listen()).ToList();
            var gdb = Listen();
            var qmp = Listen();
            List<string> arguments =
            [
                "-machine", Machine.Name, "-nodefaults", "-display", "none", "-no-reboot", "-S",
                "-d", "guest_errors,unimp" + string.Concat(options.Trace.Select(trace => ",trace:" + trace)), "-D", Option(LogFile),

                // TCG's code buffer: 1 GB by default, committed at once, which a few QEMUs side by side take from the
                // paging file ("allocate 1073741824 bytes for jit buffer"); the tests' programs need little of it
                "-accel", $"tcg,tb-size={TranslationBufferMegabytes}",
            ];
            var program = QemuTools.QemuFor(Machine) ?? throw new InvalidOperationException($"no {Machine.Program} here.");
            if (Directory.Exists(QemuTools.DataFolderOf(program)))
            {
                arguments.AddRange(["-L", QemuTools.DataFolderOf(program)]);
            }

            if (options.PsramMegabytes is { } psram)
            {
                arguments.AddRange(["-m", string.Create(CultureInfo.InvariantCulture, $"{psram}M")]);
            }

            if (options.PsramOctal)
            {
                arguments.AddRange(["-global", "driver=ssi_psram,property=is_octal,value=true"]);
            }

            if (options.SdCard is { } card)
            {
                arguments.AddRange(["-drive", $"file={Option(Path.GetFullPath(card))},if=sd,format=raw"]);
            }

            if (options.Efuse is { } efuse)
            {
                var efuseFile = Path.Combine(folder, "efuse.bin");
                File.WriteAllBytes(efuseFile, efuse);
                arguments.AddRange(["-drive", $"file={Option(efuseFile)},if=none,format=raw,id=efuse",
                    "-global", $"driver=nvram.{(Machine == QemuMachine.Esp32s3 ? "esp32s3" : "esp32")}.efuse,property=drive,value=efuse"]);
            }

            if (options.Nic)
            {
                arguments.AddRange(["-nic", "user,model=open_eth" + string.Concat(options.NicForwards.Select(forward =>
                    string.Create(CultureInfo.InvariantCulture, $",hostfwd=tcp:127.0.0.1:{forward.Host}-:{forward.Guest}")))]);
            }


            if (options.IcountShift is { } shift)
            {
                arguments.AddRange(["-icount", string.Create(CultureInfo.InvariantCulture, $"shift={shift},align=off,sleep=off")]);
            }

            for (var uart = 0; uart < UartCount; uart++)
            {
                arguments.AddRange(["-chardev", $"{Socket($"uart{uart}", uarts[uart])},logfile={Option(UartFile(uart))},logappend=off",
                    "-serial", $"chardev:uart{uart}"]);
            }

            arguments.AddRange(["-chardev", Socket("gdb", gdb), "-gdb", "chardev:gdb"]);
            arguments.AddRange(["-chardev", Socket("qmp", qmp), "-mon", "chardev=qmp,mode=control"]);
            arguments.AddRange(options.Kernel is { } kernel
                ? ["-kernel", Path.GetFullPath(kernel)]
                : ["-drive", $"file={Option(FlashImage(options.Flash!, Machine, folder))},if=mtd,format=raw"]);

            var start = new ProcessStartInfo(program)
            {
                WorkingDirectory = folder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            _process = Process.Start(start) ?? throw new InvalidOperationException("QEMU did not start.");
            KillOnClose.Add(_process);
            _errors = _process.StandardError.ReadToEndAsync();
            _ = _process.StandardOutput.ReadToEndAsync();

            async Task<Socket> AcceptAsync(TcpListener listener)
            {
                var accept = listener.AcceptSocketAsync();
                var exited = _process.WaitForExitAsync();
                if (await Task.WhenAny(accept, exited, Task.Delay(Reply)) != accept)
                {
                    throw new InvalidOperationException($"QEMU did not connect: {(_process.HasExited ? $"it exited with " +
                        $"{_process.ExitCode}: {await _errors}" : "it took too long")}\n{string.Join(' ', arguments)}");
                }

                return await accept;
            }

            foreach (var listener in uarts)
            {
                var socket = await AcceptAsync(listener);
                _uarts.Add(socket);

                // what the UART sends, as it comes; it ends when QEMU does
                var bytes = new MemoryStream();
                _received.Add((bytes, Task.Run(async () =>
                {
                    var buffer = new byte[4096];
                    try
                    {
                        int count;
                        while ((count = await socket.ReceiveAsync(buffer)) > 0)
                        {
                            lock (bytes)
                            {
                                bytes.Write(buffer, 0, count);
                            }
                        }
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException)
                    {
                    }
                })));
            }

            _gdb = new GdbRemote(await AcceptAsync(gdb));
            var qmpSocket = await AcceptAsync(qmp);
            try
            {
                _qmp = await QmpClient.ConnectAsync(qmpSocket, Reply);
                await _gdb.StartAsync(Reply);
            }
            catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
            {
                var exited = _process.WaitForExit(5000);
                throw new InvalidOperationException($"QEMU went away as it started ({e.Message}): " +
                    $"{(exited ? $"it exited with {_process.ExitCode}: {await _errors}" : "it still runs")}\n" +
                    $"{Encoding.UTF8.GetString(Read(LogFile))}\n{string.Join(' ', arguments)}", e);
            }
        }

        /// <summary>
        /// Waits for the CPU to stop, polling the time: when <paramref name="limit"/> simulated milliseconds (from
        /// <paramref name="since"/>'s instructions, or of <paramref name="clock"/>) or the wall clock's limit have passed,
        /// or the instructions stand still (the CPUs asleep with no timer to wake them, so QEMU's time stands still too: the
        /// next bytes to send go then, as sleep=off skips to the next timer), it interrupts the CPU.
        /// </summary>
        private async Task<Waited> WaitAsync(long since, double limit, List<QemuSend>? sends, Stopwatch clock)
        {
            var gdb = _gdb!;
            var (last, still) = (-1L, 0);
            while (true)
            {
                var (got, packet) = await gdb.TryReceiveAsync(Poll);
                if (got)
                {
                    return new Waited(packet, null);
                }

                double elapsed;
                try
                {
                    var icount = await IcountAsync();
                    still = icount == last ? still + 1 : 0;
                    last = icount;
                    elapsed = options.IcountShift is { } shift
                        ? (icount - since) * Math.Pow(2, shift) / 1e6
                        : clock.Elapsed.TotalMilliseconds;
                }
                catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
                {
                    // QEMU is going away (the gdbstub's socket closes next), or its QMP is stuck: the wall clock still counts
                    (elapsed, still) = (0, 0);
                }

                if (sends is not null)
                {
                    await SendDueAsync(sends, elapsed, false);
                }

                End? end = Said() is not null ? End.Said
                    : _wall.Elapsed > options.WallClock ? End.WallClock
                    : elapsed >= limit ? End.Limit
                    : null;
                if (end is null && (options.IcountShift is null || still < StillPolls))
                {
                    continue;
                }

                // stop the CPU: the end, or a look at whether it sleeps (QMP's count is the one at the CPU's last exit from
                // its loop, which a slow loop of I/O may not leave for a while)
                await gdb.InterruptAsync();
                var stopped = await gdb.ReceiveAsync(Reply);
                if (stopped is null || stopped.StartsWith("T05", StringComparison.Ordinal))
                {
                    return new Waited(stopped, null);
                }

                if (end is not null)
                {
                    return new Waited(stopped, end);
                }

                if (await IcountAsync() != last || !await InWaitiAsync())
                {
                    still = 0;
                    await gdb.SendAsync("c");
                    continue;
                }

                // asleep for good, as far as the program goes: the next bytes it is to get come now (as sleep=off skips to
                // the next timer), else the run ends
                if (sends is { Count: > 0 })
                {
                    await SendDueAsync(sends, elapsed, true);
                    still = 0;
                    await gdb.SendAsync("c");
                    continue;
                }

                return new Waited(stopped, End.Asleep);
            }
        }

        /// <summary>The first of <see cref="QemuOptions.Until"/> the console has said so far, quoted; null when none.</summary>
        private string? Said()
        {
            if (options.Until.Count == 0)
            {
                return null;
            }

            var bytes = _received[Machine.ConsoleSerial].Bytes;
            string text;
            lock (bytes)
            {
                text = Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
            }

            // whole lines only: the line that has the text is all there when the run ends
            text = text[..(text.LastIndexOf('\n') + 1)];
            return options.Until.FirstOrDefault(until => text.Contains(until, StringComparison.Ordinal)) is { } said
                ? $"\"{said}\""
                : null;
        }

        /// <summary>Whether the CPU that stopped stopped in WAITI or wfi (QEMU leaves its PC on the next instruction).</summary>
        private async Task<bool> InWaitiAsync()
        {
            var pc = await PcAsync();
            try
            {
                return Machine.Architecture == QemuArchitecture.RiscV32
                    ? RiscVStops.IsWfi(await _gdb!.ReadMemoryAsync(pc - RiscVStops.WaitLength, RiscVStops.WaitLength, Reply))
                    : XtensaStops.IsWaiti(await _gdb!.ReadMemoryAsync(pc - 3, 3, Reply), out _);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>Sends what is due by <paramref name="elapsed"/>; the next bytes whether due or not when <paramref name="now"/>.</summary>
        private async Task SendDueAsync(List<QemuSend> sends, double elapsed, bool now)
        {
            while (sends.Count > 0 && ((sends[0].AtMilliseconds ?? 0) <= elapsed || now))
            {
                var send = sends[0];
                sends.RemoveAt(0);
                now = false;
                if (send.Uart is < 0 or >= UartCount)
                {
                    throw new ArgumentException($"QEMU's machines have UARTs 0 to {UartCount - 1}, not {send.Uart}.");
                }

                await _uarts[send.Uart].SendAsync(send.Bytes);
            }
        }

        private async Task<uint> PcAsync() => await _gdb!.ReadRegisterAsync(Machine.PcRegisterNumber, Reply);

        private async Task<long> IcountAsync() => options.IcountShift is null ? 0 : await _qmp!.IcountAsync(Reply);

        /// <summary>
        /// Quits QEMU and gathers what the run did; a null <paramref name="stop"/>: QEMU ended by itself. <paramref name="marks"/>
        /// are the UARTs' files when the program started (null when it never did: all they sent is the boot's).
        /// </summary>
        private async Task<QemuRun> EndAsync(QemuStop? stop, string why, CpuStop? at, long entryIcount, long bootIcount,
            long icount, long[]? marks, Stopwatch? clock)
        {
            var started = marks is not null;
            var wall = clock?.Elapsed.TotalMilliseconds ?? 0;
            var process = _process!;
            if (stop is not null)
            {
                // the parked APP CPU's one WAITI, when it ran after the entry (it gets its turn, or not, as the CPUs take
                // turns), is not the program's
                _appCpuRan = _appCpuAtReset && !await AppCpuAtResetAsync() ? 1 : 0;
                try
                {
                    await _qmp!.ExecuteAsync("quit", TimeSpan.FromSeconds(5));
                }
                catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
                {
                }
            }

            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
                _notes.Add("QEMU did not quit: killed.");
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }

            if (stop is null)
            {
                // the SHUTDOWN event comes before QEMU closes its sockets
                await _qmp!.DisposeAsync();
                var reason = _qmp.ShutdownReason;
                _qmp = null;
                stop = reason == "guest-reset" ? QemuStop.Reset : QemuStop.Failed;
                why = reason == "guest-reset"
                    ? "the chip reset itself (a watchdog or a software reset): QEMU ends the run (-no-reboot)"
                    : $"QEMU ended (exit code {process.ExitCode}{(reason is null ? "" : ", " + reason)})";
            }

            // what each UART sent, as its file has it (whole when QEMU ends, which a socket may not be: a reset ends QEMU
            // with bytes still on their way), split where the file was when the program started; the socket agrees
            var uarts = new List<(byte[] Boot, byte[] Program)>();
            for (var uart = 0; uart < UartCount; uart++)
            {
                var (bytes, drain) = _received[uart];
                try
                {
                    await drain.WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch (TimeoutException)
                {
                }

                byte[] received;
                lock (bytes)
                {
                    received = bytes.ToArray();
                }

                var all = Logged(UartFile(uart));
                if (received.Length > all.Length || !received.AsSpan().SequenceEqual(all.AsSpan(0, received.Length)))
                {
                    _notes.Add($"UART{uart}: its socket got {received.Length} bytes that are not the {all.Length} of its file.");
                }

                var split = marks is null ? all.Length : (int)Math.Min(marks[uart], all.Length);
                uarts.Add((all[..split], all[split..]));
            }

            var log = new StringBuilder();
            foreach (var note in _notes)
            {
                log.Append("note: ").AppendLine(note);
            }

            log.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"qemu -machine {Machine.Name}{(options.IcountShift is { } s ? $" -icount shift={s}" : "")}: " +
                $"{(started ? $"{icount - entryIcount} instructions from the entry" : "not started")}, {bootIcount} before; " +
                $"{_wall.Elapsed.TotalMilliseconds:0} ms of the wall clock"));
            log.Append(Cut(Encoding.UTF8.GetString(Read(LogFile)).Replace("\r\n", "\n", StringComparison.Ordinal), 20_000));
            if (_errors is not null && (await _errors).Trim() is { Length: > 0 } errors)
            {
                log.AppendLine("stderr: " + Cut(errors, 4000));
            }

            return new QemuRun
            {
                Stop = stop.Value,
                Why = why,
                Started = started,
                Boot = uarts[0].Boot,
                Uarts = Enumerable.Range(0, UartCount).ToDictionary(uart => uart, uart => uarts[uart].Program),
                Instructions = options.IcountShift is null || !started ? null : Math.Max(0, icount - entryIcount - _appCpuRan),
                BootInstructions = options.IcountShift is null ? null : bootIcount,
                Milliseconds = options.IcountShift is { } shift ? (icount - entryIcount) * Math.Pow(2, shift) / 1e6 : wall,
                At = at,
                Log = log.ToString(),
                ProcessId = process.Id,
            };
        }

        private static string Cut(string text, int most) => text.Length <= most ? text : text[..most] + "\n...";

        /// <summary>
        /// The bytes a UART sent, from the file QEMU logs them to. On Windows QEMU's C library writes that file as text, a
        /// carriage return before each line feed: those are taken out again (each line feed's one byte before it).
        /// </summary>
        private static byte[] Logged(string path)
        {
            var bytes = Read(path);
            if (!OperatingSystem.IsWindows())
            {
                return bytes;
            }

            var sent = new List<byte>(bytes.Length);
            for (var i = 0; i < bytes.Length; i++)
            {
                if (!(bytes[i] == '\r' && i + 1 < bytes.Length && bytes[i + 1] == '\n'))
                {
                    sent.Add(bytes[i]);
                }
            }

            return [.. sent];
        }

        /// <summary>
        /// Parks the APP CPU of a machine whose QEMU runs it from reset (<see cref="QemuMachine.RunsAppCpu"/>): its PC at
        /// the reset vector, where its own view of the ROM now holds WAITI 15 and a jump back, as the chip holds its second
        /// core until the program starts it. The program running on the PRO CPU alone, -icount's count is its own.
        /// </summary>
        /// <summary>The first instruction of <paramref name="function"/> as a stop (an ESP-IDF app's); none when it is not in the ELF.</summary>
        private static IReadOnlyList<CpuStop> Entry(ElfFile elf, string function) =>
            elf.Symbols.TryGetValue(function, out var address) ? [new CpuStop(address, "entry", 0, function)] : [];

        private async Task ParkAppCpuAsync()
        {
            if (!Machine.RunsAppCpu)
            {
                return;
            }

            var gdb = _gdb!;
            var threads = await gdb.ThreadsAsync(Reply);
            if (threads.Count < 2)
            {
                return;
            }

            await gdb.SelectAsync(threads[1], Reply);
            await gdb.WriteMemoryAsync(QemuMachine.ResetVector, [0x00, 0x7F, 0x00, 0x46, 0xFE, 0xFF], Reply);
            await gdb.WriteRegisterAsync(QemuMachine.PcRegister, QemuMachine.ResetVector, Reply);
            await gdb.SelectAsync(threads[0], Reply);
        }

        /// <summary>Whether the parked APP CPU is still at its WAITI, not yet run (the CPUs take turns).</summary>
        private async Task<bool> AppCpuAtResetAsync()
        {
            if (!Machine.RunsAppCpu)
            {
                return false;
            }

            var gdb = _gdb!;
            var threads = await gdb.ThreadsAsync(Reply);
            if (threads.Count < 2)
            {
                return false;
            }

            await gdb.SelectAsync(threads[1], Reply);
            var pc = await PcAsync();
            await gdb.SelectAsync(threads[0], Reply);
            return pc == QemuMachine.ResetVector;
        }

        /// <summary>A file QEMU may still have open for writing.</summary>
        private static byte[] Read(string path)
        {
            if (!File.Exists(path))
            {
                return [];
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }

    /// <summary>Why the runner stopped the CPU.</summary>
    private enum End
    {
        Limit,
        WallClock,
        Asleep,
        Said,
    }

    /// <summary>
    /// How a wait for the CPU ended: its stop reply (none, or a W or X one: QEMU went away), and why the runner stopped it
    /// (null when the CPU stopped by itself, at a breakpoint).
    /// </summary>
    private sealed record Waited(string? Packet, End? End)
    {
        public bool Gone => Packet is null || Packet.StartsWith('W') || Packet.StartsWith('X');

        public bool Breakpoint => !Gone && End is null && Packet!.StartsWith("T05", StringComparison.Ordinal);
    }
}
