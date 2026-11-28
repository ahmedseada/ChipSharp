using System.Globalization;

namespace ChipSharp.Bytecode.Vm;

/// <summary>
/// A stand-in for the text functions of the runtime (chipsharp_console.c, chipsharp_string.c, chipsharp_string_heap.c)
/// until their port arrives: the console's writes of numbers, bools and strings.
/// </summary>
internal static partial class VmRuntimeText
{
    private const string Prefix = BytecodeAbi.RuntimePrefix;

    public static IReadOnlyDictionary<string, VmFunction> Functions { get; } = Make();

    private static Dictionary<string, VmFunction> Make()
    {
        var functions = new Dictionary<string, VmFunction>(StringComparer.Ordinal);
        void Write(string type, Func<VmArgs, string> text)
        {
            functions[Prefix + "Write" + type] = (host, a) =>
            {
                host.Write(text(a));
                return 0;
            };
            functions[Prefix + "WriteLine" + type] = (host, a) =>
            {
                host.Write(text(a) + "\r\n");
                return 0;
            };
        }

        var invariant = CultureInfo.InvariantCulture;
        Write("Int32", a => a.Int(0).ToString(invariant));
        Write("UInt32", a => ((uint)a.Int(0)).ToString(invariant));
        Write("Int64", a => a.Long(0).ToString(invariant));
        Write("UInt64", a => ((ulong)a.Long(0)).ToString(invariant));
        Write("Bool", a => a.Int(0) != 0 ? "True" : "False");
        Write("Char", a => ((char)a.Int(0)).ToString());
        Write("Float32", a => a.Float(0).ToString(invariant));
        Write("Float64", a => a.Double(0).ToString(invariant));
        functions[Prefix + "WriteString"] = (host, a) =>
        {
            host.Write(host.ReadString(a.Address(0)));
            return 0;
        };
        functions[Prefix + "WriteLineString"] = (host, a) =>
        {
            host.Write(host.ReadString(a.Address(0)) + "\r\n");
            return 0;
        };
        functions[Prefix + "WriteLine"] = (host, _) =>
        {
            host.Write("\r\n");
            return 0;
        };
        return functions;
    }
}
