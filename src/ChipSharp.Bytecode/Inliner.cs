namespace ChipSharp.Bytecode;

/// <summary>
/// Puts small methods in their callers, then leaves out the methods nothing refers to any more. A method is put in place
/// of its calls when it runs straight through (one block, no branch, its RET last), reads its frame only at its start (its
/// first parameter cells, in order, which are what its caller has just pushed) and then never again: its call becomes
/// a POP of the parameter cells it does not read, then its code. That is done when the code is no bigger than the call
/// (CALL takes 2 bytes), or for a method with one call and nothing else that refers to it, which then goes from the
/// image with its entry. The callers' operand stacks grow by what the code needs; a method of the entry, a handler the
/// runtime calls, a function word (LD_FN) or a method table's slot (a METHOD relocation) keeps its method.
/// </summary>
internal static class Inliner
{
    private const int CallBytes = 2;

    public static List<WrittenMethod> Run(EmitContext context, List<WrittenMethod> methods)
    {
        var data = context.Data;
        var pinned = new HashSet<int> { context.MethodIndex[context.Module.EntryPoint!] };
        pinned.UnionWith(methods.Select((m, i) => (m, i)).Where(p => p.m.Function.ExportName is not null).Select(p => p.i));
        foreach (var relocation in data.Relocations.Where(r => r.Kind == RelocationKind.Method))
        {
            pinned.Add((int)Read(context, data.Const, relocation.Offset));
        }

        for (var pass = 0; pass < 8; pass++)
        {
            var calls = new int[methods.Count];
            var addressed = new HashSet<int>();
            foreach (var ins in methods.SelectMany(m => m.Code))
            {
                if (ins is { Kind: InsKind.Op, Op: Opcode.Call })
                {
                    calls[ins.A]++;
                }
                else if (ins is { Kind: InsKind.Op, Op: Opcode.LdFn })
                {
                    addressed.Add((int)ins.A);
                }
            }

            var changed = false;
            for (var m = 0; m < methods.Count; m++)
            {
                if (calls[m] == 0 || Body(methods[m], m) is not { } body)
                {
                    continue;
                }

                var bytes = body.Code.Sum(CodeEncoder.SizeOf) + (body.Drop == 0 ? 0 : body.Drop <= 2 ? 1 : 2);
                var once = calls[m] == 1 && !pinned.Contains(m) && !addressed.Contains(m);
                if (bytes > CallBytes && !once)
                {
                    continue;
                }

                foreach (var caller in methods.Where((c, i) => i != m))
                {
                    changed |= Replace(context, caller, m, methods[m], body);
                }
            }

            if (!changed)
            {
                break;
            }
        }

        return Renumber(context, methods, pinned);
    }

    /// <summary>The code to put in place of a call of <paramref name="method"/>, when it can be: what it does after its start.</summary>
    private static (List<Ins> Code, int Drop)? Body(WrittenMethod method, int index)
    {
        var code = method.Code;
        if (code.Count < 2 || code[0].Kind != InsKind.Label || code[^1] is not { Kind: InsKind.Op, Op: Opcode.Ret })
        {
            return null;
        }

        // the start: its first parameter cells, in order
        var at = 1;
        var cells = 0L;
        while (at < code.Count - 1 && code[at] is { Kind: InsKind.Op } load && FrameLoad(load) is { } read
               && read.Cell == cells && cells + read.Cells <= method.ParameterCells)
        {
            cells += read.Cells;
            at++;
        }

        var body = code.GetRange(at, code.Count - 1 - at);
        if (body.Any(ins => ins.Kind != InsKind.Op || TouchesFrame(ins.Op) || ins.Op == Opcode.Ret
                || (ins.Op == Opcode.Call && ins.A == index)))
        {
            return null;
        }

        return (body, method.ParameterCells - (int)cells);
    }

    private static (long Cell, long Cells)? FrameLoad(Ins ins) => ins.Op switch
    {
        Opcode.LdL => (ins.A, 1),
        Opcode.LdLL => (ins.A, 2),
        Opcode.LdLN => (ins.A, ins.B),
        _ => null,
    };

    private static bool TouchesFrame(Opcode op) => op is Opcode.LdL or Opcode.StL or Opcode.LdLL or Opcode.StLL
        or Opcode.LdLN or Opcode.StLN or Opcode.AddrL or Opcode.IncL;

    /// <summary>Puts <paramref name="callee"/>'s code in place of each of <paramref name="caller"/>'s calls of it.</summary>
    private static bool Replace(EmitContext context, WrittenMethod caller, int index, WrittenMethod callee,
        (List<Ins> Code, int Drop) body)
    {
        if (!caller.Code.Any(ins => ins is { Kind: InsKind.Op, Op: Opcode.Call } && ins.A == index))
        {
            return false;
        }

        var code = new List<Ins>(caller.Code.Count + body.Code.Count);
        foreach (var ins in caller.Code)
        {
            if (ins is not { Kind: InsKind.Op, Op: Opcode.Call } || ins.A != index)
            {
                code.Add(ins);
                continue;
            }

            // the depth before the call: the arguments on top, which the callee's code finds as its frame's first cells
            var before = code.Count == 0 || code[^1].Kind == InsKind.Label ? 0 : code[^1].Depth;
            var start = before - callee.ParameterCells;
            if (body.Drop > 0)
            {
                code.Add(new Ins { Kind = InsKind.Op, Op = Opcode.PopN, A = body.Drop, Depth = before - body.Drop });
            }

            foreach (var inlined in body.Code)
            {
                code.Add(new Ins { Kind = InsKind.Op, Op = inlined.Op, A = inlined.A, B = inlined.B, Depth = start + inlined.Depth });
            }

            caller.MaxStack = Math.Max(caller.MaxStack, start + callee.MaxStack);
        }

        caller.Code = CodeEncoder.Peephole(code, context.PointerSize);
        return true;
    }

    /// <summary>
    /// Keeps the methods something still refers to (the entry, the handlers, the method tables' slots, and what their code
    /// calls or takes the function word of), the most called first, and gives each its new index everywhere.
    /// </summary>
    private static List<WrittenMethod> Renumber(EmitContext context, List<WrittenMethod> methods, HashSet<int> pinned)
    {
        var live = new HashSet<int>();
        var work = new Stack<int>(pinned);
        while (work.TryPop(out var m))
        {
            if (!live.Add(m))
            {
                continue;
            }

            foreach (var ins in methods[m].Code.Where(i => i is { Kind: InsKind.Op, Op: Opcode.Call or Opcode.LdFn }))
            {
                work.Push((int)ins.A);
            }
        }

        var calls = new int[methods.Count];
        foreach (var ins in live.SelectMany(m => methods[m].Code).Where(i => i is { Kind: InsKind.Op, Op: Opcode.Call }))
        {
            calls[ins.A]++;
        }

        var order = live.OrderByDescending(m => calls[m]).ThenBy(m => m).ToList();
        var map = new Dictionary<long, long>();
        for (var i = 0; i < order.Count; i++)
        {
            map[order[i]] = i;
        }

        foreach (var ins in order.SelectMany(m => methods[m].Code).Where(i => i is { Kind: InsKind.Op, Op: Opcode.Call or Opcode.LdFn }))
        {
            ins.A = map[ins.A];
        }

        var data = context.Data;
        foreach (var relocation in data.Relocations.Where(r => r.Kind == RelocationKind.Method))
        {
            var old = Read(context, data.Const, relocation.Offset);
            context.Write(data.Const.AsSpan((int)relocation.Offset, context.PointerSize), map[old], context.PointerSize);
        }

        var kept = order.Select(m => methods[m]).ToList();
        context.Methods.Clear();
        context.MethodIndex.Clear();
        foreach (var method in kept)
        {
            context.MethodIndex[method.Function] = context.Methods.Count;
            context.Methods.Add(method.Function);
        }

        return kept;
    }

    /// <summary>The pointer-sized value at <paramref name="offset"/> of the constant data, in the target's byte order.</summary>
    private static long Read(EmitContext context, byte[] bytes, long offset)
    {
        var value = 0L;
        for (var i = 0; i < context.PointerSize; i++)
        {
            var b = bytes[offset + (context.BigEndian ? context.PointerSize - 1 - i : i)];
            value |= (long)b << (8 * i);
        }

        return value;
    }
}
