namespace ChipSharp.Library;

// ChipSharp's System.Runtime.CompilerServices.InlineArray2<T> to InlineArray16<T> (.NET 10): the inline arrays Roslyn
// keeps a collection expression of 2 to 16 elements in when it makes it into a span (Span<byte> data = [1, 2, count];),
// and the arguments of a params ReadOnlySpan<T> parameter. Each is N elements of T in a row, on the stack of the method
// whose local it is, as .NET lays it out ([InlineArray(N)]: "Inline arrays", C# 12 feature specification). C# reads and
// writes them only through the helpers of the program's <PrivateImplementationDetails>, which are compiler intrinsics
// (src/ChipSharp.Frontend/InlineArrays.cs), so a substitute needs its one field and nothing else. Roslyn makes one of
// its own in the program for more than 16 elements (<>y__InlineArray17`1), with the same attribute.

#pragma warning disable CS0169 // the element field: C# repeats it N times, and reads it only through the helpers

/// <summary>Two elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray2&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray2<>))]
[System.Runtime.CompilerServices.InlineArray(2)]
internal struct InlineArray2<T>
{
    private T _element0;
}

/// <summary>Three elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray3&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray3<>))]
[System.Runtime.CompilerServices.InlineArray(3)]
internal struct InlineArray3<T>
{
    private T _element0;
}

/// <summary>Four elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray4&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray4<>))]
[System.Runtime.CompilerServices.InlineArray(4)]
internal struct InlineArray4<T>
{
    private T _element0;
}

/// <summary>Five elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray5&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray5<>))]
[System.Runtime.CompilerServices.InlineArray(5)]
internal struct InlineArray5<T>
{
    private T _element0;
}

/// <summary>Six elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray6&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray6<>))]
[System.Runtime.CompilerServices.InlineArray(6)]
internal struct InlineArray6<T>
{
    private T _element0;
}

/// <summary>Seven elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray7&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray7<>))]
[System.Runtime.CompilerServices.InlineArray(7)]
internal struct InlineArray7<T>
{
    private T _element0;
}

/// <summary>Eight elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray8&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray8<>))]
[System.Runtime.CompilerServices.InlineArray(8)]
internal struct InlineArray8<T>
{
    private T _element0;
}

/// <summary>Nine elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray9&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray9<>))]
[System.Runtime.CompilerServices.InlineArray(9)]
internal struct InlineArray9<T>
{
    private T _element0;
}

/// <summary>Ten elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray10&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray10<>))]
[System.Runtime.CompilerServices.InlineArray(10)]
internal struct InlineArray10<T>
{
    private T _element0;
}

/// <summary>Eleven elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray11&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray11<>))]
[System.Runtime.CompilerServices.InlineArray(11)]
internal struct InlineArray11<T>
{
    private T _element0;
}

/// <summary>Twelve elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray12&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray12<>))]
[System.Runtime.CompilerServices.InlineArray(12)]
internal struct InlineArray12<T>
{
    private T _element0;
}

/// <summary>Thirteen elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray13&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray13<>))]
[System.Runtime.CompilerServices.InlineArray(13)]
internal struct InlineArray13<T>
{
    private T _element0;
}

/// <summary>Fourteen elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray14&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray14<>))]
[System.Runtime.CompilerServices.InlineArray(14)]
internal struct InlineArray14<T>
{
    private T _element0;
}

/// <summary>Fifteen elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray15&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray15<>))]
[System.Runtime.CompilerServices.InlineArray(15)]
internal struct InlineArray15<T>
{
    private T _element0;
}

/// <summary>Sixteen elements of <typeparamref name="T"/> in a row: .NET 10's InlineArray16&lt;T&gt;.</summary>
[Substitute(typeof(System.Runtime.CompilerServices.InlineArray16<>))]
[System.Runtime.CompilerServices.InlineArray(16)]
internal struct InlineArray16<T>
{
    private T _element0;
}
