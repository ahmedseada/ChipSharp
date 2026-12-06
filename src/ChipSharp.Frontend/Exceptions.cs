using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend;

/// <summary>
/// C#'s <c>throw</c>. In a program without a <c>catch</c>, a thrown exception is one nothing catches, so the program
/// stops as .NET stops it then, printing "Unhandled exception. " and the exception's <c>ToString()</c> (standard error
/// and exit code 1 on a PC, UART0 and a breakpoint on a chip), and runs no finally block (see <see cref="TryFinally"/>).
/// In a program with one (<see cref="ExceptionFrames.Catches"/>), the exception goes to the catch that takes it, through
/// the finally blocks in between, and stops the program the same way when none does.
/// <list type="bullet">
/// <item>The exceptions are objects of ChipSharp.Library's substitutes for .NET's (<c>Exceptions/*.cs</c>:
/// <c>Exception</c>, <c>InvalidOperationException</c>, <c>ArgumentException</c> with its parameter's name,
/// <c>KeyNotFoundException</c>, ...), with .NET's messages; the program's own exception classes derive from them like
/// from any class (<see cref="ObjectTypes.Class"/>), overriding <c>Message</c> or <c>ToString</c> too.</item>
/// <item>A <c>throw</c> is a call of ChipSharp.Library's <c>Exceptions.Thrown.Unhandled</c>, or in a program that
/// catches of <c>Exceptions.Thrown.Throw</c> (<see cref="Thrower"/>), which the whole-program pass reaches from every
/// method that throws.</item>
/// </list>
/// An exception is an object, so a <c>throw</c> needs a heap.
/// </summary>
internal static class Exceptions
{
    /// <summary>ChipSharp.Library's class of what a throw does.</summary>
    public const string ThrownType = "ChipSharp.Library.Exceptions.Thrown";

    /// <summary>ChipSharp.Library's class of the runtime's failures made exceptions (ExceptionFrames.FailureTypes).</summary>
    public const string FailuresType = "ChipSharp.Library.Exceptions.Failures";

    private static readonly Lazy<IlMethod> Unhandled = new(() => Thrown("Unhandled"));

    private static readonly Lazy<IlMethod> Throw = new(() => Thrown("Throw"));

    /// <summary>
    /// The library method every <c>throw</c> calls with the exception: Thrown.Unhandled, which stops the program; in a
    /// program that catches, Thrown.Throw, which goes to the catch that takes it.
    /// </summary>
    public static IlMethod Thrower => ExceptionFrames.Catches ? Throw.Value : Unhandled.Value;

    /// <summary>The method <paramref name="instruction"/> makes part of the program: <see cref="Thrower"/> for a throw.</summary>
    public static IlMethod? Reached(IlInstruction instruction) =>
        instruction.OpCode == IlOpCode.Throw ? Thrower : null;

    /// <summary>
    /// The method of ChipSharp.Library's Exceptions.Failures named <paramref name="name"/>: the maker of the exception of
    /// one of the runtime's failures (<see cref="ExceptionFrames.FailureTypes"/>).
    /// </summary>
    public static IlMethod Failure(string name) =>
        LibrarySubstitutes.Assembly.FindType(FailuresType)?.Methods.FirstOrDefault(method => method.Name == name)
        ?? throw new InvalidOperationException($"ChipSharp's library has no {FailuresType}.{name}.");

    private static IlMethod Thrown(string name) =>
        LibrarySubstitutes.Assembly.FindType(ThrownType)?.Methods.FirstOrDefault(method => method.Name == name)
        ?? throw new InvalidOperationException($"ChipSharp's library has no {ThrownType}.{name}.");
}
