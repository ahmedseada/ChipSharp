namespace ChipSharp.Backend.Padauk;

/// <summary>
/// The peephole pass over one unit's lines, until nothing changes:
/// <list type="bullet">
/// <item>a goto to the label right after it goes, unless a skip comes before it (the skip would then skip what comes
/// next);</item>
/// <item>a goto to a goto goes straight to that one's target;</item>
/// <item>a skip over a goto that a goto follows, the first goto to the label after both, is the opposite skip over the
/// second goto (ceqsn and cneqsn on the PDK14 and PDK15, which have both; t0sn and t1sn on every core);</item>
/// <item>code after a goto or ret that no skip comes before, up to the next label, goes; so do the unit's labels nothing
/// goes to;</item>
/// <item>call X then ret is goto X, X returning for both;</item>
/// <item>a write to a temporary or a slot that nothing reads before it is written again or the function returns goes
/// (the value went on in A).</item>
/// </list>
/// </summary>
internal static class PadaukPeephole
{
    public static void Run(PadaukUnit unit, int core, ISet<Cell> candidates)
    {
        var code = unit.Code;
        for (var round = 0; round < 10000; round++)
        {
            var changed = false;
            changed |= Jumps(code, core);
            changed |= DeadCode(code);
            changed |= Labels(code, unit.Symbol);
            changed |= DeadStores(code, candidates);
            if (!changed)
            {
                break;
            }
        }
    }

    private static int NextReal(List<Ins> code, int i)
    {
        for (var j = i + 1; j < code.Count; j++)
        {
            if (!code[j].IsPseudo)
            {
                return j;
            }
        }

        return code.Count;
    }

    private static bool AfterSkip(List<Ins> code, int i)
    {
        for (var j = i - 1; j >= 0; j--)
        {
            if (code[j].Kind == K.Label)
            {
                return false;
            }

            if (!code[j].IsPseudo)
            {
                return code[j].IsSkip;
            }
        }

        return false;
    }

    /// <summary>True when label <paramref name="label"/> is among the lines between <paramref name="from"/> and the next instruction.</summary>
    private static bool LabelBefore(List<Ins> code, int from, string label)
    {
        for (var j = from + 1; j < code.Count && code[j].IsPseudo; j++)
        {
            if (code[j].Kind == K.Label && code[j].Target == label)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Jumps(List<Ins> code, int core)
    {
        var changed = false;
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < code.Count; i++)
        {
            if (code[i].Kind == K.Label)
            {
                labels[code[i].Target!] = i;
            }
        }

        for (var i = 0; i < code.Count; i++)
        {
            var ins = code[i];
            if (ins.Kind == K.Goto)
            {
                // to a goto: straight to its target
                for (var hops = 0; hops < 8 && labels.TryGetValue(ins.Target!, out var at); hops++)
                {
                    var next = NextReal(code, at);
                    if (next < code.Count && code[next].Kind == K.Goto && code[next].Target != ins.Target)
                    {
                        ins.Target = code[next].Target;
                        changed = true;
                        continue;
                    }

                    break;
                }

                // to the label right after it
                if (LabelBefore(code, i, ins.Target!) && !AfterSkip(code, i))
                {
                    code.RemoveAt(i);
                    return true;
                }
            }

            if (ins.IsSkip && Inverse(ins.Kind, core) is { } inverse)
            {
                var first = NextReal(code, i);
                var second = NextReal(code, first);
                if (second < code.Count && code[first].Kind == K.Goto && code[second].Kind == K.Goto
                    && LabelBefore(code, second, code[first].Target!))
                {
                    ins.Kind = inverse;
                    code.RemoveAt(first);
                    return true;
                }
            }

            if (ins.Kind == K.Call)
            {
                var next = NextReal(code, i);
                if (next < code.Count && code[next].Kind == K.Ret && !Between(code, i, next, K.Label))
                {
                    ins.Kind = K.Goto;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static bool Between(List<Ins> code, int from, int to, K kind)
    {
        for (var j = from + 1; j < to; j++)
        {
            if (code[j].Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The skip that skips when <paramref name="kind"/> does not, where the core has one.</summary>
    private static K? Inverse(K kind, int core) => kind switch
    {
        K.T0snIo => K.T1snIo,
        K.T1snIo => K.T0snIo,
        K.T0snM => K.T1snM,
        K.T1snM => K.T0snM,
        K.CeqsnAK when core != 13 => K.CneqsnAK,
        K.CneqsnAK => K.CeqsnAK,
        K.CeqsnAM when core != 13 => K.CneqsnAM,
        K.CneqsnAM => K.CeqsnAM,
        _ => null,
    };

    private static bool DeadCode(List<Ins> code)
    {
        var changed = false;
        for (var i = 0; i < code.Count; i++)
        {
            if (!code[i].EndsFlow || AfterSkip(code, i))
            {
                continue;
            }

            var j = i + 1;
            while (j < code.Count && code[j].Kind != K.Label)
            {
                if (!code[j].IsPseudo)
                {
                    code.RemoveAt(j);
                    changed = true;
                    continue;
                }

                j++;
            }
        }

        return changed;
    }

    private static bool Labels(List<Ins> code, string unit)
    {
        var used = code.Where(ins => ins.Kind is K.Goto or K.Call).Select(ins => ins.Target!).ToHashSet(StringComparer.Ordinal);
        var removed = code.RemoveAll(ins => ins.Kind == K.Label && !ins.Global && ins.Target != unit
            && ins.Target!.StartsWith(unit + "_", StringComparison.Ordinal) && !used.Contains(ins.Target));
        return removed > 0;
    }

    /// <summary>
    /// Removes the writes (mov m, a and clear m) to <paramref name="candidates"/> that nothing reads afterwards, by a
    /// liveness pass over the unit's lines; never one right after a skip, which would then skip another instruction.
    /// </summary>
    private static bool DeadStores(List<Ins> code, ISet<Cell> candidates)
    {
        if (candidates.Count == 0)
        {
            return false;
        }

        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < code.Count; i++)
        {
            if (code[i].Kind == K.Label)
            {
                labels[code[i].Target!] = i;
            }
        }

        var live = new HashSet<Cell>[code.Count + 1];
        for (var i = 0; i <= code.Count; i++)
        {
            live[i] = [];
        }

        IEnumerable<int> Successors(int i)
        {
            var ins = code[i];
            if (ins.IsPseudo)
            {
                yield return i + 1;
                yield break;
            }

            switch (ins.Kind)
            {
                case K.Goto:
                    if (labels.TryGetValue(ins.Target!, out var at))
                    {
                        yield return at;
                    }

                    yield break;
                case K.Ret or K.RetK or K.Reti:
                    yield break;
                case K.PcaddA:
                    // nothing of the unit's is read past a computed jump the generator never writes in a unit
                    yield break;
            }

            yield return i + 1;
            if (ins.IsSkip)
            {
                var next = NextReal(code, i);
                if (next < code.Count)
                {
                    yield return next + 1;
                }
            }
        }

        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = code.Count - 1; i >= 0; i--)
            {
                var ins = code[i];
                var set = new HashSet<Cell>();
                foreach (var s in Successors(i))
                {
                    set.UnionWith(live[Math.Min(s, code.Count)]);
                }

                if (ins.M is { } m && candidates.Contains(m))
                {
                    if (ins.Kind is K.MovMA or K.ClearM)
                    {
                        set.Remove(m);
                    }
                    else if (ins.ReadsM)
                    {
                        set.Add(m);
                    }
                }

                if (!set.SetEquals(live[i]))
                {
                    live[i] = set;
                    changed = true;
                }
            }
        }

        var dead = new List<int>();
        for (var i = code.Count - 1; i >= 0; i--)
        {
            var ins = code[i];
            if (ins.Kind is K.MovMA or K.ClearM && ins.M is { } m && candidates.Contains(m) && !AfterSkip(code, i))
            {
                var after = new HashSet<Cell>();
                foreach (var s in Successors(i))
                {
                    after.UnionWith(live[Math.Min(s, code.Count)]);
                }

                if (!after.Contains(m))
                {
                    dead.Add(i);
                }
            }
        }

        // from the last: each was found with the lines as they were, and none makes another live
        foreach (var i in dead)
        {
            code.RemoveAt(i);
        }

        return dead.Count > 0;
    }
}
