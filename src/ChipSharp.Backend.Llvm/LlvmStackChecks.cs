using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Llvm;

/// <summary>Where a function checks the stack (see <see cref="LlvmStackChecks"/>).</summary>
internal enum LlvmStackCheck
{
    /// <summary>It does not.</summary>
    None,

    /// <summary>In its frame, after its slots are cleared: a function that can call itself again, with small slots.</summary>
    AfterSlots,

    /// <summary>
    /// In its frame, before its slots are cleared: one with large slots that takes or returns a large struct by value.
    /// </summary>
    BeforeSlots,

    /// <summary>Before its frame, in a function of its own that then calls the one with the slots: one with large slots.</summary>
    BeforeFrame,
}

/// <summary>
/// The stack checks of a chip (a target whose capability "stackCheck" is true, as armv6m's is): a chip has no operating
/// system to stop a program whose stack runs into its variables or its heap, and a Cortex-M0+ cannot catch it either (a
/// fault of its MPU's guard region, a HardFault, would need the very stack that ran out to enter its handler: the core
/// locks up instead). So the functions through which the stack can grow without end check it themselves: when one starts,
/// it compares the stack pointer with <see cref="LimitSymbol"/>, which the linker script puts a margin above the stack's
/// bottom, and below it calls <see cref="OverflowSymbol"/> (the armv6m runtime: a stack of its own, then "Stack overflow.",
/// as .NET says it, and a stop). The checks, four instructions and a literal, are in:
/// <list type="bullet">
/// <item>every function that can call itself again (<see cref="Find"/>): in a cycle of the program's calls, through
/// other functions, virtual and interface calls and delegates (a call through an address may reach every function
/// whose address the program takes or whose method tables hold it). Only those make a stack as deep as the data they
/// work on; the others go as deep as the program's code, which the margin is for.</item>
/// <item>every function whose slots take <see cref="LargeFrame"/> bytes or more (big arrays on the stack), which could
/// pass the margin at once.</item>
/// </list>
/// <para>
/// A small frame is there when its function checks: what it writes before is in the margin. A large one could be below the
/// stack altogether, over the variables or the heap, and a check inside it comes too late, wherever it is in the function:
/// LLVM stores arguments it runs out of registers for at the frame's low end first (seen on a Cortex-M0+), an interrupt
/// writes below it, and inlined into Main it is Main's, whose first calls write below it. So a function with large arrays
/// is two (<see cref="LlvmStackCheck.BeforeFrame"/>): one under its own symbol with no frame to speak of, which asks for the
/// room of the arrays above the limit, and the one with the frame, <see cref="FrameSuffix"/>, which it then calls. When
/// there is no room, the stack pointer has not moved: nothing below the stack is written, and the call that stops the
/// program has the margin.
/// </para>
/// <para>
/// One that takes or returns a large struct by value stays one function (<see cref="LlvmStackCheck.BeforeSlots"/>): a second
/// would copy the struct once more on the stack, and could stop a program that fits. It checks before it clears its slots,
/// but LLVM may have stored arguments in its frame by then, or inlined it.
/// </para>
/// The PC needs none: Windows' guard page stops the program there (see the windows-x64 runtime).
/// </summary>
internal static class LlvmStackChecks
{
    /// <summary>The target capability that asks for the checks.</summary>
    public const string Capability = "stackCheck";

    /// <summary>The linker script's symbol (an address, not a variable): below it the stack has run out.</summary>
    public const string LimitSymbol = "__chipsharp_stack_limit";

    /// <summary><c>void chipsharp_stack_overflow(void)</c>: says so and stops; it does not return.</summary>
    public const string OverflowSymbol = "chipsharp_stack_overflow";

    /// <summary>The bytes of slots from which a function checks the stack, recursive or not.</summary>
    public const long LargeFrame = 256;

    /// <summary>
    /// <see cref="LargeFrame"/> on an AVR, whose margin is 128 bytes on an ATmega328P and 64 on an ATtiny85: an array of 64
    /// bytes takes half of it, or all.
    /// </summary>
    public const long LargeAvrFrame = 64;

    /// <summary>The bytes from which an array or a struct counts in <see cref="FrameBytes"/>.</summary>
    private const long LargeSlot = 64;

    /// <summary>
    /// What follows a function's symbol in that of the part with its slots (<see cref="LlvmStackCheck.BeforeFrame"/>); the
    /// symbols of functions and globals have no dot.
    /// </summary>
    public const string FrameSuffix = ".frame";

    /// <summary>
    /// The functions of <paramref name="module"/> that check the stack, for <paramref name="target"/>; none when the
    /// target does not ask for it.
    /// </summary>
    public static Dictionary<TirFunction, LlvmStackCheck> Find(TirModule module, TargetDescription target, LlvmTypes types)
    {
        var layout = types.Layout;
        var checks = new Dictionary<TirFunction, LlvmStackCheck>();
        if (!target.HasCapability(Capability))
        {
            return checks;
        }

        var isAvr = LlvmTypes.IsAvr(target);
        var large = isAvr ? LargeAvrFrame : LargeFrame;
        var defined = module.Functions.Where(function => function.Kind == TirFunctionKind.Defined).ToList();

        // what a call through an address may reach: the functions whose address is taken, or in a method table
        var addressed = new HashSet<TirFunction>(defined.SelectMany(function => function.Blocks)
            .SelectMany(block => block.Instructions).OfType<TirFunctionAddress>().Select(address => address.Function)
            .Where(function => function.Kind == TirFunctionKind.Defined));
        foreach (var type in module.TypeDescriptors)
        {
            addressed.UnionWith(type.VirtualMethods.OfType<TirFunction>());
            addressed.UnionWith(type.Interfaces.SelectMany(map => map.Methods).OfType<TirFunction>());
        }

        addressed.RemoveWhere(function => function.Kind != TirFunctionKind.Defined);
        var callees = new Dictionary<TirFunction, List<TirFunction>>();
        foreach (var function in defined)
        {
            var calls = new List<TirFunction>();
            var indirect = false;
            foreach (var instruction in function.Blocks.SelectMany(block => block.Instructions))
            {
                if (instruction is TirCall { Callee: { Kind: TirFunctionKind.Defined } callee })
                {
                    calls.Add(callee);
                }

                indirect |= instruction is TirCallIndirect;
            }

            if (indirect)
            {
                calls.AddRange(addressed);
            }

            callees[function] = calls;
        }

        foreach (var function in Recursive(defined, callees)
            .Union(defined.Where(function => function.Slots.Sum(slot => layout.SizeOf(slot.Type)) >= LargeFrame)))
        {
            checks[function] = LlvmStackCheck.AfterSlots;
        }

        foreach (var function in defined.Where(function => FrameBytes(function, layout) >= large))
        {
            // on an AVR also one that takes arguments on the stack: LLVM 22 can get such a call wrong (a struct of 96 bytes
            // came out changed), so none is added
            var byValue = function.Parameters.Select(parameter => parameter.Type).Append(function.ReturnType)
                .Any(type => type.IsAggregate && layout.SizeOf(type) >= large && !types.IsInMemory(type))
                || (isAvr && LlvmAvrCalls.PassesOnStack(function.ReturnType, [.. function.Parameters], types)
                    && !LlvmAvrCalls.TakesBlock(function, types));
            checks[function] = byValue ? LlvmStackCheck.BeforeSlots : LlvmStackCheck.BeforeFrame;
        }

        return checks;
    }

    /// <summary>
    /// The bytes of the arrays and structs of <paramref name="function"/> that are in its frame: those of
    /// <see cref="LargeSlot"/> or more. LLVM keeps numbers, references and small structs (a span) in registers, where it can:
    /// counted, they would stop a program whose stack holds its frame. The margin has room for those it cannot. Nor do the
    /// places of its values in memory count (<see cref="LlvmMemoryValues"/>), of which LLVM removes many.
    /// </summary>
    public static long FrameBytes(TirFunction function, TirLayout layout) => function.Slots
        .Where(slot => slot.Type.IsAggregate && layout.SizeOf(slot.Type) >= LargeSlot).Sum(slot => layout.SizeOf(slot.Type));

    /// <summary>
    /// The lines that check the stack: a stack pointer less than <paramref name="bytes"/> above the limit goes to
    /// <paramref name="overflow"/>, else on to <paramref name="next"/>. The bytes, a number of type <paramref name="size"/>
    /// (as wide as an address), are added to the limit; taken from the stack pointer, more than the RAM would pass 0.
    /// </summary>
    public static IEnumerable<string> Check(string pointer, string low, long bytes, string size, string overflow, string next)
    {
        var limit = bytes == 0 ? $"@{LimitSymbol}" : $"getelementptr (i8, ptr @{LimitSymbol}, {size} {LlvmText.Integer(bytes)})";
        yield return $"{pointer} = call ptr @llvm.stacksave.p0()";
        yield return $"{low} = icmp ult ptr {pointer}, {limit}";
        yield return $"br i1 {low}, label %{overflow}, label %{next}";
    }

    /// <summary>The declarations a function that checks the stack needs, which the module writes once.</summary>
    public static IEnumerable<string> Declarations { get; } =
    [
        "declare ptr @llvm.stacksave.p0()",
        $"declare void @{OverflowSymbol}() cold noreturn nounwind",
        $"@{LimitSymbol} = external global i8",
    ];

    /// <summary>The functions in a cycle of calls (Tarjan's strongly connected components, without recursion).</summary>
    private static HashSet<TirFunction> Recursive(List<TirFunction> functions,
        Dictionary<TirFunction, List<TirFunction>> callees)
    {
        var recursive = new HashSet<TirFunction>();
        var index = new Dictionary<TirFunction, int>();
        var lowest = new Dictionary<TirFunction, int>();
        var onStack = new HashSet<TirFunction>();
        var stack = new Stack<TirFunction>();
        foreach (var root in functions)
        {
            if (index.ContainsKey(root))
            {
                continue;
            }

            var work = new Stack<(TirFunction Function, int Next)>();
            work.Push((root, 0));
            while (work.TryPop(out var frame))
            {
                var (function, next) = frame;
                if (next == 0)
                {
                    index[function] = lowest[function] = index.Count;
                    stack.Push(function);
                    onStack.Add(function);
                }

                var calls = callees[function];
                if (next < calls.Count)
                {
                    work.Push((function, next + 1));
                    var callee = calls[next];
                    if (!index.ContainsKey(callee))
                    {
                        work.Push((callee, 0));
                    }
                    else if (onStack.Contains(callee))
                    {
                        lowest[function] = Math.Min(lowest[function], index[callee]);
                    }

                    continue;
                }

                if (lowest[function] == index[function])
                {
                    var component = new List<TirFunction>();
                    TirFunction member;
                    do
                    {
                        member = stack.Pop();
                        onStack.Remove(member);
                        component.Add(member);
                    } while (member != function);

                    if (component.Count > 1 || calls.Contains(function))
                    {
                        recursive.UnionWith(component);
                    }
                }

                if (work.TryPeek(out var caller))
                {
                    lowest[caller.Function] = Math.Min(lowest[caller.Function], lowest[function]);
                }
            }
        }

        return recursive;
    }
}
