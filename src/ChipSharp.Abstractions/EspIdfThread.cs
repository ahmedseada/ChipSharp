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
/// The OpenThread that can carry other boards' messages and lead a network (ESP-IDF's OPENTHREAD_FTD), which Create,
/// ThreadRole.Router and AddWithCode need; false for the smaller one of end devices (OPENTHREAD_MTD).
/// </param>
/// <param name="Codes">OpenThread's joiner, with the DTLS and the EC-JPAKE it needs, which JoinWithCode alone uses.</param>
/// <param name="Adds">
/// OpenThread's commissioner, with the same DTLS and EC-JPAKE, which AddWithCode alone uses. Only a router's OpenThread has one
/// (its src/core/meshcop/commissioner.cpp), so a program with it has <paramref name="Router"/> too, whatever its role.
/// </param>
public sealed record EspIdfThread(bool Router, bool Codes, bool Adds = false)
{
    private const string Create = "ChipSharp.Runtime.ThreadCreate";
    private const string Join = "ChipSharp.Runtime.ThreadJoin";
    private const string JoinWithCode = "ChipSharp.Runtime.ThreadJoinWithCode";
    private const string AddWithCode = "ChipSharp.Runtime.ThreadAddWithCode";

    /// <summary>What the library's ThreadNetwork starts its functions' names with: the C# methods that pass a role on.</summary>
    private const string Library = "ChipSharp.Library.ThreadNetwork.";

    /// <summary>All of it: what a target's copy has that no program was looked at for.</summary>
    public static EspIdfThread Whole { get; } = new(true, true, true);

    /// <summary>
    /// What <paramref name="module"/> needs. A role that is not a constant where the program gives it (a variable, a parameter
    /// of the program's own method) may be ThreadRole.Router, so the program gets the OpenThread that can be one.
    /// </summary>
    public static EspIdfThread UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return new EspIdfThread(
            Calls(Create) || Calls(AddWithCode) || EspIdfRoles.MayBeRouter(module, [Join, JoinWithCode], Library),
            Calls(JoinWithCode), Calls(AddWithCode));

        bool Calls(string name) => module.Functions.SelectMany(function => function.Blocks)
            .SelectMany(block => block.Instructions).OfType<TirCall>().Any(call => call.Callee.Name == name);
    }

    /// <summary>What <paramref name="target"/>'s copy was made for (<see cref="Mark"/>); <see cref="Whole"/> where nothing says.</summary>
    public static EspIdfThread Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        bool Has(string part) => target.Setting($"{EspIdfBuild.Key}.thread.{part}") is not "false";
        return new EspIdfThread(Has("router"), Has("codes"), Has("adds"));
    }

    /// <summary>
    /// Writes it into <paramref name="target"/>, a copy <see cref="EspIdfBuild.On"/> made for a program that uses
    /// ThreadNetwork: <c>"espIdf.thread": { "router": false, "codes": false, "adds": false }</c>.
    /// </summary>
    public void Mark(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!EspIdfBuild.IsOn(target) || target.Settings[EspIdfBuild.Key] is not JsonObject block)
        {
            throw new ArgumentException($"Target '{target.Name}' is not an ESP-IDF build's copy.", nameof(target));
        }

        // as text, the way a target's settings are read
        block["thread"] = new JsonObject
        {
            ["router"] = Router ? "true" : "false", ["codes"] = Codes ? "true" : "false", ["adds"] = Adds ? "true" : "false",
        };
    }
}
