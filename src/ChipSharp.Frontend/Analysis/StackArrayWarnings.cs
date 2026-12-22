using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;
using ChipSharp.Ir;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The warnings for arrays on the stack (<see cref="StackArrays"/>, and <c>stackalloc</c>s) that are too big for it: "an
/// array of 32 KB (byte[32768]) on the stack, more than the 16 KB of stack the target 'esp32-cam' reserves", then what to
/// do. An array of a constant size that stays in its method goes on the stack without a word, and is zeroed there each
/// time it is made. A warning is no problem: the program compiles. They are notes (see <see cref="Note"/>), one group for
/// each size, which <c>chipsharp check</c> and <c>build</c> print with the pins' warnings (<see cref="PinWarnings"/>).
/// </summary>
/// <remarks>
/// What is too big, for one array alone, or for all of one method's together (each has a room of its own in the method's
/// frame, however often a loop makes it):
/// <list type="bullet">
/// <item>on a target with a heap, more than "link.stack" (<see cref="TargetDescription.StackSize"/>): all a program that
/// makes objects has for its stack where the heap is above the variables. A program that makes none has more, and so has
/// one whose heap is in a RAM of its own, but the first object, or Wifi, can take that away, so the warning comes there
/// too, and says when the array works;</item>
/// <item>in a program built with ESP-IDF (it uses Wifi, Ble or Net), more than "espIdf.stack", its task's stack, which
/// never has more;</item>
/// <item>on a target without a heap (the Uno: 2 KB of RAM, 512 bytes of them reserved), where the stack has all the RAM
/// the variables leave: more than is left of the RAM less the static fields and the reserve, for the rest of the stack.
/// An array of 1 KB on the Uno is fine, and gets no warning.</item>
/// </list>
/// There is none on a target that reserves no stack (a PC), in a program the VM runs (its arrays are on the VM's own
/// stack), and on a chip whose compiler keeps a method's locals at fixed addresses (SDCC's for the Padauk chips: the link
/// counts them with the variables, and says so when they do not fit). Inline arrays (<see cref="InlineArrays"/>) and the
/// arrays of several methods along a chain of calls are not counted here: <see cref="StackBuffers"/> measures the former
/// along the calls, for <c>chipsharp build</c>'s report. The library's methods are looked at too: what they put on the
/// stack is the program's.
/// </remarks>
internal static class StackArrayWarnings
{
    /// <summary>
    /// The warnings of <paramref name="methods"/> for <paramref name="target"/> and <paramref name="engine"/>, method by
    /// method; none without a target. <paramref name="statics"/> are the program's arrays in static fields and
    /// <paramref name="heapArrays"/> the newarr instructions that make an array on the heap: neither is on the stack.
    /// </summary>
    public static IReadOnlyList<Note> Find(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        StaticArrays statics, IReadOnlySet<IlInstruction> heapArrays)
    {
        if (target?.StackSize is null || !ExceptionFrames.Compiles(target, engine)
            || (target.Capabilities.TryGetValue("recursion", out var recursion)
                && string.Equals(recursion, "reentrant", StringComparison.OrdinalIgnoreCase)))
        {
            return [];
        }

        var layout = new TirLayout(target.PointerSize, target.PointerSize == 2 ? 1 : null);
        var made = methods.Select(method => (Method: method, Buffers: Buffers(method, statics, heapArrays, layout)))
            .Where(method => method.Buffers.Count > 0).ToList();
        if (made.Count == 0 || RoomOf(target, methods, statics, layout) is not { } room)
        {
            return [];
        }

        var warnings = new List<Note>();
        foreach (var (method, buffers) in made)
        {
            var alone = buffers.Where(buffer => buffer.Bytes > room.Bytes).ToList();
            var together = buffers.Sum(buffer => buffer.Bytes);
            if (alone.Count > 0)
            {
                warnings.AddRange(alone.Select(buffer => new Note(method, buffer.Instruction, TooBig(buffer, room))));
            }
            else if (together > room.Bytes)
            {
                var difference = TooBigTogether(buffers, together, room);
                warnings.AddRange(buffers.Select(buffer => new Note(method, buffer.Instruction, difference)));
            }
        }

        return warnings;
    }

    /// <summary>An array or a stackalloc on the stack: the newarr or localloc, "byte[32768]", and its bytes.</summary>
    private readonly record struct Buffer(IlInstruction Instruction, string Type, long Bytes)
    {
        public bool IsArray => Instruction.OpCode == IlOpCode.Newarr;
    }

    /// <summary>
    /// The bytes an array may take, how a warning names them ("the 16 KB of stack the target 'esp32-cam' reserves"), a
    /// sentence on when more works, or on what takes the rest (may be empty), and whether a static field may have room
    /// for it: not on a target without a heap, whose link refuses the array there for the same reason.
    /// </summary>
    private sealed record Room(long Bytes, string Text, string Why, bool FitsStatic);

    /// <summary>What an array on the stack may take on <paramref name="target"/>, by the remarks' rule; null when it reserves no stack.</summary>
    private static Room? RoomOf(TargetDescription target, IReadOnlyList<IlMethod> methods, StaticArrays statics, TirLayout layout)
    {
        if (EspIdfRules.Build(target, methods) is var (variant, _, uses))
        {
            return variant.StackSize is { } task
                ? new Room((long)task, $"the {MemorySize.Text(task)} of stack the target '{target.Name}' gives a program that uses {uses}",
                    "", FitsStatic: true)
                : null;
        }

        var reserved = target.StackSize!.Value;
        if (target.HasHeap || TargetRules.DataMemory(target) is not { } ram)
        {
            return new Room((long)reserved, $"the {MemorySize.Text(reserved)} of stack the target '{target.Name}' reserves",
                "It works only in a program that leaves the stack more RAM.", FitsStatic: true);
        }

        var fields = StaticBytes(methods, statics, layout);
        var left = (long)ram.Size - fields - (long)reserved;
        if (left <= (long)reserved)
        {
            // the reserve is there whatever the static fields take: the link sees to it
            return new Room((long)reserved, $"the {MemorySize.Text(reserved)} of stack the target '{target.Name}' reserves",
                fields == 0 ? "" : $"The static fields take {MemorySize.Text((ulong)fields)} of its {MemorySize.Text(ram.Size)} of RAM.",
                FitsStatic: false);
        }

        return new Room(left, $"the {MemorySize.Text((ulong)left)} of RAM the target '{target.Name}' has left for it",
            $"Of its {MemorySize.Text(ram.Size)}, {(fields == 0 ? "" : $"the static fields take {MemorySize.Text((ulong)fields)} and ")}" +
            $"{MemorySize.Text(reserved)} are for the rest of the stack.", FitsStatic: false);
    }

    private static Difference TooBig(Buffer buffer, Room room) => new($"{(buffer.IsArray ? "new" : "stackalloc")} {buffer.Type}",
        $"{(buffer.IsArray ? "an array" : "a stackalloc")} of {Size(buffer.Bytes, room)} ({buffer.Type}) on the stack, more than {room.Text}",
        Hint(room, !room.FitsStatic ? "Make it smaller."
            : buffer.IsArray ? "Keep it in a static readonly field, or make it smaller."
            : "Use an array in a static readonly field instead, or make it smaller."));

    private static Difference TooBigTogether(IReadOnlyList<Buffer> buffers, long bytes, Room room)
    {
        var what = buffers.All(buffer => buffer.IsArray) ? "arrays"
            : buffers.Any(buffer => buffer.IsArray) ? "arrays and stackallocs"
            : "stackallocs";
        return new Difference(what, $"{what} of {Size(bytes, room)} together on the stack of one method, more than {room.Text}",
            Hint(room with { Why = room.Why.Replace("It works", "They work", StringComparison.Ordinal) },
                room.FitsStatic ? "Keep the biggest in a static readonly field, or make them smaller." : "Make them smaller."));
    }

    private static string Hint(Room room, string advice) => room.Why.Length == 0 ? advice : $"{room.Why} {advice}";

    /// <summary>"32 KB"; in bytes when it is less than a tenth of a KB more than the room, which the text in KB would not show.</summary>
    private static string Size(long bytes, Room room) =>
        bytes - room.Bytes < 103 ? $"{bytes} bytes" : MemorySize.Text((ulong)bytes);

    /// <summary>The arrays and stackallocs of a constant size that <paramref name="method"/> puts on the stack, in its IL's order.</summary>
    private static List<Buffer> Buffers(IlMethod method, StaticArrays statics, IReadOnlySet<IlInstruction> heapArrays,
        TirLayout layout)
    {
        var found = new List<Buffer>();
        if (method.Body is not { } body)
        {
            return found;
        }

        var instructions = body.Instructions;
        for (var i = 1; i < instructions.Count; i++)
        {
            var instruction = instructions[i];
            var (element, count) = instruction.OpCode switch
            {
                // C# puts the constant right before; a static field's array is a global
                IlOpCode.Newarr when !heapArrays.Contains(instruction) && !statics.IsFolded(method, i)
                    && !statics.IsMadeAtStart(method, i, out _) => (StackArrays.ElementType(instruction), Spans.Integer(instructions[i - 1])),
                IlOpCode.Localloc when Spans.FindStackallocs(body).FirstOrDefault(made => made.Localloc == i) is { } made =>
                    (made.Element, made.Count),
                _ => (null, null),
            };
            if (element is null || count is not { } length
                || !HeapArrays.TryMapElementType(element, method.Assembly, out var storage)
                // printed text's arrays (string.Concat's) are none
                || (storage == TirType.Ref && PrintedText.Of(method).Owns(instruction)))
            {
                continue;
            }

            found.Add(new Buffer(instruction, ArrayName(element, length), length * layout.SizeOf(storage)));
        }

        return found;
    }

    /// <summary>"byte[32768]", as the program writes it; an array of arrays has its length first: "int[5000][]".</summary>
    private static string ArrayName(IlType element, int length)
    {
        var name = CSharpNames.Type(element);
        var ranks = name.Length;
        while (name.AsSpan(0, ranks).EndsWith("[]"))
        {
            ranks -= 2;
        }

        return $"{name[..ranks]}[{length}]{name[ranks..]}";
    }

    /// <summary>
    /// The RAM the static fields that <paramref name="methods"/> use take: the arrays in them that are no constant tables,
    /// and the values of the others.
    /// </summary>
    private static long StaticBytes(IReadOnlyList<IlMethod> methods, StaticArrays statics, TirLayout layout) =>
        methods.SelectMany(method => method.Body?.Instructions ?? [])
            .Where(instruction => instruction.OpCode is IlOpCode.Ldsfld or IlOpCode.Stsfld or IlOpCode.Ldsflda
                && Spans.DataField(instruction) is null)
            .Select(instruction => (instruction.Operand as IlFieldOperand)?.Field.Definition).OfType<IlField>().Distinct()
            .Sum(field => statics.TryGet(field, out var array)
                ? array.IsConstant ? 0 : array.Length * layout.SizeOf(array.ElementType)
                : StaticFields.TryMapType(field, out var type) ? layout.SizeOf(type) : 0);
}
