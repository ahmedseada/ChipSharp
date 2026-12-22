using System.Runtime.CompilerServices;
using ChipSharp.Frontend.Il;
using ChipSharp.Ir;

namespace ChipSharp.Frontend;

/// <summary>
/// Inline arrays: structs marked <c>[InlineArray(N)]</c>, whose one instance field C# repeats N times, so a value of one
/// holds N elements in a row, on the stack of the method whose local it is (or in the field, the static field or the
/// object it is in). They are how C# makes a collection expression into a span (<c>Span&lt;byte&gt; data = [1, 2,
/// count];</c>), the arguments of a <c>params ReadOnlySpan&lt;T&gt;</c> parameter, and buffers of a fixed size
/// (ChipSharp.Hardware's <c>Bytes16</c>), with no heap and no <c>stackalloc</c>.
/// </summary>
/// <remarks>
/// <para>
/// The layout (<see cref="ValueTypes.StructType"/>): the TIR struct of an inline array of N elements of T has one field,
/// named as its element field (<c>_element0</c>), of <c>[N x T]</c> (a bool element as its byte, as in an array): N
/// times T's size, aligned as T, as .NET lays it out ("Inline arrays", C# 12 feature specification,
/// https://learn.microsoft.com/dotnet/csharp/language-reference/proposals/csharp-12.0/inline-arrays). IL that names the
/// element field itself (<c>ldfld</c>, <c>stfld</c>, <c>ldflda</c> in the struct's own members) reaches element 0.
/// </para>
/// <para>
/// The structs: the program's own (and its libraries'), those Roslyn makes in the program for a collection expression of
/// more than 16 elements (<c>&lt;&gt;y__InlineArray17`1</c>), and .NET 10's <c>System.Runtime.CompilerServices.InlineArray2</c>
/// to <c>InlineArray16</c>, which ChipSharp.Library has substitutes of (src/ChipSharp.Library/InlineArrays.cs), with the
/// same attribute.
/// </para>
/// <para>
/// What C# reads and writes an inline array with: the helpers Roslyn puts in the program's
/// <c>&lt;PrivateImplementationDetails&gt;</c> (<see cref="Helper"/>), which are compiler intrinsics here (see
/// <see cref="Spans.Call"/>), not methods to compile: their bodies use <c>Unsafe.As</c> and <c>Unsafe.Add</c>, which
/// ChipSharp does not have for a program. A reference to one is not linked to its definition
/// (<see cref="LibrarySubstitutes.Link(IlAssembly, IlMethodReference)"/>), so nothing reaches or compiles it:
/// <list type="bullet">
/// <item><c>InlineArrayAsSpan&lt;TBuffer, TElement&gt;(ref TBuffer, int length)</c> and <c>InlineArrayAsReadOnlySpan</c>:
/// the span of the first <c>length</c> elements, <c>{ address, length }</c>; C# gives N, or the number of elements a
/// collection expression has;</item>
/// <item><c>InlineArrayElementRef&lt;TBuffer, TElement&gt;(ref TBuffer, int index)</c> and <c>InlineArrayElementRefReadOnly</c>:
/// a reference to element <c>index</c>, unchecked as in .NET (<c>Unsafe.Add</c>): C# calls it only with a constant index
/// it has checked, and in a <c>foreach</c> over the elements; any other index goes through the span (<c>buffer[i]</c> is
/// <c>InlineArrayAsSpan(ref buffer, N)[i]</c>), whose indexer checks it;</item>
/// <item><c>InlineArrayFirstElementRef&lt;TBuffer, TElement&gt;(ref TBuffer)</c> and <c>InlineArrayFirstElementRefReadOnly</c>:
/// a reference to element 0, the struct's own address.</item>
/// </list>
/// C#'s rules for ref structs keep such a span (or reference) from outliving the inline array it views, as they keep a
/// span of a local; a collection expression's own is safe in the block it is in, so a loop that makes one again makes it
/// in the same local, with nothing left that views the one before.
/// </para>
/// </remarks>
internal static class InlineArrays
{
    /// <summary>The attribute that makes a struct an inline array: <c>[InlineArray(N)]</c>.</summary>
    public const string AttributeType = "System.Runtime.CompilerServices.InlineArrayAttribute";

    /// <summary>The type Roslyn puts its helpers in.</summary>
    public const string HelperType = "<PrivateImplementationDetails>";

    private static readonly ConditionalWeakTable<IlTypeDefinition, StrongBox<int>> Lengths = new();

    /// <summary>The TIR structs made for inline arrays (<see cref="ValueTypes.StructType"/>), for <see cref="StackBuffers"/>.</summary>
    private static readonly ConditionalWeakTable<TirStructType, object> Made = new();

    /// <summary>Notes that <paramref name="structType"/> is the TIR struct of an inline array.</summary>
    public static void Register(TirStructType structType) => Made.AddOrUpdate(structType, Made);

    /// <summary>True for the TIR struct of an inline array (see <see cref="Register"/>).</summary>
    public static bool IsStructOfInlineArray(TirStructType structType) => Made.TryGetValue(structType, out _);

    /// <summary>
    /// N, for a struct marked <c>[InlineArray(N)]</c> (an instance of a generic one is marked where its generic definition
    /// is); null for any other type.
    /// </summary>
    public static int? Length(IlTypeDefinition type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var definition = type.GenericDefinition ?? type;
        var length = Lengths.GetValue(definition, static definition => new StrongBox<int>(
            definition.Assembly.FindAttributes(definition, AttributeType) is [{ Arguments: [int n] }] ? n : 0)).Value;
        return length != 0 ? length : null;
    }

    /// <summary>True for a struct marked <c>[InlineArray(N)]</c>.</summary>
    public static bool IsInlineArray(IlTypeDefinition type) => Length(type) is not null;

    /// <summary>
    /// The inline array <paramref name="type"/> names (modifiers looked through), with its length and element type as a
    /// signature names it; null for any other type.
    /// </summary>
    public static (IlTypeDefinition Definition, int Length, IlType Element)? Of(IlType type, IlAssembly assembly)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(assembly);
        return ValueTypes.Definition(type, assembly) is { } definition && ValueTypes.IsStruct(definition)
            && Length(definition) is { } length && ElementField(definition) is { } field
            ? (definition, length, StackArrays.Primitive(ValueTypes.WithoutModifiers(field.Type)))
            : null;
    }

    /// <summary>
    /// True for a type that is an inline array or holds one: a struct with a field (or a field of a field, ...) of an
    /// inline array's type, or a reference to one of these.
    /// </summary>
    public static bool Holds(IlType type, IlAssembly assembly) => Holds(type, assembly, 0);

    /// <summary>The one instance field an inline array has, which C# repeats; null when it has not exactly one.</summary>
    public static IlField? ElementField(IlTypeDefinition type) =>
        ValueTypes.InstanceFields(type).ToList() is [var field] ? field : null;

    /// <summary>
    /// The one TIR field of an inline array of <paramref name="length"/> elements whose element field is
    /// <paramref name="name"/> of <paramref name="element"/>: <c>[length x element]</c>, a bool as its byte (see the
    /// remarks).
    /// </summary>
    public static List<(string Name, TirType Type)> Fields(string name, TirType element, int length) =>
        [(name, new TirArrayType(Storage(element), length))];

    /// <summary>
    /// The TIR type an element of an inline array has in memory, as an array's or a span's: a bool is a byte holding 0 or
    /// 1, as IL's <c>ldind.u1</c> and <c>stind.i1</c> read and write it; any other type as it is.
    /// </summary>
    public static TirType Storage(TirType element) => element == TirType.Bool ? TirType.I8 : element;

    /// <summary>The TIR array an inline array's struct (<see cref="ValueTypes.StructType"/>) holds its elements in.</summary>
    public static TirArrayType Elements(TirStructType inlineArray) => (TirArrayType)inlineArray.Fields[0].Type;

    /// <summary>
    /// What a call of one of Roslyn's helpers for inline arrays does (see the remarks), its element type
    /// (<c>TElement</c>) and, as <see cref="SpanCall.Target"/>, the inline array's (<c>TBuffer</c>); null for any other
    /// method. The helpers are recognized by their place and name (they are the program's own generic methods, but no
    /// reference to them is linked to them).
    /// </summary>
    public static SpanCall? Helper(IlMethodReference method)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (!IsHelperName(method) || method.GenericArguments is not [var buffer, var element])
        {
            return null;
        }

        var operation = (method.Name, method.ParameterTypes.Count) switch
        {
            ("InlineArrayAsSpan" or "InlineArrayAsReadOnlySpan", 2) => SpanOperation.InlineArraySpan,
            ("InlineArrayElementRef" or "InlineArrayElementRefReadOnly", 2) => SpanOperation.InlineArrayElement,
            ("InlineArrayFirstElementRef" or "InlineArrayFirstElementRefReadOnly", 1) => SpanOperation.InlineArrayFirstElement,
            _ => (SpanOperation?)null,
        };
        return operation is { } known ? new SpanCall(known, StackArrays.Primitive(element), buffer) : null;
    }

    /// <summary>
    /// True for a reference to one of Roslyn's helpers for inline arrays in <c>&lt;PrivateImplementationDetails&gt;</c>,
    /// by its place and name, linked to its definition or not.
    /// </summary>
    public static bool IsHelperName(IlMethodReference method) =>
        method is
        {
            HasThis: false, GenericArguments.Count: 2,
            DeclaringType: IlNamedType { Name: HelperType, Namespace: "", DeclaringType: null, IsDefinedInThisAssembly: true },
        }
        && method.Name.StartsWith("InlineArray", StringComparison.Ordinal);

    private static bool Holds(IlType type, IlAssembly assembly, int depth)
    {
        if (ValueTypes.WithoutModifiers(type) is IlByRefType reference)
        {
            return Holds(reference.ElementType, assembly, depth);
        }

        if (depth > 8 || ValueTypes.Definition(type, assembly) is not { } definition || !ValueTypes.IsStruct(definition))
        {
            return false;
        }

        return IsInlineArray(definition)
            || ValueTypes.InstanceFields(definition).Any(field => Holds(field.Type, definition.Assembly, depth + 1));
    }
}
