using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Llvm;

/// <summary>
/// Writes one defined function as an LLVM <c>define</c>. Its local names are stable: parameters are <c>%p.name</c>,
/// slots <c>%s.name</c>, temporaries <c>%t0</c>, <c>%t1</c>, ... in block order, and blocks keep their TIR names
/// (made LLVM-safe like symbols). The first block, <c>allocas</c>, holds the slots and jumps to the TIR entry block.
/// A <c>nullcheck</c> ends an LLVM block in the middle of a TIR block: it branches to <c>null_reference</c>, one block at
/// the end of the function that calls the runtime's <see cref="LlvmHeap.NullReferenceSymbol"/>, or goes on in a block
/// of its own, <c>not_null</c>, <c>not_null_2</c>, ...
/// <para>
/// On an AVR (see <see cref="LlvmFlash"/>) an address of flash data is written twice: as the program's value (bit 15
/// set) and as a <c>ptr addrspace(1)</c> in flash, which the loads that read it take; a load through an address that
/// may be either calls the module's reader for its type.
/// </para>
/// </summary>
internal sealed class LlvmFunctionWriter
{
    /// <summary>The bytes from which the zero of a struct or an array is llvm.memset (see <see cref="StoreZero"/>).</summary>
    private const long LargeZero = 1024;

    /// <summary>
    /// What LLVM moves no read or write of memory others know across, in either direction: inline assembly without an
    /// instruction, which it must take to read and write any memory but the function's own variables. LLVM's volatile keeps
    /// volatile accesses in their order among themselves only: of <c>data[0] = 1; ready = 1; data[0] = 2;</c> it dropped the
    /// first write, and a handler that saw <c>ready</c> read what was there before. C# promises more: what comes before a
    /// volatile write is written by then, and what comes after a volatile read is read after it. So the fence is before each
    /// volatile write and after each volatile read of a program (<see cref="TirPointerStore.IsVolatile"/>), and on both sides of
    /// a struct's copy that others can write (<see cref="CopyInto"/>). A slot a try block writes needs none: it is volatile for
    /// the way back from an exception, and the function's own. It orders what LLVM does, not what another core sees: no target
    /// runs a program on two.
    /// </summary>
    private const string Fence = "call void asm sideeffect \"\", \"~{memory}\"()";

    private readonly TirFunction _function;
    private readonly LlvmTypes _types;
    private readonly IReadOnlyDictionary<TirFunction, string> _symbols;
    private readonly IReadOnlyDictionary<TirGlobal, string> _globals;
    private readonly IReadOnlyDictionary<TirTypeDescriptor, string> _typeDescriptors;
    private readonly StringBuilder _text;

    /// <summary>The declarations of the LLVM intrinsics the function calls, which the module writes once.</summary>
    private readonly ISet<string> _declarations;

    /// <summary>Every local name used so far; labels and values share one namespace in an LLVM function.</summary>
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>How each parameter and temporary is written as an operand, e.g. "%p.n", "%t3" or "42".</summary>
    private readonly Dictionary<TirValue, string> _values = [];

    /// <summary>
    /// How each address of flash data (on an AVR) is written as a flash address, a <c>ptr addrspace(1)</c>, e.g.
    /// "%t4" or "addrspacecast (ptr @Program_Digits to ptr addrspace(1))".
    /// </summary>
    private readonly Dictionary<TirValue, string> _flash = [];

    private readonly Dictionary<TirSlot, string> _slots = [];
    private readonly Dictionary<TirBlock, string> _labels = [];

    /// <summary>The values of the function that are in memory, whose address <see cref="_values"/> has.</summary>
    private readonly LlvmMemoryValues _inMemory;

    /// <summary>The places of <see cref="_inMemory"/> in the frame, e.g. "%value", "%value_2".</summary>
    private readonly List<string> _places = [];

    /// <summary>Where the function writes its result, for one that is a value in memory: "%result".</summary>
    private string? _result;

    /// <summary>
    /// On an AVR, the structs the function's calls pass their arguments in (<see cref="LlvmAvrCalls.TakesBlock(TirFunction,
    /// LlvmTypes)"/>), one for each struct type, e.g. "{ i32, %struct.Program_Big }" and "%call.arguments".
    /// </summary>
    private readonly Dictionary<string, string> _callBlocks = [];

    private int _nextTemporary;

    /// <summary>The label of the block that stops the program with NullReferenceException; null until a nullcheck needs it.</summary>
    private string? _nullReference;

    public LlvmFunctionWriter(TirFunction function, LlvmTypes types, IReadOnlyDictionary<TirFunction, string> symbols,
        IReadOnlyDictionary<TirGlobal, string> globals, IReadOnlyDictionary<TirTypeDescriptor, string> typeDescriptors,
        StringBuilder text, ISet<string> declarations)
    {
        _function = function;
        _types = types;
        _symbols = symbols;
        _globals = globals;
        _typeDescriptors = typeDescriptors;
        _text = text;
        _declarations = declarations;
        _inMemory = new LlvmMemoryValues(function, types);
    }

    /// <summary>On an AVR, <see cref="LlvmStackChecks.AvrOverflowJump"/>; null on any other target.</summary>
    public string? OverflowJump { get; init; }

    /// <summary>Where the function checks the stack: see <see cref="LlvmStackChecks"/>.</summary>
    public LlvmStackCheck StackCheck { get; init; }

    /// <summary>The line that clears the callee-saved registers before a call that collects (<see cref="LlvmCollectCalls"/>).</summary>
    public string? ForgetRegisters { get; init; }

    /// <summary>True when the core's division instructions trap on zero (<see cref="LlvmTrappingDivisions"/>).</summary>
    public bool TrappingDivisions { get; init; }

    /// <summary>
    /// True on Xtensa: a float (32 bits) becomes an unsigned integer through UTRUNC.S there, and llvm.fptoui.sat's own check
    /// (below 0.0, or NaN, is 0) lets -0.0 through to it. The Xtensa ISA reference (RC-2010.1, the Floating-Point
    /// Coprocessor Option's UTRUNC.S) gives 0x80000000 for a negative input, and Espressif's QEMU (and chipsim, which follows
    /// it) give 0 for -0.0; which the ESP32's and the ESP32-S3's FPU does is not documented. So -0.0 becomes +0.0 first, and
    /// (uint)(-0.0f) is 0, as in .NET, whatever the hardware does: a compare and a select, on these conversions only.
    /// </summary>
    public bool ClearsNegativeZero { get; init; }

    /// <summary>Where constant data is on the target: in a flash of its own on an AVR; null as on a target without.</summary>
    public LlvmFlash? Flash { get; init; }

    /// <summary>
    /// True when the function gets a byte on the stack, so that LLVM gives it a frame pointer: on an AVR, for a call that
    /// passes arguments on the stack (see <see cref="LlvmAvrCalls"/>).
    /// </summary>
    public bool HasFrame { get; init; }

    /// <summary>True on an AVR, whose C int has 16 bits: a call to the C library's memset is LLVM's llvm.memset there.</summary>
    public bool IsAvr { get; init; }

    /// <summary>True when LLVM must not inline the function: on an AVR, a large one with a loop (see <see cref="LlvmAvrCalls"/>).</summary>
    public bool StaysOutOfLine { get; init; }

    /// <summary>
    /// True on a target without unaligned access, where MemoryMarshal.Cast checks that a span starts where its new
    /// elements may be: an array on the stack (stackalloc, newarr of a constant length) is then aligned as the heap
    /// aligns every object, for elements of any type (see <see cref="SlotAlignment"/>).
    /// </summary>
    public bool AlignsArrays { get; init; }

    public void Write()
    {
        var allocas = Unique("allocas");
        foreach (var parameter in _function.Parameters)
        {
            _values[parameter] = "%" + Unique("p." + LlvmText.Name(parameter.Name));
        }

        foreach (var slot in _function.Slots)
        {
            _slots[slot] = "%" + Unique("s." + LlvmText.Name(slot.Name));
        }

        foreach (var block in _function.Blocks)
        {
            _labels[block] = Unique(LlvmText.Name(block.Name));
        }

        // internal: only chipsharp_entry and the exported functions are called from outside, so LLVM may inline and
        // drop the rest. nounwind: nothing unwinds yet, and without it ARM targets would want the C++ unwinder linked in.
        // a value in memory is read here and never written, and its address goes nowhere but to functions that take it so too
        // (one that C# changes is copied to a slot first): said, LLVM drops the copies it is passed as, where it may
        var takesBlock = IsAvr && LlvmAvrCalls.TakesBlock(_function, _types);
        var taken = takesBlock ? "%" + Unique("arguments") : "";
        var parameters = takesBlock ? $"ptr {taken}" : string.Join(", ", _function.Parameters.Select(parameter =>
            _types.IsInMemory(parameter.Type) ? $"ptr noalias readonly captures(none) {Value(parameter)}" : Typed(parameter)));
        if (_types.IsInMemory(_function.ReturnType))
        {
            _result = "%" + Unique("result");
            parameters = $"ptr noalias {_result}" + (parameters.Length > 0 ? ", " : "") + parameters;
        }

        var linkage = LlvmExports.Linkage(_function);
        var symbol = _symbols[_function];
        if (StackCheck is LlvmStackCheck.BeforeFrame or LlvmStackCheck.BeforeFrameAndSlots)
        {
            WriteStackCheck(linkage, symbol, parameters);
            (linkage, symbol) = ("internal ", symbol + LlvmStackChecks.FrameSuffix);
        }

        // the part with the frame stays out of line: inlined, its arrays would be in the frame of the function that checks,
        // or of its caller, whose stack pointer would be below them before the check
        var staysOutOfLine = StaysOutOfLine || StackCheck is LlvmStackCheck.BeforeFrame or LlvmStackCheck.BeforeFrameAndSlots;
        _text.Append(CultureInfo.InvariantCulture,
            $"define {linkage}{ReturnedType(_function.ReturnType)} @{symbol}({parameters}) nounwind" +
            $"{(staysOutOfLine ? " noinline" : "")}{Flash?.FunctionAttributes} {{\n");

        // LLVM's entry block cannot be a jump target, and TIR's may be (a loop at the very start of a method),
        // so the slots get a block of their own. Each starts at zero, like the locals of IL's ".locals init".
        _text.Append(allocas).Append(":\n");
        foreach (var slot in _function.Slots)
        {
            Line($"{_slots[slot]} = alloca {_types.Of(slot.Type)}, align {SlotAlignment(slot)}");
        }

        foreach (var place in _inMemory.Places)
        {
            _places.Add("%" + Unique("value"));
            Line($"{_places[^1]} = alloca {_types.Of(place)}, align {_types.Alignment(place)}");
        }

        if (IsAvr)
        {
            foreach (var arguments in _function.Blocks.SelectMany(code => code.Instructions).Select(BlockArguments)
                .OfType<IReadOnlyList<TirValue>>())
            {
                if (!_callBlocks.ContainsKey(BlockType(arguments)))
                {
                    _callBlocks.Add(BlockType(arguments), "%" + Unique("call.arguments"));
                    Line($"{_callBlocks[BlockType(arguments)]} = alloca {BlockType(arguments)}, align 1");
                }
            }
        }

        // here, in LLVM's entry block: after a check of the stack it would be a variable made as the program runs, and with one
        // of those LLVM makes room for each call's arguments right before it again, frame pointer or not
        var frame = HasFrame ? "%" + Unique("avr.frame") : null;
        if (frame is not null)
        {
            Line(LlvmAvrCalls.FrameVariable(frame));
        }

        if (takesBlock)
        {
            // each parameter's value, from the caller's struct before anything can change it: the function has a copy
            for (var i = 0; i < _function.Parameters.Count; i++)
            {
                var address = Temporary();
                Line($"{address} = getelementptr {BlockType(_function.Parameters)}, ptr {taken}, i32 0, i32 {i}");
                Line($"{Value(_function.Parameters[i])} = load {PassedType(_function.Parameters[i].Type)}, ptr {address}, align 1");
            }
        }

        string? stackOverflow = null;
        if (LlvmStackChecks.HasCheckInFrame(StackCheck))
        {
            var slots = Unique("slots");
            stackOverflow = CheckStack(slots);
            _text.Append('\n').Append(slots).Append(":\n");
        }

        foreach (var slot in _function.Slots)
        {
            Line(StoreZero(slot.Type, _slots[slot], _types.Alignment(slot.Type), isVolatile: false));
        }

        // a slot a try block writes (see TirSlot.IsVolatile) stays in memory: its address goes where LLVM cannot follow
        // it, so that no store to it, through its address too, is kept in a register or dropped, and every load after
        // an exception came back to the function reads it
        foreach (var slot in _function.Slots.Where(slot => slot.IsVolatile))
        {
            Line($"call void asm sideeffect \"\", \"r,~{{memory}}\"(ptr {_slots[slot]})");
        }

        if (frame is not null)
        {
            Line(LlvmAvrCalls.FrameStore(frame));
        }

        if (StackCheck == LlvmStackCheck.AfterSlots)
        {
            stackOverflow = CheckStack(_labels[_function.EntryBlock!]);
        }
        else
        {
            Line($"br {Label(_function.EntryBlock!)}");
        }

        foreach (var block in _function.Blocks)
        {
            _text.Append('\n').Append(_labels[block]).Append(":\n");
            foreach (var instruction in block.Instructions)
            {
                Write(instruction);
            }
        }

        if (_nullReference is not null)
        {
            _text.Append('\n').Append(_nullReference).Append(":\n");
            Line($"call void @{LlvmHeap.NullReferenceSymbol}()");
            Line("unreachable");
        }

        if (stackOverflow is not null)
        {
            _text.Append('\n').Append(stackOverflow).Append(":\n");
            Line(OverflowJump is { } jump && LlvmStackChecks.HasCheckInFrame(StackCheck)
                ? jump
                : $"call void @{LlvmStackChecks.OverflowSymbol}()");
            Line("unreachable");
        }

        _text.Append("}\n");
    }

    /// <summary>
    /// The check of a function in its own frame: goes on at <paramref name="next"/>, or to the block this returns, which
    /// calls <see cref="LlvmStackChecks.OverflowSymbol"/>.
    /// </summary>
    private string CheckStack(string next)
    {
        var (pointer, low, overflow) = ("%" + Unique("stack.pointer"), "%" + Unique("stack.low"), Unique("stack_overflow"));
        if (IsAvr && LlvmStackChecks.HasCheckInFrame(StackCheck))
        {
            WriteCheck(LlvmStackChecks.CheckBothEnds(pointer, low, overflow, next));
            _declarations.Add(LlvmStackChecks.TopDeclaration);
        }
        else
        {
            CheckStack(pointer, low, 0, overflow, next);
        }

        return overflow;
    }

    private void CheckStack(string pointer, string low, long bytes, string overflow, string next) =>
        WriteCheck(LlvmStackChecks.Check(pointer, low, bytes, _types.Of(TirType.NativeInt), overflow, next));

    private void WriteCheck(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            Line(line);
        }

        foreach (var declaration in LlvmStackChecks.Declarations)
        {
            _declarations.Add(declaration);
        }
    }

    /// <summary>
    /// The function under its own symbol, for one with large slots (<see cref="LlvmStackCheck.BeforeFrame"/>): it has none,
    /// checks that there is room for them, and calls the part that has them.
    /// </summary>
    private void WriteStackCheck(string linkage, string symbol, string parameters)
    {
        var returns = ReturnedType(_function.ReturnType);
        _text.Append($"define {linkage}{returns} @{symbol}({parameters}) nounwind{Flash?.FunctionAttributes} {{\ncheck:\n");
        CheckStack("%stack.pointer", "%stack.low", LlvmStackChecks.FrameBytes(_function, _types), "stack_overflow", "frame");
        _text.Append("\nframe:\n");
        var call = $"tail call {returns} @{symbol}{LlvmStackChecks.FrameSuffix}({parameters})";
        var isVoid = returns == "void";
        Line(isVoid ? call : $"%result = {call}");
        Line(isVoid ? "ret void" : $"ret {returns} %result");
        _text.Append("\nstack_overflow:\n");
        Line($"call void @{LlvmStackChecks.OverflowSymbol}()");
        Line("unreachable");
        _text.Append("}\n\n");
    }

    private void Write(TirInstruction instruction)
    {
        if (_inMemory.PlaceOf(instruction) is { } place)
        {
            _values[instruction] = _places[place];
        }

        switch (instruction)
        {
            case TirConst constant:
                // LLVM writes constants inline as operands, so a constant needs no instruction of its own
                _values[constant] = LlvmText.Constant(constant);
                break;

            case TirBinary binary:
                // IL throws DivideByZeroException on x / 0 and x % 0, and OverflowException on int.MinValue / -1
                // (and long.MinValue / -1, and the same with %); LLVM's sdiv, udiv, srem and urem make all of these
                // undefined behaviour, so the translation checks the divisor first (ChipSharp.Frontend's
                // DivisionFunctions) and a division reaches here only when it is safe.
                // Shift amounts need no check: C# compilers mask them below the operand width.
                if (binary.MayDivideZeroByZero)
                {
                    // a division clang 23.1 does not see into, which keeps 0 / 0 a NaN (see LlvmFloatDivision)
                    var type = _types.Of(binary.Type);
                    _declarations.Add(LlvmFloatDivision.Declaration(type));
                    Define(binary, LlvmFloatDivision.Call(type, Typed(binary.Left), Typed(binary.Right)));
                    break;
                }

                var arithmetic = LlvmOpcodes.Binary(binary.Op, binary.Type.IsFloat);
                var right = Value(binary.Right);
                if (TrappingDivisions && _types.Of(binary.Type) is var integer && LlvmTrappingDivisions.NeedsGuard(binary, integer))
                {
                    // the divisor through an asm that stays in this block, so that the division does too
                    right = Temporary();
                    Line($"{right} = {LlvmTrappingDivisions.Pinned(integer, Value(binary.Right))}");
                }

                Define(binary, $"{arithmetic} {Typed(binary.Left)}, {right}");
                break;

            case TirCompare compare:
                var comparison = LlvmOpcodes.Compare(compare.Op, compare.Left.Type.IsFloat);
                Define(compare, $"{comparison} {Typed(compare.Left)}, {Value(compare.Right)}");
                break;

            case TirConvert convert:
                Convert(convert);
                break;

            case TirLoad or TirPointerLoad when _types.IsInMemory(instruction.Type):
                if (!_inMemory.IsDirect(instruction))
                {
                    CopyInto(Value(instruction), _types.Alignment(instruction.Type), instruction, isVolatile: false, isOwn: true,
                        isShared: false);
                }

                break;

            case TirLoad load:
                Define(load, $"load {Volatile(load.Slot.IsVolatile)}{_types.Of(load.Type)}, {Address(load.Slot)}");
                break;

            case TirStore { Value: TirZero, Slot: var slot }:
                Line(StoreZero(slot.Type, _slots[slot], _types.Alignment(slot.Type), slot.IsVolatile));
                break;

            case TirStore store when _types.IsInMemory(store.Value.Type):
                CopyInto(_slots[store.Slot], _types.Alignment(store.Slot.Type), store.Value, store.Slot.IsVolatile, isOwn: true,
                    _inMemory.IsShared(store.Slot));
                break;

            case TirStore store:
                Line($"store {Volatile(store.Slot.IsVolatile)}{Typed(store.Value)}, {Address(store.Slot)}");
                break;

            case TirZero zero when _inMemory.PlaceOf(zero) is not null:
                // an argument, a value in memory
                Line(StoreZero(zero.Type, Value(zero), _types.Alignment(zero.Type), isVolatile: false));
                break;

            case TirZero zero:
                // written inline like a constant: 0, false, null or zeroinitializer
                _values[zero] = LlvmText.Zero(zero.Type);
                break;

            case TirSizeOf size:
                _values[size] = SizeConstant(size.OfType);
                break;

            case TirSlotAddress address:
                // the alloca is the slot's address already
                _values[address] = _slots[address.Slot];
                break;

            case TirGlobalAddress address:
                var global = _globals[address.Global];
                if (Memory(address) == TirMemory.Constants)
                {
                    _flash[address] = LlvmFlash.FlashAddress(global);
                    _values[address] = Flash!.Tagged("@" + global);
                }
                else
                {
                    _values[address] = "@" + global;
                }

                break;

            case TirPointerLoad load:
                // unaligned: align 1, which LLVM reads so that no chip faults (byte by byte on a Cortex-M0+)
                Define(load, Load(load.Type, load.Address, Value(load.Address), FlashValue(load.Address),
                    load.IsUnaligned ? 1 : _types.Alignment(load.Type), load.IsVolatile));
                if (load.IsVolatile)
                {
                    Line(Fence);
                }

                break;

            case TirPointerStore { Value: TirZero zero, IsVolatile: false } store:
                // C#'s default of a struct, a local's too, is written through its address; a volatile store stays a store, as
                // memset does not say how wide its writes are
                Line(StoreZero(zero.Type, Value(store.Address), store.IsUnaligned ? 1 : _types.Alignment(zero.Type),
                    isVolatile: false));
                break;

            case TirPointerStore { IsVolatile: false } store when _types.IsInMemory(store.Value.Type):
                CopyInto(Value(store.Address), store.IsUnaligned ? 1 : _types.Alignment(store.Value.Type), store.Value,
                    isVolatile: false, isOwn: false, _inMemory.IsShared(store.Address));
                break;

            case TirPointerStore store when _types.IsInMemory(store.Value.Type):
                // volatile: the elements one by one, as the store says; a copy does not say how wide its writes are
                var (wholeType, whole) = (_types.Of(store.Value.Type), LlvmText.Zero(store.Value.Type));
                if (store.Value is not TirZero)
                {
                    whole = Temporary();
                    Line($"{whole} = load {wholeType}, ptr {Value(store.Value)}, align {_types.Alignment(store.Value.Type)}");
                }

                Line(Fence);
                Line($"store volatile {wholeType} {whole}, {Typed(store.Address)}, " +
                    $"align {(store.IsUnaligned ? 1 : _types.Alignment(store.Value.Type))}");
                break;

            case TirPointerStore store:
                if (store.IsVolatile)
                {
                    Line(Fence);
                }

                Line($"store {Volatile(store.IsVolatile)}{Typed(store.Value)}, {Typed(store.Address)}, " +
                    $"align {(store.IsUnaligned ? 1 : _types.Alignment(store.Value.Type))}");
                break;

            case TirFieldAddress field:
                // no inbounds: TIR does not promise that the address is that of a struct LLVM knows about
                Define(field, $"getelementptr {_types.Of(field.StructType)}, {Typed(field.Address)}, i32 0, " +
                    $"i32 {field.FieldIndex}");
                DefineInFlash(field, field.Address, address => $"getelementptr {_types.Of(field.StructType)}, " +
                    $"ptr addrspace(1) {address}, i32 0, i32 {field.FieldIndex}");
                break;

            case TirElementAddress element:
                Define(element, $"getelementptr {_types.Of(element.ElementType)}, {Typed(element.Address)}, " +
                    $"{Typed(element.Index)}");
                DefineInFlash(element, element.Address, address => $"getelementptr {_types.Of(element.ElementType)}, " +
                    $"ptr addrspace(1) {address}, {Typed(element.Index)}");
                break;

            case TirPtrToInt toInteger:
                Define(toInteger, $"ptrtoint {Typed(toInteger.Address)} to {_types.Of(toInteger.Type)}");
                break;

            case TirIntToPtr toPointer:
                Define(toPointer, $"inttoptr {Typed(toPointer.Value)} to ptr");
                break;

            case TirNewObject allocation:
                _declarations.Add(LlvmHeap.Declaration(LlvmHeap.NewObjectSymbol, _types));
                Define(allocation, $"call ptr @{LlvmHeap.NewObjectSymbol}(ptr {Descriptor(allocation.TypeDescriptor)})");
                break;

            case TirNewArray allocation:
                _declarations.Add(LlvmHeap.Declaration(LlvmHeap.NewArraySymbol, _types));
                Define(allocation, $"call ptr @{LlvmHeap.NewArraySymbol}(ptr {Descriptor(allocation.TypeDescriptor)}, " +
                    $"{Typed(allocation.Length)})");
                break;

            case TirNullCheck check:
                NullCheck(check);
                break;

            case TirArrayLength length:
                var lengthOffset = _types.Layout.ArrayLengthOffset;
                var lengthAddress = Temporary();
                Line($"{lengthAddress} = getelementptr i8, {Typed(length.Array)}, i32 {lengthOffset}");
                string? lengthInFlash = null;
                if (Memory(length.Array) == TirMemory.Constants)
                {
                    lengthInFlash = Temporary();
                    Line($"{lengthInFlash} = getelementptr i8, ptr addrspace(1) {_flash[length.Array]}, i32 {lengthOffset}");
                }

                Define(length, Load(TirType.I32, length.Array, lengthAddress, lengthInFlash,
                    _types.Alignment(TirType.I32), isVolatile: false));
                break;

            case TirArrayData data:
                Define(data, $"getelementptr i8, {Typed(data.Array)}, i32 {_types.Layout.ArrayDataOffset}");
                DefineInFlash(data, data.Array,
                    address => $"getelementptr i8, ptr addrspace(1) {address}, i32 {_types.Layout.ArrayDataOffset}");
                break;

            case TirArrayObject arrayObject:
                Define(arrayObject, $"getelementptr i8, {Typed(arrayObject.Data)}, i32 -{_types.Layout.ArrayDataOffset}");
                DefineInFlash(arrayObject, arrayObject.Data,
                    address => $"getelementptr i8, ptr addrspace(1) {address}, i32 -{_types.Layout.ArrayDataOffset}");
                break;

            case TirTypeOf typeOf:
                // the header: the descriptor's address, as the program has it
                Define(typeOf, Load(TirType.Ptr, typeOf.Reference, Value(typeOf.Reference), FlashValue(typeOf.Reference),
                    _types.Alignment(TirType.Ptr), isVolatile: false));
                break;

            case TirTypeAddress address:
                _values[address] = Descriptor(address.TypeDescriptor);
                if (Memory(address) == TirMemory.Constants)
                {
                    _flash[address] = LlvmFlash.FlashAddress(_typeDescriptors[address.TypeDescriptor]);
                }

                break;

            case TirFunctionAddress address:
                // a function's symbol is its address (a ptr addrspace(1) on an AVR, the same bits as a ptr)
                _values[address] = _types.FunctionAddress(_symbols[address.Function]);
                break;

            case TirCall call when IsAvr && call.Callee.Kind == TirFunctionKind.External
                && _symbols[call.Callee] == "memset" && call.Arguments.Count == 3:
                // the C library's memset takes its value as a C int, which has 16 bits on an AVR, not TIR's i32: LLVM's
                // own llvm.memset calls it the AVR's way (or sets small blocks itself), and gives back nothing, so the
                // call's result is the destination, as memset's is
                var memsetValue = Temporary();
                Line($"{memsetValue} = trunc {Typed(call.Arguments[1])} to i8");
                var memset = Memset(call.Arguments[2].Type);
                Line($"call void @{memset}({Typed(call.Arguments[0])}, i8 {memsetValue}, {Typed(call.Arguments[2])}, " +
                    "i1 false)");
                if (call.HasResult)
                {
                    _values[call] = Value(call.Arguments[0]);
                }

                break;

            case TirCall { Callee.MakesStruct: true } call when call.Arguments.All(IsConstant) && IsOnlyPassedOn(call):
                // an array value of constants for another function, e.g. a format: LLVM passes constants on to functions first
                // of all, before it inlines the call that would make this one. Behind a check of the stack (LlvmStackChecks:
                // the part with the frame stays out of line) that is their only way in: Console.WriteLine(DateTime.Now)
                // brought every format a date has along, 10 KB on the Uno
                _values[call] = $"{{ {string.Join(", ", call.Arguments.Select(Typed))} }}";
                break;

            case TirCall call:
                // TODO: no signext/zeroext on arguments yet. Calls between ChipSharp functions do not need them,
                // and the runtime's functions take i32 and i64 only; a C function taking a bool, i8 or i16 would.
                var arguments = Arguments(call);
                var callText = $"call {ReturnedType(call.Type)} @{_symbols[call.Callee]}({arguments})" +
                    (call.Callee.ReturnsTwice ? " returns_twice" : "");
                if (ForgetRegisters is { } forget && call.Callee.Kind == TirFunctionKind.External
                    && LlvmCollectCalls.Collects(_symbols[call.Callee]))
                {
                    Line(forget);
                }

                if (call.HasResult && !_types.IsInMemory(call.Type))
                {
                    Define(call, callText);
                }
                else
                {
                    Line(callText);
                }

                break;

            case TirCallIndirect call:
                // the address is a defined function's, from a method table: the same convention as a direct call; on an
                // AVR, the call goes through flash's address space, where the functions are
                var callee = Value(call.Callee);
                if (_types.ProgramAddressSpace != 0)
                {
                    var function = Temporary();
                    Line($"{function} = addrspacecast ptr {callee} to {_types.FunctionPointer}");
                    callee = function;
                }

                var indirectText = $"call {ReturnedType(call.Type)} {callee}" +
                    $"({Arguments(call)})";
                if (call.HasResult && !_types.IsInMemory(call.Type))
                {
                    Define(call, indirectText);
                }
                else
                {
                    Line(indirectText);
                }

                break;

            case TirReturn { Value: null }:
                Line("ret void");
                break;

            case TirReturn { Value: { } value } when _result is not null:
                if (value is TirZero)
                {
                    Line(StoreZero(value.Type, _result, _types.Alignment(value.Type), isVolatile: false));
                }
                else
                {
                    CopyInto(_result, _types.Alignment(value.Type), value, isVolatile: false, isOwn: true, isShared: false);
                }

                Line("ret void");
                break;

            case TirReturn { Value: { } value }:
                Line($"ret {Typed(value)}");
                break;

            case TirJump jump:
                Line($"br {Label(jump.Target)}");
                break;

            case TirBranch branch:
                Line($"br {Typed(branch.Condition)}, {Label(branch.WhenTrue)}, {Label(branch.WhenFalse)}");
                break;

            default:
                throw new ChipSharpException(
                    $"Function '{_function.Name}': the llvm code generator does not support '{instruction}' yet.");
        }
    }

    /// <summary>
    /// The arguments of a call as an operand list; on an AVR, for a call that takes them in a struct
    /// (<see cref="LlvmAvrCalls"/>), the lines that fill it, and its address.
    /// </summary>
    private string Arguments(TirInstruction call)
    {
        var result = _types.IsInMemory(call.Type) ? [$"ptr {Value(call)}"] : Array.Empty<string>();
        if (!IsAvr || BlockArguments(call) is not { } arguments)
        {
            return string.Join(", ", result.Concat(call.Operands.Skip(call is TirCallIndirect ? 1 : 0).Select(Typed)));
        }

        var type = BlockType(arguments);
        for (var i = 0; i < arguments.Count; i++)
        {
            var address = Temporary();
            Line($"{address} = getelementptr {type}, ptr {_callBlocks[type]}, i32 0, i32 {i}");
            Line($"store {Typed(arguments[i])}, ptr {address}, align 1");
        }

        return string.Join(", ", result.Append($"ptr {_callBlocks[type]}"));
    }

    /// <summary>The arguments of a call that passes them in a struct; null for any other instruction.</summary>
    private IReadOnlyList<TirValue>? BlockArguments(TirInstruction instruction) => instruction switch
    {
        TirCall call when LlvmAvrCalls.TakesBlock(call.Callee, _types) => call.Arguments,
        TirCallIndirect call when LlvmAvrCalls.TakesBlock(call.Type, call.Arguments, _types) => call.Arguments,
        _ => null,
    };

    private string BlockType(IReadOnlyList<TirValue> arguments) =>
        $"{{ {string.Join(", ", arguments.Select(argument => PassedType(argument.Type)))} }}";

    /// <summary>What a function that returns <paramref name="type"/> returns: nothing, for a value in memory.</summary>
    private string ReturnedType(TirType type) => _types.IsInMemory(type) ? "void" : _types.Of(type);

    /// <summary>What a parameter of <paramref name="type"/> takes: the address of a value in memory, any other as it is.</summary>
    private string PassedType(TirType type) => _types.IsInMemory(type) ? "ptr" : _types.Of(type);

    /// <summary>
    /// Copies the bytes of <paramref name="value"/>, a value in memory, or those a direct load reads
    /// (<see cref="LlvmMemoryValues.IsDirect"/>), or a load whose place <paramref name="target"/> is.
    /// <para>
    /// A copy from or to memory that others can reach has a fence before and after it: inline assembly without an instruction,
    /// which LLVM must take to read and write any memory but the function's own variables. So the bytes that others can reach
    /// are read, or written, between the two, and the original may be another from there on: LLVM cannot read it again in place
    /// of the copy, nor build the copy in it before its time. It holds for any write LLVM cannot see, as the assembly may be any
    /// of them, an interrupt handler of the module included. No address goes to the assembly: given that of the copy, LLVM had
    /// to keep every byte of it (the tests' Structs/Large took 1271 bytes of stack on the Uno for 155); so it keeps what the
    /// function uses, read there and then, and drops the copies between its variables as before.
    /// </para>
    /// </summary>
    /// <param name="target">Where to.</param>
    /// <param name="align">The alignment the target has.</param>
    /// <param name="value">What to copy.</param>
    /// <param name="isVolatile">True for a target whose bytes are written each time (a slot a try block writes).</param>
    /// <param name="isOwn">
    /// True for a target that no address of the program reaches into the middle of: a slot of the function, or a place that
    /// only this function and its caller know. The source is then the same bytes, or others.
    /// </param>
    /// <param name="isShared">True for a target that others can reach (<see cref="LlvmMemoryValues.IsShared(TirValue)"/>).</param>
    private void CopyInto(string target, int align, TirValue value, bool isVolatile, bool isOwn, bool isShared)
    {
        var sharesSource = false;
        var (type, size) = (_types.Of(value.Type), LlvmText.Integer(_types.Layout.SizeOf(value.Type)));
        var length = _types.Of(TirType.NativeInt);
        var (source, sourceAlign, mayOverlap) = (_values.GetValueOrDefault(value) ?? "", _types.Alignment(value.Type), false);
        var isDirect = _inMemory.IsDirect(value);
        if (isDirect || (value is TirLoad or TirPointerLoad && source == target))
        {
            switch (value)
            {
                case TirLoad load:
                    source = _slots[load.Slot];
                    sharesSource = _inMemory.IsShared(load.Slot);
                    isVolatile |= load.Slot.IsVolatile;
                    mayOverlap = !isOwn;
                    break;

                case TirPointerLoad load when load.IsVolatile:
                    var whole = Temporary();
                    Line($"{whole} = load volatile {type}, {Typed(load.Address)}, align {(load.IsUnaligned ? 1 : sourceAlign)}");
                    Line(Fence);
                    Line($"store {type} {whole}, ptr {target}, align {align}");
                    return;

                case TirPointerLoad load:
                    source = Value(load.Address);
                    sharesSource = _inMemory.IsShared(load.Address);
                    sourceAlign = load.IsUnaligned ? 1 : sourceAlign;
                    mayOverlap = isDirect;
                    if (Memory(load.Address) == TirMemory.Constants
                        || (Memory(load.Address) == TirMemory.Unknown && Flash!.MayBeFlash(load.Address)))
                    {
                        // the runtime's memcpy reads flash where bit 15 of the address says so
                        _declarations.Add($"declare ptr @memcpy(ptr, ptr, {length}) nounwind" +
                            Flash!.DeclarationAttributes("memcpy"));
                        Line($"call ptr @memcpy(ptr {target}, ptr {source}, {length} {size})");
                        return;
                    }

                    break;
            }
        }

        var isFenced = sharesSource || isShared;
        if (isFenced)
        {
            Line(Fence);
        }

        var copy = $"llvm.{(mayOverlap ? "memmove" : "memcpy")}.p0.p0.{length}";
        _declarations.Add($"declare void @{copy}(ptr, ptr, {length}, i1 immarg)");
        Line($"call void @{copy}(ptr align {align} {target}, ptr align {sourceAlign} {source}, {length} {size}, " +
            $"i1 {(isVolatile ? "true" : "false")})");
        if (isFenced)
        {
            Line(Fence);
        }
    }

    /// <summary>
    /// trunc, sext or zext between integers (a bool is always zero-extended: it converts to 0 or 1), sitofp or
    /// uitofp, fpext or fptrunc. A float becomes an integer through llvm.fptosi.sat or llvm.fptoui.sat, which
    /// saturate as TIR (and .NET) do, where fptosi and fptoui would give poison. Converting between two types LLVM
    /// sees as the same (e.g. nint and i64 on a 64-bit target) writes nothing: the result is the value itself.
    /// </summary>
    private void Convert(TirConvert convert)
    {
        var (from, to) = (convert.Value.Type, convert.Type);
        if (_types.Of(from) == _types.Of(to))
        {
            _values[convert] = Value(convert.Value);
            return;
        }

        var (unsigned, widens) = (convert.IsUnsigned, _types.Bits(to) > _types.Bits(from));
        if (from.IsFloat && !to.IsFloat)
        {
            var intrinsic = $"llvm.fpto{(unsigned ? "u" : "s")}i.sat.{_types.Of(to)}.f{_types.Bits(from)}";
            _declarations.Add($"declare {_types.Of(to)} @{intrinsic}({_types.Of(from)})");
            var value = Typed(convert.Value);
            if (unsigned && ClearsNegativeZero && _types.Bits(from) == 32)
            {
                // -0.0 (and +0.0) == 0.0: either becomes +0.0, which UTRUNC.S converts to 0 (see ClearsNegativeZero)
                var (isZero, cleared) = (Temporary(), Temporary());
                Line($"{isZero} = fcmp oeq {value}, 0.0");
                Line($"{cleared} = select i1 {isZero}, {_types.Of(from)} 0.0, {value}");
                value = $"{_types.Of(from)} {cleared}";
            }

            Define(convert, $"call {_types.Of(to)} @{intrinsic}({value})");
            return;
        }

        var opcode = (from.IsFloat, to.IsFloat) switch
        {
            (false, false) when from == TirType.Bool => "zext",
            (false, false) => widens ? unsigned ? "zext" : "sext" : "trunc",
            (false, true) when from == TirType.Bool => "uitofp",
            (false, true) => unsigned ? "uitofp" : "sitofp",
            _ => widens ? "fpext" : "fptrunc",
        };

        Define(convert, $"{opcode} {Typed(convert.Value)} to {_types.Of(to)}");
    }

    /// <summary>Writes "%tN = <paramref name="body"/>" and remembers %tN as the instruction's value.</summary>
    private void Define(TirInstruction instruction, string body)
    {
        var name = Temporary();
        _values[instruction] = name;
        Line($"{name} = {body}");
    }

    /// <summary>The next temporary's name, %tN, for a value that is not a TIR instruction's.</summary>
    private string Temporary() => "%" + Unique("t" + _nextTemporary++.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// A type descriptor's address as an operand, e.g. <c>@type.Program_Node</c> (with bit 15 set on an AVR, where the
    /// descriptor is in flash).
    /// </summary>
    private string Descriptor(TirTypeDescriptor type) =>
        Flash is { } flash ? flash.Address(_typeDescriptors[type], flash.InFlash(type)) : "@" + _typeDescriptors[type];

    /// <summary>Where <paramref name="address"/> points, for a load through it: see <see cref="LlvmFlash.MemoryOf"/>.</summary>
    private TirMemory Memory(TirValue address) => Flash?.MemoryOf(address) ?? TirMemory.Variables;

    /// <summary>The flash address of <paramref name="address"/> when it points to flash data; null when it does not.</summary>
    private string? FlashValue(TirValue address) => Memory(address) == TirMemory.Constants ? _flash[address] : null;

    /// <summary>
    /// For an address of flash data, its flash address too: <paramref name="body"/> (a getelementptr on a ptr
    /// addrspace(1)) of the flash address of <paramref name="from"/>, the address it is made from.
    /// </summary>
    private void DefineInFlash(TirValue address, TirValue from, Func<string, string> body)
    {
        if (Memory(address) == TirMemory.Constants)
        {
            var name = Temporary();
            _flash[address] = name;
            Line($"{name} = {body(_flash[from])}");
        }
    }

    /// <summary>
    /// What reads a <paramref name="type"/> at <paramref name="address"/>: <c>load i32, ptr %t3, align 4</c>; on an AVR,
    /// from flash (<c>load i32, ptr addrspace(1) %t4, align 1</c>) for flash data, and through the module's reader for
    /// an address that may be either (<c>call i32 @chipsharp.read.i32(ptr %t3)</c>); as on any target for RAM.
    /// </summary>
    /// <param name="type">What to read.</param>
    /// <param name="address">The TIR value that says where it points (the address, or the object a field is in).</param>
    /// <param name="value">The address read, as the program has it.</param>
    /// <param name="inFlash">The address read in flash, when it points to flash data.</param>
    /// <param name="align">The alignment the load may count on.</param>
    /// <param name="isVolatile">True for a read that must happen exactly as written.</param>
    private string Load(TirType type, TirValue address, string value, string? inFlash, int align, bool isVolatile)
    {
        var typeText = _types.Of(type);
        return Memory(address) switch
        {
            TirMemory.Constants => $"load {Volatile(isVolatile)}{typeText}, ptr addrspace(1) {inFlash}, align {align}",
            TirMemory.Unknown when Flash!.MayBeFlash(address) => $"call {typeText} @{Flash.Read(type, isVolatile)}(ptr {value})",
            _ => $"load {Volatile(isVolatile)}{typeText}, ptr {value}, align {align}",
        };
    }

    /// <summary>
    /// nullcheck: a branch to the function's <c>null_reference</c> block when the ref is null, else on into a block of its
    /// own, where the rest of the TIR block goes.
    /// </summary>
    private void NullCheck(TirNullCheck check)
    {
        _nullReference ??= Unique("null_reference");
        _declarations.Add(LlvmHeap.Declaration(LlvmHeap.NullReferenceSymbol, _types));
        var isNull = Temporary();
        var notNull = Unique("not_null");
        Line($"{isNull} = icmp eq {Typed(check.Reference)}, null");
        Line($"br i1 {isNull}, label %{_nullReference}, label %{notNull}");
        _text.Append('\n').Append(notNull).Append(":\n");
    }

    private static string Volatile(bool isVolatile) => isVolatile ? "volatile " : "";

    /// <summary>The size of a type on the target as an i32 constant; sizeof reads its 32 bits as unsigned.</summary>
    private string SizeConstant(TirType type)
    {
        var size = _types.Layout.SizeOf(type);
        return size <= uint.MaxValue
            ? LlvmText.Integer((int)(uint)size)
            : throw new ChipSharpException($"Function '{_function.Name}': {type} takes {size} bytes, more than " +
                "sizeof's 32 bits can count.");
    }

    private string Value(TirValue value) => _values[value];

    /// <summary>True for a value that is a constant of LLVM's: a number, null, the address of a global.</summary>
    private static bool IsConstant(TirValue value) => value is TirConst or TirZero or TirGlobalAddress;

    /// <summary>True for a value that calls take as an argument, and nothing else uses.</summary>
    private bool IsOnlyPassedOn(TirValue value) => _function.Blocks.SelectMany(block => block.Instructions)
        .Where(user => user.Operands.Contains(value)).All(user => user is TirCall);

    /// <summary>A value as an operand; for one in memory, its address.</summary>
    private string Typed(TirValue value) => $"{PassedType(value.Type)} {Value(value)}";

    /// <summary>A slot as the address of a load or store, e.g. "ptr %s.sum, align 4".</summary>
    private string Address(TirSlot slot) => $"ptr {_slots[slot]}, align {_types.Alignment(slot.Type)}";

    /// <summary>
    /// What writes the zero of <paramref name="type"/> at <paramref name="address"/>: a store, or for a struct or an array of
    /// <see cref="LargeZero"/> bytes or more, llvm.memset of its size, a number as wide as an address (16 bits on an AVR),
    /// e.g. <c>call void @llvm.memset.p0.i32(ptr align 1 %s.buffer, i8 0, i32 4096, i1 false)</c>. LLVM takes a store of a
    /// whole array apart, element by element, before it makes a memset of it, in a time that grows faster than the array: a
    /// program that zeroes a byte[16384] took clang 26 seconds on the ESP32, and 0.07 with llvm.memset. The machine code
    /// calls the runtime's memset for a zero this large either way, but for a volatile one (into a slot a try block writes):
    /// LLVM stored its elements one by one, 6 KB of code for 1 KB of zeros on the Pico. A struct that is a value in memory
    /// (<see cref="LlvmTypes.IsInMemory"/>) is cleared so whatever its size: from a store of the whole, LLVM takes the struct
    /// and every copy of it apart, byte by byte (54 KB of code for a few copies of one of 420 bytes on an AVR, now 3.6).
    /// </summary>
    private string StoreZero(TirType type, string address, int align, bool isVolatile)
    {
        var isInMemory = type.Kind == TirTypeKind.Struct && _types.IsInMemory(type);
        if (!type.IsAggregate || (_types.Layout.SizeOf(type) < LargeZero && !isInMemory))
        {
            return $"store {Volatile(isVolatile)}{_types.Of(type)} {LlvmText.Zero(type)}, ptr {address}, align {align}";
        }

        var size = LlvmText.Integer(_types.Layout.SizeOf(type));
        return $"call void @{Memset(TirType.NativeInt)}(ptr align {align} {address}, i8 0, " +
            $"{_types.Of(TirType.NativeInt)} {size}, i1 {(isVolatile ? "true" : "false")})";
    }

    /// <summary>The name of llvm.memset for a size of type <paramref name="size"/>, which the module then declares.</summary>
    private string Memset(TirType size)
    {
        var name = $"llvm.memset.p0.{_types.Of(size)}";
        _declarations.Add($"declare void @{name}(ptr, i8, {_types.Of(size)}, i1 immarg)");
        return name;
    }

    /// <summary>
    /// The alignment of a slot: its type's; for an array where <see cref="AlignsArrays"/>, also that of the most aligned
    /// value (8 bytes), as an array on the heap has it, so that MemoryMarshal.Cast of a span of it to longs or doubles
    /// finds it aligned for them, as .NET's stackalloc is. On a chip whose stack is aligned less (RV32E's 4 bytes),
    /// LLVM aligns the frame of such a function itself.
    /// </summary>
    private int SlotAlignment(TirSlot slot) => AlignsArrays && slot.Type is TirArrayType
        ? Math.Max(_types.Alignment(slot.Type), _types.Alignment(TirType.I64))
        : _types.Alignment(slot.Type);

    private string Label(TirBlock block) => $"label %{_labels[block]}";

    private void Line(string line) => _text.Append("  ").Append(line).Append('\n');

    /// <summary><paramref name="wanted"/>, or with _2, _3, ... after it when that is taken.</summary>
    private string Unique(string wanted)
    {
        var name = wanted;
        for (var n = 2; !_taken.Add(name); n++)
        {
            name = wanted + "_" + n.ToString(CultureInfo.InvariantCulture);
        }

        return name;
    }
}
