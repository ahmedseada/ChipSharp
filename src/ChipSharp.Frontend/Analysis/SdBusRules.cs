using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's SdBus, and the SdCardSdio of ChipSharp.Components over it, on a target:
/// <list type="bullet">
/// <item>it needs a target whose file says <c>"sdBus": true</c> among its capabilities: a chip with an SD host controller
/// the runtime drives, on a board that leaves its pins free. On any other each use is a problem, in the words of the
/// file's <c>"sdBus.why"</c> where it has them (the Black Pill whose console is on a pin of the SD bus) or in general
/// ones;</item>
/// <item>a constant pin of <c>SdBus.Open</c>, or of <c>new SdCardSdio(...)</c>, which keeps its pins in fields and gives
/// them to it later, that the target's <c>"pinFunctions"</c> do not list for its line (<c>"sdBus.clock"</c>,
/// <c>"sdBus.command"</c>, <c>"sdBus.data0"</c> to <c>"sdBus.data3"</c>) is a problem;</item>
/// <item>where each line can be on one pin alone (the ESP32's), a constant pin of <c>I2s.Open</c> that is one of them is a
/// problem in a program that uses the SD bus;</item>
/// <item>a program that is built with ESP-IDF (it uses Wifi) has no SD bus: ChipSharp's runtime there does not drive it.</item>
/// </list>
/// The whole-program pass applies it when it checks a program for a target; checked without one, a program may use SdBus.
/// </summary>
internal static class SdBusRules
{
    private const string SdBus = "ChipSharp.Hardware.SdBus";
    private const string Card = "ChipSharp.Components.SdCardSdio";
    private const string Capability = "sdBus";
    private const string I2s = "ChipSharp.Hardware.I2s";

    /// <summary>I2s.Open's arguments that are pins: SCK, WS, the data in and the data out.</summary>
    private static readonly int[] I2sPins = [1, 2, 3, 4];

    /// <summary>The lines, in the order <c>SdBus.Open</c> and SdCardSdio's constructor take their pins.</summary>
    private static readonly (string Function, string Role)[] Lines =
    [
        ("sdBus.clock", "the SD bus's clock"),
        ("sdBus.command", "the SD bus's command line"),
        ("sdBus.data0", "the SD bus's data line 0"),
        ("sdBus.data1", "the SD bus's data line 1"),
        ("sdBus.data2", "the SD bus's data line 2"),
        ("sdBus.data3", "the SD bus's data line 3"),
    ];

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that uses an SD bus
    /// <paramref name="target"/> does not have, or gives one a pin it cannot be on. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        var uses = Uses(own);
        if (uses.Count == 0)
        {
            return false;
        }

        if (!target.HasCapability(Capability))
        {
            var none = Unsupported.NoSdBus(target.Name, target.Setting("sdBus.why"));
            problems.AddRange(uses.Select(use => Problem.At(use.Method, use.Method.Body!.Instructions[use.At], none)));
            return true;
        }

        var found = false;
        foreach (var (method, at) in uses)
        {
            var instructions = method.Body!.Instructions;
            if (instructions[at].Operand is not IlMethodOperand { Method: { Name: "Open" or ".ctor" } callee }
                || callee.ParameterTypes.Count < Lines.Length)
            {
                continue;
            }

            var branches = SerialAnalogRules.BranchTargets(instructions);
            for (var i = 0; i < Lines.Length; i++)
            {
                var (function, role) = Lines[i];
                if (SerialAnalogRules.ConstantArgument(method, instructions, at, i, branches) is { } pin
                    && SerialAnalogRules.PinProblem(target, function, pin, role) is { } unsupported)
                {
                    problems.Add(Problem.At(method, instructions[at], unsupported));
                    found = true;
                }
            }
        }

        return BesideI2s(target, own, problems) || found;
    }

    /// <summary>How many of the arguments of the calls <see cref="TakesPins"/> finds are pins, the first ones.</summary>
    public static int LineCount => Lines.Length;

    /// <summary>
    /// True for a call that gives the SD bus its pins, in the order of its lines: <c>SdBus.Open</c>, or SdCardSdio's
    /// constructor (<c>call</c> on a local, or <c>newobj</c>).
    /// </summary>
    public static bool TakesPins(IlInstruction instruction) =>
        instruction is { Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: var type } } callee } }
        && callee.ParameterTypes.Count >= Lines.Length
        && (instruction.OpCode == IlOpCode.Call && type == SdBus && callee.Name == "Open"
            || instruction.OpCode is IlOpCode.Call or IlOpCode.Newobj && type == Card && callee.Name == ".ctor");

    /// <summary>
    /// Adds a problem for each constant pin of I2s.Open that the SD bus is on, on a target with I2S whose chip has each of
    /// the bus's lines on one pin alone: the two would drive the pin against each other. True when there is one.
    /// </summary>
    private static bool BesideI2s(TargetDescription target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        var pins = new Dictionary<int, string>();
        foreach (var (function, role) in Lines)
        {
            if (SerialAnalogRules.Pins(target, function) is [var only])
            {
                pins.TryAdd(only, role);
            }
        }

        if (pins.Count < Lines.Length || !HardwareContract.Has(target, "i2s"))
        {
            return false;
        }

        var found = false;
        foreach (var method in methods)
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: I2s }, Name: "Open" } },
                    })
                {
                    continue;
                }

                branches ??= SerialAnalogRules.BranchTargets(instructions);
                foreach (var argument in I2sPins)
                {
                    if (SerialAnalogRules.ConstantArgument(method, instructions, i, argument, branches) is { } pin
                        && pins.TryGetValue(pin, out var role))
                    {
                        problems.Add(Problem.At(method, instructions[i], Unsupported.I2sBesideSdBus(target, pin, role)));
                        found = true;
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Where the program uses the SD bus: its own calls of SdBus and of SdCardSdio's constructor; the calls inside
    /// ChipSharp.Components' part only when there are none (a card made with <c>default</c>).
    /// </summary>
    private static List<(IlMethod Method, int At)> Uses(IReadOnlyList<IlMethod> methods)
    {
        var program = new List<(IlMethod Method, int At)>();
        var part = new List<(IlMethod Method, int At)>();
        foreach (var method in methods)
        {
            var instructions = method.Body?.Instructions ?? [];
            var inside = method.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal);
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not { Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: var type } } callee } } instruction)
                {
                    continue;
                }

                if (instruction.OpCode == IlOpCode.Call && type == SdBus)
                {
                    (inside ? part : program).Add((method, i));
                }
                else if (instruction.OpCode is IlOpCode.Call or IlOpCode.Newobj && type == Card && callee.Name == ".ctor")
                {
                    program.Add((method, i));
                }
            }
        }

        return program.Count > 0 ? program : part;
    }
}
