using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's CameraBus, and the camera parts of ChipSharp.Components over it, on a target:
/// <list type="bullet">
/// <item>it needs a target whose file says <c>"camera": true</c> among its capabilities: a chip whose camera bus the runtime
/// drives, on a board with a camera. On any other each use is a problem;</item>
/// <item>a constant pin of <c>CameraBus.Open</c>, or of <c>new CameraModule(...)</c>, which keeps the pins of a board's
/// camera and gives them to it later, that the target's <c>"pinFunctions"</c> do not list for its line (<c>"camera.xclk"</c>,
/// <c>"camera.pclk"</c>, <c>"camera.vsync"</c>, <c>"camera.href"</c>, <c>"camera.data0"</c> to <c>"camera.data7"</c>; for a
/// CameraModule also <c>"camera.sda"</c>, <c>"camera.scl"</c> and <c>"camera.power"</c>) is a problem;</item>
/// <item>what the camera takes for itself is not there for the rest of the same program, so a constant that asks for it is a
/// problem: I2s.Open of the I2S bus the camera's is on (<c>"camera": { "i2s": 0 }</c>); a pin of the camera's lines that the
/// board also gives a program (the ESP32-CAM's GPIO 0, XCLK), or that another class's own table has; and I2c.Open or
/// I2cTarget.Open of the I2C bus a CameraModule keeps for the camera's registers;</item>
/// <item>a program that is built with ESP-IDF (it uses Wifi) has no camera's bus (<see cref="EspIdfRules"/>);</item>
/// <item>a build to native code: the interpreter (<c>--engine interpreter</c>) keeps the hardware functions it had (the
/// contract's camera entries say <c>Interpreter = false</c>), so there each use is a problem that says the camera is the
/// native code's only, before the bytecode is made (CameraBus.Open's thirteen parameters are more than a signature of the
/// bytecode's holds).</item>
/// </list>
/// The whole-program pass applies it when it checks a program for a target; checked without one, a program may use a camera.
/// </summary>
internal static class CameraBusRules
{
    private const string Bus = "ChipSharp.Hardware.CameraBus";
    private const string Module = "ChipSharp.Components.CameraModule";
    private const string Hardware = "ChipSharp.Hardware.";
    private const string Capability = "camera";

    /// <summary>Where CameraModule's constructor takes the I2C bus of the camera's registers, after its pins.</summary>
    private const int ModuleI2cBus = 15;

    /// <summary>The lines in the order <c>CameraBus.Open</c> takes their pins; CameraModule's constructor takes these, then <see cref="ModuleLines"/>.</summary>
    private static readonly (string Function, string Role)[] Lines =
    [
        ("camera.xclk", "the camera's XCLK"),
        ("camera.pclk", "the camera's PCLK"),
        ("camera.vsync", "the camera's VSYNC"),
        ("camera.href", "the camera's HREF"),
        ("camera.data0", "the camera's D0"),
        ("camera.data1", "the camera's D1"),
        ("camera.data2", "the camera's D2"),
        ("camera.data3", "the camera's D3"),
        ("camera.data4", "the camera's D4"),
        ("camera.data5", "the camera's D5"),
        ("camera.data6", "the camera's D6"),
        ("camera.data7", "the camera's D7"),
    ];

    private static readonly (string Function, string Role)[] ModuleLines =
    [
        ("camera.sda", "the camera's SDA"),
        ("camera.scl", "the camera's SCL"),
        ("camera.power", "the camera's power switch"),
    ];

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that uses a camera's bus
    /// <paramref name="target"/> (in a build with <paramref name="engine"/>) does not have, gives one a pin it cannot be on,
    /// or opens the I2S bus it is on. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods, List<Problem> problems)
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
            var none = Unsupported.NoCamera(target.Name);
            problems.AddRange(uses.Select(use => Problem.At(use.Method, use.Method.Body!.Instructions[use.At], none)));
            return true;
        }

        if (!ExceptionFrames.Compiles(target, engine))
        {
            var interpreted = Unsupported.CameraInterpreted(target.Name);
            problems.AddRange(uses.Select(use => Problem.At(use.Method, use.Method.Body!.Instructions[use.At], interpreted)));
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
            (string Function, string Role)[] lines = callee.Name == ".ctor" ? [.. Lines, .. ModuleLines] : Lines;
            for (var i = 0; i < lines.Length; i++)
            {
                var (function, role) = lines[i];
                if (SerialAnalogRules.ConstantArgument(method, instructions, at, i, branches) is { } pin
                    && SerialAnalogRules.PinProblem(target, function, pin, role) is { } unsupported)
                {
                    problems.Add(Problem.At(method, instructions[at], unsupported));
                    found = true;
                }
            }
        }

        return BesideCamera(target, own, problems) || found;
    }

    /// <summary>
    /// Adds a problem for each constant with which the program asks another class of ChipSharp.Hardware for what the camera
    /// has: its I2S bus, a pin of its lines, its registers' I2C bus. True when there is one. One that is no constant is not
    /// seen here; the runtime refuses the I2S bus.
    /// </summary>
    private static bool BesideCamera(TargetDescription target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        int? i2s = target.Settings[Capability]?["i2s"] is JsonValue value && value.TryGetValue(out int bus) ? bus : null;
        var pins = new Dictionary<int, string>();
        foreach (var (function, role) in Lines.Concat(ModuleLines))
        {
            foreach (var pin in SerialAnalogRules.Pins(target, function) ?? [])
            {
                pins.TryAdd(pin, role);
            }
        }

        var plain = SerialAnalogRules.Pins(target, "pin") ?? [];
        var i2c = RegisterBuses(methods);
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
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: var type } } callee },
                    }
                    || !type.StartsWith(Hardware, StringComparison.Ordinal))
                {
                    continue;
                }

                var name = type[Hardware.Length..];
                int? Constant(int argument) => SerialAnalogRules.ConstantArgument(method, instructions, i, argument,
                    branches ??= SerialAnalogRules.BranchTargets(instructions));
                void Add(Unsupported unsupported)
                {
                    problems.Add(Problem.At(method, instructions[i], unsupported));
                    found = true;
                }

                if (name == "I2s" && callee.Name == "Open" && Constant(0) is { } sound && sound == i2s)
                {
                    Add(Unsupported.I2sBesideCamera(target.Name, sound));
                }

                if (name is "I2c" or "I2cTarget" && callee.Name == "Open" && Constant(0) is { } registers && i2c.Contains(registers))
                {
                    Add(Unsupported.I2cBesideCamera(name, registers));
                }

                // a pin the board gives no program is refused already, by the class's own rule; the I2S buses' pins are the
                // chip's, the camera's among them
                foreach (var argument in PinArguments(name, callee.Name, callee.ParameterTypes.Count))
                {
                    if (Constant(argument) is { } pin && pins.TryGetValue(pin, out var role) && (plain.Contains(pin) || name == "I2s"))
                    {
                        Add(Unsupported.PinBesideCamera(target, pin, role));
                    }
                }
            }
        }

        return found;
    }

    /// <summary>The constant I2C buses the program's CameraModules, ChipSharp.Components' own among them, keep for their registers.</summary>
    private static HashSet<int> RegisterBuses(IReadOnlyList<IlMethod> methods)
    {
        var buses = new HashSet<int>();
        foreach (var method in methods)
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is
                    {
                        OpCode: IlOpCode.Call or IlOpCode.Newobj,
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: Module }, Name: ".ctor" } callee },
                    }
                    && callee.ParameterTypes.Count > ModuleI2cBus
                    && SerialAnalogRules.ConstantArgument(method, instructions, i, ModuleI2cBus,
                        branches ??= SerialAnalogRules.BranchTargets(instructions)) is { } bus)
                {
                    buses.Add(bus);
                }
            }
        }

        return buses;
    }

    /// <summary>Which arguments of a call of ChipSharp.Hardware's <paramref name="type"/> are pins; none for the others.</summary>
    private static int[] PinArguments(string type, string method, int parameters) => (type, method, parameters) switch
    {
        ("PulseCounter", "Gate", 4) => [0, 1],
        ("Pin" or "PulseCounter" or "Adc" or "Pwm" or "Dac" or "Bitstream", _, >= 1) => [0],
        ("Uart" or "I2c" or "I2cTarget" or "Can", "Open", >= 3) => [1, 2],
        ("Uart", "DriverEnable", 2) => [1],
        ("Spi", "Open", 6) => [1, 2, 3],
        ("I2s" or "SpiPeripheral", "Open", 8) => [1, 2, 3, 4],
        _ => [],
    };

    /// <summary>
    /// Where the program uses a camera's bus: its own calls of CameraBus and of CameraModule's constructor and members; the
    /// calls inside ChipSharp.Components' parts only when there are none.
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
                if (instructions[i] is { Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: var type } } } } instruction
                    && (instruction.OpCode == IlOpCode.Call && type is Bus or Module
                        || instruction.OpCode == IlOpCode.Newobj && type == Module))
                {
                    (inside ? part : program).Add((method, i));
                }
            }
        }

        return program.Count > 0 ? program : part;
    }
}
