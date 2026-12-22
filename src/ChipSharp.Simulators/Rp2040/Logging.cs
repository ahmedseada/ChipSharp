// Ported to C# from wokwi/rp2040js src/utils/logging.ts and src/utils/time.ts (formatTime) at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; ConsoleLogger writes to the TextWriters it
// is given (Node's console.debug and console.info go to standard output, console.warn and console.error to standard
// error), and takes the wall clock from a function, so that a run can be compared. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Globalization;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>Where rp2040js's parts write what they report, by component.</summary>
public interface ILogger
{
    void Debug(string componentName, string message);

    void Warn(string componentName, string message);

    void Error(string componentName, string message);

    void Info(string componentName, string message);
}

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

/// <summary>
/// rp2040js's ConsoleLogger: each message at or above <see cref="CurrentLogLevel"/>, after the wall-clock time and the
/// component's name; an error also throws, unless told not to.
/// </summary>
public sealed class ConsoleLogger(LogLevel currentLogLevel, TextWriter output, TextWriter errors, bool throwOnError = true,
    Func<DateTime>? now = null) : ILogger
{
    private readonly Func<DateTime> _now = now ?? (() => DateTime.Now);

    public LogLevel CurrentLogLevel { get; set; } = currentLogLevel;

    private bool AboveLogLevel(LogLevel logLevel) => logLevel >= CurrentLogLevel;

    private string FormatMessage(string componentName, string message) =>
        $"{FormatTime(_now())} [{componentName}] {message}";

    public void Debug(string componentName, string message)
    {
        if (AboveLogLevel(LogLevel.Debug))
        {
            output.WriteLine(FormatMessage(componentName, message));
        }
    }

    public void Warn(string componentName, string message)
    {
        if (AboveLogLevel(LogLevel.Warn))
        {
            errors.WriteLine(FormatMessage(componentName, message));
        }
    }

    public void Error(string componentName, string message)
    {
        if (AboveLogLevel(LogLevel.Error))
        {
            errors.WriteLine(FormatMessage(componentName, message));
            if (throwOnError)
            {
                throw new InvalidOperationException($"[{componentName}] {message}");
            }
        }
    }

    public void Info(string componentName, string message)
    {
        if (AboveLogLevel(LogLevel.Info))
        {
            output.WriteLine(FormatMessage(componentName, message));
        }
    }

    /// <summary>
    /// rp2040js's formatTime: "hh:mm:ss.mmm", each part padded once, as its leftPad and rightPad do (one char at most, so
    /// a single-digit millisecond is "5 " and not "5  ").
    /// </summary>
    public static string FormatTime(DateTime date)
    {
        var hours = LeftPad(date.Hour.ToString(CultureInfo.InvariantCulture), 2, '0');
        var minutes = LeftPad(date.Minute.ToString(CultureInfo.InvariantCulture), 2, '0');
        var seconds = LeftPad(date.Second.ToString(CultureInfo.InvariantCulture), 2, '0');
        var milliseconds = RightPad(date.Millisecond.ToString(CultureInfo.InvariantCulture), 3);
        return $"{hours}:{minutes}:{seconds}.{milliseconds}";
    }

    private static string LeftPad(string value, int minLength, char padChar = ' ') =>
        value.Length < minLength ? padChar + value : value;

    private static string RightPad(string value, int minLength, char padChar = ' ') =>
        value.Length < minLength ? value + padChar : value;
}
