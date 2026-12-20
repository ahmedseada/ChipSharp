using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' serial Bluetooth modules in a program, as chipsharp check and build see it, without building:
/// the HM-10, the HC-05 and the HC-06 in one program, every member, pass the check for the Uno and the CH32V003 and lower
/// with no heap, over the runtime's serial, pin and wait functions only (the generic cores compiled for UartPort and
/// ModulePins, called directly), no floating-point code; a program that hands a module to code written for any serial
/// port (a generic method over ISerialPort) does too; and a program that uses none of them has nothing of them. On the
/// PC only: no chip build, no simulator.
/// </summary>
public sealed class BluetoothModulesProgramTests
{
    /// <summary>Every module, its every member; the pins are put in for each board.</summary>
    private const string AllModules = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static Hm10 ble;
            static Hc05 classic;
            static Hc06 slave;

            static void Main()
            {
                Uart.Open(0, tx: TX, rx: RX, baud: 9600);
                Pin.Output(LED);
                Span<byte> address = stackalloc byte[6];

                ble = new Hm10(port: 0, state: STATE);
                var fine = ble.Open() && ble.Variant != Hm10Variant.Auto && ble.Name("ChipSharp") && ble.Address(address)
                    && ble.Restart() && ble.Sleep() && ble.Wake();
                fine &= ble.Open(Hm10Variant.Cc41, 1_000) && ble.Baud(115200);

                classic = new Hc05(port: 0, key: KEY, state: STATE);
                fine &= classic.Open() && classic.Name("Robot") && classic.Password("4321") && classic.Address(address)
                    && classic.Restart() && classic.Baud(38400);

                slave = new Hc06(port: 0, state: STATE);
                fine &= slave.Open() && slave.Variant == Hc06Variant.Linvor && slave.Name("Robot") && slave.Password("4321")
                    && slave.Address(address) && slave.Baud(19200) && slave.Open(Hc06Variant.Version3, 2_000);

                while (ble.IsConnected || classic.IsConnected || slave.IsConnected)
                {
                    var c = ble.ReadByte();
                    if (c >= 0) ble.WriteByte((byte)c);
                    c = classic.ReadByte();
                    if (c >= 0) classic.WriteByte((byte)c);
                    c = slave.ReadByte();
                    if (c >= 0) slave.WriteByte((byte)c);
                }

                Pin.Write(LED, fine);
            }
        }
        """;

    /// <summary>Code written for any serial port, handed an HM-10.</summary>
    private const string AnySerialPort = """
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Uart.Open(0, tx: TX, rx: RX, baud: 9600);
                var ble = new Hm10(port: 0);
                ble.Open();
                while (true)
                {
                    Echo(ref ble);
                }
            }

            static void Echo<TPort>(ref TPort port) where TPort : struct, ISerialPort
            {
                var c = port.ReadByte();
                if (c >= 0)
                {
                    port.WriteByte((byte)c);
                }
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    public static TheoryData<string, Dictionary<string, string>> Boards => new()
    {
        { "uno", new() { ["TX"] = "1", ["RX"] = "0", ["LED"] = "13", ["STATE"] = "7", ["KEY"] = "8" } },
        { "ch32v003-evt", new() { ["TX"] = "29", ["RX"] = "30", ["LED"] = "26", ["STATE"] = "16", ["KEY"] = "17" } },
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public void All_three_pass_the_check_and_lower_with_no_heap_over_the_runtimes_functions_only(string board,
        Dictionary<string, string> pins)
    {
        var target = Shipped.Load(board);
        var assembly = Load(Put(AllModules, pins));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.UartOpen", "ChipSharp.Runtime.UartReadByte", "ChipSharp.Runtime.UartWriteByte",
                "ChipSharp.Runtime.PinInput", "ChipSharp.Runtime.PinRead", "ChipSharp.Runtime.PinOutput",
                "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.DelayMilliseconds",
            },
            externals.ToHashSet());
        Assert.DoesNotContain(externals, name => name.Contains("Hm10", StringComparison.Ordinal)
            || name.Contains("Hc05", StringComparison.Ordinal) || name.Contains("Hc06", StringComparison.Ordinal));

        // the cores and the link, compiled for the board's port and pins
        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Hm10Core", StringComparison.Ordinal));
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Hc05Core", StringComparison.Ordinal));
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Hc06Core", StringComparison.Ordinal));
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.ModuleLink", StringComparison.Ordinal));

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void Code_written_for_any_serial_port_takes_a_module(string board, Dictionary<string, string> pins)
    {
        var target = Shipped.Load(board);
        var assembly = Load(Put(AnySerialPort, pins));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        Assert.False(IlToTir.Lower(WholeProgramPass.Analyze(assembly, target)).UsesHeap);
    }

    [Fact]
    public void A_program_that_uses_none_of_them_has_nothing_of_them()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Uart.Open(0, tx: 1, rx: 0, baud: 9600);
                    Uart.WriteByte(0, 65);
                    Pin.Output(13);
                }
            }
            """), Shipped.Load("uno"));
        Assert.DoesNotContain(program.Methods,
            method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal));
    }

    private static string Put(string source, Dictionary<string, string> pins) =>
        pins.OrderByDescending(pin => pin.Key.Length).Aggregate(source,
            (text, pin) => text.Replace(pin.Key, pin.Value, StringComparison.Ordinal));

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "BluetoothModules");
        return IlAssembly.Load(bytes, "BluetoothModules.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
