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
/// ChipSharp.Components' radio and network parts in a program, as chipsharp check and build see it, without building:
/// the RC522, the nRF24L01+ and the ESP-AT modem in one program pass the check for the Uno and the CH32V003 and lower
/// with no heap, over the runtime's SPI, pin, wait and serial functions only (the generic cores compiled for
/// SpiDevice and UartPort, called directly), no floating-point code, the parser's words constant data and no table of
/// 256 among it (CRC_A is a byte at a time: no loop of single bits for LLVM to make one of); a program
/// that uses Wifi through <c>using Wifi = ChipSharp.Components.EspAt;</c> passes there, where the same program over
/// ChipSharp.Hardware's Wifi is refused; and a program that uses none of them has nothing of them. On the PC only: no
/// chip build, no simulator.
/// </summary>
public sealed class RadioPartsProgramTests
{
    /// <summary>Every part, its every member; the pins are put in for each board.</summary>
    private const string AllParts = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static Rc522 reader;

            static void Main()
            {
                Spi.Open(0, sck: SCK, tx: MOSI, rx: MISO, frequency: 1_000_000, mode: 0);
                Uart.Open(0, tx: TX, rx: RX, baud: 115200);
                Pin.Output(LED);

                reader = new Rc522(bus: 0, cs: CS1, reset: RST);
                Span<byte> uid = stackalloc byte[10];
                Span<byte> key = stackalloc byte[6];
                key.Fill(0xFF);
                Span<byte> block = stackalloc byte[16];
                var found = reader.Open() && reader.Present() && reader.ReadUid(uid, out var length) && reader.Sak == 0x08
                    && reader.Authenticate(4, key, uid.Slice(0, length)) && reader.Read(4, block) && reader.Write(5, block);
                reader.StopCrypto();
                reader.Halt();
                var awake = reader.Present(wake: true) || reader.Version > 0x90 || Rc522.IsTrailer(7) || Rc522.CrcA(block) == 0
                    || Rc522.Bcc(uid) == 0;

                var radio = new Nrf24(bus: 0, cs: CS2, ce: CE);
                var heard = 0;
                if (radio.Open(channel: 90, rate: 250, dynamic: true) && radio.Plus)
                {
                    radio.Address(block.Slice(0, 5));
                    radio.Listen(1, block.Slice(5, 5));
                    found &= radio.Send(block);
                    radio.StartListening();
                    if (radio.Available(out var pipe))
                    {
                        heard = radio.Receive(block) + pipe + radio.Status;
                    }

                    radio.StopListening();
                }

                if (EspAt.Open(0) && EspAt.Connect("lab", "secret", 10_000))
                {
                    found &= EspAt.IsConnected && EspAt.Address.Value != 0 && EspAt.Reason == 0;
                    EspAt.Disconnect();
                }

                Pin.Write(LED, found || awake || heard > 0);
            }
        }
        """;

    /// <summary>A program of Wifi's four members; the line above it chooses whose.</summary>
    private const string Connects = """
        using ChipSharp.Components;
        using ChipSharp.Hardware;
        ALIAS

        class Program
        {
            static void Main()
            {
                Uart.Open(0, tx: TX, rx: RX, baud: 115200);
                EspAt.Open(0);
                Pin.Output(LED);
                if (Wifi.Connect("MyNetwork", "password"))
                {
                    Pin.Write(LED, Wifi.IsConnected && Wifi.Address.Value != 0);
                }

                Wifi.Disconnect();
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    public static TheoryData<string, Dictionary<string, string>> Boards => new()
    {
        { "uno", new() { ["SCK"] = "13", ["MOSI"] = "11", ["MISO"] = "12", ["TX"] = "1", ["RX"] = "0", ["LED"] = "2",
            ["CS1"] = "10", ["RST"] = "9", ["CS2"] = "8", ["CE"] = "7" } },
        { "ch32v003-evt", new() { ["SCK"] = "21", ["MOSI"] = "22", ["MISO"] = "23", ["TX"] = "29", ["RX"] = "30",
            ["LED"] = "26", ["CS1"] = "16", ["RST"] = "17", ["CS2"] = "18", ["CE"] = "19" } },
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public void All_three_pass_the_check_and_lower_with_no_heap_over_the_runtimes_functions_only(string board,
        Dictionary<string, string> pins)
    {
        var target = Shipped.Load(board);
        var assembly = Load(Put(AllParts, pins));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiTransfer", "ChipSharp.Runtime.PinOutput",
                "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.DelayMicroseconds", "ChipSharp.Runtime.UartOpen",
                "ChipSharp.Runtime.UartReadByte", "ChipSharp.Runtime.UartWriteByte",
            },
            externals.ToHashSet());
        Assert.DoesNotContain(externals, name => name.Contains("Rc522", StringComparison.Ordinal)
            || name.Contains("Nrf24", StringComparison.Ordinal) || name.Contains("EspAt", StringComparison.Ordinal));

        // the cores, compiled for the board's devices
        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Rc522Core", StringComparison.Ordinal));
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Nrf24Core", StringComparison.Ordinal));
        // (EspAt's static class over its logic since the modem's TCP and UDP: EspAtLogic, which EspAtCore wraps too)
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.EspAtLogic", StringComparison.Ordinal));
        Assert.Contains("ChipSharp.Components.EspAtParser", types);

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);

        // constant data: the parser's words (81 bytes) and their ends (10); no table of 256
        Assert.Contains(module.Globals, global => global is { IsConstant: true, Elements.Count: 81 });
        Assert.Contains(module.Globals, global => global is { IsConstant: true, Elements.Count: 10 });
        Assert.DoesNotContain(module.Globals, global => global is { Elements.Count: 256 });
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void With_the_alias_a_program_of_Wifi_passes_on_a_chip_where_the_same_program_over_Hardwares_Wifi_does_not(
        string board, Dictionary<string, string> pins)
    {
        var target = Shipped.Load(board);

        var modem = WholeProgramPass.Check(Load(Put(Connects, pins).Replace("ALIAS", "using Wifi = ChipSharp.Components.EspAt;",
            StringComparison.Ordinal)), target);
        Assert.True(modem.Problems.Count == 0, string.Join("\n", modem.Problems));
        Assert.False(IlToTir.Lower(WholeProgramPass.Analyze(Load(Put(Connects, pins).Replace("ALIAS",
            "using Wifi = ChipSharp.Components.EspAt;", StringComparison.Ordinal)), target)).UsesHeap);

        var builtIn = WholeProgramPass.Check(Load(Put(Connects, pins).Replace("ALIAS", "", StringComparison.Ordinal)), target);
        Assert.False(builtIn.IsSupported);
        Assert.Contains(builtIn.Groups, group => group.Line.StartsWith(
            $"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{board}' has none", StringComparison.Ordinal));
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
                    Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 1_000_000, mode: 0);
                    Uart.Open(0, tx: 1, rx: 0, baud: 115200);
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
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "RadioParts");
        return IlAssembly.Load(bytes, "RadioParts.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
