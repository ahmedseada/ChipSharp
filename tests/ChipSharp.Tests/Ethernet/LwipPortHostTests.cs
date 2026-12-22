using System.Runtime.InteropServices;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Sdk;
using LlvmTools = ChipSharp.Tests.Llvm.LlvmTools;

namespace ChipSharp.Tests.Ethernet;

/// <summary>
/// The lwIP port (src/ChipSharp.Runtime.Shared/chipsharp_lwip.c: native Ethernet B's IP stack, lwIP 2.1.3 with no OS) on
/// the PC: lwIP's files, the port, Net's core (chipsharp_net.c) and a test program built freestanding with clang, as
/// ChipSharp's PC programs are (Linux's system calls or Windows' kernel32, no C library), and with lwIP's C library headers
/// pointed at chipsharp_lwip_libc.h, as the chip's build rewrites them. The program (<see cref="TestProgram"/>) calls the
/// hardware contract's Ethernet and Net as a program's Main would, over a stand-in MAC driver: the board's own address
/// through lwIP's loopback for TCP and UDP both ways, and a peer on the wire the stand-in plays (ARP, a UDP echo, a reset
/// for a SYN, a DNS server, a DHCP server once turned on); the errors, the waits, the table's limit, the cable out and back,
/// Disconnect, DHCP with no server, then with one (the address, mask, router and name server from it, the lease renewed at
/// T1 with the driver's clock a minute on, released when the program leaves), and the stop inside Interrupts.Off. And the same files compiled for the STM32H743 with its flags need nothing
/// but the MAC driver, the failure stop, a random number and the ARM runtime's helpers. lwIP is found as a build finds it
/// (<see cref="Lwip"/>); without it, or without clang, the tests are skipped and say why.
/// </summary>
public sealed class LwipPortHostTests : IDisposable
{
    /// <summary>lwIP 2.1.3's files a build compiles, under its src folder.</summary>
    private static readonly string[] LwipFiles =
    [
        "core/def.c", "core/dns.c", "core/inet_chksum.c", "core/init.c", "core/ip.c", "core/mem.c", "core/memp.c",
        "core/netif.c", "core/pbuf.c", "core/stats.c", "core/sys.c", "core/tcp.c", "core/tcp_in.c", "core/tcp_out.c",
        "core/timeouts.c", "core/udp.c", "core/ipv4/dhcp.c", "core/ipv4/etharp.c", "core/ipv4/icmp.c", "core/ipv4/ip4.c",
        "core/ipv4/ip4_addr.c", "core/ipv4/ip4_frag.c", "netif/ethernet.c",
    ];

    /// <summary>ChipSharp's own files, compiled with -Werror: the port, its C library functions and Net's core.</summary>
    private static readonly string[] OwnFiles = ["chipsharp_lwip.c", "chipsharp_lwip_libc.c", "chipsharp_net.c"];

    /// <summary>The headers of lwIP's files a build rewrites to chipsharp_lwip_libc.h (its top says which).</summary>
    private static readonly string[] LibcHeaders =
        ["string.h", "stdlib.h", "stdio.h", "errno.h", "ctype.h", "limits.h", "unistd.h", "inttypes.h"];

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Directory.CreateTempSubdirectory("chipsharp-lwip-").FullName;

    public void Dispose() => Scratch.Delete(_scratch);

    [LwipFact(onThePc: true)]
    public async Task Ethernet_and_Net_run_over_lwIP_through_the_port_and_a_stand_in_MAC()
    {
        var windows = OperatingSystem.IsWindows();
        string[] flags =
        [
            windows ? "--target=x86_64-pc-windows-msvc" : "--target=x86_64-unknown-linux-gnu", "-O2",
            "-fno-stack-protector", .. windows ? Array.Empty<string>() : ["-fno-pie"],
        ];
        await File.WriteAllTextAsync(Path.Combine(_scratch, "lwip_port_test.c"), TestProgram);
        var objects = await CompileAsync(flags, [Path.Combine(_scratch, "lwip_port_test.c")]);

        var program = Path.Combine(_scratch, windows ? "lwip_port_test.exe" : "lwip_port_test");
        if (windows)
        {
            await File.WriteAllTextAsync(Path.Combine(_scratch, "kernel32.def"), "LIBRARY kernel32.dll\nEXPORTS\n" +
                "    GetStdHandle\n    WriteFile\n    ExitProcess\n    QueryPerformanceCounter\n    QueryPerformanceFrequency\n");
            var dlltool = await LlvmTools.RunAsync(LlvmTools.Tool("llvm-dlltool"),
                ["-d", "kernel32.def", "-l", "kernel32.lib", "-m", "i386:x86-64"], _scratch);
            Assert.True(dlltool.ExitCode == 0, $"llvm-dlltool failed:\n{dlltool}");
            await LlvmTools.ClangAsync(_scratch, ["--target=x86_64-pc-windows-msvc", "-nostdlib", "-fuse-ld=lld", .. objects,
                "kernel32.lib", "-o", program, "-Wl,-entry:test_start", "-Wl,-subsystem:console"]);
        }
        else
        {
            await LlvmTools.ClangAsync(_scratch, ["--target=x86_64-unknown-linux-gnu", "-nostdlib", "-static",
                "-fuse-ld=lld", "-Wl,-e,test_start", "-Wl,--gc-sections", .. objects, "-o", program]);
        }

        var run = await LlvmTools.RunAsync(program, [], _scratch);

        // the last step stops the program, as ChipSharp's failure does: exit code 1 after its message
        Assert.True(run.ExitCode == 1, run.ToString());
        Assert.Equal(Expected, run.Output.ReplaceLineEndings("\n"));
    }

    [LwipFact(tool: "llvm-nm")]
    public async Task The_port_and_lwIP_compile_for_the_stm32h743_and_need_only_the_mac_driver_and_the_arm_runtime()
    {
        // the chip's own flags (its target files), and the ARM runtime's helpers (memcpy and friends) beside the files
        var settings = ChipSettings.Read(Targets.Load("weact-h743"));
        string[] flags =
        [
            $"--target={settings.Triple}", .. settings.ProcessorFlags(ClangDriver.Clang), .. settings.ClangFlags,
            "-Wno-unused-command-line-argument",
        ];
        var objects = await CompileAsync(flags,
            [Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.ArmV7M", "armv7m_helpers.c")]);

        var defined = new HashSet<string>(StringComparer.Ordinal);
        var undefined = new HashSet<string>(StringComparer.Ordinal);
        var symbols = await LlvmTools.RunAsync(LlvmTools.Tool("llvm-nm"), objects, _scratch);
        Assert.True(symbols.ExitCode == 0, symbols.ToString());
        foreach (var parts in symbols.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2))
        {
            (parts[^2] == "U" ? undefined : defined).Add(parts[^1]);
        }

        undefined.ExceptWith(defined);
        Assert.Equal(
            [
                "chipsharp_eth_can_wait", "chipsharp_eth_link_up", "chipsharp_eth_milliseconds", // the MAC driver
                "chipsharp_eth_receive", "chipsharp_eth_send", "chipsharp_eth_start", "chipsharp_eth_stop",
                "chipsharp_fail",                                                                 // the failure stop
                "chipsharp_lwip_random",                                                          // the chip's RNG
            ],
            undefined.Order(StringComparer.Ordinal));
        Assert.Contains("chipsharp_lwip_service", defined);
        Assert.Contains("ChipSharp_Runtime_EthernetConnect", defined);
        Assert.Contains("ChipSharp_Runtime_NetConnect", defined);
    }

    /// <summary>
    /// Compiles lwIP's files, ChipSharp's own (with -Werror) and <paramref name="more"/> (with -Werror) into the scratch
    /// folder, freestanding, with <paramref name="flags"/> first; lwIP's C library headers are the shims that include
    /// chipsharp_lwip_libc.h, its arch/cc.h one that includes chipsharp_lwip_arch.h. The objects' paths.
    /// </summary>
    private async Task<string[]> CompileAsync(string[] flags, string[] more)
    {
        var lwip = Lwip.Folder!;
        var shared = Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared");
        var shims = Path.Combine(_scratch, "shims");
        Directory.CreateDirectory(Path.Combine(shims, "arch"));
        foreach (var header in LibcHeaders)
        {
            await File.WriteAllTextAsync(Path.Combine(shims, header), "#include \"chipsharp_lwip_libc.h\"\n");
        }

        await File.WriteAllTextAsync(Path.Combine(shims, "arch", "cc.h"), "#include \"chipsharp_lwip_arch.h\"\n");
        string[] common =
        [
            .. flags, "-ffreestanding", "-fno-builtin", "-nostdlibinc", "-ffunction-sections", "-fdata-sections",
            "-I", shims, "-I", shared, "-I", Path.Combine(lwip, "src", "include"), "-Wall", "-Wextra",
        ];
        var sources = LwipFiles.Select(file => (Path.Combine(lwip, "src", file), false))
            .Concat(OwnFiles.Select(file => (Path.Combine(shared, file), true)))
            .Concat(more.Select(file => (file, true)))
            .ToList();
        var objects = sources.Select((source, i) => Path.Combine(_scratch, $"{i:D2}_{Path.GetFileNameWithoutExtension(source.Item1)}.o"))
            .ToArray();
        await Task.WhenAll(sources.Select((source, i) => LlvmTools.ClangAsync(_scratch,
            [.. common, .. source.Item2 ? ["-Werror"] : Array.Empty<string>(), "-c", source.Item1, "-o", objects[i]])));
        return objects;
    }

    /// <summary>What <see cref="TestProgram"/> prints, a line a step.</summary>
    private const string Expected = """
        before: connected 0 address 0.0.0.0
        OpenUdp before a Connect: -1 NoNetwork
        Resolve before a Connect: 0 NoNetwork
        UseAddress with no PHY: 0
        UseAddress with no link: 0 after 100 ms or more
        no link: connected 0 address 0.0.0.0
        UseAddress: 1
        fixed: connected 1 address 10.0.0.2
        announced its address: 1
        Listen 5000: 0 None
        Listen 5000 again: -1 InUse
        Accept with none waiting: -1 Timeout
        Connect to a closed port: -1 Refused
        Connect: 1 None
        client's remote: 10.0.0.2:5000
        Accept: 2 None
        server's remote: 10.0.0.2:ephemeral
        connected: client 1 server 1
        client writes hello: 5 None
        server's Available: 5 None
        server reads: 5 None 'hello'
        server writes world!: 6 None
        client reads 3: 3 None 'wor'
        client's Available: 3 None
        client reads the rest: 3 None 'ld!'
        client reads with nothing there: 0 Timeout
        client writes 5000: 5000 None
        server reads 5000: 5000 all in order
        client writes 30000, the server not reading: some taken Timeout
        server reads what was taken: all in order
        server reads after the client closed: -1 Closed
        server connected: 0
        OpenUdp 6000: 1 None
        OpenUdp 6000 again: -1 InUse
        OpenUdp any port: 2 None
        Send ping: 1 None
        u1's Available: 4 None
        u1 receives: 4 None 'ping' from 10.0.0.2:ephemeral
        Send pong back: 1 None
        u2 receives: 4 None 'pong' from 10.0.0.2:6000
        u1's Available, three datagrams: 103 None
        u1 receives 10 of 100: 10 None 'ahovcjqxel' from 10.0.0.2:ephemeral
        u1 receives the next: 1 None 'a' from 10.0.0.2:ephemeral
        u1 receives the next: 2 None 'bc' from 10.0.0.2:ephemeral
        u1 receives an empty one: 0 None from 10.0.0.2:ephemeral
        u1 receives with nothing there: 0 Timeout
        Send to 127.0.0.1: 1 None
        u1 receives: 2 None 'lo' from 10.0.0.2:ephemeral
        Send to the peer's echo: 1 None
        u2 receives: 7 None 'echo me' from 10.0.0.99:7
        Connect to the peer: -1 Refused
        Connect to nobody: -1 Timeout
        asked ARP for: the peer 1 nobody 1
        Resolve 10.1.2.3: 10.1.2.3 None
        Resolve board.example: 10.0.0.99 None
        Resolve it again, remembered: 10.0.0.99 None
        Resolve missing.example: 0.0.0.0 NotFound
        Resolve silent.example: 0.0.0.0 Timeout
        opened 8
        a ninth socket: -1 NoSocket
        cable out: connected 0 address 0.0.0.0
        cable back: connected 1 address 10.0.0.2
        open before Disconnect: 1
        Disconnect: connected 0 address 0.0.0.0
        client reads after Disconnect: -1 Closed
        Send after Disconnect: 0 NoNetwork
        OpenUdp after Disconnect: -1 NoNetwork
        Connect after Disconnect: -1 NoNetwork
        Resolve after Disconnect: 0 NoNetwork
        Disconnect again: connected 0 address 0.0.0.0
        Connect with no DHCP server: 0 after 300 ms or more
        DHCP asked: 1
        after it: connected 0 address 0.0.0.0
        OpenUdp after it: -1 NoNetwork
        Connect with a DHCP server: 1 in time
        from DHCP: connected 1 address 10.0.0.42
        DHCP's messages: discovers 1 requests 1
        Resolve dhcp.example through DHCP's name server: 10.0.0.99 None
        Send to the peer's echo through DHCP's mask: 1 None
        u1 receives: 5 None 'lease' from 10.0.0.99:7
        renewed: requests 1
        after the renewal: connected 1 address 10.0.0.42
        UseAddress 10.0.0.7: 1
        DHCP's lease released: 1
        UseAddress 10.0.0.8: 1
        fixed again: connected 1 address 10.0.0.8
        Send to itself: 1 None
        Resolve with no name server: 0.0.0.0 NotFound
        frames sent while the MAC was stopped: 0
        inside Interrupts.Off: connected 1 address 10.0.0.8
        stopped: System.InvalidOperationException: Ethernet.Connect waits for the network, which it cannot do while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.

        """;

    /// <summary>
    /// The test program: the steps (test_main, at its end), over the stand-in MAC driver (chipsharp_eth_*) and its peer.
    /// </summary>
    private const string TestProgram = """
        // The lwIP port's test program (LwipPortHostTests): the hardware contract's Ethernet and Net, called as a program's
        // Main would, over a stand-in MAC driver. Freestanding, as ChipSharp's PC programs: Linux's system calls or Windows'
        // kernel32 for the clock and the output, nothing else.
        #include "chipsharp_eth.h"

        typedef unsigned long long u64;

        // ---- The PC: output, the clock, the end -----------------------------------------------------------------------------

        #if defined(_WIN32)
        typedef void *HANDLE;
        __declspec(dllimport) HANDLE __stdcall GetStdHandle(unsigned long handle);
        __declspec(dllimport) int __stdcall WriteFile(HANDLE file, const void *bytes, unsigned long count, unsigned long *written,
            void *overlapped);
        __declspec(dllimport) __declspec(noreturn) void __stdcall ExitProcess(unsigned int code);
        __declspec(dllimport) int __stdcall QueryPerformanceCounter(long long *count);
        __declspec(dllimport) int __stdcall QueryPerformanceFrequency(long long *frequency);

        static void out(const char *bytes, unsigned int count)
        {
            unsigned long written;
            WriteFile(GetStdHandle((unsigned long)-11), bytes, count, &written, 0);
        }

        static u64 host_milliseconds(void)
        {
            long long count, frequency;
            QueryPerformanceCounter(&count);
            QueryPerformanceFrequency(&frequency);
            return (u64)count / ((u64)frequency / 1000u);
        }

        __attribute__((noreturn)) static void end(int code)
        {
            ExitProcess((unsigned int)code);
        }
        #else
        static long linux_call(long number, long a, long b, long c)
        {
            long result;
            __asm__ volatile("syscall" : "=a"(result) : "a"(number), "D"(a), "S"(b), "d"(c) : "rcx", "r11", "memory");
            return result;
        }

        static void out(const char *bytes, unsigned int count)
        {
            linux_call(1, 1, (long)bytes, (long)count); // write to standard output
        }

        static u64 host_milliseconds(void)
        {
            long now[2];
            linux_call(228, 1, (long)now, 0); // clock_gettime(CLOCK_MONOTONIC)
            return (u64)now[0] * 1000u + (u64)now[1] / 1000000u;
        }

        __attribute__((noreturn)) static void end(int code)
        {
            for (;;)
            {
                linux_call(231, code, 0, 0); // exit_group
            }
        }
        #endif

        int test_main(void);

        #if defined(_WIN32)
        void test_start(void)
        {
            end(test_main());
        }
        #else
        __asm__(".text\n"
                ".globl test_start\n"
                "test_start:\n"
                "    xorl %ebp, %ebp\n"
                "    andq $-16, %rsp\n"
                "    callq test_main\n"
                "    movl %eax, %edi\n"
                "    movl $231, %eax\n"
                "    syscall\n"
                "    hlt\n");
        #endif

        // What the ARM runtimes give lwIP (armv7m_helpers.c) and a PC program has no C library for.
        void *memcpy(void *target, const void *source, __SIZE_TYPE__ count)
        {
            unsigned char *t = target;
            const unsigned char *s = source;
            while (count-- > 0)
            {
                *t++ = *s++;
            }

            return target;
        }

        void *memmove(void *target, const void *source, __SIZE_TYPE__ count)
        {
            unsigned char *t = target;
            const unsigned char *s = source;
            if (t < s)
            {
                while (count-- > 0)
                {
                    *t++ = *s++;
                }
            }
            else
            {
                while (count-- > 0)
                {
                    t[count] = s[count];
                }
            }

            return target;
        }

        void *memset(void *target, int value, __SIZE_TYPE__ count)
        {
            unsigned char *t = target;
            while (count-- > 0)
            {
                *t++ = (unsigned char)value;
            }

            return target;
        }

        int memcmp(const void *a, const void *b, __SIZE_TYPE__ count)
        {
            const unsigned char *x = a;
            const unsigned char *y = b;
            for (__SIZE_TYPE__ i = 0; i < count; i++)
            {
                if (x[i] != y[i])
                {
                    return x[i] < y[i] ? -1 : 1;
                }
            }

            return 0;
        }

        // ---- Lines ----------------------------------------------------------------------------------------------------------

        static char line[400];
        static unsigned int used;

        static void put(const char *text)
        {
            while (*text != 0 && used < sizeof line - 2)
            {
                line[used++] = *text++;
            }
        }

        static void put_int(long long number)
        {
            char digits[24];
            int n = 0;
            u64 magnitude = number < 0 ? 0u - (u64)number : (u64)number;
            do
            {
                digits[n++] = (char)('0' + magnitude % 10u);
                magnitude /= 10u;
            } while (magnitude != 0);

            if (number < 0)
            {
                put("-");
            }

            while (n > 0)
            {
                char digit[2] = {digits[--n], 0};
                put(digit);
            }
        }

        static void put_address(chipsharp_u32 address)
        {
            for (int i = 3; i >= 0; i--)
            {
                put_int((long long)((address >> (i * 8)) & 255u));
                if (i > 0)
                {
                    put(".");
                }
            }
        }

        static void put_bytes(const chipsharp_u8 *bytes, int count)
        {
            for (int i = 0; i < count && used < sizeof line - 2; i++)
            {
                line[used++] = (char)bytes[i];
            }
        }

        static const char *const errors[] = {"None", "Timeout", "NotFound", "Refused", "Unreachable", "Closed", "NoNetwork",
            "NoSocket", "InUse", "NotSupported", "Failed"};

        static void put_error(void)
        {
            chipsharp_i32 error = ChipSharp_Runtime_NetError();
            put(error >= 0 && error <= 10 ? errors[error] : "?");
        }

        static void say(void)
        {
            line[used++] = '\n';
            out(line, used);
            used = 0;
        }

        static int length(const char *text)
        {
            int n = 0;
            while (text[n] != 0)
            {
                n++;
            }

            return n;
        }

        // ChipSharp's failure: what the program writes, and the exit code 1.
        __attribute__((noreturn)) void chipsharp_fail(const char *message)
        {
            put("stopped: ");
            put(message);
            say();
            end(1);
        }

        // lwIP's random numbers (chipsharp_lwip_arch.h): a fixed sequence, the same in every run.
        chipsharp_u32 chipsharp_lwip_random(void)
        {
            static chipsharp_u32 state = 12345u;
            state = state * 1103515245u + 12345u;
            return state >> 1;
        }

        // ---- The stand-in MAC and the wire --------------------------------------------------------------------------------
        //
        // The board's MAC 02:00:00:00:00:01. On the wire, a peer that answers ARP for 10.0.0.99 and 10.0.0.53, echoes UDP on
        // 10.0.0.99 port 7, resets a TCP SYN to 10.0.0.99, and answers DNS at 10.0.0.53 (board.example and dhcp.example are
        // 10.0.0.99, missing.example does not exist, any other name gets no answer); and, once dhcp_server is 1, a DHCP
        // server at 10.0.0.1 (RFC 2131: an OFFER for a DISCOVER, an ACK for a REQUEST, of 10.0.0.42 with the mask, the
        // router 10.0.0.1 and the name server 10.0.0.53, T1 a minute), which answers ARP for itself then. Everything else
        // the board sends is dropped.

        #define PEER 0x0A000063u        // 10.0.0.99
        #define MASK_ON_WIRE 0xFFFFFF00u
        #define NAME_SERVER 0x0A000035u // 10.0.0.53
        #define FRAMES 8

        static const chipsharp_u8 board_mac[6] = {2, 0, 0, 0, 0, 1};
        static const chipsharp_u8 peer_mac[6] = {2, 0, 0, 0, 0, 0x63};

        static int phy = 1;        // a PHY answers: chipsharp_eth_start works
        static int link = 1;       // the cable is in
        static int may_wait = 1;   // chipsharp_eth_can_wait
        static int mac_started;
        static int sent_stopped;   // frames handed over while the MAC was stopped
        static int dhcp_sent;      // DHCP messages to the servers' port
        static int dhcp_server;    // the DHCP server at 10.0.0.1 answers
        static int dhcp_discovers; // DHCPDISCOVERs, DHCPREQUESTs, DHCPRELEASEs it saw
        static int dhcp_requests;
        static int dhcp_releases;
        static u64 clock_ahead;    // milliseconds the driver's clock (lwIP's sys_now) is ahead of the PC's
        static int announced;      // ARP announcements (gratuitous ARP) of the board's address
        static chipsharp_u32 asked[16];
        static int asked_count;

        static chipsharp_u8 frames[FRAMES][1514];
        static int frame_lengths[FRAMES];
        static int frames_first;
        static int frames_count;

        static unsigned int get16(const chipsharp_u8 *p)
        {
            return (unsigned int)p[0] << 8 | p[1];
        }

        static chipsharp_u32 get32(const chipsharp_u8 *p)
        {
            return (chipsharp_u32)p[0] << 24 | (chipsharp_u32)p[1] << 16 | (chipsharp_u32)p[2] << 8 | p[3];
        }

        static void set16(chipsharp_u8 *p, unsigned int value)
        {
            p[0] = (chipsharp_u8)(value >> 8);
            p[1] = (chipsharp_u8)value;
        }

        static void set32(chipsharp_u8 *p, chipsharp_u32 value)
        {
            set16(p, value >> 16);
            set16(p + 2, value & 0xffffu);
        }

        static chipsharp_u32 sum16(const chipsharp_u8 *p, int count, chipsharp_u32 sum)
        {
            for (int i = 0; i + 1 < count; i += 2)
            {
                sum += get16(p + i);
            }

            if (count & 1)
            {
                sum += (chipsharp_u32)p[count - 1] << 8;
            }

            return sum;
        }

        static unsigned int fold(chipsharp_u32 sum)
        {
            while (sum >> 16)
            {
                sum = (sum & 0xffffu) + (sum >> 16);
            }

            return ~sum & 0xffffu;
        }

        static int was_asked(chipsharp_u32 address)
        {
            for (int i = 0; i < asked_count; i++)
            {
                if (asked[i] == address)
                {
                    return 1;
                }
            }

            return 0;
        }

        // A frame for the board, the next chipsharp_eth_receive gives; its Ethernet header filled here.
        static chipsharp_u8 *reply(unsigned int type)
        {
            if (frames_count == FRAMES)
            {
                return 0;
            }

            chipsharp_u8 *f = frames[(frames_first + frames_count) % FRAMES];
            memcpy(f, board_mac, 6);
            memcpy(f + 6, peer_mac, 6);
            set16(f + 12, type);
            return f;
        }

        static void queue(int count)
        {
            frame_lengths[(frames_first + frames_count) % FRAMES] = count;
            frames_count++;
        }

        // An IPv4 packet from <from> to the board's <to>, of <protocol>, with <count> bytes after its header (filled by the
        // caller at f + 34): the header and its checksum.
        static void ip_header(chipsharp_u8 *f, chipsharp_u32 from, chipsharp_u32 to, int protocol, int count)
        {
            chipsharp_u8 *ip = f + 14;
            memset(ip, 0, 20);
            ip[0] = 0x45;
            set16(ip + 2, (unsigned int)(20 + count));
            ip[8] = 64;
            ip[9] = (chipsharp_u8)protocol;
            set32(ip + 12, from);
            set32(ip + 16, to);
            set16(ip + 10, fold(sum16(ip, 20, 0)));
        }

        static void on_arp(const chipsharp_u8 *f)
        {
            if (get16(f + 20) != 1)
            {
                return;
            }

            chipsharp_u32 sender = get32(f + 28);
            chipsharp_u32 target = get32(f + 38);
            if (sender == target)
            {
                announced++;
                return;
            }

            if (asked_count < 16 && !was_asked(target))
            {
                asked[asked_count++] = target;
            }

            if (target != PEER && target != NAME_SERVER && !(dhcp_server && target == 0x0A000001u))
            {
                return;
            }

            chipsharp_u8 *r = reply(0x0806);
            if (r == 0)
            {
                return;
            }

            set16(r + 14, 1);
            set16(r + 16, 0x0800);
            r[18] = 6;
            r[19] = 4;
            set16(r + 20, 2);
            memcpy(r + 22, peer_mac, 6);
            set32(r + 28, target);
            memcpy(r + 32, f + 22, 6);
            set32(r + 38, sender);
            queue(42);
        }

        // A UDP datagram to the board, its checksum 0 (none: allowed in IPv4).
        static void udp_reply(chipsharp_u32 from, unsigned int from_port, chipsharp_u32 to, unsigned int to_port,
            const chipsharp_u8 *data, int count)
        {
            chipsharp_u8 *r = reply(0x0800);
            if (r == 0)
            {
                return;
            }

            chipsharp_u8 *udp = r + 34;
            set16(udp, from_port);
            set16(udp + 2, to_port);
            set16(udp + 4, (unsigned int)(8 + count));
            set16(udp + 6, 0);
            memmove(udp + 8, data, (__SIZE_TYPE__)count);
            ip_header(r, from, to, 17, 8 + count);
            queue(34 + 8 + count);
        }

        // DNS at 10.0.0.53: the question's name read, the answer built after it.
        static void on_dns(chipsharp_u32 to, unsigned int to_port, const chipsharp_u8 *query, int count)
        {
            char name[64];
            int n = 0;
            int at = 12;
            while (at < count && query[at] != 0 && n < 60)
            {
                int label = query[at++];
                if (n > 0)
                {
                    name[n++] = '.';
                }

                for (int i = 0; i < label && at < count && n < 60; i++)
                {
                    name[n++] = (char)query[at++];
                }
            }

            name[n] = 0;
            int question_end = at + 1 + 4; // the name's 0, its type and class
            int known = (n == 13 && memcmp(name, "board.example", 13) == 0) || (n == 12 && memcmp(name, "dhcp.example", 12) == 0);
            int missing = n == 15 && memcmp(name, "missing.example", 15) == 0;
            if ((!known && !missing) || question_end > count)
            {
                return; // no answer
            }

            chipsharp_u8 answer[300];
            memcpy(answer, query, (__SIZE_TYPE__)question_end);
            set16(answer + 2, missing ? 0x8183 : 0x8180); // a response; NXDOMAIN for the missing name
            set16(answer + 6, known ? 1 : 0);
            set16(answer + 8, 0);
            set16(answer + 10, 0);
            int length = question_end;
            if (known)
            {
                chipsharp_u8 *a = answer + length;
                set16(a, 0xc00c);   // the question's name
                set16(a + 2, 1);    // A
                set16(a + 4, 1);    // IN
                set32(a + 6, 60);   // its TTL
                set16(a + 10, 4);
                set32(a + 12, PEER);
                length += 16;
            }

            udp_reply(NAME_SERVER, 53, to, to_port, answer, length);
        }

        // DHCP at 10.0.0.1, port 67 (RFC 2131, 2 and 4.3; the options of RFC 2132): <message> the client's, after its UDP
        // header (BOOTP's fixed part, 236 bytes, then the magic cookie and the options); the answer to the board's port 68,
        // to 255.255.255.255 (the client has no address yet; a renewal's ACK is the same), from the server's port 67.
        static void on_dhcp(const chipsharp_u8 *message, int count)
        {
            if (count < 244 || message[0] != 1 || get32(message + 236) != 0x63825363u)
            {
                return;
            }

            int type = 0;
            for (int at = 240; at + 1 < count && message[at] != 255;)
            {
                if (message[at] == 0)
                {
                    at++;
                    continue;
                }

                if (message[at] == 53 && at + 2 < count)
                {
                    type = message[at + 2];
                }

                at += 2 + message[at + 1];
            }

            dhcp_discovers += type == 1;
            dhcp_requests += type == 3;
            dhcp_releases += type == 7;
            if (!dhcp_server || (type != 1 && type != 3))
            {
                return;
            }

            chipsharp_u8 answer[300];
            memset(answer, 0, sizeof answer);
            answer[0] = 2;                          // BOOTREPLY
            answer[1] = 1;
            answer[2] = 6;
            memcpy(answer + 4, message + 4, 4);     // xid
            memcpy(answer + 10, message + 10, 2);   // flags
            memcpy(answer + 12, message + 12, 4);   // ciaddr (a renewal's)
            set32(answer + 16, 0x0A00002Au);        // yiaddr: 10.0.0.42
            memcpy(answer + 28, message + 28, 16);  // chaddr
            set32(answer + 236, 0x63825363u);
            chipsharp_u8 *o = answer + 240;
            *o++ = 53, *o++ = 1, *o++ = type == 1 ? 2 : 5;          // DHCPOFFER, DHCPACK
            *o++ = 54, *o++ = 4, set32(o, 0x0A000001u), o += 4;     // the server
            *o++ = 51, *o++ = 4, set32(o, 600), o += 4;             // the lease: 10 minutes
            *o++ = 58, *o++ = 4, set32(o, 60), o += 4;              // T1: renew after a minute
            *o++ = 59, *o++ = 4, set32(o, 300), o += 4;             // T2
            *o++ = 1, *o++ = 4, set32(o, MASK_ON_WIRE), o += 4;     // the subnet mask
            *o++ = 3, *o++ = 4, set32(o, 0x0A000001u), o += 4;      // the router
            *o++ = 6, *o++ = 4, set32(o, NAME_SERVER), o += 4;      // the name server
            *o++ = 255;
            udp_reply(0x0A000001u, 67, 0xFFFFFFFFu, 68, answer, (int)(o - answer));
        }

        static void on_ip(const chipsharp_u8 *f, int count)
        {
            const chipsharp_u8 *ip = f + 14;
            int header = (ip[0] & 15) * 4;
            int total = (int)get16(ip + 2);
            if (total > count - 14)
            {
                return;
            }

            chipsharp_u32 from = get32(ip + 12);
            chipsharp_u32 to = get32(ip + 16);
            const chipsharp_u8 *payload = ip + header;
            int payload_count = total - header;
            if (ip[9] == 17)
            {
                unsigned int from_port = get16(payload);
                unsigned int to_port = get16(payload + 2);
                if (to_port == 67)
                {
                    dhcp_sent++;
                    on_dhcp(payload + 8, payload_count - 8);
                }
                else if (to == PEER && to_port == 7)
                {
                    udp_reply(PEER, 7, from, from_port, payload + 8, payload_count - 8);
                }
                else if (to == NAME_SERVER && to_port == 53)
                {
                    on_dns(from, from_port, payload + 8, payload_count - 8);
                }
            }
            else if (ip[9] == 6 && to == PEER && (payload[13] & 0x02) != 0)
            {
                // a SYN to the peer: reset, as a closed port answers (RFC 9293 3.10.7.1)
                chipsharp_u8 *r = reply(0x0800);
                if (r == 0)
                {
                    return;
                }

                chipsharp_u8 *tcp = r + 34;
                memset(tcp, 0, 20);
                set16(tcp, get16(payload + 2));
                set16(tcp + 2, get16(payload));
                set32(tcp + 8, get32(payload + 4) + 1);
                tcp[12] = 0x50;
                tcp[13] = 0x14; // RST, ACK
                chipsharp_u8 pseudo[12];
                set32(pseudo, PEER);
                set32(pseudo + 4, from);
                pseudo[8] = 0;
                pseudo[9] = 6;
                set16(pseudo + 10, 20);
                set16(tcp + 16, fold(sum16(tcp, 20, sum16(pseudo, 12, 0))));
                ip_header(r, PEER, from, 6, 20);
                queue(54);
            }
        }

        chipsharp_i32 chipsharp_eth_start(chipsharp_u8 *mac)
        {
            if (!phy)
            {
                return 0;
            }

            memcpy(mac, board_mac, 6);
            mac_started = 1;
            return 1;
        }

        void chipsharp_eth_stop(void)
        {
            mac_started = 0;
            frames_count = 0;
        }

        chipsharp_i32 chipsharp_eth_link_up(void)
        {
            return link;
        }

        chipsharp_i32 chipsharp_eth_send(const chipsharp_u8 *frame, chipsharp_i32 count)
        {
            if (!mac_started)
            {
                sent_stopped++;
                return 1;
            }

            if (count >= 42 && get16(frame + 12) == 0x0806)
            {
                on_arp(frame);
            }
            else if (count >= 34 && get16(frame + 12) == 0x0800)
            {
                on_ip(frame, count);
            }

            return 1;
        }

        chipsharp_i32 chipsharp_eth_receive(chipsharp_u8 *frame, chipsharp_i32 capacity)
        {
            if (!mac_started || frames_count == 0)
            {
                return 0;
            }

            int count = frame_lengths[frames_first];
            const chipsharp_u8 *f = frames[frames_first];
            frames_first = (frames_first + 1) % FRAMES;
            frames_count--;
            if (count > capacity)
            {
                return 0;
            }

            memcpy(frame, f, (__SIZE_TYPE__)count);
            return count;
        }

        chipsharp_u32 chipsharp_eth_milliseconds(void)
        {
            return (chipsharp_u32)(host_milliseconds() + clock_ahead);
        }

        chipsharp_i32 chipsharp_eth_can_wait(void)
        {
            return may_wait;
        }

        // ---- The program --------------------------------------------------------------------------------------------------

        #define BOARD 0x0A000002u // 10.0.0.2
        #define MASK 0xFFFFFF00u  // 255.255.255.0
        #define GATEWAY 0x0A000001u

        static chipsharp_u8 big[30000];
        static chipsharp_u8 got[30000];

        static void ethernet(const char *what)
        {
            put(what);
            put(": connected ");
            put_int(ChipSharp_Runtime_EthernetConnected());
            put(" address ");
            put_address(ChipSharp_Runtime_EthernetAddress());
            say();
        }

        // An Ethernet call's result.
        static void value(const char *what, long long number)
        {
            put(what);
            put(": ");
            put_int(number);
            say();
        }

        // A Net call's result, and NetError after it.
        static void result(const char *what, long long value)
        {
            put(what);
            put(": ");
            put_int(value);
            put(" ");
            put_error();
            say();
        }

        static chipsharp_u32 resolve(const char *name, chipsharp_i32 timeout)
        {
            return ChipSharp_Runtime_NetResolve((const chipsharp_u8 *)name, length(name), timeout);
        }

        static chipsharp_i32 write_text(chipsharp_i32 socket, const char *text)
        {
            return ChipSharp_Runtime_NetWrite(socket, (const chipsharp_u8 *)text, length(text), 1000);
        }

        static chipsharp_i32 send_text(chipsharp_i32 socket, chipsharp_u32 address, chipsharp_i32 port, const char *text)
        {
            return ChipSharp_Runtime_NetSend(socket, address, port, (const chipsharp_u8 *)text, length(text));
        }

        // Read: what it gave, as text, and the error.
        static void read_line(const char *what, chipsharp_i32 socket, chipsharp_i32 count, chipsharp_i32 timeout)
        {
            chipsharp_u8 buffer[64];
            chipsharp_i32 n = ChipSharp_Runtime_NetRead(socket, buffer, count, timeout);
            put(what);
            put(": ");
            put_int(n);
            put(" ");
            put_error();
            if (n > 0)
            {
                put(" '");
                put_bytes(buffer, n);
                put("'");
            }

            say();
        }

        // Receive: what it gave, as text, the error and the sender (the remote end).
        static void receive_line(const char *what, chipsharp_i32 socket, chipsharp_i32 count, chipsharp_i32 timeout)
        {
            chipsharp_u8 buffer[64];
            chipsharp_i32 n = ChipSharp_Runtime_NetReceive(socket, buffer, count, timeout);
            put(what);
            put(": ");
            put_int(n);
            put(" ");
            put_error();
            if (n > 0)
            {
                put(" '");
                put_bytes(buffer, n);
                put("'");
            }

            if (n >= 0 && ChipSharp_Runtime_NetError() == 0)
            {
                put(" from ");
                put_address(ChipSharp_Runtime_NetRemoteAddress(socket));
                chipsharp_i32 port = ChipSharp_Runtime_NetRemotePort(socket);
                put(":");
                if (port >= 49152)
                {
                    put("ephemeral"); // lwIP's local ports start at 49152 (UDP_LOCAL_PORT_RANGE_START)
                }
                else
                {
                    put_int(port);
                }
            }

            say();
        }

        // Reads until <count> bytes came or a read gives none: all of them, in order (big's pattern)? With <show>, how many.
        static void read_all(const char *what, chipsharp_i32 socket, chipsharp_i32 count, int show)
        {
            chipsharp_i32 total = 0;
            while (total < count)
            {
                chipsharp_i32 n = ChipSharp_Runtime_NetRead(socket, got + total, count - total < 2048 ? count - total : 2048, 1000);
                if (n <= 0)
                {
                    break;
                }

                total += n;
            }

            int in_order = 1;
            for (chipsharp_i32 i = 0; i < total; i++)
            {
                in_order &= got[i] == big[i];
            }

            put(what);
            put(":");
            if (show)
            {
                put(" ");
                put_int(total);
            }

            put(total == count ? " all" : " not all");
            put(in_order ? " in order" : " out of order");
            say();
        }

        int test_main(void)
        {
            for (int i = 0; i < (int)sizeof big; i++)
            {
                big[i] = (chipsharp_u8)('a' + (i * 7 + i / 251) % 26);
            }

            ethernet("before");
            result("OpenUdp before a Connect", ChipSharp_Runtime_NetOpenUdp(0));
            result("Resolve before a Connect", resolve("board.example", 100));

            phy = 0;
            value("UseAddress with no PHY", ChipSharp_Runtime_EthernetUseAddress(BOARD, MASK, GATEWAY, NAME_SERVER, 200));
            phy = 1;

            link = 0;
            u64 began = host_milliseconds();
            chipsharp_i32 up = ChipSharp_Runtime_EthernetUseAddress(BOARD, MASK, GATEWAY, NAME_SERVER, 100);
            put("UseAddress with no link: ");
            put_int(up);
            put(host_milliseconds() - began >= 100 ? " after 100 ms or more" : " too soon");
            say();
            ethernet("no link");
            link = 1;

            value("UseAddress", ChipSharp_Runtime_EthernetUseAddress(BOARD, MASK, GATEWAY, NAME_SERVER, 1000));
            ethernet("fixed");
            put("announced its address: ");
            put_int(announced > 0);
            say();

            // TCP to the board's own address
            chipsharp_i32 listener = ChipSharp_Runtime_NetListen(5000);
            result("Listen 5000", listener);
            result("Listen 5000 again", ChipSharp_Runtime_NetListen(5000));
            result("Accept with none waiting", ChipSharp_Runtime_NetAccept(listener, 50));
            result("Connect to a closed port", ChipSharp_Runtime_NetConnect(BOARD, 5001, 1000));
            chipsharp_i32 client = ChipSharp_Runtime_NetConnect(BOARD, 5000, 1000);
            result("Connect", client);
            put("client's remote: ");
            put_address(ChipSharp_Runtime_NetRemoteAddress(client));
            put(":");
            put_int(ChipSharp_Runtime_NetRemotePort(client));
            say();
            chipsharp_i32 server = ChipSharp_Runtime_NetAccept(listener, 1000);
            result("Accept", server);
            put("server's remote: ");
            put_address(ChipSharp_Runtime_NetRemoteAddress(server));
            put(ChipSharp_Runtime_NetRemotePort(server) >= 49152 ? ":ephemeral" : ":?");
            say();
            put("connected: client ");
            put_int(ChipSharp_Runtime_NetConnected(client));
            put(" server ");
            put_int(ChipSharp_Runtime_NetConnected(server));
            say();
            result("client writes hello", write_text(client, "hello"));
            result("server's Available", ChipSharp_Runtime_NetAvailable(server));
            read_line("server reads", server, 64, 1000);
            result("server writes world!", write_text(server, "world!"));
            read_line("client reads 3", client, 3, 1000);
            result("client's Available", ChipSharp_Runtime_NetAvailable(client));
            read_line("client reads the rest", client, 64, 1000);
            read_line("client reads with nothing there", client, 64, 50);
            result("client writes 5000", ChipSharp_Runtime_NetWrite(client, big, 5000, 1000));
            read_all("server reads 5000", server, 5000, 1);

            chipsharp_i32 taken = ChipSharp_Runtime_NetWrite(client, big, 30000, 200);
            put("client writes 30000, the server not reading: ");
            put(taken > 0 && taken < 30000 ? "some taken " : "wrong count ");
            put_error();
            say();
            read_all("server reads what was taken", server, taken, 0);

            ChipSharp_Runtime_NetClose(client);
            read_line("server reads after the client closed", server, 64, 1000);
            put("server connected: ");
            put_int(ChipSharp_Runtime_NetConnected(server));
            say();
            ChipSharp_Runtime_NetClose(server);

            // UDP to the board's own address
            chipsharp_i32 u1 = ChipSharp_Runtime_NetOpenUdp(6000);
            result("OpenUdp 6000", u1);
            result("OpenUdp 6000 again", ChipSharp_Runtime_NetOpenUdp(6000));
            chipsharp_i32 u2 = ChipSharp_Runtime_NetOpenUdp(0);
            result("OpenUdp any port", u2);
            result("Send ping", send_text(u2, BOARD, 6000, "ping"));
            result("u1's Available", ChipSharp_Runtime_NetAvailable(u1));
            receive_line("u1 receives", u1, 64, 1000);
            result("Send pong back", send_text(u1, ChipSharp_Runtime_NetRemoteAddress(u1), ChipSharp_Runtime_NetRemotePort(u1),
                "pong"));
            receive_line("u2 receives", u2, 64, 1000);
            ChipSharp_Runtime_NetSend(u2, BOARD, 6000, big, 100);
            send_text(u2, BOARD, 6000, "a");
            send_text(u2, BOARD, 6000, "bc");
            result("u1's Available, three datagrams", ChipSharp_Runtime_NetAvailable(u1));
            receive_line("u1 receives 10 of 100", u1, 10, 1000);
            receive_line("u1 receives the next", u1, 64, 1000);
            receive_line("u1 receives the next", u1, 64, 1000);
            ChipSharp_Runtime_NetSend(u2, BOARD, 6000, big, 0);
            receive_line("u1 receives an empty one", u1, 64, 1000);
            receive_line("u1 receives with nothing there", u1, 64, 50);
            result("Send to 127.0.0.1", send_text(u2, 0x7F000001u, 6000, "lo"));
            receive_line("u1 receives", u1, 64, 1000);

            // over the wire, to the peer
            result("Send to the peer's echo", send_text(u2, PEER, 7, "echo me"));
            receive_line("u2 receives", u2, 64, 1000);
            result("Connect to the peer", ChipSharp_Runtime_NetConnect(PEER, 80, 1000));
            result("Connect to nobody", ChipSharp_Runtime_NetConnect(0x0A000062u, 80, 100));
            put("asked ARP for: the peer ");
            put_int(was_asked(PEER));
            put(" nobody ");
            put_int(was_asked(0x0A000062u));
            say();

            // names
            put("Resolve 10.1.2.3: ");
            put_address(resolve("10.1.2.3", 100));
            put(" ");
            put_error();
            say();
            put("Resolve board.example: ");
            put_address(resolve("board.example", 1000));
            put(" ");
            put_error();
            say();
            put("Resolve it again, remembered: ");
            put_address(resolve("board.example", 1));
            put(" ");
            put_error();
            say();
            put("Resolve missing.example: ");
            put_address(resolve("missing.example", 1000));
            put(" ");
            put_error();
            say();
            put("Resolve silent.example: ");
            put_address(resolve("silent.example", 100));
            put(" ");
            put_error();
            say();

            // the table's limit
            ChipSharp_Runtime_NetClose(u1);
            ChipSharp_Runtime_NetClose(u2);
            ChipSharp_Runtime_NetClose(listener);
            chipsharp_i32 open[8];
            int opened = 0;
            for (int i = 0; i < 8; i++)
            {
                open[i] = ChipSharp_Runtime_NetOpenUdp(0);
                opened += open[i] >= 0;
            }

            put("opened ");
            put_int(opened);
            say();
            result("a ninth socket", ChipSharp_Runtime_NetOpenUdp(0));
            for (int i = 0; i < 8; i++)
            {
                ChipSharp_Runtime_NetClose(open[i]);
            }

            // the cable out and back
            link = 0;
            ethernet("cable out");
            link = 1;
            ethernet("cable back");

            // Disconnect, with a connection and a UDP socket open
            listener = ChipSharp_Runtime_NetListen(5002);
            client = ChipSharp_Runtime_NetConnect(BOARD, 5002, 1000);
            server = ChipSharp_Runtime_NetAccept(listener, 1000);
            u1 = ChipSharp_Runtime_NetOpenUdp(0);
            put("open before Disconnect: ");
            put_int(listener >= 0 && client >= 0 && server >= 0 && u1 >= 0);
            say();
            ChipSharp_Runtime_EthernetDisconnect();
            ethernet("Disconnect");
            read_line("client reads after Disconnect", client, 64, 50);
            result("Send after Disconnect", send_text(u1, BOARD, 6000, "x"));
            result("OpenUdp after Disconnect", ChipSharp_Runtime_NetOpenUdp(0));
            result("Connect after Disconnect", ChipSharp_Runtime_NetConnect(BOARD, 5002, 100));
            result("Resolve after Disconnect", resolve("board.example", 100));
            ChipSharp_Runtime_NetClose(client);
            ChipSharp_Runtime_NetClose(server);
            ChipSharp_Runtime_NetClose(listener);
            ChipSharp_Runtime_NetClose(u1);
            ChipSharp_Runtime_EthernetDisconnect();
            ethernet("Disconnect again");

            // DHCP with no server
            began = host_milliseconds();
            up = ChipSharp_Runtime_EthernetConnect(300);
            put("Connect with no DHCP server: ");
            put_int(up);
            put(host_milliseconds() - began >= 300 ? " after 300 ms or more" : " too soon");
            say();
            put("DHCP asked: ");
            put_int(dhcp_sent > 0);
            say();
            ethernet("after it");
            result("OpenUdp after it", ChipSharp_Runtime_NetOpenUdp(0));

            // DHCP with a server: the address, the mask, the router and the name server from it
            dhcp_server = 1;
            began = host_milliseconds();
            up = ChipSharp_Runtime_EthernetConnect(3000);
            put("Connect with a DHCP server: ");
            put_int(up);
            put(host_milliseconds() - began < 3000 ? " in time" : " too late");
            say();
            ethernet("from DHCP");
            put("DHCP's messages: discovers ");
            put_int(dhcp_discovers >= 1);
            put(" requests ");
            put_int(dhcp_requests);
            say();
            put("Resolve dhcp.example through DHCP's name server: ");
            put_address(resolve("dhcp.example", 1000));
            put(" ");
            put_error();
            say();
            u1 = ChipSharp_Runtime_NetOpenUdp(0);
            result("Send to the peer's echo through DHCP's mask", send_text(u1, PEER, 7, "lease"));
            receive_line("u1 receives", u1, 64, 1000);
            ChipSharp_Runtime_NetClose(u1);

            // the lease's renewal at T1, a minute (lwIP's DHCP counts in its coarse timer's minutes): the clock a minute and
            // a second on, then IsConnected, the service point, runs lwIP's timers: a DHCPREQUEST to the server, its ACK
            int requests = dhcp_requests;
            clock_ahead += 61000;
            for (int i = 0; i < 10; i++)
            {
                ChipSharp_Runtime_EthernetConnected();
            }

            put("renewed: requests ");
            put_int(dhcp_requests - requests);
            say();
            ethernet("after the renewal");

            // another fixed address, no name server; a Connect while connected leaves first
            value("UseAddress 10.0.0.7", ChipSharp_Runtime_EthernetUseAddress(0x0A000007u, MASK, GATEWAY, 0, 1000));
            put("DHCP's lease released: ");
            put_int(dhcp_releases);
            say();
            value("UseAddress 10.0.0.8", ChipSharp_Runtime_EthernetUseAddress(0x0A000008u, MASK, GATEWAY, 0, 1000));
            ethernet("fixed again");
            u1 = ChipSharp_Runtime_NetOpenUdp(0);
            result("Send to itself", send_text(u1, 0x0A000008u, 7000, "x"));
            put("Resolve with no name server: ");
            put_address(resolve("other.example", 100));
            put(" ");
            put_error();
            say();
            ChipSharp_Runtime_NetClose(u1);

            put("frames sent while the MAC was stopped: ");
            put_int(sent_stopped);
            say();

            // inside Interrupts.Off: IsConnected only reads; Connect stops the program
            may_wait = 0;
            ethernet("inside Interrupts.Off");
            ChipSharp_Runtime_EthernetConnect(1000);
            put("went on");
            say();
            return 0;
        }
        """;
}

/// <summary>
/// Where lwIP 2.1.3 is, as the chip's build finds it: the folder the environment variable <see cref="Variable"/> names,
/// else <c>lwip-2.1.3</c> in ChipSharp's tools folder (<see cref="InstalledTools.Root"/>); either may be lwIP's own folder
/// (the one with src/core/init.c) or the folder its release archive was unpacked into (lwip-2.1.3 in it). Null when
/// neither has it.
/// </summary>
internal static class Lwip
{
    public const string Variable = "CHIPSHARP_LWIP";

    public const string FolderName = "lwip-2.1.3";

    private static readonly Lazy<string?> Found = new(Find);

    public static string? Folder => Found.Value;

    private static string? Find()
    {
        var places = new List<string>();
        if (Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } set)
        {
            places.Add(set.Trim().Trim('"'));
        }

        if (InstalledTools.Root(Environment.GetEnvironmentVariable) is { } root)
        {
            places.Add(Path.Combine(root, FolderName));
        }

        return places.SelectMany(place => new[] { place, Path.Combine(place, FolderName) })
            .FirstOrDefault(place => File.Exists(Path.Combine(place, "src", "core", "init.c")));
    }
}

/// <summary>
/// A test that needs lwIP 2.1.3 (<see cref="Lwip"/>) and clang (<see cref="LlvmTools"/>), and the LLVM tool
/// <c>tool</c> when it names one; with <c>onThePc</c>, also a PC whose programs ChipSharp builds (Windows x64, Linux
/// x86-64). Skipped otherwise, saying what is missing. In a test collection of its own, as the tests that build programs.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class LwipFactAttribute : FactAttribute
{
    public LwipFactAttribute(bool onThePc = false, string? tool = null)
    {
        if (Missing(onThePc, tool) is { } reason)
        {
            Skip = reason;
        }
    }

    private static string? Missing(bool onThePc, string? tool)
    {
        if (Lwip.Folder is null)
        {
            var root = InstalledTools.Root(Environment.GetEnvironmentVariable);
            return $"lwIP 2.1.3 was not found: set {Lwip.Variable} to its folder (the one with src/core/init.c)" +
                (root is null ? "." : $", or install it with chipsharp setup (into '{Path.Combine(root, Lwip.FolderName)}').");
        }

        if (onThePc && (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
                        || RuntimeInformation.OSArchitecture != Architecture.X64))
        {
            return "The PC's programs are built for Windows x64 and Linux x86-64; this machine is neither.";
        }

        try
        {
            _ = LlvmTools.Clang;
            if (tool is not null || (onThePc && OperatingSystem.IsWindows()))
            {
                _ = LlvmTools.Tool(tool ?? "llvm-dlltool");
            }

            return null;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }
}
