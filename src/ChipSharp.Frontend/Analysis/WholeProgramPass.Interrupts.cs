using System.Reflection;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// Interrupt handlers in the whole-program pass (see <see cref="Interrupts"/>): the methods marked
/// <c>[Interrupt(...)]</c> are part of the program though nothing calls them, and the pass checks their rules.
/// </summary>
public static partial class WholeProgramPass
{
    /// <summary>
    /// Like <see cref="Analyze(IlAssembly)"/>, for <paramref name="target"/>: each interrupt handler must name an event
    /// the target has an interrupt for (its "interrupts" table), and the program it returns knows that interrupt, so that
    /// the translation can put the handler where the chip looks for it.
    /// </summary>
    /// <exception cref="ChipSharpException">As for <see cref="Analyze(IlAssembly)"/>; also when the target's table is not well formed.</exception>
    public static IlProgram Analyze(IlAssembly assembly, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Check(assembly, target).ToProgram();
    }

    /// <summary>
    /// The methods marked <c>[Interrupt(...)]</c> that may handle their event: those of the right shape (static, void,
    /// no parameters) that name an event of <paramref name="target"/> (of ChipSharp.Hardware when it is null). A
    /// problem for each that may not, and for each of two or more handlers of one event.
    /// </summary>
    private static List<InterruptHandler> FindHandlers(IlAssembly assembly, TargetDescription? target, List<Problem> problems)
    {
        var table = target is null ? null : Interrupts.ForTarget(target);
        var handlers = new List<InterruptHandler>();
        foreach (var (method, name) in Interrupts.FindMarked(assembly))
        {
            if (!method.IsStatic || method.ReturnType != IlType.Void || method.Parameters.Count > 0)
            {
                problems.Add(Problem.InMethod(method, Unsupported.HandlerShape));
            }
            else if (table is { Count: 0 })
            {
                problems.Add(Problem.InMethod(method, Unsupported.NoInterrupts(target!.Name)));
            }
            else if (name is not null && table is not null && table.TryGetValue(name, out var interrupt))
            {
                handlers.Add(new InterruptHandler(method, name, interrupt));
            }
            else if (name is not null && table is null && Interrupts.LibraryEvents.Contains(name, StringComparer.Ordinal))
            {
                handlers.Add(new InterruptHandler(method, name, null));
            }
            else
            {
                var known = table?.Keys ?? Interrupts.LibraryEvents;
                problems.Add(Problem.InMethod(method, Unsupported.UnknownEvent(name, known, target?.Name)));
            }
        }

        foreach (var sameEvent in handlers.GroupBy(handler => handler.Event).Where(group => group.Count() > 1))
        {
            problems.AddRange(sameEvent.Select(handler => Problem.InMethod(handler.Method, Unsupported.TwoHandlers(sameEvent.Key))));
        }

        return handlers;
    }

    /// <summary>
    /// Adds a problem for every place in <paramref name="methods"/> (the program, with <paramref name="entryPoint"/>
    /// first) that breaks a rule of the <paramref name="handlers"/>: a call that starts an event no method is marked to
    /// handle, a wait or a new object (or an array on the heap, <paramref name="heapArrays"/>) in what a handler runs, a
    /// reference other than null stored where the collector reads references (<see cref="HandlerStores"/>), and every
    /// use of a static field that a handler and the rest of the program share (one of them writing it) when it
    /// is not volatile. The type initializers run before Main, before any interrupt can come, so what they alone do
    /// does not count.
    /// </summary>
    private static void CheckHandlers(IlMethod entryPoint, IReadOnlyList<IlMethod> methods,
        IReadOnlyList<InterruptHandler> handlers, List<Problem> problems, IReadOnlySet<IlInstruction> heapArrays)
    {
        var program = methods.ToHashSet();
        var main = Reach([entryPoint], program);
        var inHandlers = Reach(handlers.Select(handler => handler.Method), program, printedText: true);

        // a method marked for the event that breaks a rule has a problem of its own already
        var handled = Interrupts.FindMarked(entryPoint.Assembly).Select(marked => marked.Event).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        // the fields each side uses, and whether either writes them
        var mainFields = new HashSet<IlField>();
        var handlerFields = new HashSet<IlField>();
        var written = new HashSet<IlField>();
        foreach (var method in methods.Where(method => main.Contains(method) || inHandlers.Contains(method)))
        {
            foreach (var (instruction, field) in FieldUses(method))
            {
                if (main.Contains(method))
                {
                    mainFields.Add(field);
                }

                if (inHandlers.Contains(method))
                {
                    handlerFields.Add(field);
                }

                // through its address (ref field, a field of a struct field) it may be written too, unless it is
                // readonly: then only its type's initializer writes it, before Main
                if (instruction.OpCode is IlOpCode.Stsfld or IlOpCode.Ldsflda
                    && (field.Attributes & FieldAttributes.InitOnly) == 0)
                {
                    written.Add(field);
                }
            }
        }

        var shared = mainFields.Where(field => handlerFields.Contains(field) && written.Contains(field) && !IsVolatile(field))
            .ToHashSet();
        HashSet<IlMethod>? storing = null;

        // the places are in the program's own methods: a library substitute's calls count where the program calls it
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            // the collector runs with interrupts on: what a handler runs stores no reference but null (HandlerStores);
            // a library substitute's stores count where the program calls it
            var stores = new HashSet<IlInstruction>();
            IReadOnlySet<IlInstruction> printedBoxes = new HashSet<IlInstruction>();
            IReadOnlySet<IlInstruction> keptText = new HashSet<IlInstruction>();
            if (inHandlers.Contains(method))
            {
                storing ??= Storing(methods);
                stores.UnionWith(HandlerStores.Find(method).Concat(SubstituteStores(method, storing)));
                (printedBoxes, keptText) = HandlerText(method, program, heapArrays);
            }

            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                // ExternalFlash's Read, Write and Erase call its Size too (the library's range check): one problem a place;
                // so do Net's members (Connect by name resolves first, Receive reads the sender after), the access
                // point's and ESP-NOW's, one for each class
                var flashInHandler = false;
                HashSet<Unsupported>? networkInHandler = null;
                foreach (var external in RuntimeCalls(instruction))
                {
                    if (Interrupts.Starters.TryGetValue(external.DisplayName, out var started) && !handled.Contains(started))
                    {
                        problems.Add(Problem.At(method, instruction, Unsupported.Unhandled(started)));
                    }

                    if (inHandlers.Contains(method) && Interrupts.Waits.Contains(external.DisplayName))
                    {
                        if (external.DisplayName.StartsWith("ChipSharp.Runtime.ExternalFlash", StringComparison.Ordinal))
                        {
                            if (!flashInHandler)
                            {
                                problems.Add(Problem.At(method, instruction, Unsupported.ExternalFlashInHandler));
                                flashInHandler = true;
                            }

                            continue;
                        }

                        if (NetworkInHandler(external.DisplayName) is { } network)
                        {
                            if ((networkInHandler ??= []).Add(network))
                            {
                                problems.Add(Problem.At(method, instruction, network));
                            }

                            continue;
                        }

                        problems.Add(Problem.At(method, instruction, external.DisplayName == Interrupts.PulseIn
                            ? Unsupported.PulseInInHandler
                            : external.DisplayName.StartsWith("ChipSharp.Runtime.Storage", StringComparison.Ordinal)
                                ? Unsupported.StorageInHandler
                                : external.DisplayName.StartsWith("ChipSharp.Runtime.Ble", StringComparison.Ordinal)
                                    ? Unsupported.BleInHandler
                                    : external.DisplayName.StartsWith("ChipSharp.Runtime.Wifi", StringComparison.Ordinal)
                                        ? Unsupported.WifiInHandler
                                    : external.DisplayName.StartsWith("ChipSharp.Runtime.Ethernet", StringComparison.Ordinal)
                                        ? Unsupported.EthernetInHandler
                                        : external.DisplayName.StartsWith("ChipSharp.Runtime.Usb", StringComparison.Ordinal)
                                            ? Unsupported.UsbClassInHandler
                                        : external.DisplayName.StartsWith(SdBusRuntime.FunctionPrefix, StringComparison.Ordinal)
                                            ? Unsupported.SdBusInHandler
                                        : external.DisplayName.StartsWith(CameraBusRuntime.FunctionPrefix, StringComparison.Ordinal)
                                            ? Unsupported.CameraInHandler
                                            : Unsupported.WaitInHandler));
                    }
                }

                // the runtime stops a program that makes an object (an array on the heap too) in a handler: this finds
                // it before it runs
                if (inHandlers.Contains(method) && (ClassRules.Allocates(instruction) || heapArrays.Contains(instruction)
                    || LibraryAllocates(instruction, program, heapArrays) // WholeProgramPass.Collections.cs
                    || Boxes(instruction, method.Assembly) && !printedBoxes.Contains(instruction)
                    || keptText.Contains(instruction)))
                {
                    problems.Add(Problem.At(method, instruction, Unsupported.AllocationInHandler));
                }

                if (stores.Contains(instruction))
                {
                    problems.Add(Problem.At(method, instruction, Unsupported.ReferenceStoreInHandler));
                }
            }

            if (main.Contains(method) || inHandlers.Contains(method))
            {
                foreach (var (instruction, field) in FieldUses(method).Where(use => shared.Contains(use.Field)))
                {
                    problems.Add(Problem.At(method, instruction, Unsupported.NotVolatile(field)));
                }
            }
        }
    }

    /// <summary>
    /// The handler problem of a runtime function of Net, WifiAccessPoint, EspNow, ThreadNetwork or Zigbee (one message for each
    /// class, whichever of its functions a place runs); null for any other.
    /// </summary>
    private static Unsupported? NetworkInHandler(string external) =>
        external.StartsWith("ChipSharp.Runtime.Net", StringComparison.Ordinal) ? Unsupported.NetInHandler
        : external.StartsWith("ChipSharp.Runtime.AccessPoint", StringComparison.Ordinal) ? Unsupported.AccessPointInHandler
        : external.StartsWith("ChipSharp.Runtime.EspNow", StringComparison.Ordinal) ? Unsupported.EspNowInHandler
        : external.StartsWith("ChipSharp.Runtime.Thread", StringComparison.Ordinal) ? Unsupported.ThreadInHandler
        : external.StartsWith("ChipSharp.Runtime.Zigbee", StringComparison.Ordinal) ? Unsupported.ZigbeeInHandler
        : null;

    /// <summary>
    /// <paramref name="roots"/> and every method of <paramref name="program"/> they reach through calls (constructors
    /// too, see <see cref="ValueTypes.CalledMethod"/>), and through virtual calls what they can run on the objects the
    /// program makes (<see cref="VirtualDispatch"/>). With <paramref name="printedText"/> (what the handlers run), also
    /// the ToString that printed or kept text runs for a hole of a struct (its own) or an object (what its slot runs on
    /// the objects the program makes), which no instruction calls (see <see cref="PrintedText"/>).
    /// </summary>
    private static HashSet<IlMethod> Reach(IEnumerable<IlMethod> roots, HashSet<IlMethod> program, bool printedText = false)
    {
        var reached = new HashSet<IlMethod>();
        var pending = new Stack<IlMethod>(roots);
        VirtualDispatch? dispatch = null;
        Dictionary<string, HashSet<IlMethod>>? delegateTargets = null;
        while (pending.TryPop(out var method))
        {
            if (!reached.Add(method))
            {
                continue;
            }

            var instructions = method.Body?.Instructions ?? [];
            for (var i = 0; i < instructions.Count; i++)
            {
                if (ValueTypes.CalledMethod(instructions[i]) is { } callee && program.Contains(callee))
                {
                    pending.Push(callee);
                }

                if (VirtualMethods.CalledSlot(instructions, i) is { } slot)
                {
                    dispatch ??= VirtualDispatch.Of(program);
                    foreach (var target in dispatch.Targets(slot, null))
                    {
                        if (target.Method is { } overrider && program.Contains(overrider))
                        {
                            pending.Push(overrider);
                        }
                    }
                }

                // a delegate invoked runs what a delegate of its type may call (see Delegates)
                if (instructions[i] is { Operand: IlMethodOperand { Method: var invoked } }
                    && Delegates.IsInvoke(invoked, method.Assembly))
                {
                    dispatch ??= VirtualDispatch.Of(program);
                    delegateTargets ??= Delegates.TargetsByType(program, dispatch);
                    foreach (var target in delegateTargets.GetValueOrDefault(Delegates.Family(invoked.DeclaringType,
                        method.Assembly)) ?? [])
                    {
                        if (program.Contains(target))
                        {
                            pending.Push(target);
                        }
                    }
                }
            }

            if (printedText && instructions.Any(instruction => instruction.OpCode is IlOpCode.Call or IlOpCode.Callvirt
                or IlOpCode.Box))
            {
                var printed = PrintedText.Of(method);
                foreach (var piece in printed.Prints.Values.Concat(printed.Builds.Values).SelectMany(site => site.Pieces))
                {
                    if (piece.Value is { Definition: { } structType })
                    {
                        // a struct's own ToString (without one, ValueType's: its type's name, fixed text)
                        foreach (var own in structType.Methods.Where(m => m is
                            { Name: "ToString", IsStatic: false, Parameters.Count: 0 } && program.Contains(m)))
                        {
                            pending.Push(own);
                        }
                    }
                    else if (piece.Object is not null)
                    {
                        dispatch ??= VirtualDispatch.Of(program);
                        foreach (var target in dispatch.Targets(Boxing.ObjectSlot("ToString"), null))
                        {
                            if (target.Method is { } overrider && program.Contains(overrider))
                            {
                                pending.Push(overrider);
                            }
                        }
                    }
                }
            }
        }

        return reached;
    }

    /// <summary>True for a <c>box</c> of a value: it makes an object (see <see cref="Boxing"/>); one of a reference is the reference itself.</summary>
    private static bool Boxes(IlInstruction instruction, IlAssembly assembly) =>
        instruction is { OpCode: IlOpCode.Box, Operand: IlTypeOperand { Type: var type } }
        && !ObjectTypes.TryMapType(type, assembly, out _) && ValueTypes.WithoutModifiers(type) is not IlArrayType;

    /// <summary>
    /// What the text of <paramref name="method"/>, which a handler runs, makes. <c>Boxes</c>: the <c>box</c> instructions
    /// that make no object, a value boxed for a hole of printed text (<c>Console.WriteLine(Wifi.Address)</c>,
    /// <c>Console.WriteLine("{0}", count)</c>: <see cref="PrintedRole.Box"/>) that the print writes with no heap, which the
    /// translation keeps in a slot with no box made (Lowering/MethodLowering.PrintedText.cs). Such a hole is a number,
    /// bool, char or enum (or a nullable of one), or formatted text (DateTime, DateOnly, TimeOnly, ChipSharp.Hardware's
    /// IpAddress: <see cref="FormattedValues"/>) whose Print makes no object; a struct's box stays one (its ToString runs
    /// on the box). <c>Kept</c>: where kept text makes its string (<see cref="PrintedText.Builds"/>: <c>var s =
    /// $"..."</c>, a ToString, a Concat that is not printed straight away), an object made as <c>new</c> makes one; but
    /// not where it is fixed text (no part, or one literal).
    /// </summary>
    private static (HashSet<IlInstruction> Boxes, HashSet<IlInstruction> Kept) HandlerText(IlMethod method,
        HashSet<IlMethod> program, IReadOnlySet<IlInstruction> heapArrays)
    {
        var boxes = new HashSet<IlInstruction>();
        var instructions = method.Body?.Instructions ?? [];
        if (!instructions.Any(instruction => instruction.OpCode is IlOpCode.Box or IlOpCode.Call or IlOpCode.Callvirt))
        {
            return (boxes, []);
        }

        var printed = PrintedText.Of(method);
        foreach (var piece in printed.Prints.Values.SelectMany(site => site.Pieces))
        {
            if (piece is { Literal: null, Object: null, Value: null, Source.OpCode: IlOpCode.Box }
                && printed.Roles.GetValueOrDefault(piece.Source) == PrintedRole.Box
                && printed.Verdicts.GetValueOrDefault(piece.Source) is null
                && (piece.Formatted is not { } formatted || !PrintAllocates(formatted, program, heapArrays)))
            {
                boxes.Add(piece.Source);
            }
        }

        boxes.ExceptWith(printed.Builds.Values.SelectMany(site => site.Pieces).Select(piece => piece.Source));
        // kept text of no part or of one literal is that fixed text, no string made (Lowering/MethodLowering.KeptText.cs)
        return (boxes, [.. printed.Builds.Where(site => site.Value.Pieces is not ([] or [{ Literal: not null }]))
            .Select(site => site.Key)]);
    }

    /// <summary>True when the Print of <paramref name="formatted"/> (see <see cref="FormattedValues"/>), or what it calls, makes an object.</summary>
    private static bool PrintAllocates(IlTypeDefinition formatted, HashSet<IlMethod> program,
        IReadOnlySet<IlInstruction> heapArrays) =>
        FormattedValues.Print(formatted) is not { } print || !program.Contains(print)
        || Reach([print], program).Any(reached => (reached.Body?.Instructions ?? [])
            .Any(made => ClassRules.Allocates(made) || heapArrays.Contains(made)));

    /// <summary>The library substitutes among <paramref name="methods"/> that store references (themselves, or through the substitutes they call).</summary>
    private static HashSet<IlMethod> Storing(IReadOnlyList<IlMethod> methods)
    {
        var substitutes = methods.Where(LibrarySubstitutes.Defines).ToHashSet();
        var storing = substitutes.Where(method => HandlerStores.Find(method).Any()).ToHashSet();
        for (var grown = true; grown;)
        {
            grown = false;
            foreach (var method in substitutes.Where(method => !storing.Contains(method)))
            {
                if ((method.Body?.Instructions ?? []).Any(instruction =>
                    ValueTypes.CalledMethod(instruction) is { } callee && storing.Contains(callee)))
                {
                    storing.Add(method);
                    grown = true;
                }
            }
        }

        return storing;
    }

    /// <summary>The calls in <paramref name="method"/>, a method of the program, of a library substitute in <paramref name="storing"/>.</summary>
    private static IEnumerable<IlInstruction> SubstituteStores(IlMethod method, HashSet<IlMethod> storing) =>
        LibrarySubstitutes.Defines(method)
            ? []
            : (method.Body?.Instructions ?? []).Where(instruction =>
                ValueTypes.CalledMethod(instruction) is { } callee && storing.Contains(callee));

    /// <summary>
    /// The static fields of the program's own types that <paramref name="method"/> reads (ldsfld), writes (stsfld) or
    /// takes the address of (ldsflda: <c>ref field</c>, or a field of a struct in it).
    /// </summary>
    private static IEnumerable<(IlInstruction Instruction, IlField Field)> FieldUses(IlMethod method)
    {
        foreach (var instruction in method.Body?.Instructions ?? [])
        {
            if (instruction is
                {
                    OpCode: IlOpCode.Ldsfld or IlOpCode.Stsfld or IlOpCode.Ldsflda,
                    Operand: IlFieldOperand { Field.Definition: { IsStatic: true } field },
                })
            {
                yield return (instruction, field);
            }
        }
    }

    /// <summary>True for a C# <c>volatile</c> field: its type is required to be modified by IsVolatile.</summary>
    private static bool IsVolatile(IlField field)
    {
        for (var type = field.Type; type is IlModifiedType modified; type = modified.UnmodifiedType)
        {
            if (modified is
                {
                    IsRequired: true,
                    Modifier: IlNamedType { Namespace: "System.Runtime.CompilerServices", Name: "IsVolatile" },
                })
            {
                return true;
            }
        }

        return false;
    }
}
