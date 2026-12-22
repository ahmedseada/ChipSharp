using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The role a program can ask for in a Thread or a Zigbee network, read from the translated program: whether its build needs
/// the stack that can be a router (<see cref="EspIdfThread"/>, <see cref="EspIdfZigbee"/>).
/// </summary>
internal static class EspIdfRoles
{
    /// <summary>EndDevice, the highest role of an end device (SleepyEndDevice is 0, Router 2), in ThreadRole and in ZigbeeRole.</summary>
    private const long EndDevice = 1;

    /// <summary>
    /// True when a call in <paramref name="module"/> of one of the runtime's functions <paramref name="joins"/>, which take the
    /// role before the timeout, their last parameter, may give the router's: a constant that is not an end device's, or a value
    /// that is no constant. The methods whose names start with <paramref name="library"/> (ChipSharp.Library's own) pass
    /// theirs on, so what each of their callers gives counts.
    /// </summary>
    public static bool MayBeRouter(TirModule module, IReadOnlyList<string> joins, string library)
    {
        ArgumentNullException.ThrowIfNull(module);
        var calls = module.Functions.SelectMany(function => function.Blocks).SelectMany(block => block.Instructions)
            .OfType<TirCall>().ToList();
        var addressed = module.Functions.SelectMany(function => function.Blocks).SelectMany(block => block.Instructions)
            .OfType<TirFunctionAddress>().Select(address => address.Function).ToHashSet();
        return calls.Where(call => joins.Contains(call.Callee.Name)).Any(call => Router(call.Arguments[^2], []));

        bool Router(TirValue role, HashSet<TirParameter> seen) => role switch
        {
            TirConst constant => constant.IntegerValue is < 0 or > EndDevice,
            TirParameter { Function: var function } parameter
                when function.Name.StartsWith(library, StringComparison.Ordinal) && !addressed.Contains(function) =>
                seen.Add(parameter)
                    && calls.Any(call => call.Callee == function && Router(call.Arguments[parameter.Index], seen)),
            _ => true,
        };
    }
}
