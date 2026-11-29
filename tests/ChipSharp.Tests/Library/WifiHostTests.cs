using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Wi-Fi on the PC (ChipSharp.Hardware.Wifi, the target "host"): Connect is true when the PC has a working network
/// connection (an adapter that is up, with an IPv4 address and a default gateway) and ignores the name and password;
/// Address is the PC's primary IPv4 address, printed in its dotted form; Disconnect makes the program forget it. A PC
/// with no network (a CI machine's) gives false and 0.0.0.0: the tests check the shape against what .NET sees of the
/// PC's adapters, not a fixed address. A program that does not use Wifi carries none of it, and an address prints with
/// no heap.
/// </summary>
public sealed class WifiHostTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Connect_is_the_PCs_own_connection_and_Address_its_primary_IPv4_address_in_dotted_form(string target)
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.Address);
            Console.WriteLine(Wifi.Connect("MyNetwork", "password", 3000));
            Console.WriteLine(Wifi.IsConnected);
            Console.WriteLine(Wifi.Address);
            Console.WriteLine($"[{Wifi.Address,-15}] [{Wifi.Address,15}]");
            Console.WriteLine(Wifi.Address.ToString());
            Console.WriteLine(Wifi.Connect("", "", 1));                     // an open network's: still the PC's
            Wifi.Disconnect();
            Console.WriteLine(Wifi.IsConnected);
            Console.WriteLine(Wifi.Address);
            Console.WriteLine(Wifi.Address == IpAddress.None);
            Wifi.Disconnect();                                               // not connected: nothing
            Console.WriteLine(Wifi.IsConnected);
            """, "Wifi", Targets.Load(target));

        Assert.Equal(0, run.ExitCode);
        var lines = run.Text.Split("\r\n");
        var (working, addresses) = PcConnection();
        Assert.Equal("0.0.0.0", lines[0]);                                  // before Connect: none
        Assert.Equal(working.ToString(), lines[1]);
        Assert.Equal(working.ToString(), lines[2]);
        if (working)
        {
            Assert.Matches(@"^(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(\.(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}$", lines[3]);
            Assert.NotEqual("0.0.0.0", lines[3]);
            Assert.Contains(lines[3], addresses);
        }
        else
        {
            Assert.Equal("0.0.0.0", lines[3]);
        }

        Assert.Equal($"[{lines[3],-15}] [{lines[3],15}]", lines[4]);
        Assert.Equal(lines[3], lines[5]);
        Assert.Equal(working.ToString(), lines[6]);
        Assert.Equal(["False", "0.0.0.0", "True", "False", ""], lines[7..]);
    }

    [HostTheory]
    [InlineData("\"123456789012345678901234567890123\", \"\", 1000",
        "System.ArgumentException: A Wi-Fi network's name has at most 32 bytes of UTF-8. (Parameter 'network')")]
    [InlineData("\"ééééééééééééééééé\", \"\", 1000", // 17 of them: 34 bytes of UTF-8
        "System.ArgumentException: A Wi-Fi network's name has at most 32 bytes of UTF-8. (Parameter 'network')")]
    [InlineData("\"MyNetwork\", new string('x', 65), 1000",
        "System.ArgumentException: A Wi-Fi password has at most 64 bytes of UTF-8. (Parameter 'password')")]
    [InlineData("\"MyNetwork\", null!, 1000",
        "System.ArgumentNullException: Value cannot be null. (Parameter 'password')")]
    [InlineData("\"MyNetwork\", \"password\", 0",
        "System.ArgumentOutOfRangeException: The time Wifi.Connect waits must be above 0 milliseconds. " +
        "(Parameter 'timeoutMilliseconds')\r\nActual value was 0.")]
    public async Task Connect_stops_the_program_for_a_name_or_password_no_network_has_and_for_no_time(string arguments,
        string exception)
    {
        var run = await BuildAndRunAsync($$"""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("before");
            Console.WriteLine(Wifi.Connect({{arguments}}));
            Console.WriteLine("after");
            """, "WifiArguments", Targets.Load("host"));

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.Equal($"Unhandled exception. {exception}", run.Errors.TrimEnd());
    }

    [HostFact]
    public async Task The_longest_name_and_password_are_32_and_64_bytes_of_UTF_8()
    {
        // 16 é are 32 bytes, 64 x the password of WPA2's 64 hex digits
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Wifi.Connect("éééééééééééééééé", new string('x', 64), 1);
            Wifi.Connect("12345678901234567890123456789012", "", 1);
            Console.WriteLine("taken");
            """, "WifiLongest", Targets.Load("host"));

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("taken\r\n", run.Text);
    }

    [HostFact]
    public void A_program_that_does_not_use_Wifi_carries_none_of_it_and_one_that_does_imports_iphlpapi()
    {
        var host = Targets.Load("host");
        var plain = Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(new IpAddress(10, 0, 0, 1));
            """, "NoWifi", host);
        var wifi = Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Wifi.Connect("MyNetwork", "password", 1));
            """, "UsesWifi", host);

        string[] wifiImports = ["iphlpapi.dll", "GetAdaptersAddresses", "Sleep", "VirtualFree"];
        Assert.All(wifiImports, name => Assert.False(Names(plain, name), name));
        Assert.All(wifiImports, name => Assert.True(Names(wifi, name), name));
    }

    [HostFact]
    public async Task An_address_prints_with_no_heap_on_a_PC_without_one()
    {
        // the target without its heap links no allocator: a program whose text made a string would not link
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            var address = new IpAddress(192, 168, 1, 42);
            Console.WriteLine(address);
            Console.WriteLine($"[{address,-16}][{address,16}] {address == IpAddress.None} {address.Value:X8}");
            Console.WriteLine(new IpAddress(0xFFFFFFFF));
            Console.WriteLine(IpAddress.None);
            Console.WriteLine(new IpAddress(10, 0, 200, 7) != address);
            Span<char> text = stackalloc char[15];
            Console.WriteLine(new IpAddress(255, 255, 255, 255).TryFormat(text, out var length) ? length : -1);
            Console.WriteLine(address.TryFormat(text[..11], out length) ? length : -1);
            Console.WriteLine(Wifi.Address);
            """, "AddressWithoutHeap", Targets.Load("host").WithoutHeap());

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("""
            192.168.1.42
            [192.168.1.42    ][    192.168.1.42] False C0A8012A
            255.255.255.255
            0.0.0.0
            True
            15
            -1
            0.0.0.0

            """.ReplaceLineEndings("\r\n"), run.Text);
    }

    [Fact]
    public void On_dotnet_an_address_is_a_value_and_Wifi_throws()
    {
        var address = new ChipSharp.Hardware.IpAddress(192, 168, 1, 42);

        Assert.Equal("192.168.1.42", address.ToString());
        Assert.Equal(0xC0A8012Au, address.Value);
        Assert.Equal(address, new ChipSharp.Hardware.IpAddress(0xC0A8012A));
        Assert.True(address != ChipSharp.Hardware.IpAddress.None);
        Assert.Equal("0.0.0.0", default(ChipSharp.Hardware.IpAddress).ToString());
        Assert.Equal("255.255.255.255", new ChipSharp.Hardware.IpAddress(uint.MaxValue).ToString());
        Assert.Throws<PlatformNotSupportedException>(() => ChipSharp.Hardware.Wifi.Connect("MyNetwork", "password"));
        Assert.Throws<PlatformNotSupportedException>(() => ChipSharp.Hardware.Wifi.Address);
    }

    /// <summary>
    /// What .NET sees of the PC's network: whether an adapter is up with an IPv4 default gateway and an IPv4 address in
    /// use (as chipsharp_wifi.c looks for one), and the addresses of such adapters, one of which Address must be.
    /// </summary>
    private static (bool Working, IReadOnlyList<string> Addresses) PcConnection()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, []); // a PC program runs on Windows only: the test is skipped elsewhere
        }

        var addresses = new List<string>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            var properties = adapter.GetIPProperties();
            if (adapter.OperationalStatus != OperationalStatus.Up || !properties.GatewayAddresses.Any(gateway =>
                gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any)))
            {
                continue;
            }

            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork
                    && unicast.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
                {
                    addresses.Add(unicast.Address.ToString());
                }
            }
        }

        return (addresses.Count > 0, addresses);
    }

    /// <summary>The program built for <paramref name="target"/> (the host or one like it) and run.</summary>
    private async Task<ProgramRun> BuildAndRunAsync(string source, string name, TargetDescription target) =>
        await HostRun.RunAsync(Build(source, name, target), [], _scratch);

    /// <summary>
    /// The program of <paramref name="source"/>, as the whole-program pass finds it for <paramref name="target"/>,
    /// built with the target's code generator and the windows-x64 runtime: the program's path.
    /// </summary>
    private string Build(string source, string name, TargetDescription target)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name);
        var analysis = WholeProgramPass.Check(IlAssembly.Load(bytes, name + ".dll"), target);
        Assert.True(analysis.IsSupported, analysis.Summary);
        var module = Lowered.Lower(analysis.ToProgram());
        ICodeGenerator generator = target.Backend == "c" ? new ChipSharp.Backend.C.CCodeGenerator() : new LlvmCodeGenerator();
        IArchRuntime runtime = new WindowsX64Runtime();
        var code = new GeneratedCode([.. generator.Generate(module, target).Files, .. runtime.Startup(target).Files]);
        var folder = Path.Combine(_scratch, name);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder }).Build(code, target).Path;
    }

    /// <summary>True when the program's file names <paramref name="name"/> (an import's DLL or function is in it once imported).</summary>
    private static bool Names(string program, string name) =>
        Encoding.ASCII.GetString(File.ReadAllBytes(program)).Contains(name + "\0", StringComparison.OrdinalIgnoreCase);
}
