using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend;

/// <summary>
/// The part of an assembly ChipSharp compiles: its entry point and every method the entry point can reach,
/// already checked against <see cref="SupportedSubset"/> by the whole-program pass. The IL-to-TIR translation reads it.
/// </summary>
/// <remarks>
/// One shared rule: the entry point may take a <c>string[] args</c> it never reads (C#'s top-level statements
/// produce one). The whole-program pass accepts it only when no instruction loads it, and the translation
/// leaves that parameter out of the TIR function.
/// </remarks>
public sealed class IlProgram
{
    private IReadOnlyList<IlMethod>? _typeInitializers;
    private StaticArrays? _staticArrays;
    private HeapArrays? _heapArrays;

    public IlProgram(IlAssembly assembly, IReadOnlyList<IlMethod> methods)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(methods);
        if (methods.Count == 0)
        {
            throw new ArgumentException("A program has at least its entry point.", nameof(methods));
        }

        Assembly = assembly;
        Methods = methods;
    }

    public IlAssembly Assembly { get; }

    /// <summary>The method the program starts with; always the first of <see cref="Methods"/>.</summary>
    public IlMethod EntryPoint => Methods[0];

    /// <summary>
    /// Every method of the program the entry point can reach, itself included: the entry point first, then in the
    /// order they are first called. Each appears once. Library calls (see <see cref="KnownExternals"/>) are not in it.
    /// The initializers (<c>.cctor</c>) of the types the program uses are in it too, where their type is first used, and
    /// so are the <see cref="InterruptHandlers"/>, right after the entry point, and the methods they reach.
    /// </summary>
    public IReadOnlyList<IlMethod> Methods { get; }

    /// <summary>
    /// The methods the chip runs when an event happens (see <see cref="Interrupts"/>), at most one per event, each among
    /// <see cref="Methods"/>. Nothing in the program needs to call them.
    /// </summary>
    public IReadOnlyList<InterruptHandler> InterruptHandlers { get; init; } = [];

    /// <summary>
    /// True when the target reads and writes values at any address (its capability "unalignedAccess"; true when the
    /// program is not for one target): else MemoryMarshal.Cast checks that the span it gives starts where its elements
    /// may be (see <see cref="Spans"/>).
    /// </summary>
    public bool UnalignedAccess { get; init; } = true;

    /// <summary>
    /// The narrowing the TIR gets once it is translated (see <see cref="TargetNarrowing"/>): arithmetic in 8 or 16 bits
    /// where that gives C#'s result, on an 8-bit chip; null (when the program is not for one target, too) for none.
    /// </summary>
    public Ir.Optimizations.TirNarrowingOptions? Narrowing { get; init; }

    /// <summary>
    /// The order of a number's bytes on the target, which <c>BitConverter.IsLittleEndian</c> gives; null when the program
    /// is not for one target: the program then finds it out when it starts.
    /// </summary>
    public Endianness? Endian { get; init; }

    /// <summary>
    /// The runtime functions that are constants of the target, with their numbers (<see cref="TargetConstants"/>): the
    /// translation writes the number in place of a call. None when the program is not for one target, or is for the
    /// interpreter, which calls them.
    /// </summary>
    public IReadOnlyDictionary<string, long> Constants { get; init; } = new Dictionary<string, long>();

    /// <summary>
    /// The line end of the text the library makes (<see cref="LineEnds"/>), the target's: "\r\n" unless its file says
    /// "lineEnd": "lf". The translation folds the bodies with it, as the whole-program pass did.
    /// </summary>
    public string LineEnd { get; init; } = LineEnds.CarriageReturnLineFeed;

    /// <summary>
    /// True when the program catches exceptions (it has a catch, and its target's code generator compiles one): its
    /// methods are those of catch mode (see <see cref="ExceptionFrames"/>), which the translation keeps to.
    /// </summary>
    public bool Catches { get; init; }

    /// <summary>
    /// In a program that catches, the runtime's failures its catches can take: each one's place in
    /// <see cref="ExceptionFrames.FailureTypes"/> and the library method that makes its exception, among
    /// <see cref="Methods"/>.
    /// </summary>
    internal IReadOnlyList<(int Kind, IlMethod Maker)> Failures { get; init; } = [];

    /// <summary>
    /// The type initializers among <see cref="Methods"/> (static field initializers and static constructors), in the
    /// order the program runs them when it starts, before the entry point (see <see cref="StaticInitialization"/>):
    /// those of the types the entry point uses, then those of the types only the interrupt handlers use.
    /// </summary>
    public IReadOnlyList<IlMethod> TypeInitializers => _typeInitializers ??=
        StaticInitialization.RunOrder(Methods, InterruptHandlers.Select(handler => handler.Method));

    /// <summary>
    /// The arrays in static fields of <see cref="Methods"/> (see <see cref="Frontend.StaticArrays"/>): constant tables
    /// and static fixed arrays, globals that need no heap.
    /// </summary>
    internal StaticArrays StaticArrays => _staticArrays ??= StaticArrays.Find(Methods);

    /// <summary>
    /// The array parameters of <see cref="Methods"/> that are kept, and those that may be null (see
    /// <see cref="Frontend.HeapArrays"/>): what decides, with each method's own IL, which arrays are on the heap.
    /// </summary>
    internal HeapArrays HeapArrays => _heapArrays ??= HeapArrays.Find(Methods, StaticArrays);
}
