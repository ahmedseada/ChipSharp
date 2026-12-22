using System.Runtime.CompilerServices;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend;

/// <summary>
/// The text a line ends with in the text ChipSharp.Library makes (StringBuilder.AppendLine, Environment.NewLine, the
/// exceptions' texts), folded into the program as string literals for its target: "\r\n", as .NET's on Windows, unless
/// the target's file says <c>"lineEnd": "lf"</c> (host.json's "linux" part: a PC program built on Linux prints what .NET
/// prints there), then "\n". The library writes each such text as a property of ChipSharp.Library.LineEndText whose
/// getter returns its Windows literal (<c>NewLine => "\r\n"</c>, <c>InnerExceptionStart => "\r\n ---> "</c>); each
/// <c>call LineEndText.get_X()</c> is an <c>ldstr</c> of that literal, its "\r\n" the target's line end, in
/// <see cref="IlMethod.Body"/> (both are 5 bytes and push one string, so no offset moves, and C# concatenates a property
/// as it does a literal), so a target that keeps "\r\n" (Windows' host, every chip) is checked and compiled exactly as
/// when the library had the literals themselves. The whole-program pass and the translation run inside
/// <see cref="Enter"/>, as for catch mode (<see cref="ExceptionFrames"/>); outside it, "\r\n".
/// </summary>
public static class LineEnds
{
    /// <summary>The target file's setting: "crlf" (the default) or "lf".</summary>
    public const string Setting = "lineEnd";

    /// <summary>The library's class of texts with a line end, each a property whose getter is folded.</summary>
    public const string TextsType = "ChipSharp.Library.LineEndText";

    /// <summary>Windows' line end, .NET's there and every chip's.</summary>
    public const string CarriageReturnLineFeed = "\r\n";

    /// <summary>Linux's line end, .NET's there.</summary>
    public const string LineFeed = "\n";

    private static readonly AsyncLocal<string?> Mode = new();

    /// <summary>Each body read, with its two foldings, made when first asked for.</summary>
    private static readonly ConditionalWeakTable<IlMethodBody, Folded> Bodies = new();

    /// <summary>The line end of the program being checked or translated: "\r\n" outside <see cref="Enter"/>.</summary>
    public static string Current => Mode.Value ?? CarriageReturnLineFeed;

    /// <summary>The line end <paramref name="target"/> asks for ("\r\n" for no target); an error for a setting it does not know.</summary>
    public static string For(TargetDescription? target) => target?.Setting(Setting) switch
    {
        null or "crlf" => CarriageReturnLineFeed,
        "lf" => LineFeed,
        var other => throw new ChipSharpException($"Target '{target!.Name}': \"{Setting}\" is '{other}': it must be \"crlf\" " +
            "(lines end with \"\\r\\n\", as .NET's on Windows) or \"lf\" (\"\\n\", as .NET's on Linux)."),
    };

    /// <summary>The line end <paramref name="lineEnd"/> for the methods' bodies, until the scope is disposed.</summary>
    public static Scope Enter(string lineEnd)
    {
        ArgumentNullException.ThrowIfNull(lineEnd);
        var outer = Mode.Value;
        Mode.Value = lineEnd;
        return new Scope(outer);
    }

    /// <summary>The line end before <see cref="Enter"/>, which disposing puts back.</summary>
    public readonly struct Scope(string? outer) : IDisposable
    {
        public void Dispose() => Mode.Value = outer;
    }

    /// <summary>
    /// <paramref name="body"/> with each call of a LineEndText getter an ldstr of its text for <see cref="Current"/>;
    /// itself when it has none.
    /// </summary>
    internal static IlMethodBody? Fold(IlMethodBody? body) =>
        body is null ? null : Bodies.GetValue(body, read => new Folded(read)).For(Current);

    /// <summary>
    /// The Windows text of <c>call ChipSharp.Library.LineEndText::get_X()</c>: the literal its getter returns
    /// (<c>ldstr "..."; ret</c>); null for any other instruction. A getter that is not a literal is an error in the library.
    /// </summary>
    private static string? TextOf(IlInstruction instruction)
    {
        if (instruction is not { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: { HasThis: false } callee } }
            || callee.GenericArguments.Count != 0 || !callee.Name.StartsWith("get_", StringComparison.Ordinal)
            || callee.DeclaringType is not IlNamedType { IsDefinedInThisAssembly: true, FullName: TextsType })
        {
            return null;
        }

        // (a Debug build of the library may put nops around them)
        return callee.Definition?.BodyAsRead?.Instructions.Where(i => i.OpCode != IlOpCode.Nop).ToList() is
            [{ OpCode: IlOpCode.Ldstr, Operand: IlStringOperand { Value: var text } }, { OpCode: IlOpCode.Ret }]
            ? text
            : throw new ChipSharpException($"{TextsType}.{callee.Name[4..]}: a text with a line end must be a property " +
                "that returns a string literal, which ChipSharp folds for the target (LineEnds).");
    }

    /// <summary>A body and its two foldings, each made once; the body itself for both when it calls no LineEndText getter.</summary>
    private sealed class Folded
    {
        private readonly IlMethodBody _body;
        private readonly Dictionary<int, string> _texts = [];
        private readonly Lazy<IlMethodBody> _crlf;
        private readonly Lazy<IlMethodBody> _lf;

        public Folded(IlMethodBody body)
        {
            _body = body;
            for (var i = 0; i < body.Instructions.Count; i++)
            {
                if (TextOf(body.Instructions[i]) is { } text)
                {
                    _texts[i] = text;
                }
            }

            _crlf = new Lazy<IlMethodBody>(() => With(CarriageReturnLineFeed));
            _lf = new Lazy<IlMethodBody>(() => With(LineFeed));
        }

        public IlMethodBody For(string lineEnd) =>
            _texts.Count == 0 ? _body : lineEnd == LineFeed ? _lf.Value : _crlf.Value;

        private IlMethodBody With(string lineEnd)
        {
            var instructions = _body.Instructions
                .Select((instruction, i) => _texts.TryGetValue(i, out var text)
                    ? new IlInstruction(instruction.Offset, IlOpCode.Ldstr,
                        new IlStringOperand(lineEnd == CarriageReturnLineFeed ? text : text.Replace(CarriageReturnLineFeed, lineEnd, StringComparison.Ordinal)),
                        instruction.Size)
                    : instruction)
                .ToList();
            return new IlMethodBody(_body.Method, _body.MaxStack, _body.InitLocals, _body.CodeSize, _body.Locals, instructions,
                _body.ExceptionRegions, _body.Frames);
        }
    }
}
