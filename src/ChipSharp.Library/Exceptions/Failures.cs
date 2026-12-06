namespace ChipSharp.Library.Exceptions;

/// <summary>
/// The exceptions of the runtime's failures, in a program that catches: where .NET throws (an index outside an array, a
/// division by zero, a cast that fails, Parse given no number, a pin a serial port cannot use, ...), the runtime says it
/// as .NET says an exception nothing catches ("Unhandled exception. System.IndexOutOfRangeException: Index was outside
/// the bounds of the array."). When a catch of the try blocks running may take that, the runtime makes the exception from
/// its text instead (src/ChipSharp.Runtime.Shared/chipsharp_catch.c): its type names one of these, which makes it with
/// the message, and the runtime throws it. Each is the exception .NET throws there, of the same type and with the same
/// <see cref="Exception.Message"/>; the runtime takes an argument exception's parameter from the end of its message
/// (" (Parameter 'name')"), and an ArgumentOutOfRangeException's actual value, as text, from the line after it.
/// </summary>
/// <remarks>
/// The frontend's ExceptionFrames links the runtime to only the ones a catch of the program can take: a catch of
/// IndexOutOfRangeException needs IndexOutOfRange alone, one of Exception every one.
/// </remarks>
internal static class Failures
{
    public static Exception IndexOutOfRange(string message) => new IndexOutOfRangeException(message);

    public static Exception NullReference(string message) => new NullReferenceException(message);

    public static Exception DivideByZero(string message) => new DivideByZeroException(message);

    public static Exception Overflow(string message) => new OverflowException(message);

    public static Exception Arithmetic(string message) => new ArithmeticException(message);

    public static Exception InvalidCast(string message) => new InvalidCastException(message);

    public static Exception InvalidOperation(string message) => new InvalidOperationException(message);

    public static Exception Format(string message) => new FormatException(message);

    public static Exception OutOfMemory(string message) => new OutOfMemoryException(message);

    public static Exception DataMisaligned(string message) => new DataMisalignedException(message);

    public static Exception PlatformNotSupported(string message) => new PlatformNotSupportedException(message);

    public static Exception Argument(string message, string? parameter) => new ArgumentException(message, parameter);

    public static Exception ArgumentNull(string message, string? parameter) => new ArgumentNullException(parameter, message);

    /// <summary>"Non-negative number required." of 'index', and for one that says it the value, kept as its text.</summary>
    public static Exception ArgumentOutOfRange(string message, string? parameter, string? actual) => actual is null
        ? new ArgumentOutOfRangeException(parameter, message)
        : new ArgumentOutOfRangeException(parameter, actual, message);
}
