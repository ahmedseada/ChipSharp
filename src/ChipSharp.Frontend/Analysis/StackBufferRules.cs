using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// Stack buffers without <c>stackalloc</c> (see <see cref="InlineArrays"/>): inline arrays, which a collection expression
/// as a span (<c>Span&lt;byte&gt; data = [1, 2, count];</c>), a <c>params</c> span's arguments and ChipSharp.Hardware's
/// <c>Bytes16</c> are, compile for the native code generators only. In a build for the interpreter (<c>host-vm</c>, or
/// <c>--engine interpreter</c>: <see cref="ExceptionFrames.Compiles"/> says which builds are native), which keeps the C#
/// it had, each place in the program's own methods that has one is a problem that says so: a local or a parameter
/// (or return value) whose type is an inline array or holds one, and each call of Roslyn's helpers that view one (an
/// element, a span of it), which a field of one is reached through. Checked without a target, a program may use them.
/// The whole-program pass applies it.
/// </summary>
internal static class StackBufferRules
{
    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that has an inline array, in a build
    /// for the interpreter (<paramref name="engine"/>, or the target's own). True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        if (target is null || ExceptionFrames.Compiles(target, engine))
        {
            return false;
        }

        var unsupported = Unsupported.StackBuffersInterpreted(target.Name);
        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var assembly = method.Assembly;
            if (InlineArrays.Holds(method.ReturnType, assembly))
            {
                problems.Add(Problem.InSignature(method, "return type", method.ReturnType, unsupported));
                found = true;
            }

            foreach (var parameter in method.Parameters.Where(parameter => InlineArrays.Holds(parameter.Type, assembly)))
            {
                problems.Add(Problem.InSignature(method, $"parameter '{parameter.Name}'", parameter.Type, unsupported));
                found = true;
            }

            if (method.Body is not { } body)
            {
                continue;
            }

            // the params span of a format (Console.WriteLine("{0} {1} {2} {3}", ...)) is printed text's, which the
            // interpreter has had: C# keeps its values in an InlineArray local too
            var printed = PrintedText.Of(method);
            foreach (var local in body.Locals.Where(local => InlineArrays.Holds(local.Type, assembly)
                && !printed.InlineArrayLocals.Contains(local.Index)))
            {
                problems.Add(Problem.InLocal(method, local, unsupported));
                found = true;
            }

            foreach (var instruction in body.Instructions)
            {
                if (instruction is { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: var callee } }
                    && InlineArrays.Helper(callee) is not null && !printed.Owns(instruction))
                {
                    problems.Add(Problem.At(method, instruction, unsupported));
                    found = true;
                }
            }
        }

        return found;
    }
}
