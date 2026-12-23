using System.Reflection;
using System.Text.RegularExpressions;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;

namespace RenodeDiff;

/// <summary>
/// The GPIO connections of a Renode platform (its .repl files, the <c>using</c> chain included), wired between the
/// ported models as Renode's platform loader wires them: entries in the order they are first declared (a later
/// declaration of the same name adds to the first), each entry's connection lines in order, each line's targets in
/// order; a destination input that several sources reach gets a CombinedInput, its inputs in that same order (read
/// from Renode 1.17.1 itself: the endpoints of the Blue Pill's TIM1 update line, USART1's DMA request and TIM4's
/// channel 3 are combiners, at the inputs this order gives). Only the connections are read here; the models and their
/// properties are the runner's (TraceRun.cs). A connection to a model the runner does not make (the NVIC, its combined
/// inputs, the CPU) is left out: nothing it does reaches a model.
/// </summary>
internal static partial class Platform
{
    /// <summary>One connection: the source model and its line (a property's name, a number, or null for the default), the target and its input.</summary>
    public sealed record Connection(string Source, string? Line, int? Number, string Target, int? Local, int Input);

    /// <summary>The connections of <paramref name="file"/>, read from its <c>using</c> files first.</summary>
    public static List<Connection> Read(string file, string renodeFolder)
    {
        var entries = new List<(string Name, List<string> Lines)>();
        Load(file, renodeFolder, entries);
        var result = new List<Connection>();
        foreach (var (name, lines) in entries)
        {
            foreach (var line in lines)
            {
                result.AddRange(Parse(name, line));
            }
        }

        return result;
    }

    /// <summary>
    /// Connects the models of <paramref name="models"/> as <paramref name="connections"/> say, adding a CombinedInput
    /// where several sources reach one input (returned, by its target and input, for the steps to name).
    /// </summary>
    public static void Wire(IReadOnlyList<Connection> connections, IReadOnlyDictionary<string, object> models)
    {
        var present = connections.Where(c => models.ContainsKey(c.Source) && models.ContainsKey(c.Target)).ToList();
        var groups = present.GroupBy(c => (c.Target, c.Local, c.Input)).ToDictionary(g => g.Key, g => g.ToList());
        var combiners = new Dictionary<(string, int?, int), CombinedInput>();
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
    }

    private static IGPIO SourceLine(object model, Connection c)
    {
        if (c.Number is int number)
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
        local is int l ? ((ILocalGPIOReceiver)model).GetLocalReceiver(l) : (IGPIOReceiver)model;

    private static void Load(string file, string renodeFolder, List<(string Name, List<string> Lines)> entries)
    {
        List<string>? current = null;
        var inString = false;
        var depth = 0;
        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw;
            if (inString)
            {
                inString = !line.Contains("'''", StringComparison.Ordinal);
                continue;
            }

            if (line.Split("'''").Length == 2)
            {
                inString = true;
                continue;
            }

            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0 && !line.Contains("@http", StringComparison.Ordinal))
            {
                line = line[..comment];
            }

            if (line.TrimStart().StartsWith("using ", StringComparison.Ordinal))
            {
                var path = line.Trim()[6..].Trim().Trim('"');
                var resolved = path.StartsWith("./", StringComparison.Ordinal)
                    ? Path.Combine(Path.GetDirectoryName(file)!, path[2..])
                    : Path.Combine(renodeFolder, path);
                Load(resolved, renodeFolder, entries);
                continue;
            }

            depth += line.Count(ch => ch == '{') - line.Count(ch => ch == '}');
            if (depth > 0 || line.Trim() == "}")
            {
                continue;
            }

            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && EntryHeader().Match(line) is { Success: true } header)
            {
                var name = header.Groups[1].Value;
                var existing = entries.FindIndex(e => e.Name == name);
                if (existing < 0)
                {
                    entries.Add((name, []));
                    existing = entries.Count - 1;
                }

                current = entries[existing].Lines;
                continue;
            }

            if (current is not null && line.Contains("->", StringComparison.Ordinal))
            {
                current.Add(line.Trim());
            }
        }
    }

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
        else if (left.StartsWith('['))
        {
            foreach (var item in List(left))
            {
                sources.Add(int.TryParse(item, out var n) ? (null, n) : (item, null));
            }
        }
        else
        {
            sources.Add(int.TryParse(left, out var n) ? (null, n) : (left, null));
        }

        foreach (var target in right.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var at = target.IndexOf('@');
            var who = target[..at];
            int? local = null;
            if (who.Contains('#'))
            {
                local = int.Parse(who[(who.IndexOf('#') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                who = who[..who.IndexOf('#')];
            }

            var inputs = target[(at + 1)..].StartsWith('[') ? List(target[(at + 1)..]).Select(int.Parse).ToList() : [int.Parse(target[(at + 1)..])];
            if (inputs.Count != sources.Count)
            {
                throw new InvalidDataException($"{entry}: {line}: {sources.Count} sources, {inputs.Count} inputs");
            }

            for (var i = 0; i < sources.Count; i++)
            {
                yield return new Connection(entry, sources[i].Line, sources[i].Number, who.Trim(), local, inputs[i]);
            }
        }
    }

    // [a, b-c, d] -> a, b, ..., c, d
    private static IEnumerable<string> List(string text)
    {
        foreach (var item in text.Trim().TrimStart('[').TrimEnd(']').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = item.IndexOf('-');
            if (dash > 0 && int.TryParse(item[..dash], out var from) && int.TryParse(item[(dash + 1)..], out var to))
            {
                for (var n = from; n <= to; n++)
                {
                    yield return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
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
