using System.Diagnostics.CodeAnalysis;

namespace ChipSharp.Library;

/// <summary>
/// The runtime functions of a throw in a program that catches (Exceptions.Thrown.Throw). In
/// src/ChipSharp.Runtime.Shared/chipsharp_catch.c, which a program with a catch is built with; the failures' own
/// (NullReference) in every runtime's failures file.
/// </summary>
internal static partial class Runtime
{
    /// <summary>
    /// Goes to the catch that takes <paramref name="exception"/>, through the finally blocks in between, when one of the
    /// try blocks running has one (its type, or a filter, which then decides); returns when none has.
    /// </summary>
    public static void Raise(object exception) => throw (Exception)exception;

    /// <summary>
    /// The exception nothing catches is about to be said: what the program writes of it until it stops is written as it
    /// comes (a failure on the way too, as without a catch), not kept to be thrown.
    /// </summary>
    public static void Uncaught()
    {
    }

    /// <summary>NullReferenceException: <c>throw null</c>.</summary>
    [DoesNotReturn]
    public static void NullReference() => throw new NullReferenceException();
}
