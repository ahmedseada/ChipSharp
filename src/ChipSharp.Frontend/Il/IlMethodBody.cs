namespace ChipSharp.Frontend.Il;

/// <summary>
/// The IL of a method: its instructions in order, its locals, its stack depth and its exception-handling regions.
/// Every branch and switch target is the offset of one of <see cref="Instructions"/>.
/// </summary>
public sealed class IlMethodBody
{
    internal IlMethodBody(IlMethod method, int maxStack, bool initLocals, int codeSize, IReadOnlyList<IlLocal> locals,
        IReadOnlyList<IlInstruction> instructions, IReadOnlyList<IlExceptionRegion> exceptionRegions,
        IlFrames? frames = null)
    {
        Method = method;
        MaxStack = maxStack;
        InitLocals = initLocals;
        CodeSize = codeSize;
        Locals = locals;
        Instructions = instructions;
        ExceptionRegions = exceptionRegions;
        Frames = frames ?? IlFrames.None;
    }

    /// <summary>
    /// In a program that catches exceptions, the handler frames of the method's try blocks, once
    /// <see cref="ExceptionFrames"/> has made its exception regions plain IL (then <see cref="ExceptionRegions"/> is
    /// empty); none in any other body.
    /// </summary>
    public IlFrames Frames { get; }

    public IlMethod Method { get; }

    /// <summary>The most values the evaluation stack holds at once, as the compiler declared it.</summary>
    public int MaxStack { get; }

    /// <summary>True when the locals start zeroed (C# always sets it unless told to skip it).</summary>
    public bool InitLocals { get; }

    /// <summary>The length of the IL in bytes.</summary>
    public int CodeSize { get; }

    /// <summary>The local variables, by number. Their names live in the PDB, so they print as V_0, V_1, ...</summary>
    public IReadOnlyList<IlLocal> Locals { get; }

    /// <summary>The instructions in order of offset.</summary>
    public IReadOnlyList<IlInstruction> Instructions { get; }

    /// <summary>The try regions and their handlers, innermost first, as the metadata lists them.</summary>
    public IReadOnlyList<IlExceptionRegion> ExceptionRegions { get; }

    /// <summary>The index in <see cref="Instructions"/> of the instruction that starts at <paramref name="offset"/>, or -1.</summary>
    public int IndexOf(int offset)
    {
        int low = 0, high = Instructions.Count - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var at = Instructions[middle].Offset;
            if (at == offset)
            {
                return middle;
            }

            if (at < offset)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return -1;
    }
}

/// <summary>A local variable: its number and its type. <c>ToString()</c> writes e.g. "int32 V_0".</summary>
public sealed record IlLocal(int Index, IlType Type)
{
    public override string ToString() => $"{Type} V_{Index}";
}

/// <summary>What kind of handler an exception-handling region has.</summary>
public enum IlExceptionRegionKind
{
    /// <summary><c>catch (T)</c>: runs when the exception is a <see cref="IlExceptionRegion.CatchType"/>.</summary>
    Catch,

    /// <summary><c>catch when (...)</c>: the filter at <see cref="IlExceptionRegion.FilterOffset"/> decides.</summary>
    Filter,

    /// <summary><c>finally</c>: runs however the try region is left.</summary>
    Finally,

    /// <summary>Runs only when the try region is left by an exception (C# never emits it).</summary>
    Fault,
}

/// <summary>
/// A try region and its handler, as offsets into the method's IL. The ends are exclusive: an end is the offset of
/// the first instruction after the region, or the code size.
/// </summary>
public sealed record IlExceptionRegion(
    IlExceptionRegionKind Kind,
    int TryOffset,
    int TryLength,
    int HandlerOffset,
    int HandlerLength,
    IlType? CatchType,
    int? FilterOffset)
{
    public int TryEnd => TryOffset + TryLength;

    public int HandlerEnd => HandlerOffset + HandlerLength;
}

/// <summary>
/// A try block's handler frame in a program that catches exceptions (see <see cref="ExceptionFrames"/>): where control
/// enters it, the frame is set up (the runtime's <c>chipsharp_try_enter</c>), and an exception that a catch of it may
/// take comes back to that place, then goes on at <paramref name="Landing"/> with the exception in the local
/// <paramref name="ExceptionLocal"/>.
/// </summary>
/// <param name="Index">Its number among the method's frames.</param>
/// <param name="TryOffset">Where the try block starts: its first instruction, which sets the frame up.</param>
/// <param name="TryEnd">Where it ends (exclusive): an instruction from TryOffset up to here is inside it.</param>
/// <param name="Landing">The IL that goes on when an exception came: the tests of the catch clauses, or the finally.</param>
/// <param name="ExceptionLocal">The local (an object) the exception is put in when it comes.</param>
/// <param name="Catches">
/// The types its catch clauses take, for the runtime's search of a frame that takes an exception: null for a frame
/// that takes none (a finally, a fault: the exception passes through it); a null type for anything (a catch with no type
/// or of Exception, a filter).
/// </param>
public sealed record IlFrame(int Index, int TryOffset, int TryEnd, int Landing, int ExceptionLocal,
    IReadOnlyList<IlType?>? Catches)
{
    /// <summary>True when an instruction at <paramref name="offset"/> is inside the try block.</summary>
    public bool Contains(int offset) => offset >= TryOffset && offset < TryEnd;
}

/// <summary>
/// The handler frames of a body (see <see cref="IlMethodBody.Frames"/>), and what its instructions added after its IL
/// do for them: <paramref name="Pops"/>, the frames each takes off the chain before it goes on (a leave out of their try
/// blocks), and <paramref name="Origins"/>, the instruction of the method's own IL that one of them stands for, whose try
/// blocks it is in.
/// </summary>
public sealed record IlFrames(IReadOnlyList<IlFrame> List, IReadOnlyDictionary<int, IReadOnlyList<int>> Pops,
    IReadOnlyDictionary<int, int> Origins)
{
    /// <summary>A body with no frames.</summary>
    public static IlFrames None { get; } = new([], new Dictionary<int, IReadOnlyList<int>>(), new Dictionary<int, int>());

    public int Count => List.Count;
}
