using ChipSharp.Frontend.Il;
using ChipSharp.Tests.Support;
using Microsoft.CodeAnalysis;

namespace ChipSharp.Tests.Catch;

/// <summary>
/// C# programs that catch exceptions and go on (try/catch, see ChipSharp.Frontend's ExceptionFrames): each prints what it
/// catches, which must be what .NET prints, compiled in Release and in Debug, on the PC through both code generators and
/// on every chip with a heap. None prints an exception's ToString() or a stack trace, which ChipSharp does not keep.
/// </summary>
internal static class CatchPrograms
{
    /// <summary>A catch of the type thrown, with and without its variable; a runtime's failure caught; nothing thrown.</summary>
    public const string Basics = """
        using System;

        class Program
        {
            static int Divide(int a, int b) => a / b;

            static void Main()
            {
                try
                {
                    Console.WriteLine("before");
                    Console.WriteLine(Divide(7, 0));
                    Console.WriteLine("not here");
                }
                catch (DivideByZeroException e)
                {
                    Console.WriteLine($"caught {e.GetType().FullName}: {e.Message}");
                }

                try
                {
                    throw new InvalidOperationException("own message");
                }
                catch (InvalidOperationException e)
                {
                    Console.WriteLine(e.Message);
                    Console.WriteLine(e.GetType().Name);
                }

                try
                {
                    throw new InvalidOperationException();
                }
                catch (Exception e)
                {
                    Console.WriteLine(e.Message);
                }

                try
                {
                    Console.WriteLine("nothing thrown");
                }
                catch (Exception)
                {
                    Console.WriteLine("not here");
                }

                Console.WriteLine("after");
            }
        }
        """;

    /// <summary>Several catch clauses, in order: derived types before their bases, a filter, one without a variable, a catch-all.</summary>
    public const string Clauses = """
        using System;

        class Program
        {
            static void Fail(int which)
            {
                switch (which)
                {
                    case 0: throw new ArgumentNullException("name");
                    case 1: throw new ArgumentOutOfRangeException("index", which, "Too far.");
                    case 2: throw new ArgumentException("Bad argument.", "value");
                    case 3: throw new DivideByZeroException();
                    case 4: throw new OverflowException();
                    case 5: throw new NotSupportedException("no");
                    case 6: throw new FormatException("format");
                    default: throw new ApplicationException("app");
                }
            }

            static void Main()
            {
                for (var i = 0; i < 8; i++)
                {
                    try
                    {
                        Fail(i);
                    }
                    catch (ArgumentNullException e)
                    {
                        Console.WriteLine($"null {e.ParamName}: {e.Message}");
                    }
                    catch (ArgumentOutOfRangeException e)
                    {
                        Console.WriteLine($"range {e.ParamName} {e.ActualValue}: {e.Message}");
                    }
                    catch (ArgumentException e)
                    {
                        Console.WriteLine($"argument {e.ParamName}: {e.Message}");
                    }
                    catch (ArithmeticException e)
                    {
                        Console.WriteLine($"arithmetic {e.GetType().Name}: {e.Message}");
                    }
                    catch (SystemException e) when (e is NotSupportedException)
                    {
                        Console.WriteLine($"system {e.Message}");
                    }
                    catch (FormatException)
                    {
                        Console.WriteLine("format, no variable");
                    }
                    catch
                    {
                        Console.WriteLine("anything else");
                    }
                }
            }
        }
        """;

    /// <summary>when filters: true, false (on to the next clause, or out to an outer try), on the message, a catch-all filter.</summary>
    public const string Filters = """
        using System;

        class CodedException : Exception
        {
            public CodedException(int code) : base("code " + code) => Code = code;

            public int Code { get; }
        }

        class Program
        {
            static int Calls;

            static bool Log(string what, bool result)
            {
                Calls++;
                Console.WriteLine($"filter {what}: {result}");
                return result;
            }

            static void Throw(int code) => throw new CodedException(code);

            static void Main()
            {
                for (var code = 1; code <= 4; code++)
                {
                    try
                    {
                        try
                        {
                            Throw(code);
                        }
                        catch (CodedException e) when (Log("odd", e.Code % 2 == 1))
                        {
                            Console.WriteLine($"inner caught {e.Code}");
                        }
                        catch (CodedException e) when (e.Code == 4)
                        {
                            Console.WriteLine($"inner four {e.Message}");
                        }
                    }
                    catch (CodedException e) when (Log("outer", true))
                    {
                        Console.WriteLine($"outer caught {e.Code}");
                    }
                }

                Console.WriteLine($"filters ran {Calls} times");
                try
                {
                    Throw(9);
                }
                catch when (Calls > 100)
                {
                    Console.WriteLine("not here");
                }
                catch (Exception e) when (e.Message.Contains("9"))
                {
                    Console.WriteLine("message filter " + e.Message);
                }
            }
        }
        """;

    /// <summary>throw; and throw e; up through methods, an inner exception, a throw; after a try and catch inside the catch.</summary>
    public const string Rethrow = """
        using System;

        class Program
        {
            static void Inner() => throw new InvalidOperationException("inner problem");

            static void Middle()
            {
                try
                {
                    Inner();
                }
                catch (InvalidOperationException e)
                {
                    Console.WriteLine("middle saw " + e.Message);
                    throw;
                }
            }

            static void Wrap()
            {
                try
                {
                    Middle();
                }
                catch (Exception e)
                {
                    throw new ApplicationException("wrapped", e);
                }
            }

            static void Again()
            {
                try
                {
                    Wrap();
                }
                catch (ApplicationException e)
                {
                    Console.WriteLine("again saw " + e.Message);
                    throw e;
                }
            }

            static void Main()
            {
                try
                {
                    Again();
                }
                catch (ApplicationException e)
                {
                    Console.WriteLine(e.Message);
                    Console.WriteLine(e.InnerException.GetType().FullName);
                    Console.WriteLine(e.InnerException.Message);
                    Console.WriteLine(e.GetBaseException().Message);
                }

                try
                {
                    try
                    {
                        throw new FormatException("first");
                    }
                    catch (FormatException)
                    {
                        try
                        {
                            throw new NotImplementedException("second");
                        }
                        catch (NotImplementedException e)
                        {
                            Console.WriteLine("inside the catch: " + e.Message);
                        }

                        throw;
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("rethrown after a nested catch: " + e.Message);
                }
            }
        }
        """;

    /// <summary>
    /// Nested try blocks: a catch with a filter and a finally in a recursion, a try in a try, a throw in a catch and in
    /// a finally (which replaces the exception that was on its way).
    /// </summary>
    public const string Nested = """
        using System;

        class Program
        {
            static int Depth(int n)
            {
                try
                {
                    if (n == 0)
                    {
                        throw new InvalidOperationException("bottom");
                    }

                    return Depth(n - 1) + 1;
                }
                catch (InvalidOperationException e) when (n == 3)
                {
                    Console.WriteLine($"caught at {n}: {e.Message}");
                    return 100;
                }
                finally
                {
                    Console.WriteLine($"leaving {n}");
                }
            }

            static void Main()
            {
                Console.WriteLine(Depth(5));

                try
                {
                    try
                    {
                        throw new ArgumentException("a");
                    }
                    finally
                    {
                        Console.WriteLine("inner finally");
                    }
                }
                catch (ArgumentException e)
                {
                    Console.WriteLine("caught " + e.Message);
                }
                finally
                {
                    Console.WriteLine("outer finally");
                }

                try
                {
                    try
                    {
                        throw new ArgumentException("in try");
                    }
                    catch (ArgumentException)
                    {
                        throw new InvalidOperationException("in catch");
                    }
                }
                catch (InvalidOperationException e)
                {
                    Console.WriteLine("outer caught " + e.Message);
                }

                try
                {
                    try
                    {
                        Console.WriteLine("try");
                    }
                    finally
                    {
                        throw new NotSupportedException("in finally");
                    }
                }
                catch (NotSupportedException e)
                {
                    Console.WriteLine("caught " + e.Message);
                }

                try
                {
                    try
                    {
                        throw new FormatException("lost");
                    }
                    finally
                    {
                        throw new NotSupportedException("replaces it");
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("caught " + e.Message);
                }
            }
        }
        """;

    /// <summary>
    /// Loops around try blocks (continue, break, a retry), and the variables a try block changes, read in its catch, its
    /// finally and after it; a return out of a loop inside a try.
    /// </summary>
    public const string Loops = """
        using System;

        class Program
        {
            static int[] Data = { 5, 0, 2, 0, 4 };

            static void Main()
            {
                int total = 0;
                int failures = 0;
                long product = 1;
                string last = "none";
                for (var i = 0; i < 7; i++)
                {
                    try
                    {
                        total += 100 / Data[i];
                        product *= Data[i] + 1;
                        last = "ok " + i;
                        if (i == 4)
                        {
                            continue;
                        }
                    }
                    catch (DivideByZeroException)
                    {
                        failures++;
                        last = "zero at " + i;
                        continue;
                    }
                    catch (IndexOutOfRangeException)
                    {
                        last = "past the end at " + i;
                        break;
                    }
                    finally
                    {
                        total += 1000;
                    }

                    Console.WriteLine($"after {i}: {total}");
                }

                Console.WriteLine($"{total} {failures} {product} {last}");

                var attempts = 0;
                while (true)
                {
                    try
                    {
                        attempts++;
                        if (attempts < 3)
                        {
                            throw new TimeoutException("try again");
                        }

                        Console.WriteLine($"done after {attempts}");
                        break;
                    }
                    catch (TimeoutException e)
                    {
                        Console.WriteLine($"{e.Message} ({attempts})");
                    }
                }

                Console.WriteLine(Find(new[] { 3, 1, 4, 1, 5 }, 4));
                Console.WriteLine(Find(new[] { 3, 1 }, 9));
            }

            static int Find(int[] values, int wanted)
            {
                var index = 0;
                try
                {
                    while (true)
                    {
                        if (values[index] == wanted)
                        {
                            return index;
                        }

                        index++;
                    }
                }
                catch (IndexOutOfRangeException)
                {
                    return -index;
                }
            }
        }
        """;

    /// <summary>
    /// An exception on its way out through finally blocks, using statements (of a class and of a struct), a foreach over a
    /// list and an iterator's own try/finally, which all run, innermost first, before the catch.
    /// </summary>
    public const string Unwinding = """
        using System;
        using System.Collections.Generic;

        class Resource : IDisposable
        {
            private readonly string _name;

            public Resource(string name)
            {
                _name = name;
                Console.WriteLine("open " + name);
            }

            public void Dispose() => Console.WriteLine("close " + _name);
        }

        struct Guard : IDisposable
        {
            public int Id;

            public void Dispose() => Console.WriteLine("guard " + Id + " released");
        }

        class Program
        {
            static IEnumerable<int> Countdown(int from)
            {
                using var resource = new Resource("countdown");
                try
                {
                    for (var i = from; ; i--)
                    {
                        if (i == 0)
                        {
                            throw new InvalidOperationException("no zero");
                        }

                        yield return i;
                    }
                }
                finally
                {
                    Console.WriteLine("countdown finally");
                }
            }

            static void Level(int n)
            {
                using var guard = new Guard { Id = n };
                using (new Resource("level " + n))
                {
                    if (n == 0)
                    {
                        var list = new List<int> { 1, 2, 3 };
                        foreach (var x in list)
                        {
                            if (x == 2)
                            {
                                Console.WriteLine(list[x + 5]);
                            }

                            Console.WriteLine("item " + x);
                        }
                    }

                    Level(n - 1);
                }
            }

            static void Main()
            {
                try
                {
                    Level(2);
                }
                catch (ArgumentOutOfRangeException e)
                {
                    Console.WriteLine("caught: " + e.Message);
                }

                try
                {
                    foreach (var x in Countdown(3))
                    {
                        Console.WriteLine(x);
                    }
                }
                catch (InvalidOperationException e)
                {
                    Console.WriteLine("caught: " + e.Message);
                }

                try
                {
                    foreach (var x in Countdown(5))
                    {
                        if (x == 4)
                        {
                            throw new FormatException("stop the loop");
                        }

                        Console.WriteLine(x);
                    }
                }
                catch (FormatException e)
                {
                    Console.WriteLine("caught: " + e.Message);
                }
            }
        }
        """;

    /// <summary>
    /// The runtime's own checks caught as the types .NET throws, with .NET's messages and parameters: an index, a division
    /// by zero, an overflow, null, a cast, Parse, a dictionary's key, a list's index, Substring, Array.Copy, TimeSpan,
    /// a span, Math.Round.
    /// </summary>
    public const string Failures = """
        using System;
        using System.Collections.Generic;

        class Node
        {
            public int Value;
            public Node Next;
        }

        class Animal
        {
        }

        class Dog : Animal
        {
        }

        class Cat : Animal
        {
        }

        class Program
        {
            static void Show(Exception e) => Console.WriteLine($"{e.GetType().FullName}: {e.Message}");

            static int Zero;
            static int[] Small = new int[2];
            static Node Nothing;
            static Animal Pet = new Cat();
            static int MinValue = int.MinValue;
            static int MinusOne = -1;

            static void Main()
            {
                try { Console.WriteLine(Small[Zero + 5]); } catch (IndexOutOfRangeException e) { Show(e); }
                try { Console.WriteLine(10 / Zero); } catch (DivideByZeroException e) { Show(e); }
                try { Console.WriteLine(10L % Zero); } catch (ArithmeticException e) { Show(e); }
                try { Console.WriteLine(MinValue / MinusOne); } catch (OverflowException e) { Show(e); }
                try { Console.WriteLine(Nothing.Value); } catch (NullReferenceException e) { Show(e); }
                try { var dog = (Dog)Pet; Console.WriteLine(dog == null); } catch (InvalidCastException e) { Show(e); }
                try { Console.WriteLine(int.Parse("12x")); } catch (FormatException e) { Show(e); }
                try { Console.WriteLine(int.Parse("99999999999")); } catch (OverflowException e) { Show(e); }
                try { Console.WriteLine(new Dictionary<int, string>()[3]); } catch (KeyNotFoundException e) { Show(e); }
                try { Console.WriteLine(new List<int>()[0]); } catch (ArgumentOutOfRangeException e) { Show(e); Console.WriteLine(e.ParamName); }
                try { Console.WriteLine("abc".Substring(5)); } catch (ArgumentOutOfRangeException e) { Show(e); Console.WriteLine(e.ParamName); }
                try { Array.Copy(Small, new int[1], -1); } catch (ArgumentOutOfRangeException e) { Show(e); Console.WriteLine(e.ParamName); }
                try { Console.WriteLine(TimeSpan.FromDays(1e10).Ticks); } catch (OverflowException e) { Show(e); }
                try { var span = new Span<int>(Small, 1, 5); Console.WriteLine(span.Length); } catch (ArgumentOutOfRangeException e) { Show(e); }
                try { Console.WriteLine(Math.Round(1.5, 20)); } catch (ArgumentOutOfRangeException e) { Show(e); }
                try { string text = null; Console.WriteLine(text.Length); } catch (NullReferenceException e) { Show(e); }
                try { object boxed = 5; Console.WriteLine((string)boxed); } catch (InvalidCastException e) { Show(e); }
                Console.WriteLine("all caught");
            }
        }
        """;

    /// <summary>
    /// The program's own exceptions (a hierarchy, an overridden Message), throw null, an exception kept after its catch,
    /// a catch in a method a delegate is passed to, and a catch of a type parameter.
    /// </summary>
    public const string Own = """
        using System;

        class SensorException : Exception
        {
            public SensorException(string message, int pin) : base(message) => Pin = pin;

            public int Pin { get; }
        }

        class SensorTimeout : SensorException
        {
            public SensorTimeout(int pin) : base("timed out", pin)
            {
            }

            public override string Message => base.Message + " on pin " + Pin;
        }

        class Program
        {
            static void Read(int pin)
            {
                if (pin == 3)
                {
                    throw new SensorTimeout(pin);
                }

                if (pin == 4)
                {
                    throw new SensorException("bad reading", pin);
                }

                Console.WriteLine("read " + pin);
            }

            static void Main()
            {
                for (var pin = 2; pin <= 4; pin++)
                {
                    try
                    {
                        Read(pin);
                    }
                    catch (SensorTimeout e)
                    {
                        Console.WriteLine($"{e.Message} ({e.GetType().Name})");
                    }
                    catch (SensorException e)
                    {
                        Console.WriteLine($"{e.Message} at {e.Pin} ({e.GetType().FullName})");
                    }
                }

                try
                {
                    throw null;
                }
                catch (NullReferenceException e)
                {
                    Console.WriteLine("throw null: " + e.Message);
                }

                Exception kept = null;
                for (var i = 0; i < 3; i++)
                {
                    try
                    {
                        throw new SensorException("attempt " + i, i);
                    }
                    catch (SensorException e)
                    {
                        kept = e;
                    }
                }

                Console.WriteLine(kept.Message);
                Console.WriteLine(Describe(() => throw new NotImplementedException()));
                Console.WriteLine(Describe(() => Console.WriteLine("no throw")));
                Console.WriteLine(Catch<FormatException>(() => int.Parse("?")));
                Console.WriteLine(Catch<FormatException>(() => throw new InvalidCastException()));
            }

            static string Describe(Action action)
            {
                try
                {
                    action();
                    return "fine";
                }
                catch (Exception e)
                {
                    return e.GetType().Name + ": " + e.Message;
                }
            }

            static string Catch<T>(Action action) where T : Exception
            {
                try
                {
                    action();
                    return "nothing";
                }
                catch (T e)
                {
                    return "caught " + typeof(T).Name + ": " + e.Message;
                }
                catch (Exception e)
                {
                    return "other " + e.GetType().Name;
                }
            }
        }
        """;

    /// <summary>
    /// Thousands of exceptions made, thrown, caught and dropped, with arrays made in the try blocks and a few messages
    /// kept: the collector frees what the unwound frames held and keeps what the catches keep (run in a small heap too).
    /// </summary>
    public const string Garbage = """
        using System;
        using System.Collections.Generic;

        class Program
        {
            static void Main()
            {
                var kept = new List<string>();
                var caught = 0;
                for (var i = 0; i < 3000; i++)
                {
                    try
                    {
                        var buffer = new int[i % 50 + 1];
                        if (i % 3 == 0)
                        {
                            throw new InvalidOperationException("number " + i);
                        }

                        buffer[i % 60] = i;
                        caught += buffer.Length;
                    }
                    catch (InvalidOperationException e)
                    {
                        caught++;
                        if (i % 500 == 0)
                        {
                            kept.Add(e.Message);
                        }
                    }
                    catch (IndexOutOfRangeException e)
                    {
                        caught += 1000;
                        if (i % 97 == 0)
                        {
                            kept.Add(i + " " + e.Message);
                        }
                    }
                }

                Console.WriteLine(caught);
                foreach (var message in kept)
                {
                    Console.WriteLine(message);
                }
            }
        }
        """;

    /// <summary>Every program, by name.</summary>
    public static IReadOnlyList<(string Name, string Source)> All { get; } =
    [
        ("Basics", Basics),
        ("Clauses", Clauses),
        ("Filters", Filters),
        ("Rethrow", Rethrow),
        ("Nested", Nested),
        ("Loops", Loops),
        ("Unwinding", Unwinding),
        ("Failures", Failures),
        ("Own", Own),
        ("Garbage", Garbage),
    ];

    /// <summary>
    /// Programs a catch does not take an exception of: it stops the program as one without a catch does, saying what it
    /// always said, without running the finally blocks around it. Each prints "start" first.
    /// </summary>
    public static IReadOnlyList<(string Name, string Source)> Uncaught { get; } =
    [
        ("OtherType", """
            using System;

            class Program
            {
                static void Main()
                {
                    try
                    {
                        Console.WriteLine("start");
                        throw new InvalidOperationException("nobody catches this");
                    }
                    catch (FormatException)
                    {
                        Console.WriteLine("not here");
                    }
                    finally
                    {
                        Console.WriteLine("finally");
                    }
                }
            }
            """),
        ("Failure", """
            using System;

            class Program
            {
                static int[] Values = new int[2];
                static int Index = 5;

                static void Main()
                {
                    try
                    {
                        Console.WriteLine("start");
                        using (new Closer())
                        {
                            Console.WriteLine(Values[Index]);
                        }
                    }
                    catch (ArgumentException)
                    {
                        Console.WriteLine("not here");
                    }
                }
            }

            class Closer : IDisposable
            {
                public void Dispose() => Console.WriteLine("closed");
            }
            """),
        ("FromCatch", """
            using System;

            class Program
            {
                static void Main()
                {
                    try
                    {
                        Console.WriteLine("start");
                        throw new FormatException("first");
                    }
                    catch (FormatException e)
                    {
                        throw new InvalidOperationException("from the catch of " + e.Message);
                    }
                }
            }
            """),
        ("FilterSaysNo", """
            using System;

            class Program
            {
                static void Main()
                {
                    try
                    {
                        Console.WriteLine("start");
                        throw new ArgumentException("bad", "value");
                    }
                    catch (ArgumentException e) when (e.ParamName == "other")
                    {
                        Console.WriteLine("not here");
                    }
                }
            }
            """),
    ];

    public static string Source(string name) => All.Single(program => program.Name == name).Source;

    /// <summary>Each program's name, compiled in Release (false) and in Debug (true).</summary>
    public static TheoryData<string, bool> InReleaseAndDebug()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, _) in All)
        {
            data.Add(name, false);
            data.Add(name, true);
        }

        return data;
    }

    /// <summary>Each program's name.</summary>
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in All)
        {
            data.Add(name);
        }

        return data;
    }

    /// <summary>Each program of <see cref="Uncaught"/> by name.</summary>
    public static TheoryData<string> UncaughtNames()
    {
        var data = new TheoryData<string>();
        foreach (var (name, _) in Uncaught)
        {
            data.Add(name);
        }

        return data;
    }

    public static IlAssembly Compile(string source, string name, bool debug, IEnumerable<string>? references = null) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], references ?? [], name, OutputKind.ConsoleApplication,
            debug ? OptimizationLevel.Debug : OptimizationLevel.Release), name + ".dll");
}
