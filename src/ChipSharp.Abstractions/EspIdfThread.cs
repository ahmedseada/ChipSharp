using System.Text.Json.Nodes;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// What of OpenThread an ESP-IDF build of a program that uses ThreadNetwork has (<see cref="EspIdfBuild.Thread"/>): only what
/// the program can ask for, as OpenThread is most of such a program's flash and RAM. The build finds it in the translated
/// program (<see cref="UsedBy"/>) and writes it into the target's copy (<see cref="Mark"/>), where the runtime reads it
/// (<see cref="Of"/>).
/// </summary>
/// <param name="Router">
/// The OpenThread that can carry other boards' messages and lead a network (ESP-IDF's OPENTHREAD_FTD), which Create and
/// ThreadRole.Router need; false for the smaller one of end devices (OPENTHREAD_MTD).
/// </param>
/// <param name="Codes">OpenThread's joiner, with the DTLS and the EC-JPAKE it needs, which JoinWithCode alone uses.</param>
public sealed record EspIdfThread(bool Router, bool Codes)
{
    private const string Create = "ChipSharp.Runtime.ThreadCreate";
    private const string Join = "ChipSharp.Runtime.ThreadJoin";
    private const string JoinWithCode = "ChipSharp.Runtime.ThreadJoinWithCode";

    /// <summary>What the library's ThreadNetwork starts its functions' names with: the C# methods that pass a role on.</summary>
    private const string Library = "ChipSharp.Library.ThreadNetwork.";

    /// <summary>ThreadRole.EndDevice, the highest role of an end device (SleepyEndDevice is 0, Router 2).</summary>
    private const long EndDevice = 1;

    /// <summary>All of it: what a target's copy has that no program was looked at for.</summary>
    public static EspIdfThread Whole { get; } = new(true, true);

    /// <summary>
    /// What <paramref name="module"/> needs. A role that is not a constant where the program gives it (a variable, a parameter
    /// of the program's own method) may be ThreadRole.Router, so the program gets the OpenThread that can be one.
    /// </summary>
    public static EspIdfThread UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var calls = module.Functions.SelectMany(function => function.Blocks).SelectMany(block => block.Instructions)
            .OfType<TirCall>().ToList();
        var addressed = module.Functions.SelectMany(function => function.Blocks).SelectMany(block => block.Instructions)
            .OfType<TirFunctionAddress>().Select(address => address.Function).ToHashSet();

        // the runtime's functions take the role before the timeout, their last parameter
        var roles = calls.Where(call => call.Callee.Name is Join or JoinWithCode).Select(call => call.Arguments[^2]);
        return new EspIdfThread(Calls(Create) || roles.Any(role => MayBeRouter(role, [])), Calls(JoinWithCode));

        bool Calls(string name) => calls.Any(call => call.Callee.Name == name);

        bool MayBeRouter(TirValue role, HashSet<TirParameter> seen) => role switch
        {
            TirConst constant => constant.IntegerValue is < 0 or > EndDevice,

            // the library's own methods pass theirs on: what each of their callers gives
            TirParameter { Function: var function } parameter
                when function.Name.StartsWith(Library, StringComparison.Ordinal) && !addressed.Contains(function) =>
                seen.Add(parameter)
                    && calls.Any(call => call.Callee == function && MayBeRouter(call.Arguments[parameter.Index], seen)),
            _ => true,
        };
    }

    /// <summary>What <paramref name="target"/>'s copy was made for (<see cref="Mark"/>); <see cref="Whole"/> where nothing says.</summary>
    public static EspIdfThread Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        bool Has(string part) => target.Setting($"{EspIdfBuild.Key}.thread.{part}") is not "false";
        return new EspIdfThread(Has("router"), Has("codes"));
    }

    /// <summary>
    /// Writes it into <paramref name="target"/>, a copy <see cref="EspIdfBuild.On"/> made for a program that uses
    /// ThreadNetwork: <c>"espIdf.thread": { "router": false, "codes": false }</c>.
    /// </summary>
    public void Mark(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!EspIdfBuild.IsOn(target) || target.Settings[EspIdfBuild.Key] is not JsonObject block)
        {
            throw new ArgumentException($"Target '{target.Name}' is not an ESP-IDF build's copy.", nameof(target));
        }

        // as text, the way a target's settings are read
        block["thread"] = new JsonObject { ["router"] = Router ? "true" : "false", ["codes"] = Codes ? "true" : "false" };
    }
}
