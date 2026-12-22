using System.Reflection;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Library substitutes (<see cref="LibrarySubstitutes"/>): ChipSharp's own C# for library types, in ChipSharp.Library,
/// compiled with the programs that use them. What links to them, what the whole-program pass reaches and checks, what
/// stays a library member ChipSharp does not have, and how they reach the runtime.
/// </summary>
public sealed class LibrarySubstituteTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void The_library_next_to_the_frontend_has_substitutes_for_TimeSpan_Timing_the_exceptions_and_the_collections()
    {
        Assert.Equal(
            [
                "ChipSharp.Library.Adc for ChipSharp.Hardware.Adc",
                "ChipSharp.Library.Array for System.Array",
                "ChipSharp.Library.BinaryPrimitives for System.Buffers.Binary.BinaryPrimitives",
                "ChipSharp.Library.BitConverter for System.BitConverter",
                "ChipSharp.Library.Bits for ChipSharp.Hardware.Bits",
                "ChipSharp.Library.Bitstream for ChipSharp.Hardware.Bitstream",
                "ChipSharp.Library.Ble for ChipSharp.Hardware.Ble",
                "ChipSharp.Library.BleAccess for ChipSharp.Hardware.BleAccess",
                "ChipSharp.Library.BleCharacteristic for ChipSharp.Hardware.BleCharacteristic",
                "ChipSharp.Library.BleCompany for ChipSharp.Hardware.BleCompany",
                "ChipSharp.Library.BleSerial for ChipSharp.Hardware.BleSerial",
                "ChipSharp.Library.BleService for ChipSharp.Hardware.BleService",
                "ChipSharp.Library.Bytes128 for ChipSharp.Hardware.Bytes128",
                "ChipSharp.Library.Bytes16 for ChipSharp.Hardware.Bytes16",
                "ChipSharp.Library.Bytes256 for ChipSharp.Hardware.Bytes256",
                "ChipSharp.Library.Bytes32 for ChipSharp.Hardware.Bytes32",
                "ChipSharp.Library.Bytes64 for ChipSharp.Hardware.Bytes64",
                "ChipSharp.Library.Bytes8 for ChipSharp.Hardware.Bytes8",
                "ChipSharp.Library.CameraBus for ChipSharp.Hardware.CameraBus",
                "ChipSharp.Library.CameraBusResult for ChipSharp.Hardware.CameraBusResult",
                "ChipSharp.Library.Can for ChipSharp.Hardware.Can",
                "ChipSharp.Library.CanFrame for ChipSharp.Hardware.CanFrame",
                "ChipSharp.Library.CanMode for ChipSharp.Hardware.CanMode",
                "ChipSharp.Library.CanState for ChipSharp.Hardware.CanState",
                "ChipSharp.Library.Clock for ChipSharp.Hardware.Clock",
                "ChipSharp.Library.Collections.CollectionExtensions for System.Collections.Generic.CollectionExtensions",
                "ChipSharp.Library.Collections.CollectionsMarshal for System.Runtime.InteropServices.CollectionsMarshal",
                "ChipSharp.Library.Collections.Dictionary`2 for System.Collections.Generic.Dictionary`2",
                "ChipSharp.Library.Collections.Dictionary`2+Enumerator for System.Collections.Generic.Dictionary`2+Enumerator",
                "ChipSharp.Library.Collections.Dictionary`2+KeyCollection for System.Collections.Generic.Dictionary`2+KeyCollection",
                "ChipSharp.Library.Collections.Dictionary`2+KeyCollection+Enumerator for System.Collections.Generic.Dictionary`2+KeyCollection+Enumerator",
                "ChipSharp.Library.Collections.Dictionary`2+ValueCollection for System.Collections.Generic.Dictionary`2+ValueCollection",
                "ChipSharp.Library.Collections.Dictionary`2+ValueCollection+Enumerator for System.Collections.Generic.Dictionary`2+ValueCollection+Enumerator",
                "ChipSharp.Library.Collections.Enumerable for System.Linq.Enumerable",
                "ChipSharp.Library.Collections.HashSet`1 for System.Collections.Generic.HashSet`1",
                "ChipSharp.Library.Collections.HashSet`1+Enumerator for System.Collections.Generic.HashSet`1+Enumerator",
                "ChipSharp.Library.Collections.List`1 for System.Collections.Generic.List`1",
                "ChipSharp.Library.Collections.List`1+Enumerator for System.Collections.Generic.List`1+Enumerator",
                "ChipSharp.Library.Collections.Queue`1 for System.Collections.Generic.Queue`1",
                "ChipSharp.Library.Collections.Queue`1+Enumerator for System.Collections.Generic.Queue`1+Enumerator",
                "ChipSharp.Library.Collections.Stack`1 for System.Collections.Generic.Stack`1",
                "ChipSharp.Library.Collections.Stack`1+Enumerator for System.Collections.Generic.Stack`1+Enumerator",
                "ChipSharp.Library.Comparer`1 for System.Collections.Generic.Comparer`1",
                "ChipSharp.Library.Console for System.Console",
                "ChipSharp.Library.ConsolePort for ChipSharp.Hardware.ConsolePort",
                "ChipSharp.Library.Dac for ChipSharp.Hardware.Dac",
                "ChipSharp.Library.DateOnly for System.DateOnly",
                "ChipSharp.Library.DateTime for System.DateTime",
                "ChipSharp.Library.DateTimeKind for System.DateTimeKind",
                "ChipSharp.Library.DayOfWeek for System.DayOfWeek",
                "ChipSharp.Library.Environment for System.Environment",
                "ChipSharp.Library.EqualityComparer`1 for System.Collections.Generic.EqualityComparer`1",
                "ChipSharp.Library.EspNow for ChipSharp.Hardware.EspNow",
                "ChipSharp.Library.Ethernet for ChipSharp.Hardware.Ethernet",
                "ChipSharp.Library.Exceptions.ApplicationException for System.ApplicationException",
                "ChipSharp.Library.Exceptions.ArgumentException for System.ArgumentException",
                "ChipSharp.Library.Exceptions.ArgumentNullException for System.ArgumentNullException",
                "ChipSharp.Library.Exceptions.ArgumentOutOfRangeException for System.ArgumentOutOfRangeException",
                "ChipSharp.Library.Exceptions.ArithmeticException for System.ArithmeticException",
                "ChipSharp.Library.Exceptions.DataMisalignedException for System.DataMisalignedException",
                "ChipSharp.Library.Exceptions.DivideByZeroException for System.DivideByZeroException",
                "ChipSharp.Library.Exceptions.Exception for System.Exception",
                "ChipSharp.Library.Exceptions.FormatException for System.FormatException",
                "ChipSharp.Library.Exceptions.IndexOutOfRangeException for System.IndexOutOfRangeException",
                "ChipSharp.Library.Exceptions.InvalidCastException for System.InvalidCastException",
                "ChipSharp.Library.Exceptions.InvalidOperationException for System.InvalidOperationException",
                "ChipSharp.Library.Exceptions.KeyNotFoundException for System.Collections.Generic.KeyNotFoundException",
                "ChipSharp.Library.Exceptions.NotImplementedException for System.NotImplementedException",
                "ChipSharp.Library.Exceptions.NotSupportedException for System.NotSupportedException",
                "ChipSharp.Library.Exceptions.NullReferenceException for System.NullReferenceException",
                "ChipSharp.Library.Exceptions.ObjectDisposedException for System.ObjectDisposedException",
                "ChipSharp.Library.Exceptions.OutOfMemoryException for System.OutOfMemoryException",
                "ChipSharp.Library.Exceptions.OverflowException for System.OverflowException",
                "ChipSharp.Library.Exceptions.PlatformNotSupportedException for System.PlatformNotSupportedException",
                "ChipSharp.Library.Exceptions.SystemException for System.SystemException",
                "ChipSharp.Library.Exceptions.TimeoutException for System.TimeoutException",
                "ChipSharp.Library.ExternalFlash for ChipSharp.Hardware.ExternalFlash",
                "ChipSharp.Library.I2c for ChipSharp.Hardware.I2c",
                "ChipSharp.Library.I2cTarget for ChipSharp.Hardware.I2cTarget",
                "ChipSharp.Library.I2s for ChipSharp.Hardware.I2s",
                "ChipSharp.Library.I2sChannels for ChipSharp.Hardware.I2sChannels",
                "ChipSharp.Library.InlineArray10`1 for System.Runtime.CompilerServices.InlineArray10`1",
                "ChipSharp.Library.InlineArray11`1 for System.Runtime.CompilerServices.InlineArray11`1",
                "ChipSharp.Library.InlineArray12`1 for System.Runtime.CompilerServices.InlineArray12`1",
                "ChipSharp.Library.InlineArray13`1 for System.Runtime.CompilerServices.InlineArray13`1",
                "ChipSharp.Library.InlineArray14`1 for System.Runtime.CompilerServices.InlineArray14`1",
                "ChipSharp.Library.InlineArray15`1 for System.Runtime.CompilerServices.InlineArray15`1",
                "ChipSharp.Library.InlineArray16`1 for System.Runtime.CompilerServices.InlineArray16`1",
                "ChipSharp.Library.InlineArray2`1 for System.Runtime.CompilerServices.InlineArray2`1",
                "ChipSharp.Library.InlineArray3`1 for System.Runtime.CompilerServices.InlineArray3`1",
                "ChipSharp.Library.InlineArray4`1 for System.Runtime.CompilerServices.InlineArray4`1",
                "ChipSharp.Library.InlineArray5`1 for System.Runtime.CompilerServices.InlineArray5`1",
                "ChipSharp.Library.InlineArray6`1 for System.Runtime.CompilerServices.InlineArray6`1",
                "ChipSharp.Library.InlineArray7`1 for System.Runtime.CompilerServices.InlineArray7`1",
                "ChipSharp.Library.InlineArray8`1 for System.Runtime.CompilerServices.InlineArray8`1",
                "ChipSharp.Library.InlineArray9`1 for System.Runtime.CompilerServices.InlineArray9`1",
                "ChipSharp.Library.IpAddress for ChipSharp.Hardware.IpAddress",
                "ChipSharp.Library.IpEndPoint for ChipSharp.Hardware.IpEndPoint",
                "ChipSharp.Library.Ipv6Address for ChipSharp.Hardware.Ipv6Address",
                "ChipSharp.Library.MacAddress for ChipSharp.Hardware.MacAddress",
                "ChipSharp.Library.Math for System.Math",
                "ChipSharp.Library.MathF for System.MathF",
                "ChipSharp.Library.MemberInfo for System.Reflection.MemberInfo",
                "ChipSharp.Library.Memory for ChipSharp.Hardware.Memory",
                "ChipSharp.Library.MemoryExtensions for System.MemoryExtensions",
                "ChipSharp.Library.MidiController for ChipSharp.Hardware.MidiController",
                "ChipSharp.Library.MidiMessage for ChipSharp.Hardware.MidiMessage",
                "ChipSharp.Library.MidiMessageKind for ChipSharp.Hardware.MidiMessageKind",
                "ChipSharp.Library.MidiNote for ChipSharp.Hardware.MidiNote",
                "ChipSharp.Library.MidpointRounding for System.MidpointRounding",
                "ChipSharp.Library.Net for ChipSharp.Hardware.Net",
                "ChipSharp.Library.NetError for ChipSharp.Hardware.NetError",
                "ChipSharp.Library.Pairs.KeyValuePair for System.Collections.Generic.KeyValuePair",
                "ChipSharp.Library.Pairs.KeyValuePair`2 for System.Collections.Generic.KeyValuePair`2",
                "ChipSharp.Library.PulseCounter for ChipSharp.Hardware.PulseCounter",
                "ChipSharp.Library.Pwm for ChipSharp.Hardware.Pwm",
                "ChipSharp.Library.RuntimeHelpers for System.Runtime.CompilerServices.RuntimeHelpers",
                "ChipSharp.Library.SdBus for ChipSharp.Hardware.SdBus",
                "ChipSharp.Library.SdBusResult for ChipSharp.Hardware.SdBusResult",
                "ChipSharp.Library.SdResponse for ChipSharp.Hardware.SdResponse",
                "ChipSharp.Library.SpareBits for ChipSharp.Hardware.SpareBits",
                "ChipSharp.Library.Spi for ChipSharp.Hardware.Spi",
                "ChipSharp.Library.SpiFrames for ChipSharp.Hardware.SpiFrames",
                "ChipSharp.Library.SpiPeripheral for ChipSharp.Hardware.SpiPeripheral",
                "ChipSharp.Library.Stopwatch for System.Diagnostics.Stopwatch",
                "ChipSharp.Library.Storage for ChipSharp.Hardware.Storage",
                "ChipSharp.Library.StringBuilder for System.Text.StringBuilder",
                "ChipSharp.Library.Text16 for ChipSharp.Hardware.Text16",
                "ChipSharp.Library.Text32 for ChipSharp.Hardware.Text32",
                "ChipSharp.Library.ThreadError for ChipSharp.Hardware.ThreadError",
                "ChipSharp.Library.ThreadNetwork for ChipSharp.Hardware.ThreadNetwork",
                "ChipSharp.Library.ThreadNetworkState for ChipSharp.Hardware.ThreadNetworkState",
                "ChipSharp.Library.ThreadRole for ChipSharp.Hardware.ThreadRole",
                "ChipSharp.Library.TimeOnly for System.TimeOnly",
                "ChipSharp.Library.TimeSpan for System.TimeSpan",
                "ChipSharp.Library.Timing for ChipSharp.Hardware.Timing",
                "ChipSharp.Library.Tuples.ValueTuple for System.ValueTuple",
                "ChipSharp.Library.Tuples.ValueTuple`1 for System.ValueTuple`1",
                "ChipSharp.Library.Tuples.ValueTuple`2 for System.ValueTuple`2",
                "ChipSharp.Library.Tuples.ValueTuple`3 for System.ValueTuple`3",
                "ChipSharp.Library.Tuples.ValueTuple`4 for System.ValueTuple`4",
                "ChipSharp.Library.Tuples.ValueTuple`5 for System.ValueTuple`5",
                "ChipSharp.Library.Tuples.ValueTuple`6 for System.ValueTuple`6",
                "ChipSharp.Library.Tuples.ValueTuple`7 for System.ValueTuple`7",
                "ChipSharp.Library.Tuples.ValueTuple`8 for System.ValueTuple`8",
                "ChipSharp.Library.Type for System.Type",
                "ChipSharp.Library.Uart for ChipSharp.Hardware.Uart",
                "ChipSharp.Library.UartParity for ChipSharp.Hardware.UartParity",
                "ChipSharp.Library.UartStopBits for ChipSharp.Hardware.UartStopBits",
                "ChipSharp.Library.UsbDirection for ChipSharp.Hardware.UsbDirection",
                "ChipSharp.Library.UsbDisk for ChipSharp.Hardware.UsbDisk",
                "ChipSharp.Library.UsbDiskRequest for ChipSharp.Hardware.UsbDiskRequest",
                "ChipSharp.Library.UsbGamepad for ChipSharp.Hardware.UsbGamepad",
                "ChipSharp.Library.UsbKey for ChipSharp.Hardware.UsbKey",
                "ChipSharp.Library.UsbKeyboard for ChipSharp.Hardware.UsbKeyboard",
                "ChipSharp.Library.UsbMidi for ChipSharp.Hardware.UsbMidi",
                "ChipSharp.Library.UsbMouse for ChipSharp.Hardware.UsbMouse",
                "ChipSharp.Library.UsbMouseButton for ChipSharp.Hardware.UsbMouseButton",
                "ChipSharp.Library.Wifi for ChipSharp.Hardware.Wifi",
                "ChipSharp.Library.WifiAccessPoint for ChipSharp.Hardware.WifiAccessPoint",
                "ChipSharp.Library.Zigbee for ChipSharp.Hardware.Zigbee",
                "ChipSharp.Library.ZigbeeAddress for ChipSharp.Hardware.ZigbeeAddress",
                "ChipSharp.Library.ZigbeeAttribute for ChipSharp.Hardware.ZigbeeAttribute",
                "ChipSharp.Library.ZigbeeChange for ChipSharp.Hardware.ZigbeeChange",
                "ChipSharp.Library.ZigbeeDevice for ChipSharp.Hardware.ZigbeeDevice",
                "ChipSharp.Library.ZigbeeError for ChipSharp.Hardware.ZigbeeError",
                "ChipSharp.Library.ZigbeeRole for ChipSharp.Hardware.ZigbeeRole",
                "ChipSharp.Library.ZigbeeState for ChipSharp.Hardware.ZigbeeState",
            ],
            LibrarySubstitutes.Substituted.Select(pair => $"{pair.Key.FullName} for {pair.Value}").Order(StringComparer.Ordinal));
        Assert.Equal(
            Path.Combine(Path.GetDirectoryName(typeof(LibrarySubstitutes).Assembly.Location)!, LibrarySubstitutes.FileName),
            LibrarySubstitutes.Assembly.FilePath);
        Assert.Null(LibrarySubstitutes.Assembly.EntryPoint);
    }

    [Fact]
    public void The_factories_in_any_unit_bind_to_the_overloads_dotnet_10_has_and_each_links_to_its_substitute()
    {
        var main = Load("""
            using System;

            class Program
            {
                static void Main()
                {
                    Console.WriteLine(TimeSpan.FromMilliseconds(500).Ticks);
                    Console.WriteLine(TimeSpan.FromSeconds(2).Ticks);
                    Console.WriteLine(TimeSpan.FromMicroseconds(250).Ticks);
                    Console.WriteLine(TimeSpan.FromDays(1).Ticks);
                    Console.WriteLine(TimeSpan.FromSeconds(1.5).Ticks);
                }
            }
            """).EntryPoint!;

        var calls = Calls(main);

        // an int converts better to long than to double: FromMilliseconds(500) is FromMilliseconds(long), and FromDays has
        // an int overload of its own; FromSeconds(long, long = 0, long = 0) loses to FromSeconds(long)
        Assert.Equal(
            ["FromMilliseconds(int64)", "get_Ticks()", "WriteLine(int64)", "FromSeconds(int64)", "get_Ticks()",
                "WriteLine(int64)", "FromMicroseconds(int64)", "get_Ticks()", "WriteLine(int64)", "FromDays(int32)",
                "get_Ticks()", "WriteLine(int64)", "FromSeconds(float64)", "get_Ticks()", "WriteLine(int64)"],
            calls.Select(call => $"{call.Name}({string.Join(", ", call.ParameterTypes)})"));
        Assert.All(calls.Where(call => call.Name != "WriteLine"), call =>
        {
            Assert.Equal("System.TimeSpan", ((IlNamedType)call.DeclaringType).FullName);
            Assert.False(((IlNamedType)call.DeclaringType).IsDefinedInThisAssembly);
            var substitute = Assert.IsType<IlMethod>(call.Definition);
            Assert.Same(LibrarySubstitutes.Assembly, substitute.Assembly);
            Assert.Equal($"ChipSharp.Library.TimeSpan.{call.Name}", substitute.DisplayName);
        });
        Assert.All(calls.Where(call => call.Name == "WriteLine"), call => Assert.Null(call.Definition));
    }

    [Fact]
    public void The_whole_program_pass_reaches_the_substitute_members_the_program_uses_and_nothing_else()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using System;

            class Program
            {
                static void Main() => Console.WriteLine(TimeSpan.FromSeconds(2).Ticks);
            }
            """));

        Assert.Equal(
            ["Program.Main()", "ChipSharp.Library.TimeSpan.FromSeconds(long)", "ChipSharp.Library.TimeSpan.get_Ticks()",
                "ChipSharp.Library.TimeSpan.FromUnits(long, long, long, long)",
                "ChipSharp.Library.TimeSpan.FromTicks(long)", "ChipSharp.Library.TimeSpan..ctor(long)"],
            program.Methods.Select(CSharpNames.Method));

        // TimeSpan.Zero and the other fields are not used, so their initializer is not part of the program
        Assert.Empty(program.TypeInitializers);
    }

    [Fact]
    public void A_field_of_a_substitute_links_to_its_field_and_its_initializer_runs_before_Main()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using System;

            class Program
            {
                static void Main()
                {
                    Console.WriteLine(TimeSpan.MaxValue.Ticks);
                    Console.WriteLine(TimeSpan.Zero == TimeSpan.FromTicks(0));
                }
            }
            """));

        var fields = program.EntryPoint.Body!.Instructions.Select(i => i.Operand).OfType<IlFieldOperand>()
            .Select(operand => operand.Field).ToList();
        Assert.Equal(["MaxValue", "Zero"], fields.Select(field => field.Name));
        Assert.All(fields, field => Assert.Equal("ChipSharp.Library.TimeSpan", field.Definition?.DeclaringType.FullName));
        var initializer = Assert.Single(program.TypeInitializers);
        Assert.Equal("ChipSharp.Library.TimeSpan..cctor", initializer.DisplayName);

        var module = IlToTir.Lower(program);
        Assert.Equal(ProgramFunctions.StartName, module.EntryPoint!.Name);
        Assert.Contains(module.Globals, global => global.Name == "ChipSharp.Library.TimeSpan.MaxValue");
    }

    [Fact]
    public void A_library_member_without_a_substitute_is_still_a_library_method_that_is_not_available()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;

            class Program
            {
                static void Main()
                {
                    Console.WriteLine(TimeSpan.FromMilliseconds(1, 500).Ticks);
                    Console.WriteLine(TimeSpan.FromSeconds(2).Ticks);
                }
            }
            """));

        var problem = Assert.Single(analysis.Problems);
        Assert.True(problem.IsLibraryCall);
        Assert.Equal("the library method System.TimeSpan.FromMilliseconds(long, long)", problem.Feature);
        Assert.Equal("Program.Main", problem.Method.DisplayName);
    }

    [Fact]
    public void Substitutes_call_substitutes_Timing_Delay_reads_TimeSpan_Ticks_through_the_library_type()
    {
        var program = WholeProgramPass.Analyze(LoadWithHardware("""
            using System;
            using ChipSharp.Hardware;

            Timing.Delay(TimeSpan.FromMilliseconds(500));
            Timing.DelayMilliseconds(1);
            """));

        var delay = Assert.Single(program.Methods, method => method.DisplayName == "ChipSharp.Library.Timing.Delay");
        Assert.Same(delay, Assert.Single(Calls(program.EntryPoint), call => call.Name == "Delay").Definition);

        // Delay's IL names System.TimeSpan's get_Ticks, as the program's would (System.Runtime's TimeSpan, which is
        // System.Private.CoreLib's): it links to the TimeSpan substitute
        var ticks = Assert.Single(Calls(delay), call => call.Name == "get_Ticks");
        Assert.Equal("[System.Private.CoreLib]System.TimeSpan", ticks.DeclaringType.ToString());
        Assert.Equal("ChipSharp.Library.TimeSpan.get_Ticks", ticks.Definition?.DisplayName);
        Assert.Contains(ticks.Definition, program.Methods);

        // and its own calls of ChipSharp.Hardware stay the runtime's functions
        var module = IlToTir.Lower(program);
        Assert.Equal(
            ["ChipSharp.Runtime.DelayMicroseconds", "ChipSharp.Runtime.DelayMilliseconds", "ChipSharp.Runtime.TimeSpanOutOfRange"],
            module.Functions.Where(function => function.Kind == TirFunctionKind.External).Select(function => function.Name)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_TimeSpan_anywhere_in_the_program_is_the_one_struct_type_of_the_substitute_with_the_ticks_long()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using System;

            class Program
            {
                static TimeSpan last;

                static void Main()
                {
                    var blink = new Blink { Period = TimeSpan.FromMilliseconds(250) };
                    TimeSpan[] laps = { blink.Period, Twice(blink.Period) };
                    last = laps[1];
                    Console.WriteLine(last.Ticks);
                }

                static TimeSpan Twice(TimeSpan span) => span + span;
            }

            struct Blink
            {
                public int Pin;
                public TimeSpan Period;
            }
            """));

        var module = IlToTir.Lower(program);

        var timeSpan = Assert.Single(module.FindStructTypes(), type => type.Name == "ChipSharp.Library.TimeSpan");
        Assert.Equal([("_ticks", TirType.I64)], timeSpan.Fields.Select(field => (field.Name, field.Type)));
        var blink = Assert.Single(module.FindStructTypes(), type => type.Name == "Blink");
        Assert.Same(timeSpan, blink.Fields[1].Type);
        Assert.Same(timeSpan, Assert.Single(module.Globals, global => global.Name == "Program.last").Type);
        var twice = Assert.Single(module.Functions, function => function.Name == "Program.Twice");
        Assert.Same(timeSpan, twice.ReturnType);
        Assert.Same(timeSpan, twice.Parameters[0].Type);
        Assert.Same(timeSpan, Assert.Single(module.Functions, function => function.Name == "ChipSharp.Library.TimeSpan.op_Addition")
            .ReturnType);
    }

    [Fact]
    public void A_runtime_function_of_the_library_is_a_call_to_the_runtime_and_its_dotnet_body_is_left_out()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using System;

            class Program
            {
                static void Main() => Console.WriteLine((TimeSpan.MaxValue + TimeSpan.FromTicks(1)).Ticks);
            }
            """));

        Assert.DoesNotContain(program.Methods, method => method.DeclaringType.FullName == LibrarySubstitutes.RuntimeType);
        var addition = Assert.Single(program.Methods, method => method.Name == "op_Addition");
        var overflow = Assert.Single(Calls(addition), call => call.Name == "TimeSpanOverflow");
        Assert.Null(overflow.Definition);
        Assert.True(KnownExternals.TryMap(overflow, out var function));
        Assert.Equal(("ChipSharp.Runtime.TimeSpanOverflow", TirType.Void), (function.DisplayName, function.ReturnType));
        Assert.Empty(function.ParameterTypes);

        var module = IlToTir.Lower(program);
        var external = Assert.Single(module.Functions, f => f.Name == "ChipSharp.Runtime.TimeSpanOverflow");
        Assert.Equal(TirFunctionKind.External, external.Kind);
    }

    [Fact]
    public void Every_runtime_function_of_the_library_is_in_every_runtime()
    {
        var functions = LibrarySubstitutes.Assembly.FindType(LibrarySubstitutes.RuntimeType)!.Methods
            .Where(method => method.IsStatic && method.Name != ".cctor").ToList();
        var windows = new WindowsX64Runtime().Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == WindowsX64Runtime.FailuresFileName).Content;
        var pico = new Rp2040Runtime().Startup(Targets.Load("pico")).Files
            .Single(file => file.FileName == Rp2040Runtime.FailuresFileName).Content;

        // the ones given a parameter's name and a message (StringBuilder's) are the shared runtime's, with the heap's
        var text = new WindowsX64Runtime().Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == WindowsX64Runtime.StringHeapFileName).Content;
        static bool OfText(IlMethod method) => method.Parameters.Count > 0 && method.Name != "Unhandled"
            && method.Parameters[0].Type == IlType.String && !method.Name.StartsWith("Throw", StringComparison.Ordinal);

        // the exceptions given as fixed text (DateTime's) are the shared runtime's, every target's
        var exceptions = new WindowsX64Runtime().Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == WindowsX64Runtime.ExceptionsFileName).Content;
        static bool Thrown(IlMethod method) => method.Name.StartsWith("Throw", StringComparison.Ordinal);

        // the clock's are the PC's chipsharp_clock.c and the Pico's runtime; LocalUtcOffset a chip's is 0 (armv6m's);
        // WriteChars the console's
        var clock = new WindowsX64Runtime().Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == WindowsX64Runtime.ClockFileName).Content;
        var picoClock = new Rp2040Runtime().Startup(Targets.Load("pico")).Files
            .Single(file => file.FileName == Rp2040Runtime.SourceFileName).Content;
        var console = new WindowsX64Runtime().Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == WindowsX64Runtime.ConsoleFileName).Content;
        static bool Returns(IlMethod method) => method.Name.StartsWith("Clock", StringComparison.Ordinal)
            || method.Name is "LocalUtcOffset" or "WriteChars" || Measures(method);

        // ChipSharp.Hardware's Memory (wave 2's gaps): the heap's numbers, the shared heap's chipsharp_heap.c (an ESP-IDF
        // build's glue gives SystemFreeMemory instead)
        var heap = new WindowsX64Runtime().Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == WindowsX64Runtime.HeapFileName).Content;
        static bool Measures(IlMethod method) => method.Name is "GcHeapFree" or "GcHeapSize" or "SystemFreeMemory";

        // a throw's in a program that catches (Exceptions.Thrown.Throw) are the catch runtime's, chipsharp_catch.c
        var catching = CatchRuntime.Files.Single(file => file.FileName == CatchRuntime.SourceFileName).Content;
        Assert.Contains("void ChipSharp_Runtime_Raise(void *exception)", catching);
        Assert.Contains("void ChipSharp_Runtime_Uncaught(void)", catching);
        functions.RemoveAll(method => method.Name is "Raise" or "Uncaught");

        Assert.Equal(50, functions.Count);
        Assert.Equal(["GcHeapFree", "GcHeapSize", "SystemFreeMemory"], functions.Where(Measures).Select(m => m.Name).Order(StringComparer.Ordinal));
        Assert.All(functions.Where(Measures), method =>
            Assert.Contains($"long long {LlvmCodeGenerator.SymbolName($"ChipSharp.Runtime.{method.Name}")}(void)", heap));
        Assert.All(functions.Where(Thrown), method =>
            Assert.Contains($"NORETURN void {LlvmCodeGenerator.SymbolName($"ChipSharp.Runtime.{method.Name}")}(",
                exceptions));
        Assert.All(functions.Where(method => method.Name.StartsWith("Clock", StringComparison.Ordinal)), method =>
        {
            var symbol = LlvmCodeGenerator.SymbolName($"ChipSharp.Runtime.{method.Name}");
            Assert.Contains($" {symbol}(", clock);
            Assert.Contains($" {symbol}(", picoClock);
        });
        Assert.Contains("long long ChipSharp_Runtime_LocalUtcOffset(void)", clock);
        Assert.Contains("void ChipSharp_Runtime_WriteChars(const unsigned short *chars, s32 count)", console);
        Assert.All(functions.Where(method => !OfText(method) && !Thrown(method) && !Returns(method)), method =>
        {
            // Unhandled takes the text of an exception, a string object; Math's the numbers their messages say
            var symbol = LlvmCodeGenerator.SymbolName($"ChipSharp.Runtime.{method.Name}");
            var parameters = method.Parameters.Count == 0 ? "void)" : method.Name == "Unhandled" ? "const void *text)" : "";
            Assert.Contains($"__declspec(noreturn) void {symbol}({parameters}", windows);
            Assert.Contains($"__attribute__((noreturn)) void {symbol}({parameters}", pico);
        });
        Assert.All(functions.Where(OfText), method =>
            Assert.Contains($"__attribute__((noreturn)) void {LlvmCodeGenerator.SymbolName($"ChipSharp.Runtime.{method.Name}")}(",
                text));
    }

    [Fact]
    public void On_dotnet_each_runtime_function_throws_the_exception_dotnet_throws_there()
    {
        // (each given a parameter's name, a message and a value: "count", "a message", -1; and Math's numbers, see Argument)
        // (but the clock's, the offset of local time, WriteChars and Memory's numbers, which give what .NET's do, and do
        // not throw)
        var thrown = typeof(global::ChipSharp.Library.Runtime).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => !(method.Name.StartsWith("Clock", StringComparison.Ordinal) && method.Name != "ClockStart")
                && method.Name is not ("LocalUtcOffset" or "WriteChars" or "Raise" or "Uncaught" or "GcHeapFree"
                    or "GcHeapSize" or "SystemFreeMemory"))
            .OrderBy(method => method.Name)
            .Select(method => Assert.Throws<TargetInvocationException>(() => method.Invoke(null,
                [.. method.GetParameters().Select(Argument)])).InnerException!)
            .Select(exception => $"{exception.GetType().Name}: {exception.Message.ReplaceLineEndings("\n")}");

        Assert.Equal(
            [
                "ArgumentNullException: Value cannot be null. (Parameter 'action')",
                "ArgumentException: a message (Parameter 'count')",
                "ArgumentOutOfRangeException: count ('-1') must be a non-negative value. (Parameter 'count')\nActual value was -1.",
                "ArgumentOutOfRangeException: count ('-1') must be a non-negative and non-zero value. (Parameter 'count')\n" +
                    "Actual value was -1.",
                "ArgumentNullException: Value cannot be null. (Parameter 'count')",
                "ArgumentOutOfRangeException: a message (Parameter 'count')",
                "ArithmeticException: Function does not accept floating point Not-a-Number values.",
                "ArgumentNullException: Value cannot be null. (Parameter 'array')",
                "PlatformNotSupportedException: ChipSharp.Hardware.Clock.Start runs on a chip, not on .NET: build this " +
                    "program with ChipSharp for a target such as 'pico' and run it there (or in the rp2040js simulator).",
                "ArgumentNullException: Value cannot be null. (Parameter 'comparison')",
                "ArgumentNullException: Value cannot be null. (Parameter 'converter')",
                "ArgumentOutOfRangeException: Count must be positive and count must refer to a location within the " +
                    "string/array/collection. (Parameter 'count')",
                "ArgumentException: Delegates must be of the same type.",
                "IndexOutOfRangeException: Index was outside the bounds of the array.",
                "ArgumentException: The value '-1' is not valid for this usage of the type MidpointRounding. " +
                    "(Parameter 'mode')",
                "ArgumentException: Offset and length were out of bounds for the array or count is greater than the " +
                    "number of elements from index to the end of the source collection.",
                "ArgumentNullException: Value cannot be null. (Parameter 'match')",
                "ArgumentException: '1.5' cannot be greater than 1.5.",
                "ArgumentException: '2.5' cannot be greater than 2.5.",
                "ArgumentException: '-1' cannot be greater than -1.",
                "ArgumentException: '1' cannot be greater than 1.",
                "OverflowException: Negating the minimum value of a twos complement number is invalid.",
                "ArgumentOutOfRangeException: Non-negative number required. (Parameter 'index')",
                "ArgumentOutOfRangeException: Non-negative number required. (Parameter 'length')",
                "NullReferenceException: Object reference not set to an instance of an object.",
                "OutOfMemoryException: Insufficient memory to continue the execution of the program.",
                "ArgumentOutOfRangeException: Rounding digits must be between 0 and -1, inclusive. " +
                    "(Parameter 'digits')",
                "ArgumentOutOfRangeException: Index was out of range. Must be non-negative and less than the size of the " +
                    "collection. (Parameter 'startIndex')",
                "ArgumentOutOfRangeException: Index was out of range. Must be non-negative and less than or equal to the " +
                    "size of the collection. (Parameter 'startIndex')",
                "InvalidOperationException: a message",
                "InvalidOperationException: countxcount",
                "ArgumentOutOfRangeException: a message (Parameter 'count')\nActual value was -1.",
                "OverflowException: The duration cannot be returned for TimeSpan.MinValue because the absolute value of " +
                    "TimeSpan.MinValue exceeds the value of TimeSpan.MaxValue.",
                "ArgumentException: TimeSpan does not accept floating point Not-a-Number values.",
                "ArgumentException: TimeSpan does not accept floating point Not-a-Number values. (Parameter 'divisor')",
                "ArgumentException: TimeSpan does not accept floating point Not-a-Number values. (Parameter 'factor')",
                "ArgumentOutOfRangeException: TimeSpan overflowed because the duration is too long.",
                "OverflowException: TimeSpan overflowed because the duration is too long.",
                "InvalidOperationException: Unhandled exception. a message",
            ],
            thrown);

        // Memory's numbers on .NET: the GC's memory as the heap, what it has not taken as free, no system beside it
        Assert.True(global::ChipSharp.Library.Runtime.GcHeapSize() > 0);
        Assert.InRange(global::ChipSharp.Library.Runtime.GcHeapFree(), 0L, global::ChipSharp.Library.Runtime.GcHeapSize());
        Assert.Equal(0L, global::ChipSharp.Library.Runtime.SystemFreeMemory());
    }

    [Fact]
    public void An_interrupt_handler_cannot_wait_with_Timing_Delay_either_and_the_problem_is_where_it_calls_it()
    {
        var analysis = WholeProgramPass.Check(LoadWithHardware("""
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMilliseconds(10);
            Timing.Delay(TimeSpan.FromSeconds(1));

            partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Timing.Delay(TimeSpan.FromMicroseconds(5));
            }
            """));

        var problem = Assert.Single(analysis.Problems);
        Assert.Same(Unsupported.WaitInHandler, problem.Unsupported);
        Assert.Equal("Program.Tick", problem.Method.DisplayName);
        Assert.Equal("Delay", ((IlMethodOperand)problem.Method.Body!.Instructions.Single(i => i.Offset == problem.Offset)
            .Operand!).Method.Name);
    }

    [Fact]
    public void A_readonly_field_that_Main_and_a_handler_read_through_its_address_is_not_shared_writing()
    {
        // TimeSpan.Zero.Ticks takes Zero's address (ldsflda): a readonly struct needs no copy
        var analysis = WholeProgramPass.Check(LoadWithHardware("""
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMilliseconds(10);
            Console.WriteLine(TimeSpan.Zero.Ticks);

            partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Write(25, TimeSpan.Zero.Ticks == 0);
            }
            """));

        Assert.True(analysis.IsSupported, analysis.Details);
        Assert.Contains(analysis.Methods.Single(method => method.DisplayName == "Program.Tick").Body!.Instructions,
            instruction => instruction.OpCode == IlOpCode.Ldsflda);
    }

    [Fact]
    public void The_substitutes_stand_for_these_library_members()
    {
        Assert.Equal(
            ["System.TimeSpan.Zero", "System.TimeSpan.new TimeSpan(long)", "System.TimeSpan.Ticks",
                "System.TimeSpan.FromMilliseconds(long)", "System.TimeSpan.FromMilliseconds(double)",
                "System.TimeSpan.operator +(System.TimeSpan, System.TimeSpan)",
                "ChipSharp.Hardware.Timing.Delay(System.TimeSpan)"],
            LibrarySubstitutes.Members.Where(member => member is "System.TimeSpan.Zero" or "System.TimeSpan.new TimeSpan(long)"
                or "System.TimeSpan.Ticks" or "System.TimeSpan.operator +(System.TimeSpan, System.TimeSpan)"
                || member.Contains(".FromMilliseconds(", StringComparison.Ordinal)
                || member.Contains("Timing", StringComparison.Ordinal)));
        Assert.DoesNotContain(LibrarySubstitutes.Members, member => member.Contains("Interval", StringComparison.Ordinal));
        Assert.Equal(LibrarySubstitutes.Members.Count, LibrarySubstitutes.Members.Distinct().Count());
    }

    /// <summary>
    /// What a runtime function is given to say its message: "a message" for a message or a text, "count" for any other
    /// string, -1 for an int or a long, 1 for an ulong, 2.5 for a double and 1.5 for a float.
    /// </summary>
    private static object Argument(ParameterInfo parameter) => parameter.ParameterType switch
    {
        var type when type == typeof(int) => parameter.Name == "length" ? 1 : -1,
        var type when type == typeof(char).MakeByRefType() => 'x',
        var type when type == typeof(long) => -1L,
        var type when type == typeof(ulong) => 1UL,
        var type when type == typeof(double) => 2.5,
        var type when type == typeof(float) => 1.5f,
        _ => parameter.Name is "message" or "text" ? "a message" : "count",
    };

    private static IlAssembly Load(string source) => IlAssembly.Load(CSharpCompiler.Compile(source, "Test"), "Test.dll");

    private static IlAssembly LoadWithHardware(string source) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "Test"), "Test.dll");

    /// <summary>The methods <paramref name="method"/> calls (and the constructors newobj calls), in order.</summary>
    private static List<IlMethodReference> Calls(IlMethod method) =>
        [.. method.Body!.Instructions.Where(i => i.OpCode is IlOpCode.Call or IlOpCode.Newobj)
            .Select(i => ((IlMethodOperand)i.Operand!).Method)];

}
