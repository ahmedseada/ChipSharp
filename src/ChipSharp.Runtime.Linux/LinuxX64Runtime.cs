using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.Linux;

/// <summary>
/// The runtime of PC programs built on Linux (target "host" on Linux, runtime "linux-x64": host.json's "linux" part): the
/// twin of the windows-x64 runtime (src/ChipSharp.Runtime.Windows), a static Linux x86-64 program with no C library.
/// Its own files talk to the kernel through its system calls: the entry point, the console, a stack overflow and the
/// console's port (<see cref="SourceFileName"/>), the clock with the time zone of /etc/localtime or TZ
/// (<see cref="ClockFileName"/>), the heap's memory (<see cref="HeapLinuxFileName"/>) and Wi-Fi as the PC's own network
/// connection (<see cref="WifiFileName"/>). The windows-x64 runtime's files that need nothing of Windows but a few of its
/// functions (the failures' messages, memset and memcpy, the Bluetooth LE, Thread and Zigbee stand-ins) are compiled as they are, over
/// those functions written on Linux's system calls (<see cref="Win32FileName"/>; the target's flags make their
/// <c>__declspec</c> and <c>__stdcall</c> plain C). The files shared with every runtime are the same as the windows-x64
/// runtime's. What a program prints is what .NET prints on Linux: lines end with "\n" (the target defines
/// CHIPSHARP_LF_LINES for the shared console, and standard error drops the "\r" of the failures' "\r\n").
/// </summary>
public sealed class LinuxX64Runtime : IArchRuntime
{
    /// <summary>The entry point (<c>chipsharp_start</c>), the console's output, a stack overflow and the console's port.</summary>
    public const string SourceFileName = "chipsharp_runtime_linux.c";

    /// <summary>The Windows functions the windows-x64 runtime's portable files call, on Linux's system calls.</summary>
    public const string Win32FileName = "chipsharp_win32_linux.c";

    /// <summary>The clock (DateTime.Now and UtcNow, Clock.Start) and the uptime (Stopwatch, Environment.TickCount).</summary>
    public const string ClockFileName = "chipsharp_clock_linux.c";

    /// <summary>What the heap needs from Linux: its memory (mmap) and the top of the stack.</summary>
    public const string HeapLinuxFileName = "chipsharp_heap_linux.c";

    /// <summary>Wi-Fi (ChipSharp.Hardware.Wifi), for a target with "wifi": the PC's own network connection.</summary>
    public const string WifiFileName = "chipsharp_wifi_linux.c";

    /// <summary>What a program does where .NET would throw: the windows-x64 runtime's file, as it is.</summary>
    public const string FailuresFileName = "chipsharp_failures.c";

    /// <summary>memset, memcpy and memmove: the windows-x64 runtime's file, as it is.</summary>
    public const string MemoryFileName = "chipsharp_memory.c";

    /// <summary>The Bluetooth LE stand-in with its scripted phone: the windows-x64 runtime's file, as it is.</summary>
    public const string BleStandInFileName = "chipsharp_ble_windows.c";

    /// <summary>The Thread stand-in with its scripted network: the windows-x64 runtime's file, as it is.</summary>
    public const string ThreadStandInFileName = "chipsharp_thread_windows.c";

    /// <summary>The Zigbee stand-in with its scripted network: the windows-x64 runtime's file, as it is.</summary>
    public const string ZigbeeStandInFileName = "chipsharp_zigbee_windows.c";

    /// <summary>The heap's size in bytes, <c>chipsharp_heap_size</c>, written for the target from its "heap" capability.</summary>
    public const string HeapSizeFileName = "chipsharp_heap_size.c";

    /// <summary>The files shared with the other runtimes that every PC program has, in the windows-x64 runtime's order.</summary>
    private static readonly string[] SharedFileNames =
    [
        "chipsharp_console.c", "chipsharp_float_text.c", "chipsharp_float_math.c", "chipsharp_math.c",
        "chipsharp_math_musl.c", "chipsharp_math_amd.c",
    ];

    public string Name => "linux-x64";

    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            new GeneratedFile(SourceFileName, Read(SourceFileName)),
            new GeneratedFile(Win32FileName, Read(Win32FileName)),
            .. SharedFileNames.Select(name => new GeneratedFile(name, Read(name))),
            new GeneratedFile(FailuresFileName, Read(FailuresFileName)),
            new GeneratedFile(MemoryFileName, Read(MemoryFileName)),
            new GeneratedFile(ClockFileName, Read(ClockFileName)),
            new GeneratedFile("chipsharp_string.c", Read("chipsharp_string.c")),
            new GeneratedFile("chipsharp_exceptions.c", Read("chipsharp_exceptions.c")),
            .. target.HeapSize is { } heap
                ?
                [
                    new GeneratedFile("chipsharp_heap.c", Read("chipsharp_heap.c")),
                    new GeneratedFile(HeapLinuxFileName, Read(HeapLinuxFileName)),
                    new GeneratedFile(HeapSizeFileName, HeapSize(target.Name, heap)),
                    new GeneratedFile("chipsharp_string_heap.c", Read("chipsharp_string_heap.c")),
                ]
                : Array.Empty<GeneratedFile>(),
            // before Wi-Fi's and Bluetooth LE's: an object linked after the program's last function, though none of it is used,
            // may round the code's end up, and a program that uses those would change by that
            .. target.HasCapability("thread")
                ?
                [
                    new GeneratedFile("chipsharp_thread.c", Read("chipsharp_thread.c")),
                    new GeneratedFile(ThreadStandInFileName, Read(ThreadStandInFileName)),
                ]
                : Array.Empty<GeneratedFile>(),
            .. target.HasCapability("zigbee")
                ?
                [
                    new GeneratedFile("chipsharp_zigbee.c", Read("chipsharp_zigbee.c")),
                    new GeneratedFile(ZigbeeStandInFileName, Read(ZigbeeStandInFileName)),
                ]
                : Array.Empty<GeneratedFile>(),
            .. target.HasCapability("wifi") ? [new GeneratedFile(WifiFileName, Read(WifiFileName))] : Array.Empty<GeneratedFile>(),
            .. target.HasCapability("ble")
                ? [new GeneratedFile("chipsharp_ble.c", Read("chipsharp_ble.c")), new GeneratedFile(BleStandInFileName, Read(BleStandInFileName))]
                : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>The C of <see cref="HeapSizeFileName"/>: <c>chipsharp_heap_size</c>, the heap's size in bytes.</summary>
    public static string HeapSize(string target, ulong bytes) =>
        $"// The heap of target '{target}', from its \"heap\" capability: the bytes chipsharp_heap_linux.c takes from Linux.\n" +
        $"const unsigned long long chipsharp_heap_size = {bytes.ToString(CultureInfo.InvariantCulture)}ull;\n";

    public RuntimeSources InterruptEntry(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([]);
    }

    public RuntimeSources Atomics(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([]);
    }

    /// <summary>One of the runtime's source files, e.g. <see cref="SourceFileName"/>.</summary>
    public static string Read(string fileName)
    {
        var assembly = typeof(LinuxX64Runtime).Assembly;
        using var stream = assembly.GetManifestResourceStream(fileName)
            ?? throw new ChipSharpException($"The runtime source '{fileName}' is missing from {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
