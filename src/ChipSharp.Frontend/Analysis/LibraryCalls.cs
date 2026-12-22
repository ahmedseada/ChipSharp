namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The library methods a program can call, as a message lists them after a call to one that is not there: a few short
/// lines by type (<see cref="Summary"/>), or every method with its parameters (<see cref="Details"/>). Both come from
/// <see cref="KnownExternals"/> and the library substitutes (<see cref="LibrarySubstitutes.Members"/>), so a method
/// added there shows up here.
/// </summary>
internal static class LibraryCalls
{
    /// <summary>The most names a line of <see cref="Summary"/> lists for one type; <see cref="Details"/> has every one.</summary>
    private const int MostNames = 20;

    /// <summary>
    /// Every library method a program can call: the .NET ones first (with the members of spans ChipSharp compiles
    /// itself, <see cref="Spans.Members"/>), then ChipSharp's own.
    /// </summary>
    private static readonly string[] Known =
    [
        .. KnownExternals.All.Select(function => function.LibraryMethod).Concat(ArrayMethods.Members)
            .Concat(LibrarySubstitutes.Members).Concat(Spans.Members).Concat(StringMethods.Members)
            .OrderBy(method => method.StartsWith("ChipSharp.", StringComparison.Ordinal)),
    ];

    /// <summary>
    /// The library methods by type, the .NET ones with their names and ChipSharp's own by type only:
    /// <code>
    /// ChipSharp can call these library methods (--details lists each one with its parameters):
    ///   Console.Write and Console.WriteLine of (nothing), text, int, uint, long, ulong, bool, float, double
    ///   Math and MathF: Abs, Min, Max, Sqrt
    ///   TimeSpan: FromTicks, FromDays, ..., Equals, its constructors, properties and operators
    ///   ChipSharp.Hardware: Pin, Timing, Registers, I2c, Spi (see the README)
    /// </code>
    /// </summary>
    public static string Summary { get; } = Summarize(Known);

    /// <summary>
    /// Every library method with its parameters, one line per type:
    /// <code>
    /// ChipSharp can call these library methods:
    ///   System.Console: Write(string), Write(int), ..., WriteLine(), WriteLine(string), ...
    /// </code>
    /// </summary>
    public static string Details { get; } = List(Known);

    /// <summary>
    /// The lines of <see cref="Summary"/> for <paramref name="methods"/>, e.g. "System.Console.WriteLine(int)".
    /// </summary>
    internal static string Summarize(IEnumerable<string> methods)
    {
        var lines = new List<string>
        {
            "ChipSharp can call these library methods (--details lists each one with its parameters):",
        };
        foreach (var space in methods.Select(Parse).GroupBy(method => method.Namespace))
        {
            if (space.Key.StartsWith("ChipSharp", StringComparison.Ordinal))
            {
                // ChipSharp's own libraries: the README shows how to use them
                var types = string.Join(", ", space.Select(method => method.Type).Distinct());
                lines.Add($"  {space.Key}: {types} (see the README)");
                continue;
            }

            // types with the same methods share a line: "Math and MathF: Abs, Min, Max, Sqrt"; a type whose methods are
            // overloads of the same parameters lists those: "Console.Write and Console.WriteLine of (nothing), text, ..."
            var sameNames = space.GroupBy(method => method.Type).GroupBy(type => Names(type));
            foreach (var same in sameNames)
            {
                var types = And([.. same.Select(type => type.Key)]);
                if (same.Count() == 1 && SharedParameters([.. same.First()]) is var (names, parameters, alone))
                {
                    lines.Add($"  {And([.. names.Select(name => $"{types}.{name}")])} of {string.Join(", ", parameters)}");
                    if (alone.Count > 0)
                    {
                        lines.Add($"  {And([.. alone.Select(name => $"{types}.{name}")])}");
                    }
                }
                else
                {
                    lines.Add($"  {types}: {same.Key}");
                }
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// The lines of <see cref="Details"/> for <paramref name="methods"/>; a property (written without parentheses) by
    /// its name alone.
    /// </summary>
    internal static string List(IEnumerable<string> methods) => string.Join("\n",
        [
            "ChipSharp can call these library methods:",
            .. methods.Select(Parse).GroupBy(method => method.FullType).Select(type =>
                $"  {type.Key}: {string.Join(", ", type.Select(method =>
                    method.IsProperty ? method.Name : $"{method.Name}({method.Parameters})"))}"),
        ]);

    /// <summary>
    /// For the methods of one type that are overloads of the same parameters (Console.Write and Console.WriteLine,
    /// where WriteLine also takes nothing), their names and those parameters as <see cref="Parameters"/> writes them,
    /// those of the name with the most overloads, and apart from them the names that take nothing at all, its
    /// properties last (Console.Read, Console.ReadLine and Console.KeyAvailable); null when the methods take different
    /// parameters (Math), the type has constructors or operators, or properties beside methods that all take nothing.
    /// </summary>
    private static (List<string> Names, List<string> Parameters, List<string> Alone)? SharedParameters(List<Method> methods)
    {
        if (methods.Any(method => IsConstructor(method) || IsOperator(method)))
        {
            return null;
        }

        // a property takes nothing: it goes apart, with the methods that take nothing
        var properties = methods.Where(method => method.IsProperty).Select(method => method.Name).Distinct().ToList();
        var byName = methods.Where(method => !method.IsProperty).GroupBy(method => method.Name).ToList();
        if (byName.Count == 0)
        {
            return null;
        }

        var widest = byName.MaxBy(overloads => overloads.Count())!.ToList();
        List<string> alone = widest.Any(method => method.Parameters.Length > 0)
            ? [.. byName.Where(overloads => overloads.All(method => method.Parameters.Length == 0)).Select(o => o.Key), .. properties]
            : [];
        if (properties.Count > 0 && alone.Count == 0)
        {
            return null;
        }

        var shared = byName.Where(overloads => !alone.Contains(overloads.Key)).ToList();
        return shared.All(overloads => overloads.All(method => widest.Any(other => other.Parameters == method.Parameters)))
            ? ([.. shared.Select(overloads => overloads.Key)], [.. widest.Select(Parameters)], alone)
            : null;
    }

    /// <summary>"int", "text" for a string, "(nothing)" for no parameters, "(int, bool)" for several.</summary>
    private static string Parameters(Method method) => method.Parameters switch
    {
        "" => "(nothing)",
        "string" => "text",
        var parameters when parameters.Contains(',', StringComparison.Ordinal) => $"({parameters})",
        var parameters => parameters,
    };

    private static bool IsConstructor(Method method) => method.Name.StartsWith("new ", StringComparison.Ordinal);

    private static bool IsOperator(Method method) => method.Name.StartsWith("operator ", StringComparison.Ordinal);

    /// <summary>
    /// The names of a type's methods, each once, and its constructors, properties (and fields) and operators in a few
    /// words: "FromSeconds, Add, its constructors, properties and operators".
    /// </summary>
    private static string Names(IEnumerable<Method> methods)
    {
        var list = methods.ToList();
        var kinds = new List<string>();
        if (list.Any(IsConstructor))
        {
            kinds.Add("constructors");
        }

        if (list.Any(method => method.IsProperty))
        {
            kinds.Add("properties");
        }

        if (list.Any(IsOperator))
        {
            kinds.Add("operators");
        }

        var names = list.Where(method => !IsConstructor(method) && !method.IsProperty && !IsOperator(method))
            .Select(method => method.Name).Distinct().ToList();
        if (names.Count > MostNames)
        {
            // a type of many methods (BinaryPrimitives): the first ones, and how many there are
            names = [.. names.Take(MostNames), $"... ({names.Count} in all)"];
        }

        return string.Join(", ", kinds.Count == 0 ? names : names.Append($"its {And(kinds)}"));
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    private static string And(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    /// <summary>
    /// "System.Console.WriteLine(int)" as its namespace, type, name and parameters; also a property without parentheses
    /// ("System.TimeSpan.Ticks") and an operator ("System.TimeSpan.operator &lt;(System.TimeSpan, System.TimeSpan)").
    /// </summary>
    private static Method Parse(string method)
    {
        var open = method.IndexOf('(', StringComparison.Ordinal);
        var qualified = open < 0 ? method : method[..open];
        var parameters = open < 0 ? "" : method[(open + 1)..].TrimEnd(')');
        var dot = qualified.IndexOf(".operator ", StringComparison.Ordinal) is >= 0 and var op ? op : LastDot(qualified);
        var fullType = dot < 0 ? "" : qualified[..dot];
        var name = qualified[(dot + 1)..];
        var typeDot = LastDot(fullType);
        return new Method(typeDot < 0 ? "" : fullType[..typeDot], fullType[(typeDot + 1)..], fullType, name, parameters,
            IsProperty: open < 0);
    }

    /// <summary>The last '.' of <paramref name="name"/> outside a generic's type arguments, or -1.</summary>
    private static int LastDot(string name)
    {
        var depth = 0;
        for (var i = name.Length - 1; i >= 0; i--)
        {
            switch (name[i])
            {
                case '>':
                    depth++;
                    break;
                case '<':
                    depth--;
                    break;
                case '.' when depth == 0:
                    return i;
            }
        }

        return -1;
    }

    private sealed record Method(string Namespace, string Type, string FullType, string Name, string Parameters,
        bool IsProperty);
}
