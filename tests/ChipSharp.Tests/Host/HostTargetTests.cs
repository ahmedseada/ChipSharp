using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Host;

public sealed class HostTargetTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void Host_is_a_complete_windows_x64_target_built_with_clang()
    {
        var host = Targets.Load("host");

        Assert.Equal(["host", "x86_64"], host.InheritanceChain);
        Assert.True(host.IsComplete);
        // from x86_64
        Assert.Equal("llvm", host.Backend);
        Assert.Equal(8, host.PointerSize);
        Assert.Equal(Endianness.Little, host.Endian);
        Assert.True(host.HasCapability("hwMultiply"));
        Assert.True(host.HasCapability("hwDivide"));
        Assert.True(host.HasCapability("fpu"));
        Assert.Equal("full", host.Capabilities["atomics"]);
        // from host itself
        Assert.Equal("clang", host.Toolchain);
        Assert.Equal("windows-x64", host.Runtime);
        Assert.Equal("x86_64-pc-windows-msvc", host.Triple);
        Assert.Null(host.Image);
        Assert.Null(host.Flasher);
    }

    [Fact]
    public void Host_links_a_console_program_that_starts_in_the_runtime_and_imports_kernel32_for_wifi_iphlpapi_and_for_net_ws2_32()
    {
        var host = Targets.Load("host");

        Assert.Equal("chipsharp_start", host.Setting("link.entry"));
        Assert.Equal("console", host.Setting("link.subsystem"));
        Assert.Equal("i386:x86-64", host.Setting("link.machine"));
        var dlls = host.Settings["link"]!["imports"]!.AsObject();
        Assert.Equal(["kernel32.dll", "iphlpapi.dll", "ws2_32.dll"], dlls.Select(d => d.Key));
        Assert.Equal(["GetStdHandle", "WriteFile", "ExitProcess", "VirtualAlloc", "AddVectoredExceptionHandler",
                "SetThreadStackGuarantee", "GetSystemTimePreciseAsFileTime", "GetTimeZoneInformation",
                "QueryPerformanceCounter", "QueryPerformanceFrequency", "GetTickCount64", "Sleep", "VirtualFree", "GetFileType",
                "PeekNamedPipe", "ReadFile", "GetEnvironmentVariableW", "CreateFileW", "CloseHandle"],
            dlls["kernel32.dll"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal(["GetAdaptersAddresses"], dlls["iphlpapi.dll"]!.AsArray().Select(f => f!.GetValue<string>()));
        // Net's: Winsock 2's sockets and names (chipsharp_net_windows.c), imported only by a program that calls one
        Assert.Equal(["WSAStartup", "WSAGetLastError", "socket", "closesocket", "connect", "bind", "listen", "accept", "send",
                "recv", "sendto", "recvfrom", "select", "ioctlsocket", "getsockopt", "setsockopt", "getaddrinfo", "freeaddrinfo"],
            dlls["ws2_32.dll"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.True(host.HasCapability("wifi"));
        Assert.True(host.HasCapability("net"));
        Assert.Equal(["-O2", "-nostdlib", "-fuse-ld=lld", "-ffunction-sections", "-fdata-sections", "-Wno-override-module"],
            host.Settings["clang"]!["flags"]!.AsArray().Select(f => f!.GetValue<string>()));
    }

    [Fact]
    public void The_toolchain_and_runtime_the_host_names_are_found_in_the_registry()
    {
        var host = Targets.Load("host");
        var registry = new ComponentRegistry()
            .Register(new ClangToolchain())
            .Register(new WindowsX64Runtime());

        Assert.IsType<ClangToolchain>(registry.Get<IToolchain>(host.Toolchain!));
        Assert.IsType<WindowsX64Runtime>(registry.Get<IArchRuntime>(host.Runtime!));
    }

    [Fact]
    public void The_runtime_is_freestanding_C_with_the_entry_point_every_print_function_and_the_shared_float_text()
    {
        var host = Targets.Load("host");
        var runtime = new WindowsX64Runtime();

        var files = runtime.Startup(host).Files;

        Assert.Equal(
            ["chipsharp_runtime.c", "chipsharp_console.c", "chipsharp_float_text.c", "chipsharp_float_math.c",
                "chipsharp_math.c", "chipsharp_math_musl.c", "chipsharp_math_amd.c", "chipsharp_failures.c",
                "chipsharp_memory.c", "chipsharp_chkstk.S", "chipsharp_clock.c", "chipsharp_string.c",
                "chipsharp_exceptions.c", "chipsharp_heap.c", "chipsharp_heap_windows.c", "chipsharp_heap_size.c",
                "chipsharp_string_heap.c", "chipsharp_wifi.c", "chipsharp_ble.c", "chipsharp_ble_windows.c",
                "chipsharp_thread.c", "chipsharp_thread_windows.c", "chipsharp_zigbee.c", "chipsharp_zigbee_windows.c",
                "chipsharp_access_point_windows.c", "chipsharp_espnow_windows.c",
                "chipsharp_net.c", "chipsharp_net_windows.c"],
            files.Select(f => f.FileName));
        var file = files[0];
        Assert.Equal(WindowsX64Runtime.Source, file.Content);
        Assert.Equal(WindowsX64Runtime.Console, files[1].Content);
        Assert.Equal(WindowsX64Runtime.FloatText, files[2].Content);
        Assert.Equal(WindowsX64Runtime.FloatMath, files[3].Content);
        Assert.All(files, f => Assert.DoesNotContain("#include", f.Content));
        Assert.Contains("void chipsharp_start(void)", file.Content);
        Assert.Contains("int chipsharp_entry(void);", file.Content);
        Assert.Contains("void chipsharp_console_write(const char *bytes, unsigned int count)", file.Content);
        string[] functions =
        [
            "void ChipSharp_Runtime_WriteLine(void)",
            "void ChipSharp_Runtime_WriteString(const string *value)",
            "void ChipSharp_Runtime_WriteLineString(const string *value)",
            // C#'s int, uint and bool: 32 bits on every target (s32, u32: an int or a long, as AVR's int has 16)
            "void ChipSharp_Runtime_WriteInt32(s32 value)",
            "void ChipSharp_Runtime_WriteLineInt32(s32 value)",
            "void ChipSharp_Runtime_WriteUInt32(u32 value)",
            "void ChipSharp_Runtime_WriteLineUInt32(u32 value)",
            "void ChipSharp_Runtime_WriteInt64(long long value)",
            "void ChipSharp_Runtime_WriteLineInt64(long long value)",
            "void ChipSharp_Runtime_WriteUInt64(unsigned long long value)",
            "void ChipSharp_Runtime_WriteLineUInt64(unsigned long long value)",
            "void ChipSharp_Runtime_WriteBool(s32 value)",
            "void ChipSharp_Runtime_WriteLineBool(s32 value)",
            "void ChipSharp_Runtime_WriteFloat32(float value)",
            "void ChipSharp_Runtime_WriteLineFloat32(float value)",
            "void ChipSharp_Runtime_WriteFloat64(double value)",
            "void ChipSharp_Runtime_WriteLineFloat64(double value)",
        ];
        Assert.All(functions, f => Assert.Contains(f, files[1].Content));
        Assert.Contains("void chipsharp_console_write(const char *bytes, unsigned int count);", files[1].Content);
        Assert.All(KnownExternals.All.Where(f => f.LibraryMethod.StartsWith("System.Console", StringComparison.Ordinal)),
            f => Assert.Contains($" {LlvmCodeGenerator.SymbolName(f.DisplayName)}(", files[1].Content));
        Assert.Contains("int chipsharp_float64_text(u64 bits, char *text)", files[2].Content);
        Assert.Contains("int chipsharp_float32_text(u32 bits, char *text)", files[2].Content);
        Assert.Contains("double fmod(double x, double y)", files[3].Content); // what LLVM calls for % on doubles
        Assert.Contains("float fmodf(float x, float y)", files[3].Content);
        // the Math methods: the exact ones in the float math, the transcendental ones in chipsharp_math.c
        Assert.All(KnownExternals.All.Where(f => f.LibraryMethod.StartsWith("System.Math", StringComparison.Ordinal)),
            f => Assert.Contains($" {LlvmCodeGenerator.SymbolName(f.DisplayName)}(", files[3].Content + files[4].Content));
        Assert.Empty(runtime.InterruptEntry(host).Files);
        Assert.Empty(runtime.Atomics(host).Files);
    }
}
