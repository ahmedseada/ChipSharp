namespace ChipSharp.Library.Exceptions;

/// <summary>
/// What C#'s <c>throw</c> does in a program ChipSharp compiles. ChipSharp's translation makes every <c>throw</c> a call
/// of one of these two:
/// <list type="bullet">
/// <item><see cref="Unhandled"/>, in a program without a <c>catch</c>: a thrown exception is one nothing catches, and
/// the program stops as .NET stops it then, without running a finally block: it prints "Unhandled exception. " and the
/// exception's <c>ToString()</c> (an override too; .NET's stack trace after it is not there), on standard error with
/// exit code 1 on a PC, over UART0 and at a breakpoint on a chip; <c>throw null</c> stops with .NET's
/// NullReferenceException.</item>
/// <item><see cref="Throw"/>, in a program with one (also C#'s <c>throw;</c>): the runtime looks for a catch that takes
/// the exception among the try blocks running (src/ChipSharp.Runtime.Shared/chipsharp_catch.c) and goes there,
/// through the finally blocks in between; when none does, the program stops as above.</item>
/// </list>
/// </summary>
internal static class Thrown
{
    public static void Unhandled(Exception exception) => Runtime.Unhandled(exception.ToString());

    /// <summary>
    /// A throw in a program that catches: <c>throw null</c> is .NET's NullReferenceException, which the runtime's
    /// failure throws in its turn; an exception a catch takes never comes back from <see cref="Runtime.Raise"/>; one
    /// nothing takes stops the program as <see cref="Unhandled"/> does, its text written as it is made.
    /// </summary>
    public static void Throw(Exception exception)
    {
        if (exception is null)
        {
            Runtime.NullReference();
        }

        Runtime.Raise(exception);
        Runtime.Uncaught();
        Runtime.Unhandled(exception.ToString());
    }
}
