using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace ChipSharp.Frontend.Il;

/// <summary>
/// Where .NET defines its own types. IL names a .NET type in the assembly its code was compiled against: System.Runtime
/// for a project's <c>dotnet build</c> (the reference assemblies), System.Private.CoreLib against the runtime's own
/// assemblies, netstandard or mscorlib for a library built for .NET Standard or .NET Framework. All but the one that
/// defines the type are facades, which forward it to another assembly (an ExportedType that is a forwarder), and the
/// CLR follows those forwarders when it loads the code. ChipSharp follows them the same way, through the assemblies of
/// the .NET it runs on, so that a type is one type whichever assembly names it: <c>[System.Runtime]System.Span`1</c>,
/// <c>[netstandard]System.Span`1</c> and <c>[System.Private.CoreLib]System.Span`1</c> are all
/// System.Private.CoreLib's, and a program's signatures and a library's compare equal (an interface's method and the
/// struct's that implements it, an overload, a generic instance).
/// </summary>
/// <remarks>
/// An assembly that is not one of the runtime's (a program's, a library's, ChipSharp.Hardware) has no forwarders here:
/// its types stay where the IL names them. So does every type when the runtime's assemblies are not files (a .NET
/// that runs from a single file).
/// </remarks>
internal static class TypeForwarders
{
    // longer than any real chain of facades (netstandard to System.Runtime to System.Private.CoreLib): a cycle
    private const int MaxForwards = 16;

    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    /// <summary>The folder of the runtime's assemblies, where System.Private.CoreLib is; null when they are not files.</summary>
    private static readonly string? Runtime = RuntimeFolder();

    /// <summary>The types each of the runtime's assemblies forwards, by full name, to the name of the assembly it forwards them to.</summary>
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Forwarded =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The assembly that defines the type <paramref name="fullName"/> (namespace-qualified, not nested) that IL names
    /// in the assembly <paramref name="assembly"/>: that one, or the one its forwarders lead to.
    /// </summary>
    public static string DefiningAssembly(string assembly, string fullName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(fullName);
        for (var i = 0; i < MaxForwards && Forwards(assembly).TryGetValue(fullName, out var target); i++)
        {
            assembly = target;
        }

        return assembly;
    }

    /// <summary>
    /// The .NET type <paramref name="ns"/>.<paramref name="name"/> of System.Runtime (as a project's build names it), in
    /// the assembly that defines it: a type ChipSharp's own code names, equal to the one a program's IL names, whatever
    /// the program was compiled against.
    /// </summary>
    public static IlNamedType Type(string ns, string name) =>
        new(ns, name, null, DefiningAssembly("System.Runtime", ns.Length == 0 ? name : $"{ns}.{name}"));

    private static IReadOnlyDictionary<string, string> Forwards(string assembly) =>
        Runtime is null ? None : Forwarded.GetOrAdd(assembly, Read);

    /// <summary>The forwarders of the runtime's assembly named <paramref name="assembly"/>; none when it has none, or is not one.</summary>
    private static IReadOnlyDictionary<string, string> Read(string assembly)
    {
        var path = Path.Combine(Runtime!, assembly + ".dll");
        if (assembly.Length == 0 || assembly.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !File.Exists(path))
        {
            return None;
        }

        try
        {
            using var pe = new PEReader(File.OpenRead(path));
            if (!pe.HasMetadata)
            {
                return None;
            }

            var reader = pe.GetMetadataReader();
            var forwards = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var handle in reader.ExportedTypes)
            {
                // (a nested type is forwarded with the type it is nested in, whose forwarder is the one followed)
                var exported = reader.GetExportedType(handle);
                if (exported.IsForwarder && exported.Implementation.Kind == HandleKind.AssemblyReference)
                {
                    var ns = reader.GetString(exported.Namespace);
                    var name = reader.GetString(exported.Name);
                    var target = reader.GetAssemblyReference((AssemblyReferenceHandle)exported.Implementation);
                    forwards.TryAdd(ns.Length == 0 ? name : $"{ns}.{name}", reader.GetString(target.Name));
                }
            }

            return forwards;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return None;
        }
    }

    private static string? RuntimeFolder()
    {
        var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
        return string.IsNullOrEmpty(folder) || !Directory.Exists(folder) ? null : folder;
    }
}
