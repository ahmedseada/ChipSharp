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
/// <item>a program that is built with ESP-IDF (it uses Wifi) has no SD bus: ChipSharp's runtime there does not drive it.</item>
/// </list>
/// The whole-program pass applies it when it checks a program for a target; checked without one, a program may use SdBus.
/// </summary>
internal static class SdBusRules
{
    private const string SdBus = "ChipSharp.Hardware.SdBus";
    private const string Card = "ChipSharp.Components.SdCardSdio";
    private const string Capability = "sdBus";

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

        if (WithEspIdf(target, own) is { } feature)
        {
            var missing = Unsupported.NotInEspIdfBuild(SdBus, feature, target.Name, "SD bus");
            problems.AddRange(uses.Select(use => Problem.At(use.Method, use.Method.Body!.Instructions[use.At], missing)));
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

    /// <summary>The feature ("Wifi") that has the program built with ESP-IDF on <paramref name="target"/>; null when none does.</summary>
    private static string? WithEspIdf(TargetDescription target, IReadOnlyList<IlMethod> methods)
    {
        if (!EspIdfBuild.Available(target) || EspIdfBuild.IsOn(target))
        {
            return null;
        }

        var called = methods.SelectMany(method => method.Body?.Instructions ?? [])
            .Select(instruction => instruction is
                {
                    OpCode: IlOpCode.Call,
                    Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: var type } },
                }
                ? type
                : null)
            .ToHashSet(StringComparer.Ordinal);
        var feature = EspIdfBuild.Features.FirstOrDefault(feature => called.Contains(feature.HardwareClass));
        return feature?.HardwareClass[(feature.HardwareClass.LastIndexOf('.') + 1)..];
    }
}
