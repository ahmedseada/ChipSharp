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
    /// In its frame, before its slots are cleared: one that copies large structs, or whose frame may have those of a function
    /// it calls.
    /// </summary>
    BeforeSlots,

    /// <summary>Before its frame, in a function of its own that then calls the one with the slots: one with large slots.</summary>
    BeforeFrame,

    /// <summary>Both: one with large arrays that copies large structs too, or may have the copies of a function it calls.</summary>
    BeforeFrameAndSlots,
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
/// Copies of large structs (<see cref="LlvmMemoryValues"/>, a struct taken or returned by value) are another matter: LLVM
/// removes most of them, once it has inlined the function into the one that calls it. Kept out of line, a program whose
/// struct of 321 bytes is passed and returned took 1200 bytes of stack for 141, and four times the flash; counted before, they
/// stop a program that fits. So such a function stays one, may be inlined, and compares the stack pointer its frame gave it,
/// which is exact, before it clears its slots (<see cref="LlvmStackCheck.BeforeSlots"/>). Inlined, its copies are in the frame
/// of the function that calls it, which makes calls of its own before; so that one checks too where it starts, and so on up
/// to Main. What is written before such a check is what LLVM stores of the arguments, a few bytes at most. Main itself is not
/// inlined into chipsharp_entry when the program has a heap: the call that sets the heap up comes before Main's check there,
/// and would write below a frame that is too big.
/// </para>
/// The PC needs none: Windows' guard page stops the program there (see the windows-x64 runtime).
/// </summary>
internal static class LlvmStackChecks
{
    /// <summary>The target capability that asks for the checks.</summary>
    public const string Capability = "stackCheck";

    /// <summary>The linker script's symbol (an address, not a variable): below it the stack has run out.</summary>
    public const string LimitSymbol = "__chipsharp_stack_limit";

    /// <summary>The linker script's symbol of the end of the stack, where it starts.</summary>
    private const string TopSymbol = "__chipsharp_stack_top";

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
        var copies = defined.Where(function => new LlvmMemoryValues(function, types) is { IsUsed: true } values
            && values.Places.Concat(function.Slots.Select(slot => slot.Type)).Where(type => type.IsAggregate)
                .Sum(layout.SizeOf) >= large).ToHashSet();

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

        // the functions whose frame may have copies: those with their own, and those that call one, in turn
        for (var more = true; more;)
        {
            more = false;
            foreach (var function in defined.Where(function => !copies.Contains(function)))
            {
                more |= callees[function].Exists(copies.Contains) && copies.Add(function);
            }
        }

        foreach (var function in copies)
        {
            checks[function] = LlvmStackCheck.BeforeSlots;
        }

        foreach (var function in defined.Where(function => FrameBytes(function, types) >= large))
        {
            // on an AVR also one that takes arguments on the stack: LLVM 22 can get such a call wrong (a struct of 96 bytes
            // came out changed), so none is added
            var byValue = function.Parameters.Select(parameter => parameter.Type).Append(function.ReturnType)
                .Any(type => type.IsAggregate && layout.SizeOf(type) >= large && !types.IsInMemory(type))
                || (isAvr && LlvmAvrCalls.PassesOnStack(function.ReturnType, [.. function.Parameters], types)
                    && !LlvmAvrCalls.TakesBlock(function, types));
            checks[function] = byValue ? LlvmStackCheck.BeforeSlots
                : copies.Contains(function) ? LlvmStackCheck.BeforeFrameAndSlots : LlvmStackCheck.BeforeFrame;
        }

        return checks;
    }

    /// <summary>True for a check in the function's own frame, before its slots are cleared.</summary>
    public static bool HasCheckInFrame(LlvmStackCheck check) =>
        check is LlvmStackCheck.BeforeSlots or LlvmStackCheck.BeforeFrameAndSlots;

    /// <summary>
    /// The bytes of the arrays and structs of <paramref name="function"/> that are in its frame: those of
    /// <see cref="LargeSlot"/> or more. LLVM keeps numbers, references and small structs (a span) in registers, where it can:
    /// counted, they would stop a program whose stack holds its frame. The margin has room for those it cannot. Nor do structs
    /// that are values in memory count, in a function that copies one: LLVM may remove them (see the remarks above).
    /// </summary>
    public static long FrameBytes(TirFunction function, LlvmTypes types)
    {
        var copies = new LlvmMemoryValues(function, types).IsUsed;
        return function.Slots.Select(slot => slot.Type)
            .Where(type => type.IsAggregate && types.Layout.SizeOf(type) >= LargeSlot
                && !(copies && type.Kind == TirTypeKind.Struct && types.IsInMemory(type)))
            .Sum(types.Layout.SizeOf);
    }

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

    /// <summary>
    /// The lines that check a frame there already on an AVR, whose stack pointer of 16 bits goes on below 0 at the top: two
    /// structs of 1200 bytes in its 2 KB, and it is far above the limit. So one past the stack's end stops the program too.
    /// </summary>
    public static IEnumerable<string> CheckBothEnds(string pointer, string low, string overflow, string next)
    {
        yield return $"{pointer} = call ptr @llvm.stacksave.p0()";
        yield return $"{low}.below = icmp ult ptr {pointer}, @{LimitSymbol}";
        yield return $"{low}.above = icmp uge ptr {pointer}, @{TopSymbol}";
        yield return $"{low} = or i1 {low}.below, {low}.above";
        yield return $"br i1 {low}, label %{overflow}, label %{next}";
    }

    /// <summary>
    /// What a check in its own frame does on an AVR when there is no room: a jump, as a call would push its return address
    /// below the stack first, two bytes of somebody's variable. RJMP reaches all of a chip with 8 KB of flash or less, which
    /// has no JMP.
    /// </summary>
    public static string AvrOverflowJump(TargetDescription target) => "call void asm sideeffect \"" +
        $"{(target.Memory.TryGetValue("flash", out var flash) && flash.Size > 8192 ? "jmp" : "rjmp")} {OverflowSymbol}\", \"\"()";

    /// <summary>The declaration <see cref="CheckBothEnds"/> needs besides <see cref="Declarations"/>.</summary>
    public const string TopDeclaration = $"@{TopSymbol} = external global i8";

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
