using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// The GPIO connections of an STM32 platform, given in Renode's platform syntax (the connection lines of a .repl file:
/// <c>name:</c> entries, each with lines such as <c>-> nvic@37</c>, <c>DMARequest -> dma1@4 | dma1@5</c>,
/// <c>[0-4] -> nvic@[6-10]</c>, <c>0 -> gpioPortA#08@01</c>), wired between a chip's models as Renode's platform
/// loader wires them: the entries in the order they are first declared (a later declaration of the same name adds its
/// lines to the first's), each entry's lines in order, each line's targets in order; an input that several sources reach
/// gets a CombinedInput, its inputs in that same order (read from Renode 1.17.1 itself by W6 and W7: the Blue Pill's
/// TIM1 update line, USART1's DMA request and TIM4's channel 3 reach combiners at the inputs this order gives;
/// tools/chipsim-diff/renode/cs/Platform.cs, whose reading of the syntax this is). A line's source is the model's
/// property of that name, its numbered output (<see cref="INumberedGPIOOutput"/>) for a number, or its default
/// interrupt (the property marked <see cref="DefaultInterruptAttribute"/>, or its only GPIO) when it names none; its
/// target is the model's input, or its local receiver (<c>name#local@input</c>, <see cref="ILocalGPIOReceiver"/>). A
/// connection to a model the chip does not have (the CPU, which reads the NVIC's IRQ line itself) is left out.
/// ChipSharp's own code.
/// </summary>
public static partial class Stm32Wiring
{
    /// <summary>One connection: the source model and its line (a property's name, a number, or null for the default), the target and its input.</summary>
    public sealed record Connection(string Source, string? Line, int? Number, string Target, int? Local, int Input);

    /// <summary>The connections of <paramref name="platform"/>'s lines, in the order Renode makes them.</summary>
    public static IReadOnlyList<Connection> Read(string platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        var entries = new List<(string Name, List<string> Lines)>();
        List<string>? current = null;
        foreach (var raw in platform.ReplaceLineEndings("\n").Split('\n'))
        {
            var comment = raw.IndexOf("//", StringComparison.Ordinal);
            var line = comment >= 0 ? raw[..comment] : raw;
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && EntryHeader().Match(line) is { Success: true } header)
            {
                var name = header.Groups[1].Value;
                var index = entries.FindIndex(e => e.Name == name);
                if (index < 0)
                {
                    entries.Add((name, []));
                    index = entries.Count - 1;
                }

                current = entries[index].Lines;
                continue;
            }

            if (current is not null && line.Contains("->", StringComparison.Ordinal))
            {
                current.Add(line.Trim());
            }
        }

        return [.. entries.SelectMany(entry => entry.Lines.SelectMany(line => Parse(entry.Name, line)))];
    }

    /// <summary>
    /// Connects the models of <paramref name="models"/> as <paramref name="connections"/> say, adding a CombinedInput where
    /// several sources reach one input; returns those, by the target, its local receiver and its input.
    /// </summary>
    public static IReadOnlyDictionary<(string Target, int? Local, int Input), CombinedInput> Wire(
        IReadOnlyList<Connection> connections, IReadOnlyDictionary<string, object> models)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(models);
        var present = connections.Where(c => models.ContainsKey(c.Source) && models.ContainsKey(c.Target)).ToList();
        var groups = present.GroupBy(c => (c.Target, c.Local, c.Input)).ToDictionary(g => g.Key, g => g.ToList());
        var combiners = new Dictionary<(string Target, int? Local, int Input), CombinedInput>();
        foreach (var c in present)
        {
            var key = (c.Target, c.Local, c.Input);
            var sources = groups[key];
            var gpio = SourceLine(models[c.Source], c);
            if (sources.Count == 1)
            {
                gpio.Connect(Receiver(models[c.Target], c.Local), c.Input);
                continue;
            }

            if (!combiners.TryGetValue(key, out var combiner))
            {
                combiner = combiners[key] = new CombinedInput(sources.Count);
                combiner.OutputLine.Connect(Receiver(models[c.Target], c.Local), c.Input);
            }

            gpio.Connect(combiner, sources.IndexOf(c));
        }

        return combiners;
    }

    private static IGPIO SourceLine(object model, Connection c)
    {
        if (c.Number is { } number)
        {
            return ((INumberedGPIOOutput)model).Connections[number];
        }

        var properties = model.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => typeof(IGPIO).IsAssignableFrom(p.PropertyType)).ToList();
        var property = c.Line is { } name
            ? properties.Single(p => p.Name == name)
            : properties.SingleOrDefault(p => p.GetCustomAttribute<DefaultInterruptAttribute>() is not null) ?? properties.Single();
        return (IGPIO)property.GetValue(model)!;
    }

    private static IGPIOReceiver Receiver(object model, int? local) =>
        local is { } l ? ((ILocalGPIOReceiver)model).GetLocalReceiver(l) : (IGPIOReceiver)model;

    // a connection line: [source] -> target@input | target#local@input | target@[a-b] ...
    private static IEnumerable<Connection> Parse(string entry, string line)
    {
        var arrow = line.IndexOf("->", StringComparison.Ordinal);
        var left = line[..arrow].Trim();
        var right = line[(arrow + 2)..].Trim();
        var sources = new List<(string? Line, int? Number)>();
        if (left.Length == 0)
        {
            sources.Add((null, null));
        }
        else
        {
            foreach (var item in left.StartsWith('[') ? List(left) : [left])
            {
                sources.Add(int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (null, n) : (item, null));
            }
        }

        foreach (var target in right.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var at = target.IndexOf('@', StringComparison.Ordinal);
            var who = target[..at].Trim();
            int? local = null;
            var hash = who.IndexOf('#', StringComparison.Ordinal);
            if (hash >= 0)
            {
                local = int.Parse(who[(hash + 1)..], CultureInfo.InvariantCulture);
                who = who[..hash];
            }

            var inputs = target[(at + 1)..].StartsWith('[')
                ? List(target[(at + 1)..]).Select(i => int.Parse(i, CultureInfo.InvariantCulture)).ToList()
                : [int.Parse(target[(at + 1)..], CultureInfo.InvariantCulture)];
            if (inputs.Count != sources.Count)
            {
                throw new InvalidOperationException($"{entry}: {line}: {sources.Count} sources, {inputs.Count} inputs");
            }

            for (var i = 0; i < sources.Count; i++)
            {
                yield return new Connection(entry, sources[i].Line, sources[i].Number, who, local, inputs[i]);
            }
        }
    }

    // [a, b-c, d] -> a, b, ..., c, d
    private static IEnumerable<string> List(string text)
    {
        foreach (var item in text.Trim().TrimStart('[').TrimEnd(']').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = item.IndexOf('-', StringComparison.Ordinal);
            if (dash > 0 && int.TryParse(item[..dash], CultureInfo.InvariantCulture, out var from)
                && int.TryParse(item[(dash + 1)..], CultureInfo.InvariantCulture, out var to))
            {
                for (var n = from; n <= to; n++)
                {
                    yield return n.ToString(CultureInfo.InvariantCulture);
                }
            }
            else
            {
                yield return item;
            }
        }
    }

    [GeneratedRegex(@"^(\w+):")]
    private static partial Regex EntryHeader();
}
