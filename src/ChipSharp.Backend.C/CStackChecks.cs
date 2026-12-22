using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.C;

/// <summary>
/// The stack checks of a target whose capability "stackCheck" is true (the STM8's and the PDK14's): a chip has no
/// operating system to stop a program whose stack runs into its variables, so the functions through which the stack
/// can grow without end check it themselves, as the llvm code generator's do (its LlvmStackChecks): every function that
/// can call itself again (<see cref="CCallGraph.Recursive"/>), and on a compiler that keeps every frame on the stack every
/// function whose slots, parameters and large copies (<see cref="CCopies.StackBytes"/>) take <see cref="LargeFrame"/> bytes
/// or more, or all that the limit leaves above the variables (<see cref="IsLarge"/>), which could pass it at once;
/// the others go as deep as the program's code, which the margin is for. When one starts, it compares where its frame
/// is, the address of a byte of it (portable C, which SDCC makes 4 instructions of on the STM8, 5 on the PDK14), with
/// <see cref="LimitMacro"/>, the end of the stack's room less a margin, less what one more call of it takes
/// (<see cref="FrameBytes"/>), and past it calls <see cref="OverflowSymbol"/> (the runtime's: "Stack overflow.", as .NET
/// says it, then the failure stop).
/// <para>
/// A large frame could be over the variables altogether, or past the end of RAM: the call that stops the program would
/// write there, and an interrupt. So a function with one is two (<see cref="Check.BeforeFrame"/>), as in the llvm code
/// generator: one under its own symbol, with no frame to speak of, which checks, and the one with the frame,
/// <see cref="FrameSuffix"/>, which it then calls, a large struct it takes by value passed on by its address. One that
/// passes such a struct straight on to another call stays one function (SDCC 4.6 passes a struct at an address wrong, see
/// <see cref="CCopies.Forwarded"/>), and one with a parameter so far behind such a struct that SDCC does not reach it from
/// a small frame (<see cref="ReachesParameters"/>); it checks before it clears its large slots.
/// </para>
/// </summary>
/// <remarks>
/// The limit comes from the target file: the region of the variables and the stack ("link.data", RAM by default), the
/// room the variables must leave for the stack ("link.stack"), which the toolchain sdcc checks at link time, and which
/// way it grows ("c.stack"). Growing up (the PDK14: from the variables to the end of RAM), the stack's room ends at the
/// end of RAM, less the margin. Growing down (the STM8: from the end of RAM toward the variables at its start), it ends
/// where the variables do, which only the link knows: the program's own variables, which the file has, and as much again
/// as the margin for the runtime's, and the margin. The margin is a quarter of "link.stack" (at least 4 bytes, at most
/// 1 KB): what the stack may still need after a check passes, for the calls of functions that do not check, an
/// interrupt, the call that stops the program.
/// </remarks>
internal static class CStackChecks
{
    /// <summary>The target capability that asks for the checks.</summary>
    public const string Capability = "stackCheck";

    /// <summary><c>void chipsharp_stack_overflow(void)</c>, the runtime's: says so and stops; it does not return.</summary>
    public const string OverflowSymbol = "chipsharp_stack_overflow";

    /// <summary>The macro of the limit, an address: the file defines it from the target.</summary>
    public const string LimitMacro = "CS_STACK_LIMIT";

    /// <summary>
    /// The bytes of slots, parameters and large copies from which a function checks the stack, recursive or not, where the
    /// limit leaves more than that above the variables.
    /// </summary>
    public const long LargeFrame = 256;

    /// <summary>The name of the byte whose address a checking function compares.</summary>
    public const string FrameName = "cs_frame";

    /// <summary>What follows a function's symbol in that of the part with its frame (<see cref="Check.BeforeFrame"/>).</summary>
    public const string FrameSuffix = "_frame";

    /// <summary>
    /// The functions of <paramref name="module"/> that check the stack, each with its check, and the limit they check
    /// against, or none when <paramref name="target"/> does not ask for checks. <paramref name="copies"/> has every
    /// function that is written.
    /// </summary>
    public static (Dictionary<TirFunction, Check> Checks, Limit? Limit) Find(TirModule module, TargetDescription target,
        CReachable reachable, CTypes types, CSettings settings, IReadOnlyDictionary<TirFunction, CCopies> copies)
    {
        if (!target.HasCapability(Capability))
        {
            return ([], null);
        }

        var variables = module.Globals.Where(global => reachable.Globals.Contains(global) && !global.IsConstant)
            .Sum(global => global.ObjectType is null ? types.Layout.SizeOf(global.Type) : 0);
        var limit = LimitOf(target, settings, (ulong)variables);
        var recursive = CCallGraph.Recursive(module);
        var framesOnStack = settings.Reentrant is null;
        var checks = new Dictionary<TirFunction, Check>();
        foreach (var function in module.Functions.Where(copies.ContainsKey))
        {
            var parameters = function.Parameters.Sum(parameter => types.Layout.SizeOf(parameter.Type));
            var isLarge = framesOnStack && IsLarge(function.Slots.Sum(slot => types.Layout.SizeOf(slot.Type)) + parameters
                + copies[function].StackBytes(pushesArguments: true), limit, recursive.Contains(function));
            if (isLarge || recursive.Contains(function))
            {
                checks[function] = new Check(limit, FrameBytes(function, types, copies[function], limit.Up, framesOnStack),
                    BeforeFrame: isLarge && !PassesOn(function, copies[function])
                        && ReachesParameters(function, types, copies[function], settings.LargeFrame));
            }
        }

        return (checks, limit);
    }

    /// <summary>
    /// Whether a frame of <paramref name="bytes"/> is large: <see cref="LargeFrame"/>, or on a chip with little RAM the two
    /// margins the limit leaves above the variables (128 bytes on the STM8S103), which a function that does not check could
    /// take whole. One that checks as it can call itself has a large frame from one margin: its frame, there when it checks,
    /// may be past the limit by all of its bytes, and the call that stops the program needs the other.
    /// </summary>
    private static bool IsLarge(long bytes, Limit limit, bool isRecursive) =>
        bytes >= Math.Min(LargeFrame, (long)limit.Margin * (isRecursive ? 1 : 2));

    /// <summary>Whether <paramref name="function"/> passes a large struct it takes by value to a call as it is.</summary>
    private static bool PassesOn(TirFunction function, CCopies copies) => copies.Liveness.Live
        .Any(instruction => instruction is TirCall or TirCallIndirect
            && instruction.Operands.Any(operand => copies.IsLarge(operand.Type) && function.Parameters.Contains(operand)));

    /// <summary>
    /// Whether the part of <paramref name="function"/> that checks could pass its parameters on: SDCC's STM8 port, which
    /// reaches <paramref name="reach"/> bytes from the stack pointer (<see cref="CSettings.LargeFrame"/>), stops with an
    /// internal error on a parameter past them in a function with a small frame ("Extended stack access, but y not
    /// prepared for extended stack access"). The stack pointer moves as the arguments are pushed; a large struct is passed
    /// by its address, which is worked out, at any distance.
    /// </summary>
    private static bool ReachesParameters(TirFunction function, CTypes types, CCopies copies, int? reach)
    {
        var passed = function.Parameters.Sum(parameter => copies.IsLarge(parameter.Type)
            ? types.Layout.PointerSize
            : types.Layout.SizeOf(parameter.Type));
        var end = CheckingFrame + passed;
        foreach (var parameter in function.Parameters)
        {
            end += types.Layout.SizeOf(parameter.Type);
            if (end > reach && !copies.IsLarge(parameter.Type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The bytes between the stack pointer and the parameters in the part of a function that checks: the byte, the return
    /// address, and what comes in registers (an address or an int, a byte), with some to spare.
    /// </summary>
    private const long CheckingFrame = 8;

    /// <summary>
    /// A function's check: it stops the program when the byte whose address it takes is past <paramref name="Limit"/>
    /// less <paramref name="Bytes"/>; in a function of its own when <paramref name="BeforeFrame"/>.
    /// </summary>
    internal sealed record Check(Limit Limit, long Bytes, bool BeforeFrame)
    {
        /// <summary>Its lines, after the slots: the byte, <paramref name="frame"/>, and the call that stops the program.</summary>
        public IEnumerable<string> Lines(string frame)
        {
            var bytes = Bytes.ToString(CultureInfo.InvariantCulture);
            var bound = Limit.Up ? $"{LimitMacro} - {bytes}u" : $"{LimitMacro} + {bytes}u";
            yield return $"uint8_t {frame};";
            yield return $"if ((uintptr_t)&{frame} {(Limit.Up ? ">" : "<")} {bound})";
            yield return $"    {OverflowSymbol}();";
        }
    }

    /// <summary>
    /// What one more call of <paramref name="function"/> takes of the stack: its arguments (two bytes each byte where the
    /// stack grows up: SDCC's PDK14 pushes A and the flags), the return address, its slots, the byte the check reads, its
    /// large copies, and what the compiler keeps of the other values it computes there, a byte for each byte of them up to
    /// <see cref="Temporaries"/> (most stay in registers; the margin takes the rest). Where every call's arguments go on the
    /// stack (<paramref name="pushesArguments"/>), those of the calls it makes are among its large copies, and a large
    /// struct of its own is not counted again: it is there already when the function checks.
    /// </summary>
    public static long FrameBytes(TirFunction function, CTypes types, CCopies copies, bool up, bool pushesArguments)
    {
        var arguments = function.Parameters.Where(parameter => !pushesArguments || !copies.IsLarge(parameter.Type))
            .Sum(parameter => types.Layout.SizeOf(parameter.Type)) * (up ? 2 : 1);
        var values = copies.Liveness.Live.Where(instruction => instruction.HasResult && instruction is not TirConst
            && !copies.IsLarge(instruction.Type)).Sum(instruction => types.Layout.SizeOf(instruction.Type));
        return arguments + 2 + function.Slots.Sum(slot => types.Layout.SizeOf(slot.Type)) + 1
            + copies.StackBytes(pushesArguments) + Math.Min(values, Temporaries);
    }

    /// <summary>The most bytes of a frame's values below <see cref="CCopies.Large"/> that <see cref="FrameBytes"/> counts.</summary>
    private const long Temporaries = 8;

    /// <summary>Where the stack's room ends, less the margin, and which way it grows.</summary>
    internal sealed record Limit(ulong Address, bool Up, ulong Margin)
    {
        /// <summary>The definition of <see cref="LimitMacro"/>: <c>#define CS_STACK_LIMIT 0x0340u</c>.</summary>
        public string Definition =>
            $"#define {LimitMacro} 0x{Address.ToString("X4", CultureInfo.InvariantCulture)}u";
    }

    /// <summary>
    /// The limit: growing down, the start of the region, the program's <paramref name="variables"/> bytes, the runtime's
    /// (a margin's worth) and the margin; growing up, the end of the region less the margin (see the remarks).
    /// </summary>
    private static Limit LimitOf(TargetDescription target, CSettings settings, ulong variables)
    {
        ChipSharpException Missing(string what) => new($"Target '{target.Name}' asks for stack checks (\"stackCheck\": " +
            $"true), which the c code generator writes from the region of the stack and its size: {what}.");

        var link = target.Settings["link"];
        var regionName = link?["data"]?.GetValue<string>() ?? "ram";
        if (!target.Memory.TryGetValue(regionName, out var region))
        {
            throw Missing($"the target has no memory region '{regionName}' (\"link.data\")");
        }

        var stackText = link?["stack"]?.GetValue<string>()
            ?? throw Missing("say how much of it the stack has, in \"link.stack\" (e.g. \"256\")");
        if (!ulong.TryParse(stackText, NumberStyles.None, CultureInfo.InvariantCulture, out var stack) || stack == 0
            || stack >= region.Size)
        {
            throw Missing($"\"link.stack\" must be a number of bytes below the region's {region.Size}, not '{stackText}'");
        }

        var margin = Math.Max(4UL, Math.Min(1024UL, stack / 4));
        var end = region.Origin + region.Size;
        return settings.StackGrowsUp
            ? new Limit(end - margin, Up: true, margin)
            : new Limit(Math.Min(region.Origin + variables + 2 * margin, end - margin), Up: false, margin);
    }
}
