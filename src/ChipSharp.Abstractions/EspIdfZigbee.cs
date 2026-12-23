using System.Text.Json.Nodes;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which of Espressif's two Zigbee stacks an ESP-IDF build of a program that uses Zigbee has (<see cref="EspIdfBuild.Zigbee"/>):
/// the bigger one only for a program that can ask for a router. The build finds it in the translated program
/// (<see cref="UsedBy"/>) and writes it into the target's copy (<see cref="Mark"/>), where the toolchain and the runtime read
/// it (<see cref="Of"/>).
/// </summary>
/// <param name="Router">
/// The stack that can carry other devices' messages (the library's libesp-zigbee-core.zczr), which ZigbeeRole.Router needs;
/// false for the smaller one of end devices (libesp-zigbee-core.zed).
/// </param>
public sealed record EspIdfZigbee(bool Router)
{
    private const string Join = "ChipSharp.Runtime.ZigbeeJoin";
    private const string JoinWithCode = "ChipSharp.Runtime.ZigbeeJoinWithCode";

    /// <summary>What the library's Zigbee starts its functions' names with: the C# methods that pass a role on.</summary>
    private const string Library = "ChipSharp.Library.Zigbee.";

    /// <summary>
    /// What <paramref name="module"/> needs. A role that is not a constant where the program gives it (a variable, a parameter
    /// of the program's own method) may be ZigbeeRole.Router, so the program gets the stack that can be one.
    /// </summary>
    public static EspIdfZigbee UsedBy(TirModule module) => new(EspIdfRoles.MayBeRouter(module, [Join, JoinWithCode], Library));

    /// <summary>
    /// What <paramref name="target"/>'s copy was made for (<see cref="Mark"/>); the bigger stack where nothing says.
    /// </summary>
    public static EspIdfZigbee Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new EspIdfZigbee(target.Setting($"{EspIdfBuild.Key}.zigbee.router") is not "false");
    }

    /// <summary>
    /// Writes it into <paramref name="target"/>, a copy <see cref="EspIdfBuild.On"/> made for a program that uses Zigbee:
    /// <c>"espIdf.zigbee": { "router": false }</c>.
    /// </summary>
    public void Mark(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!EspIdfBuild.IsOn(target) || target.Settings[EspIdfBuild.Key] is not JsonObject block)
        {
            throw new ArgumentException($"Target '{target.Name}' is not an ESP-IDF build's copy.", nameof(target));
        }

        // as text, the way a target's settings are read
        block["zigbee"] = new JsonObject { ["router"] = Router ? "true" : "false" };
    }
}
