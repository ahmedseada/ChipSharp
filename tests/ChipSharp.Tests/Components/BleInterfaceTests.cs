using System.Reflection;
using ChipSharp.Backend.Llvm;
using ChipSharp.Components;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' general interfaces for Bluetooth, so that code runs over any Bluetooth part: IBlePeripheral
/// (<see cref="Ble"/>'s members, signature for signature) with <see cref="BleRadio"/>, the chip's own radio, and
/// <see cref="BleSerialPort"/>, <see cref="BleSerial"/> as an <see cref="ISerialPort"/>. Each forwards to
/// ChipSharp.Hardware (on .NET: its PlatformNotSupportedException, naming the member); code that takes them as type
/// arguments (a <c>TRadio : struct, IBlePeripheral</c>, EspAtCore over a <c>TPort : struct, ISerialPort</c>) passes the
/// check without a target and lowers with no heap and no boxing, calling the runtime's Bluetooth functions directly; on
/// a target it is refused as Ble and BleSerial are (no target has them yet); a program that uses none of them has nothing
/// of them. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class BleInterfaceTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>Code over both interfaces, given the chip's own radio and its serial link.</summary>
    private const string OverInterfaces = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Serve(new BleRadio());
                BleSerial.Open("ChipSharp");
                Echo(new BleSerialPort());
                var modem = new EspAtCore<BleSerialPort>(new BleSerialPort());   // any ISerialPort code runs over it
                Pin.Output(15);
                Pin.Write(15, modem.Open());
            }

            static void Serve<TRadio>(TRadio radio) where TRadio : struct, IBlePeripheral
            {
                var led = radio.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001",
                    BleAccess.Write, maxLength: 1);
                var count = radio.Characteristic("180F", "2A19", BleAccess.Read | BleAccess.Notify);
                radio.Start("ChipSharp LED");
                Span<byte> value = stackalloc byte[1];
                if (radio.Read(led, value) == 1 && radio.IsConnected && radio.IsSubscribed(count))
                {
                    radio.Write(count, value);
                }

                radio.Stop();
                radio.Advertise("ChipSharp");
                radio.Advertise("ChipSharp", value);
            }

            static void Echo<TPort>(TPort port) where TPort : struct, ISerialPort
            {
                var b = port.ReadByte();
                if (b >= 0)
                {
                    port.WriteByte((byte)b);
                }
            }
        }
        """;

    [Fact]
    public void IBlePeripheral_has_Bles_members_signature_for_signature()
    {
        static string Signature(MethodInfo method) => $"{method.ReturnType.Name} {method.Name}(" + string.Join(", ",
            method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}{(p.HasDefaultValue ? $" = {p.DefaultValue}" : "")}")) + ")";

        var ble = typeof(Ble).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(Signature).Order(StringComparer.Ordinal);
        var peripheral = typeof(IBlePeripheral).GetMethods(BindingFlags.Public | BindingFlags.Instance).Select(Signature)
            .Order(StringComparer.Ordinal);

        // the names of the Bluetooth SIG's numbers (the no-hex wave's BleService, BleCharacteristic and BleCompany): two
        // more Characteristic overloads and one more Advertise, on both (9 members became 12)
        Assert.Equal(ble, peripheral);
        Assert.Equal(["Boolean get_IsConnected()",
            "Int32 Characteristic(BleService service, BleCharacteristic uuid, BleAccess access, Int32 maxLength = 20)",
            "Int32 Characteristic(String service, BleCharacteristic uuid, BleAccess access, Int32 maxLength = 20)",
            "Int32 Characteristic(String service, String uuid, BleAccess access, Int32 maxLength = 20)",
            "Int32 Read(Int32 characteristic, Span`1 buffer)"],
            peripheral.Where(s => s.StartsWith("Int32", StringComparison.Ordinal) || s.StartsWith("Boolean get", StringComparison.Ordinal)));
        Assert.Contains("Void Advertise(String name, BleCompany company, ReadOnlySpan`1 data)", peripheral);
        Assert.Equal(12, peripheral.Count());
    }

    [Fact]
    public void BleRadio_and_BleSerialPort_are_readonly_structs_of_no_fields_that_forward_to_ChipSharp_Hardware()
    {
        foreach (var type in (Type[])[typeof(BleRadio), typeof(BleSerialPort)])
        {
            Assert.True(type.IsValueType);
            Assert.NotNull(type.GetCustomAttribute<System.Runtime.CompilerServices.IsReadOnlyAttribute>());
            Assert.Empty(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        }

        Assert.True(typeof(IBlePeripheral).IsAssignableFrom(typeof(BleRadio)));
        Assert.True(typeof(ISerialPort).IsAssignableFrom(typeof(BleSerialPort)));

        // on .NET each reaches ChipSharp.Hardware's member of its name, which runs on a chip only
        var radio = new BleRadio();
        var port = new BleSerialPort();
        Assert.All(new (string Member, Action Call)[]
        {
            ("Ble.Advertise", () => radio.Advertise("ChipSharp")),
            ("Ble.Advertise", () => radio.Advertise("ChipSharp", [0xFF, 0xFF])),
            ("Ble.Characteristic", () => radio.Characteristic("180F", "2A19", BleAccess.Read)),
            // the no-hex wave's overloads that take the Bluetooth SIG's names
            ("Ble.Advertise", () => radio.Advertise("ChipSharp", BleCompany.Testing, [1])),
            ("Ble.Characteristic", () => radio.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read, 1)),
            ("Ble.Characteristic", () => radio.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", BleCharacteristic.Temperature,
                BleAccess.Read, 2)),
            ("Ble.Start", () => radio.Start("ChipSharp")),
            ("Ble.Stop", radio.Stop),
            ("Ble.IsConnected", () => _ = radio.IsConnected),
            ("Ble.Write", () => radio.Write(0, [1])),
            ("Ble.Read", () => radio.Read(0, new byte[1])),
            ("Ble.IsSubscribed", () => radio.IsSubscribed(0)),
            ("BleSerial.ReadByte", () => port.ReadByte()),
            ("BleSerial.WriteByte", () => port.WriteByte(1)),
        }, call =>
        {
            var error = Assert.Throws<PlatformNotSupportedException>(call.Call);
            Assert.StartsWith($"ChipSharp.Hardware.{call.Member} runs on a chip, not on .NET", error.Message);
        });
    }

    [Fact]
    public void Code_over_them_passes_the_check_without_a_target_and_lowers_with_no_heap_calling_the_radio_directly()
    {
        var assembly = Load(OverInterfaces);

        var check = WholeProgramPass.Check(assembly);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.BleAdvertise", "ChipSharp.Runtime.BleCharacteristic", "ChipSharp.Runtime.BleStart",
                "ChipSharp.Runtime.BleStop", "ChipSharp.Runtime.BleConnected", "ChipSharp.Runtime.BleWrite",
                "ChipSharp.Runtime.BleRead", "ChipSharp.Runtime.BleSubscribed", "ChipSharp.Runtime.BleSerialOpen",
                "ChipSharp.Runtime.BleSerialRead", "ChipSharp.Runtime.BleSerialWrite",
            },
            externals);

        // the generic code compiled for the structs, which it calls directly
        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        Assert.Contains("ChipSharp.Components.BleRadio", types);
        Assert.Contains("ChipSharp.Components.BleSerialPort", types);
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.EspAtCore", StringComparison.Ordinal));

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, Shipped.Load("uno").WithoutHeap()).Files
            .Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("uno", "has no Bluetooth radio")]
    [InlineData("esp32c3-supermini", "has a radio (the chip's own 2.4 GHz radio, Bluetooth 5 LE), but ChipSharp does not drive it yet")]
    public void On_a_target_code_over_them_is_refused_as_Ble_and_BleSerial_are(string board, string why)
    {
        var analysis = WholeProgramPass.Check(Load(OverInterfaces), Shipped.Load(board));

        Assert.False(analysis.IsSupported);
        Assert.Contains(analysis.Groups, group => group.Line.StartsWith(
            $"ChipSharp.Hardware.Ble needs Bluetooth LE, and the target '{board}' {why}: 9 places in ", StringComparison.Ordinal)
            && group.Line.Contains("ChipSharp.Components.BleRadio", StringComparison.Ordinal));
        Assert.Contains(analysis.Groups, group => group.Line.StartsWith(
            $"ChipSharp.Hardware.BleSerial needs Bluetooth LE, and the target '{board}' {why}: 3 places in ", StringComparison.Ordinal)
            && group.Line.Contains("ChipSharp.Components.BleSerialPort", StringComparison.Ordinal));
    }

    [Fact]
    public void A_program_that_uses_none_of_them_has_nothing_of_them()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Uart.Open(0, tx: 1, rx: 0, baud: 115200);
                    var port = new UartPort(0);
                    port.WriteByte((byte)'A');
                }
            }
            """), Shipped.Load("uno"));

        Assert.DoesNotContain(program.Methods, method => method.DeclaringType.FullName.Contains("Ble", StringComparison.Ordinal));
        Assert.DoesNotContain(IlToTir.Lower(program).Functions, function => function.Name.Contains("Ble", StringComparison.Ordinal));
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "BleParts");
        return IlAssembly.Load(bytes, "BleParts.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
