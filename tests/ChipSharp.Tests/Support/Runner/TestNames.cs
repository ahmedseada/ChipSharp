namespace ChipSharp.Tests.Support.Runner;

/// <summary>
/// The group of a test and its name as the runner's lines write it: "group: what it checks", e.g.
/// <c>esp32c5: Each program prints over UART0 what dotnet prints (name: "Square")</c>. A test's group is the folder (and
/// namespace) of tests/ChipSharp.Tests it is in (<c>ChipSharp.Tests.Esp32c5</c> is esp32c5), the few tests at the top of
/// the folder have theirs in <see cref="TopLevel"/>; tools/test-map.json names every group, and a test checks that each
/// test has one of those.
/// </summary>
public static class TestNames
{
    private const string Root = "ChipSharp.Tests.";

    /// <summary>The groups of the test classes at the top of tests/ChipSharp.Tests (namespace ChipSharp.Tests).</summary>
    public static IReadOnlyDictionary<string, string> TopLevel { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ComponentRegistryTests"] = "Components",
        ["SizeParserTests"] = "Targets",
        ["TargetCapabilityTests"] = "Targets",
        ["TargetLoaderTests"] = "Targets",
    };

    /// <summary>
    /// The group of the test class <paramref name="className"/> (its full name, e.g. "ChipSharp.Tests.Avr.AvrRuntimeTests"),
    /// e.g. "Avr"; null when it has none (a class at the top of the tests that <see cref="TopLevel"/> does not name).
    /// </summary>
    public static string? GroupOf(string className)
    {
        if (!className.StartsWith(Root, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = className[Root.Length..];
        var dot = rest.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0)
        {
            return rest[..dot];
        }

        var plus = rest.IndexOf('+', StringComparison.Ordinal);
        return TopLevel.GetValueOrDefault(plus > 0 ? rest[..plus] : rest);
    }

    /// <summary>The group as the names write it: lower case, e.g. "esp32c5"; "(no group)" for a class without one.</summary>
    public static string Label(string className) => GroupOf(className)?.ToLowerInvariant() ?? "(no group)";

    /// <summary>
    /// The test's name in the runner's lines: its group, a colon, the method's name with spaces for its underscores, and a
    /// theory case's values, from xunit's display name (<c>Class.Method(target: "pico")</c> is <c>... ("pico")</c>, without
    /// the parameters' names, so that only the group is followed by a colon: "heap:" keeps the heap group, not a case
    /// of a parameter named heap). A test whose attribute sets a display name of its own has that after the group.
    /// </summary>
    public static string Readable(string className, string methodName, string displayName)
    {
        var prefix = className + "." + methodName;
        string what;
        if (displayName.StartsWith(prefix, StringComparison.Ordinal))
        {
            var arguments = displayName[prefix.Length..].Trim();
            what = methodName.Replace('_', ' ') + (arguments.Length > 0 ? " " + WithoutNames(arguments) : "");
        }
        else
        {
            what = displayName;
        }

        return $"{Label(className)}: {what}";
    }

    /// <summary>
    /// xunit's "(name: value, other: value)" as "(value, value)": a parameter's name and colon taken away where one
    /// starts (after the parenthesis or a comma and a space), outside the values' quotes.
    /// </summary>
    private static string WithoutNames(string arguments)
    {
        var text = new System.Text.StringBuilder(arguments.Length);
        var quote = '\0';
        for (var i = 0; i < arguments.Length; i++)
        {
            var c = arguments[i];
            if (quote != '\0')
            {
                text.Append(c);
                if (c == '\\' && i + 1 < arguments.Length)
                {
                    text.Append(arguments[++i]);
                }
                else if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
            }

            text.Append(c);
            var starts = (c == '(' && text.Length == 1) || (c == ' ' && i > 0 && arguments[i - 1] == ',');
            if (starts)
            {
                var end = i + 1;
                while (end < arguments.Length && (char.IsLetterOrDigit(arguments[end]) || arguments[end] == '_'))
                {
                    end++;
                }

                if (end > i + 1 && end + 1 < arguments.Length && arguments[end] == ':' && arguments[end + 1] == ' ')
                {
                    i = end + 1;
                }
            }
        }

        return text.ToString();
    }
}

/// <summary>
/// The tests a run keeps (<c>CHIPSHARP_FILTER</c>): texts separated by "|", and a test runs when its name (the
/// "group: what it checks" of <see cref="TestNames.Readable"/>, a case's values too) or its class and method
/// (<c>ChipSharp.Tests.Avr.Class.Method</c>) contains one of them, ignoring case. "esp32c5" so keeps the esp32c5 group and
/// every test on the ESP32-C5 elsewhere (a conformance or backend case whose target is esp32c5-devkitc); "il:" keeps the
/// il group only. No texts keep every test.
/// </summary>
public static class TestFilter
{
    /// <summary>The texts of a filter, each trimmed; null for none (every test).</summary>
    public static IReadOnlyList<string>? Parse(string? text)
    {
        var texts = (text ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return texts.Length == 0 ? null : texts;
    }

    /// <summary>Whether a test with these names is kept: every test without texts, else one where a name contains a text.</summary>
    public static bool Keeps(IReadOnlyList<string>? texts, params string[] names) =>
        texts is not { Count: > 0 }
        || texts.Any(text => names.Any(name => name.Contains(text, StringComparison.OrdinalIgnoreCase)));
}
