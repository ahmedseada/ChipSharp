using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>What spans (<see cref="Spans"/>) cannot do yet, in C# words.</summary>
internal sealed partial record Unsupported
{
    public static readonly Unsupported SpanOfArrayEscapes = Heap(
        "a span of an array that leaves the method that creates the array (returned, or stored where the caller " +
        "sees it)", false,
        "For now, keep the span in the method that creates the array; the methods it calls can take the span as a " +
        "parameter, and return it.");

    public static readonly Unsupported SpanReuse = Heap(
        "a span of an array or of stackalloc made in a loop while a span or reference made there before may still be " +
        "in use", false, "For now, make the array or the stackalloc once, before the loop, and reuse it.");

    public static readonly Unsupported SpanToArray = Heap("copying a span into a new array (ToArray)", false,
        "For now, copy it into an array of your own with CopyTo.");

    public static readonly Unsupported SpansOfReferences = Heap("spans of strings, objects or arrays", true,
        "For now, use spans of numbers, bools, structs or enums.");

    public static readonly Unsupported StackallocSizes = new("stackalloc of a size known only when the program runs",
        false, "For now, give it a constant size, such as stackalloc byte[16].");

    public static readonly Unsupported StackallocPointers = new("stackalloc into a pointer (int* p = stackalloc int[4])",
        false, "For now, make a span of it: Span<int> buffer = stackalloc int[4];");

    public static readonly Unsupported StackallocInitializers = new(
        "a stackalloc initializer that branches (stackalloc int[] { c ? 1 : 2 })", false,
        "For now, store the elements one by one after the stackalloc.");

    /// <summary>
    /// A collection expression as a span (or a <c>params</c> span's arguments) whose elements ChipSharp cannot keep in an
    /// inline array, when what its elements need says nothing (see <see cref="ForCollectionExpression"/>).
    /// </summary>
    public static readonly Unsupported SpanCollectionExpressions = new(
        "collection expressions as spans of these elements", true,
        "For now, use a span of numbers, bools, chars, enums or structs (Span<int> s = [1, 2, count];), or an array.");

    public static readonly Unsupported PointerSpans = new("spans of pointers (new Span<T>(void*, int))", true,
        "For now, use stackalloc or an array.");

    /// <summary>
    /// An inline array (a collection expression as a span, a <c>params</c> span's arguments, ChipSharp.Hardware's
    /// <c>Bytes16</c>, a struct marked <c>[InlineArray]</c>) in a build for the interpreter (<c>host-vm</c>, or
    /// <c>--engine interpreter</c>), which keeps the C# it had: see <see cref="StackBufferRules"/>.
    /// </summary>
    public static Unsupported StackBuffersInterpreted(string target) => Rule(
        "inline arrays (a collection expression as a span, Span<byte> data = [1, 2, count];, the arguments of a params " +
        "span, Bytes16 and the other buffers of ChipSharp.Hardware, a struct marked [InlineArray]) are the native " +
        $"code's only, and this build of the target '{target}' is for the interpreter",
        "Build the program to native code (--engine native): the interpreter keeps the C# it had. There, use stackalloc " +
        "(Span<byte> data = stackalloc byte[] { 1, 2, count };) or an array.");

    /// <summary>
    /// MemoryMarshal.Read, Write, AsBytes or Cast of a type that is not plain data: <paramref name="type"/> as C# writes
    /// it, and why (e.g. "the field Person.Name has type string"). .NET throws ArgumentException there when the program
    /// runs; ChipSharp says so when it compiles.
    /// </summary>
    public static Unsupported MemoryMarshalOf(string type, string why) => Rule(
        $"MemoryMarshal reads and writes as bytes only values with no references in them, laid out as C# lays them " +
        $"out by default, and {type} is not one ({why})",
        "Read and write numbers, bools, enums and structs of them, without [StructLayout(Pack = ...)].");

    /// <summary>
    /// The feature of a span type that cannot be compiled: what its elements need (<c>Span&lt;char&gt;</c> is characters,
    /// a span of strings or objects holds references); null when its elements are fine.
    /// </summary>
    public static Unsupported? ForSpan(IlType element, IlAssembly assembly) =>
        StackArrays.TryMapElementType(element, assembly, out _) ? null
        // a span of references views an array on the heap (or a list's), on a target with one
        : HeapArrays.IsReferenceElement(element, assembly) ? HeapUse(SpansOfReferences)
        : WholeProgramPass.ForArrayElement(element, assembly) is var unsupported && unsupported == ArraysOfReferences
            ? SpansOfReferences
            : unsupported;

    /// <summary>
    /// What keeps one of the InlineArray structs of System.Runtime.CompilerServices (<c>InlineArray3&lt;T&gt;</c>, which
    /// C# makes a collection expression into a span with, and a <c>params</c> span's arguments) from compiling, when
    /// ChipSharp has no struct for it: what its elements need (a heap for strings or objects, ...), else
    /// <see cref="SpanCollectionExpressions"/>. Null for any other type.
    /// </summary>
    public static Unsupported? ForCollectionExpression(IlType type, IlAssembly assembly) =>
        ValueTypes.WithoutModifiers(type) is IlGenericInstanceType
        {
            Definition: IlNamedType { Namespace: "System.Runtime.CompilerServices", IsDefinedInThisAssembly: false } named,
            Arguments: [var element],
        } && named.Name.StartsWith("InlineArray", StringComparison.Ordinal)
            ? ForSpan(StackArrays.Primitive(element), assembly) ?? SpanCollectionExpressions
            : null;
}
