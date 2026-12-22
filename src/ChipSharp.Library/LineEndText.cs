namespace ChipSharp.Library;

/// <summary>
/// The library's texts that hold a line end, each as .NET writes it on Windows. ChipSharp folds each property into the
/// program as a string literal for its target (the frontend's LineEnds): as it is, "\r\n", on Windows' host and every
/// chip; with "\n" for each "\r\n" on a target whose file says <c>"lineEnd": "lf"</c> (the host target on Linux, where
/// .NET ends lines so). Each must stay a property that returns one literal; a text made of a line end and more is one
/// property, so that C# concatenates it as it did the literal.
/// </summary>
internal static class LineEndText
{
    /// <summary>A line's end: StringBuilder.AppendLine's, Environment.NewLine.</summary>
    public static string NewLine => "\r\n";

    /// <summary>What comes before an inner exception's text in Exception.ToString().</summary>
    public static string InnerExceptionStart => "\r\n ---> ";

    /// <summary>What comes after it.</summary>
    public static string InnerExceptionEnd => "\r\n   --- End of inner exception stack trace ---";

    /// <summary>What comes before an ObjectDisposedException's object name in its message.</summary>
    public static string ObjectNameStart => "\r\nObject name: '";
}
