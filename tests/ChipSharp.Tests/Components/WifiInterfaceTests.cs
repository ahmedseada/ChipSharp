using System.Reflection;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Components;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Microsoft.CodeAnalysis;

namespace ChipSharp.Tests.Components;

/// <summary>
/// IWifi, ChipSharp.Components' general interface of a Wi-Fi module (the owner's decision of 2026-12-20, Wi-Fi wave 1's
/// piece C): ChipSharp.Hardware.Wifi's four members (Connect, IsConnected, Address, Disconnect), signature for signature,
/// as instance members, so that code over it takes the module as a type argument (<c>where TWifi : struct, IWifi</c>, as
/// <see cref="ISerialPort"/>, <see cref="IBlockDevice"/> and <see cref="IOneWireBus"/> are taken: ChipSharp calls the
/// struct's methods directly, with no heap) and works with any module. Two have it: WifiRadio, a struct with nothing in it
/// over the chip's own radio (Wifi), and the ESP-AT modem's logic, <see cref="EspAtCore{TPort}"/> (the static
/// <see cref="EspAt"/> stays as it is: a static class has no interfaces). One generic program then behaves the same over
/// both: on .NET over the modem's logic with a scripted modem; on the PC (-t host), whose Wifi is the PC's own
/// connection, over WifiRadio as over Wifi itself and over the scripted modem as its script says; and it passes the check
/// over the modem on chips with no heap (the Uno, the CH32V003) and over WifiRadio where Wifi runs (the PC, the ESP32-S3).
/// <para>
/// Written before IWifi and WifiRadio exist, so skipped, and compiled today: the tests reach the two types by name
/// (<see cref="ComponentsType"/>, reflection) or in C# compiled while the test runs (<see cref="Joins"/>,
/// <see cref="ScriptedModem"/>), never in this file's own code. Piece C removes <see cref="NotYet"/> from each test and
/// makes it pass.
/// </para>
/// </summary>
public sealed class WifiInterfaceTests : IDisposable
{
    /// <summary>Why every test here is skipped until piece C is done.</summary>
    private const string NotYet = "Wi-Fi wave 1, piece C (IWifi in ChipSharp.Components, WifiRadio, EspAtCore's IWifi): not " +
        "implemented yet.";

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The program's own code, written once for any Wi-Fi module: its four members through the interface, each step's
    /// result in one line.
    /// </summary>
    private const string Joins = """
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        public static class Joins
        {
            public static string Run<TWifi>(ref TWifi wifi, string network, string password) where TWifi : struct, IWifi
            {
                var before = wifi.IsConnected + " " + wifi.Address;
                var joined = wifi.Connect(network, password, 3_000);
                var during = wifi.IsConnected + " " + (wifi.Address != IpAddress.None);
                wifi.Disconnect();
                var after = wifi.IsConnected + " " + wifi.Address;
                return before + "|" + joined + "|" + during + "|" + after;
            }
        }
        """;

    /// <summary>
    /// An ESP-AT modem on the other end of a port, as a script: each command line it is sent (ending in CR LF) gets the
    /// next of its replies, those of Espressif's ESP-AT user guide (<see cref="EspAtModem"/>'s): Open's AT, ATE0,
    /// AT+CWMODE=1 and AT+CWQAP; Connect's AT+CWJAP and AT+CIFSR, 192.168.1.42; Disconnect's AT+CWQAP. Plain C# that
    /// ChipSharp compiles too (static fields, a switch), so the same script runs on .NET and in a PC program.
    /// </summary>
    private const string ScriptedModem = """
        using ChipSharp.Components;

        public struct ScriptedModem : ISerialPort
        {
            static int command;     // the reply being sent: the command line's number
            static int at = -1;     // how far into it; -1 while no line has ended
            static int last;        // the byte received before

            public int ReadByte()
            {
                if (at < 0)
                {
                    return -1;
                }

                var reply = Reply(command);
                if (reply.Length == 0)
                {
                    at = -1;
                    return -1;
                }

                int c = reply[at++];
                if (at == reply.Length)
                {
                    at = -1;            // all of it sent: the next line gets the next reply
                    command++;
                }

                return c;
            }

            public void WriteByte(byte value)
            {
                if (last == '\r' && value == '\n')
                {
                    at = 0;
                }

                last = value;
            }

            static string Reply(int line) => line switch
            {
                0 or 1 or 2 or 3 => "\r\nOK\r\n",
                4 => "WIFI CONNECTED\r\nWIFI GOT IP\r\n\r\nOK\r\n",
                5 => "+CIFSR:STAIP,\"192.168.1.42\"\r\n+CIFSR:STAMAC,\"18:fe:34:a1:b2:c3\"\r\n\r\nOK\r\n",
                6 => "WIFI DISCONNECT\r\n\r\nOK\r\n",
                _ => "",
            };
        }
        """;

    /// <summary>What <see cref="Joins"/> gives over the scripted modem: not connected, joined, connected with an address, left.</summary>
    private const string OverTheScript = "False 0.0.0.0|True|True True|False 0.0.0.0";

    [Fact(Skip = NotYet)]
    public void IWifi_has_Wifis_four_members_signature_for_signature_as_instance_members()
    {
        var iwifi = ComponentsType("IWifi");

        Assert.True(iwifi.IsInterface && iwifi.IsPublic);
        var members = Shapes(iwifi, BindingFlags.Instance);
        Assert.Equal(["Address", "Connect", "Disconnect", "IsConnected"], members.Select(member => member.Name));
        Assert.Equal(Shapes(typeof(Wifi), BindingFlags.Static), members);
        Assert.Contains(("Connect", "System.Boolean Connect(System.String network, System.String password, " +
            "System.Int32 timeoutMilliseconds = 30000)"), members);
    }

    [Fact(Skip = NotYet)]
    public void WifiRadio_is_a_struct_with_nothing_in_it_over_the_chips_Wifi_that_implements_IWifi()
    {
        var iwifi = ComponentsType("IWifi");
        var radio = ComponentsType("WifiRadio");

        // a value type of no fields: the chip has one radio, Wifi's, and the struct only reaches it
        Assert.True(radio.IsValueType && radio.IsPublic);
        Assert.Contains(iwifi, radio.GetInterfaces());
        Assert.Empty(radio.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));

        // its members are Wifi's: on .NET they throw as Wifi's do (ChipSharp.Hardware's ChipOnly)
        var instance = Activator.CreateInstance(radio)!;
        AssertWifis("Connect", () => iwifi.GetMethod("Connect")!.Invoke(instance, ["MyNetwork", "password", 1_000]));
        AssertWifis("IsConnected", () => iwifi.GetProperty("IsConnected")!.GetValue(instance));
        AssertWifis("Address", () => iwifi.GetProperty("Address")!.GetValue(instance));
        AssertWifis("Disconnect", () => iwifi.GetMethod("Disconnect")!.Invoke(instance, null));

        static void AssertWifis(string member, Action call)
        {
            var error = Assert.Throws<TargetInvocationException>(call);
            var inner = Assert.IsType<PlatformNotSupportedException>(error.InnerException);
            Assert.StartsWith($"ChipSharp.Hardware.Wifi.{member} runs on a chip", inner.Message, StringComparison.Ordinal);
        }
    }

    [Fact(Skip = NotYet)]
    public void The_ESP_AT_modems_logic_implements_IWifi_for_any_port_and_works_through_it()
    {
        var iwifi = ComponentsType("IWifi");
        Assert.Contains(iwifi, typeof(EspAtCore<>).GetInterfaces());

        // over the test's model of a modem (EspAtModem), through the interface only: the box is the one modem's logic
        var modem = new EspAtModem();
        var core = new EspAtCore<EspAtPort>(new EspAtPort(modem));
        Assert.True(core.Open());
        object boxed = core;
        modem.Commands.Clear();

        Assert.True((bool)iwifi.GetMethod("Connect")!.Invoke(boxed, ["lab", "secret", 30_000])!);
        Assert.True((bool)iwifi.GetProperty("IsConnected")!.GetValue(boxed)!);
        Assert.Equal(new IpAddress(192, 168, 1, 42), iwifi.GetProperty("Address")!.GetValue(boxed));
        iwifi.GetMethod("Disconnect")!.Invoke(boxed, null);
        Assert.False((bool)iwifi.GetProperty("IsConnected")!.GetValue(boxed)!);
        Assert.Equal(IpAddress.None, iwifi.GetProperty("Address")!.GetValue(boxed));
        Assert.Equal(["AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR", "AT+CWQAP"], modem.Commands);
    }

    [Fact(Skip = NotYet)]
    public void A_generic_method_over_IWifi_runs_on_dotnet_over_the_modems_logic_and_a_scripted_modem()
    {
        const string onDotnet = """
            using ChipSharp.Components;

            public static class OnDotnet
            {
                public static string OverEspAt()
                {
                    var modem = new EspAtCore<ScriptedModem>(new ScriptedModem());
                    var open = modem.Open();
                    return open + "|" + Joins.Run(ref modem, "lab", "secret");
                }
            }
            """;
        var bytes = CSharpCompiler.Compile([Joins, ScriptedModem, onDotnet],
            [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "WifiInterfaceOnDotnet", OutputKind.DynamicallyLinkedLibrary);

        var result = Assembly.Load(bytes).GetType("OnDotnet")!.GetMethod("OverEspAt")!.Invoke(null, null);

        Assert.Equal("True|" + OverTheScript, result);
    }

    [HostFact(Skip = NotYet)]
    public async Task A_generic_program_over_IWifi_behaves_over_WifiRadio_as_over_Wifi_and_over_the_modem_as_its_script_on_the_PC()
    {
        // the PC's Wifi is its own connection (WifiHostTests): Connect is true with an adapter that is up, false on a PC
        // with no network; either way WifiRadio's line is Wifi's own, step for step
        const string main = """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            static class Program
            {
                static void Main()
                {
                    var radio = new WifiRadio();
                    Console.WriteLine(Joins.Run(ref radio, "MyNetwork", "password"));
                    Console.WriteLine(Direct());
                    var modem = new EspAtCore<ScriptedModem>(new ScriptedModem());
                    Console.WriteLine(modem.Open());
                    Console.WriteLine(Joins.Run(ref modem, "lab", "secret"));
                }

                // Joins.Run's steps written on Wifi itself
                static string Direct()
                {
                    var before = Wifi.IsConnected + " " + Wifi.Address;
                    var joined = Wifi.Connect("MyNetwork", "password", 3_000);
                    var during = Wifi.IsConnected + " " + (Wifi.Address != IpAddress.None);
                    Wifi.Disconnect();
                    var after = Wifi.IsConnected + " " + Wifi.Address;
                    return before + "|" + joined + "|" + during + "|" + after;
                }
            }
            """;

        var run = await HostRun.RunAsync(BuildForThePc([Joins, ScriptedModem, main], "WifiInterface"), [], _scratch);

        Assert.Equal(0, run.ExitCode);
        var lines = run.Text.Split("\r\n");
        Assert.Equal(5, lines.Length);
        Assert.Equal(lines[1], lines[0]);
        Assert.Matches(@"^False 0\.0\.0\.0\|(True\|True True|False\|False False)\|False 0\.0\.0\.0$", lines[0]);
        Assert.Equal(["True", OverTheScript, ""], lines[2..]);
        if (lines[0].Contains("|True|", StringComparison.Ordinal))
        {
            Assert.Equal(OverTheScript, lines[0]);                      // a PC with a network: the same as the modem's
        }
    }

    /// <summary>A generic program that needs no heap: the module's address printed, its state read, then left.</summary>
    private const string NoHeapJoins = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        static class Joins
        {
            public static bool Run<TWifi>(ref TWifi wifi) where TWifi : struct, IWifi
            {
                if (!wifi.Connect("MyNetwork", "password", 10_000))
                {
                    return false;
                }

                Console.WriteLine(wifi.Address);
                var on = wifi.IsConnected;
                wifi.Disconnect();
                return on && !wifi.IsConnected;
            }
        }

        class Program
        {
            static void Main()
            {
                MODULE
            }
        }
        """;

    [Theory(Skip = NotYet)]
    [InlineData("uno", "1", "0")]
    [InlineData("ch32v003-evt", "29", "30")]
    public void Over_the_modem_the_generic_program_passes_the_check_on_a_chip_with_no_heap_and_over_WifiRadio_it_needs_Wifi(
        string board, string tx, string rx)
    {
        // the pins of the board's serial port (RadioPartsProgramTests' boards), which the console shares
        var target = Shipped.Load(board);
        var modem = Load(NoHeapJoins.Replace("MODULE", $"Uart.Open(0, tx: {tx}, rx: {rx}, baud: 115200); " +
            "var modem = new EspAtCore<UartPort>(new UartPort(0)); Console.WriteLine(modem.Open(3_000) && Joins.Run(ref modem));",
            StringComparison.Ordinal));
        var radio = Load(NoHeapJoins.Replace("MODULE", "var radio = new WifiRadio(); Console.WriteLine(Joins.Run(ref radio));",
            StringComparison.Ordinal));

        var overModem = WholeProgramPass.Check(modem, target);
        var overRadio = WholeProgramPass.Check(radio, target);

        Assert.True(overModem.Problems.Count == 0, string.Join("\n", overModem.Problems));
        Assert.False(IlToTir.Lower(WholeProgramPass.Analyze(modem, target)).UsesHeap);
        Assert.False(overRadio.IsSupported);
        Assert.Contains(overRadio.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.Wifi needs Wi-Fi", StringComparison.Ordinal));
    }

    [Theory(Skip = NotYet)]
    [InlineData("host")]
    [InlineData("esp32s3-devkitc")]
    public void Over_WifiRadio_the_generic_program_passes_the_check_where_Wifi_runs(string board)
    {
        var radio = Load(NoHeapJoins.Replace("MODULE", "var radio = new WifiRadio(); Console.WriteLine(Joins.Run(ref radio));",
            StringComparison.Ordinal));

        var analysis = WholeProgramPass.Check(radio, Shipped.Load(board));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    /// <summary>ChipSharp.Components' public type <paramref name="name"/>, by name: it may not be there yet.</summary>
    private static Type ComponentsType(string name) =>
        typeof(EspAt).Assembly.GetType("ChipSharp.Components." + name)
        ?? throw new InvalidOperationException($"ChipSharp.Components.{name} is not there yet.");

    /// <summary>
    /// The public members <paramref name="type"/> declares (static or instance), as "Name: signature", by name: methods
    /// with their parameters and defaults, properties with their accessors (EspAtLogicTests' shapes).
    /// </summary>
    private static List<(string Name, string Shape)> Shapes(Type type, BindingFlags kind)
    {
        static string Shape(MemberInfo member) => member switch
        {
            MethodInfo method => $"{method.ReturnType} {method.Name}(" + string.Join(", ", method.GetParameters()
                .Select(p => $"{p.ParameterType} {p.Name}" + (p.HasDefaultValue ? $" = {p.DefaultValue}" : ""))) + ")",
            PropertyInfo property => $"{property.PropertyType} {property.Name} {{ get; }}" + (property.CanWrite ? " set;" : ""),
            _ => member.ToString()!,
        };

        return
        [
            .. type.GetMembers(BindingFlags.Public | BindingFlags.DeclaredOnly | kind)
                .Where(member => member is not MethodInfo { IsSpecialName: true })
                .Select(member => (member.Name, Shape(member)))
                .OrderBy(member => member.Name, StringComparer.Ordinal),
        ];
    }

    /// <summary>The program of <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "WifiInterface");
        return IlAssembly.Load(bytes, "WifiInterface.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }

    /// <summary>
    /// <paramref name="sources"/> built for the PC (-t host) as WifiHostTests builds its programs, ChipSharp.Components'
    /// C# with them: the program's path.
    /// </summary>
    private string BuildForThePc(IReadOnlyList<string> sources, string name)
    {
        var target = Shipped.Load("host");
        var bytes = CSharpCompiler.Compile(sources, [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name);
        var analysis = WholeProgramPass.Check(IlAssembly.Load(bytes, name + ".dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]),
            target);
        Assert.True(analysis.IsSupported, analysis.Summary);
        var module = Lowered.Lower(analysis.ToProgram());
        IArchRuntime runtime = new WindowsX64Runtime();
        var code = new GeneratedCode([.. new LlvmCodeGenerator().Generate(module, target).Files, .. runtime.Startup(target).Files]);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = Path.Combine(_scratch, name) }).Build(code, target).Path;
    }
}
