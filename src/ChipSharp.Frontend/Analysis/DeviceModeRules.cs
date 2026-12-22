using System.Reflection;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's device mode, I2cTarget and SpiPeripheral (the chip as the device of another chip's bus):
/// <list type="bullet">
/// <item>a program that uses one needs a target whose file says <c>"i2cTarget": true</c> or <c>"spiPeripheral": true</c>
/// among its capabilities; on any other every call is a problem, which says so, with the reason where the target's file has
/// one (<c>"i2cTarget": { "why": "..." }</c>, the ESP32 boards');</item>
/// <item>a build to native code: the interpreter (host-vm, <c>--engine interpreter</c>) keeps the hardware functions it had
/// (the contract's I2cTarget and SpiPeripheral entries say <c>Interpreter = false</c>), so there each call is a problem
/// that says they are the native code's only, before the bytecode is made (SpiPeripheral.Open's ten parameters are more
/// than a signature of the bytecode's holds);</item>
/// <item>the constant arguments of Open must be ones the target has: the buses and pins of its "i2c" table (I2cTarget)
/// or its "spiPeripheral" table (<c>"buses": [{ "sck": [...], "tx": [...], "rx": [...], "select": [...] }]</c>), an
/// address of 8 to 119, and a mode of the table's <c>"modes"</c> (the PL022 of the RP2040 cannot do 0 and 2); an argument
/// known only when the program runs is the chip's runtime's to check;</item>
/// <item>Open's two buffers, which the runtime keeps and writes into from its interrupt, must be memory that lasts: a
/// <c>static readonly</c> array, or a static inline array (Bytes32), and not the same one twice. This one holds with no
/// target too.</item>
/// </list>
/// </summary>
internal static class DeviceModeRules
{
    private const int LowestAddress = 8;
    private const int HighestAddress = 119;

    private static readonly HardwareBuses.Bus[] Buses =
    [
        new("I2cTarget", "I2C", DeviceModeRuntime.I2cTargetCapability,
            ["bus", "sda", "scl", "address", "received", "reply"], ["sda", "scl"], [], "i2c"),
        new("SpiPeripheral", "SPI", DeviceModeRuntime.SpiPeripheralCapability,
            ["bus", "sck", "tx", "rx", "select", "mode", "received", "reply"], ["sck", "tx", "rx", "select"], []),
    ];

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that uses device mode as
    /// <paramref name="target"/> (in a build with <paramref name="engine"/>) cannot, or gives it a buffer that does not
    /// last. True when one is about the target.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        var native = ExceptionFrames.Compiles(target, engine);
        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? targets = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand
                        {
                            Method: { DeclaringType: IlNamedType { Namespace: "ChipSharp.Hardware", DeclaringType: null } type } callee,
                        },
                    }
                    || Buses.FirstOrDefault(bus => bus.Type == type.Name) is not { } bus)
                {
                    continue;
                }

                if (target is not null && !target.HasCapability(bus.Capability))
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.NoDeviceMode(bus.Type, bus.Name,
                        bus.Capability, target.Name, target.HasCapability(bus.Name.ToLowerInvariant()),
                        target.Setting(bus.Capability + ".why"))));
                    found = true;
                    continue;
                }

                if (target is not null && !native)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.DeviceModeInterpreted(bus.Type, target.Name)));
                    found = true;
                    continue;
                }

                if (callee.Name != "Open" || callee.ParameterTypes.Count != bus.Parameters.Length)
                {
                    continue;
                }

                targets ??= SerialAnalogRules.BranchTargets(instructions);
                if (target is not null)
                {
                    var at = i;
                    var arguments = bus.Parameters
                        .Select((_, index) => SerialAnalogRules.ConstantArgument(method, instructions, at, index, targets))
                        .ToArray();
                    foreach (var unsupported in HardwareBuses.Check(bus, target, arguments).Concat(Check(bus, target, arguments)))
                    {
                        problems.Add(Problem.At(method, instructions[i], unsupported));
                        found = true;
                    }
                }

                var received = LastingBuffer(method, instructions, i, bus.Parameters.Length - 2, targets);
                var reply = LastingBuffer(method, instructions, i, bus.Parameters.Length - 1, targets);
                if (received is null || reply is null)
                {
                    problems.Add(Problem.At(method, instructions[i],
                        Unsupported.DeviceBuffer(bus.Type, received is null ? "received" : "reply")));
                }
                else if (received == reply)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.SameDeviceBuffer(bus.Type, received.Name)));
                }
            }
        }

        return found;
    }

    /// <summary>What is wrong with an address no target can have, and with a mode the chip's peripheral does not do.</summary>
    private static IEnumerable<Unsupported> Check(HardwareBuses.Bus bus, TargetDescription target, int?[] arguments)
    {
        var address = Array.IndexOf(bus.Parameters, "address");
        if (address >= 0 && arguments[address] is { } number && number is < LowestAddress or > HighestAddress)
        {
            yield return Unsupported.TargetAddress(number, LowestAddress, HighestAddress);
        }

        var mode = Array.IndexOf(bus.Parameters, "mode");
        if (mode >= 0 && arguments[mode] is { } spiMode and >= 0 and <= 3
            && target.Settings[bus.Capability]?["modes"] is JsonArray modes)
        {
            var allowed = modes.Select(item => item!.GetValue<int>()).ToList();
            if (!allowed.Contains(spiMode))
            {
                yield return Unsupported.PeripheralMode(spiMode, allowed, target.Name);
            }
        }
    }

    /// <summary>
    /// The static field whose memory argument <paramref name="index"/> of the call at <paramref name="call"/> is a span
    /// of: a <c>static readonly</c> array's (the array itself, or AsSpan or new Span of it), or a static inline array's
    /// (also one in a static struct). Null for any other span: of an array or buffer of a method's, a parameter, an array
    /// the program may replace.
    /// </summary>
    private static IlField? LastingBuffer(IlMethod method, IReadOnlyList<IlInstruction> instructions, int call, int index,
        HashSet<int> targets)
    {
        var span = SerialAnalogRules.ArgumentSource(method, instructions, call, index, targets);
        if (span is not { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: var maker } }
            || maker.Name is not ("op_Implicit" or "AsSpan" or "InlineArrayAsSpan"))
        {
            return null;
        }

        var at = IndexOf(instructions, span);
        var source = SerialAnalogRules.ArgumentSource(method, instructions, at, 0, targets);
        if (maker.Name != "InlineArrayAsSpan")
        {
            return source is { OpCode: IlOpCode.Ldsfld, Operand: IlFieldOperand { Field.Definition: { } array } }
                && (array.Attributes & FieldAttributes.InitOnly) != 0
                ? array
                : null;
        }

        // the buffer itself, or a field of a static struct: from its address back to the static field's
        for (var i = source is null ? -1 : IndexOf(instructions, source); i >= 0; i--)
        {
            switch (instructions[i])
            {
                case { OpCode: IlOpCode.Ldflda, Operand: IlFieldOperand { Field.DeclaringType: var owner } }
                    when i > 0 && !targets.Contains(instructions[i].Offset) && owner is not null:
                    continue;
                case { OpCode: IlOpCode.Ldsflda, Operand: IlFieldOperand { Field.Definition: { } buffer } }:
                    return buffer;
                default:
                    return null;
            }
        }

        return null;
    }

    private static int IndexOf(IReadOnlyList<IlInstruction> instructions, IlInstruction instruction)
    {
        for (var i = 0; i < instructions.Count; i++)
        {
            if (ReferenceEquals(instructions[i], instruction))
            {
                return i;
            }
        }

        return -1;
    }
}
