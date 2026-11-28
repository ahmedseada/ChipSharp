using System.Text.Json;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Runner;

/// <summary>tools/test-map.json, read: the smoke tests, the groups, and each rule's paths and texts.</summary>
internal sealed record TestMap(IReadOnlyList<string> Smoke, IReadOnlyList<string> Groups, IReadOnlyList<TestMapRule> Rules)
{
    public static string File { get; } = Path.Combine(Repository.Root, "tools", "test-map.json");

    public static TestMap Load()
    {
        using var json = JsonDocument.Parse(System.IO.File.ReadAllText(File),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = json.RootElement;
        return new TestMap(Strings(root.GetProperty("smoke")), Strings(root.GetProperty("groups")),
        [
            .. root.GetProperty("rules").EnumerateArray().Select(rule => new TestMapRule(
                Strings(rule.GetProperty("paths")),
                rule.TryGetProperty("tests", out var tests) ? Strings(tests) : [],
                rule.TryGetProperty("full", out var full) && full.GetBoolean(),
                rule.TryGetProperty("users", out var users) && users.GetBoolean())),
        ]);
    }

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(item => item.GetString()!)];
}

internal sealed record TestMapRule(IReadOnlyList<string> Paths, IReadOnlyList<string> Tests, bool Full, bool Users);
