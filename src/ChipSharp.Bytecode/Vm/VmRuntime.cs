using System.Diagnostics;

namespace ChipSharp.Bytecode.Vm;

/// <summary>
/// The runtime's functions for the reference VM, in C#, by their C symbol: the text ones (<see cref="VmRuntimeText"/>,
/// ported from chipsharp_string.c, chipsharp_string_heap.c and chipsharp_console.c), and here the float math (.NET's
/// own Math and MathF, whose results the programs compare with), memcpy, memmove and memset, the heap's, the PC's clock
/// (as the windows-x64 runtime's chipsharp_clock.c), Console.Read, and every function that stops the program as .NET
/// stops one with an exception nothing catches.
/// </summary>
public static class VmRuntime
{
    private const string Prefix = BytecodeAbi.RuntimePrefix;

    private static readonly Dictionary<string, VmFunction> Core = MakeCore();

    /// <summary>The function with the C symbol <paramref name="symbol"/>; null when the reference VM has none.</summary>
    public static VmFunction? Find(string symbol) =>
        VmRuntimeText.Functions.TryGetValue(symbol, out var text) ? text
        : Core.TryGetValue(symbol, out var core) ? core
        : symbol.StartsWith(Prefix, StringComparison.Ordinal) && Failure(symbol[Prefix.Length..]) is { } failure ? failure
        : null;

    private static Dictionary<string, VmFunction> MakeCore()
    {
        var functions = new Dictionary<string, VmFunction>(StringComparer.Ordinal)
        {
            ["memcpy"] = (host, a) => Move(host, a.Address(0), a.Address(1), a.Long(2)),
            ["memmove"] = (host, a) => Move(host, a.Address(0), a.Address(1), a.Long(2)),
            ["memset"] = (host, a) =>
            {
                for (var i = 0L; i < a.Long(2); i++)
                {
                    host.SetU8(a.Address(0) + i, (byte)a.Int(1));
                }

                return a.Address(0);
            },
            ["chipsharp_heap_lock"] = (_, _) => 0,
            ["chipsharp_heap_unlock"] = (_, _) => 0,
            ["chipsharp_fail"] = (host, a) => Stop(host, host.CString(a.Address(0))),
            [Prefix + "GcCollect"] = (_, _) => 0,
            [Prefix + "GcKeepAlive"] = (_, _) => 0,
            [Prefix + "GcGetTotalMemory"] = (host, _) => host is ReferenceVm vm ? vm.HeapUsed : 0,
            [Prefix + "GcTotalMemory"] = (host, _) => host is ReferenceVm vm ? vm.HeapUsed : 0,
            [Prefix + "GcTotalAllocatedBytes"] = (host, _) => host is ReferenceVm vm ? vm.HeapUsed : 0,
            [Prefix + "GcCollectionCount"] = (_, _) => 0,
            [Prefix + "ConsoleRead"] = (host, _) => host.ReadConsole(),
            [Prefix + "ClockUtcTicks"] = (host, _) => Clock(host).UtcTicks(),
            [Prefix + "ClockLocalTicks"] = (host, _) => Clock(host).UtcTicks() + Clock(host).Offset(),
            [Prefix + "LocalUtcOffset"] = (host, _) => Clock(host).Offset(),
            [Prefix + "ClockStart"] = (host, a) => Clock(host).Start(a.Long(0)),
            [Prefix + "ClockTimestamp"] = (_, _) => Stopwatch.GetTimestamp(),
            [Prefix + "ClockFrequency"] = (_, _) => Stopwatch.Frequency,
            [Prefix + "ClockElapsedTicks"] = (_, a) => Stopwatch.GetElapsedTime(a.Long(0), a.Long(1)).Ticks,
            [Prefix + "ClockTickCount64"] = (_, _) => Environment.TickCount64,
            [Prefix + "Unhandled"] = (host, a) => Stop(host, host.ReadString(a.Address(0)) ?? "System.Exception"),
            [Prefix + "ScaleBFloat64"] = (_, a) => VmResult.Of(Math.ScaleB(a.Double(0), a.Int(1))),
            [Prefix + "ScaleBFloat32"] = (_, a) => VmResult.Of(MathF.ScaleB(a.Float(0), a.Int(1))),
            [Prefix + "ILogBFloat64"] = (_, a) => Math.ILogB(a.Double(0)),
            [Prefix + "ILogBFloat32"] = (_, a) => MathF.ILogB(a.Float(0)),
            [Prefix + "ReciprocalEstimateFloat64"] = (_, a) => VmResult.Of(1.0 / a.Double(0)),
            [Prefix + "ReciprocalEstimateFloat32"] = (_, a) => VmResult.Of(1f / a.Float(0)),
            [Prefix + "ReciprocalSqrtEstimateFloat64"] = (_, a) => VmResult.Of(1.0 / Math.Sqrt(a.Double(0))),
            [Prefix + "ReciprocalSqrtEstimateFloat32"] = (_, a) => VmResult.Of(1f / MathF.Sqrt(a.Float(0))),
        };

        void One(string name, Func<double, double> f64, Func<float, float> f32)
        {
            functions[Prefix + name + "Float64"] = (_, a) => VmResult.Of(f64(a.Double(0)));
            functions[Prefix + name + "Float32"] = (_, a) => VmResult.Of(f32(a.Float(0)));
        }

        void Two(string name, Func<double, double, double> f64, Func<float, float, float> f32)
        {
            functions[Prefix + name + "Float64"] = (_, a) => VmResult.Of(f64(a.Double(0), a.Double(1)));
            functions[Prefix + name + "Float32"] = (_, a) => VmResult.Of(f32(a.Float(0), a.Float(1)));
        }

        One("Abs", Math.Abs, Math.Abs);
        One("Sqrt", Math.Sqrt, MathF.Sqrt);
        One("Sin", Math.Sin, MathF.Sin);
        One("Cos", Math.Cos, MathF.Cos);
        One("Tan", Math.Tan, MathF.Tan);
        One("Asin", Math.Asin, MathF.Asin);
        One("Acos", Math.Acos, MathF.Acos);
        One("Atan", Math.Atan, MathF.Atan);
        One("Sinh", Math.Sinh, MathF.Sinh);
        One("Cosh", Math.Cosh, MathF.Cosh);
        One("Tanh", Math.Tanh, MathF.Tanh);
        One("Asinh", Math.Asinh, MathF.Asinh);
        One("Acosh", Math.Acosh, MathF.Acosh);
        One("Atanh", Math.Atanh, MathF.Atanh);
        One("Exp", Math.Exp, MathF.Exp);
        One("Log", Math.Log, MathF.Log);
        One("Log2", Math.Log2, MathF.Log2);
        One("Log10", Math.Log10, MathF.Log10);
        One("Cbrt", Math.Cbrt, MathF.Cbrt);
        One("Floor", Math.Floor, MathF.Floor);
        One("Ceiling", Math.Ceiling, MathF.Ceiling);
        One("Truncate", Math.Truncate, MathF.Truncate);
        One("Round", Math.Round, MathF.Round);
        One("BitIncrement", Math.BitIncrement, MathF.BitIncrement);
        One("BitDecrement", Math.BitDecrement, MathF.BitDecrement);
        Two("Min", Math.Min, Math.Min);
        Two("Max", Math.Max, Math.Max);
        Two("Atan2", Math.Atan2, MathF.Atan2);
        Two("Pow", Math.Pow, MathF.Pow);
        Two("CopySign", Math.CopySign, MathF.CopySign);
        Two("IEEERemainder", Math.IEEERemainder, MathF.IEEERemainder);
        Two("MinMagnitude", Math.MinMagnitude, MathF.MinMagnitude);
        Two("MaxMagnitude", Math.MaxMagnitude, MathF.MaxMagnitude);
        functions[Prefix + "FusedMultiplyAddFloat64"] = (_, a) =>
            VmResult.Of(Math.FusedMultiplyAdd(a.Double(0), a.Double(1), a.Double(2)));
        functions[Prefix + "FusedMultiplyAddFloat32"] = (_, a) =>
            VmResult.Of(MathF.FusedMultiplyAdd(a.Float(0), a.Float(1), a.Float(2)));
        return functions;
    }

    private static long Move(IVmHost host, long to, long from, long bytes)
    {
        if (host is ReferenceVm vm)
        {
            vm.Move(to, from, bytes);
        }
        else
        {
            var copy = new byte[bytes];
            for (var i = 0L; i < bytes; i++)
            {
                copy[i] = host.U8(from + i);
            }

            for (var i = 0L; i < bytes; i++)
            {
                host.SetU8(to + i, copy[i]);
            }
        }

        return to;
    }

    /// <summary>The runtime's functions that stop the program, with the exception .NET throws there.</summary>
    private static VmFunction? Failure(string name)
    {
        string? message = name switch
        {
            "IndexOutOfRange" => "System.IndexOutOfRangeException: Index was outside the bounds of the array.",
            "NullReference" => "System.NullReferenceException: Object reference not set to an instance of an object.",
            "DivideByZero" => "System.DivideByZeroException: Attempted to divide by zero.",
            "Overflow" or "NegateOverflow" => "System.OverflowException: Arithmetic operation resulted in an overflow.",
            "OutOfMemory" => "System.OutOfMemoryException: Insufficient memory to continue the execution of the program.",
            "InvalidCast" => null,
            _ when name.EndsWith("Null", StringComparison.Ordinal) || name.StartsWith("Argument", StringComparison.Ordinal)
                || name.StartsWith("TimeSpan", StringComparison.Ordinal) || name.StartsWith("Huge", StringComparison.Ordinal)
                || name.Contains("Below", StringComparison.Ordinal) || name.Contains("TooShort", StringComparison.Ordinal)
                || name.Contains("OutOfRange", StringComparison.Ordinal) || name.StartsWith("Negative", StringComparison.Ordinal)
                || name is "DataMisaligned" or "DelegateTypes" or "EnumCompareType" or "InvalidOffsetLength" or "RoundingDigits"
                    or "InvalidMidpointRounding" or "ArithmeticNaN" or "StartIndexAtEnd" or "StartIndexPastEnd"
                    or "MinMaxFloat32" or "MinMaxFloat64" or "MinMaxInt64" or "MinMaxUInt64" or "Throw" or "ThrowText"
                    or "ThrowValue" or "StackOverflow" or "HeapInInterrupt" => $"System.Exception: ChipSharp_Runtime_{name}",
            _ => "",
        };
        if (name == "InvalidCast")
        {
            return (host, a) => Stop(host, $"System.InvalidCastException: Unable to cast object of type '{host.TypeName(a.Address(0))}' " +
                $"to type '{host.TypeName(a.Address(1))}'.");
        }

        return message is null or "" ? null : (host, _) => Stop(host, message);
    }

    /// <summary>Stops the program (<see cref="IVmHost.Fail"/>), as a runtime function that returns nothing.</summary>
    public static long Stop(IVmHost host, string message)
    {
        host.Fail(message);
        return 0;
    }

    /// <summary>The PC's clock, as the windows-x64 runtime's: Windows' until Clock.Start, then a software clock with no time zone.</summary>
    private sealed class VmClock
    {
        private long? _startTicks;
        private long _startCount;

        public long UtcTicks() => _startTicks is { } ticks
            ? ticks + Stopwatch.GetElapsedTime(_startCount).Ticks
            : DateTime.UtcNow.Ticks;

        public long Offset() => _startTicks is null ? TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).Ticks : 0;

        public long Start(long ticks)
        {
            _startTicks = ticks;
            _startCount = Stopwatch.GetTimestamp();
            return 0;
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IVmHost, VmClock> Clocks = new();

    private static VmClock Clock(IVmHost host) => Clocks.GetValue(host, _ => new VmClock());
}
