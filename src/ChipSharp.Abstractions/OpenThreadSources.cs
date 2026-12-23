using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Abstractions;

/// <summary>
/// OpenThread's and mbedTLS's sources for a program that uses ThreadNetwork on a chip ChipSharp drives without its maker's
/// SDK (the nRF52840: <see cref="IThreadRuntime"/>, <see cref="ThreadBuild"/>). Neither is in the repository: <c>chipsharp
/// setup -t &lt;board&gt;</c> unpacks both, pinned by SHA-256 (setup/tools.json's "openthread" and "mbedtls"), into the
/// tools' folder, or <see cref="Variable"/> and <see cref="MbedTlsVariable"/> name folders of the same versions. Their
/// licences (BSD-3-Clause; Apache-2.0, of the two mbedTLS offers) ask whoever gives a program away to give their notices
/// along: THIRD-PARTY-NOTICES has them.
/// <para>
/// The build compiles them where they are (<see cref="SourceLibrary"/>), as they are: every source of OpenThread's core for
/// both kinds of device, by OpenThread's own list, and every file of mbedTLS's library. The settings say what of them there
/// is (OPENTHREAD_FTD or OPENTHREAD_MTD, the chip's core configuration), and the linker takes what the program uses.
/// </para>
/// </summary>
public static partial class OpenThreadSources
{
    /// <summary>OpenThread's id in setup/tools.json.</summary>
    public const string ToolId = "openthread";

    /// <summary>The environment variable that names an OpenThread folder (the one with src/ and include/ in it) instead.</summary>
    public const string Variable = "CHIPSHARP_OPENTHREAD";

    /// <summary>
    /// The version of OpenThread's interface (its include/openthread/instance.h, OPENTHREAD_API_VERSION) that ChipSharp's
    /// port is written for: commit cbb66cc0's, setup/tools.json's.
    /// </summary>
    public const int ApiVersion = 656;

    /// <summary>mbedTLS's id in setup/tools.json.</summary>
    public const string MbedTlsToolId = "mbedtls";

    /// <summary>The environment variable that names an mbedTLS folder (the one with library/ and include/ in it) instead.</summary>
    public const string MbedTlsVariable = "CHIPSHARP_MBEDTLS";

    /// <summary>The version of mbedTLS that OpenThread's commit has as its third_party/mbedtls/repo.</summary>
    public const string MbedTlsVersion = "3.6.8";

    /// <summary>ChipSharp's header in place of the C library's (src/ChipSharp.Runtime.Shared).</summary>
    public const string LibcHeader = "chipsharp_openthread_libc.h";

    /// <summary>The C library functions they call that the chip's runtime has not.</summary>
    public const string LibcSource = "chipsharp_openthread_libc.c";

    /// <summary>The C library's headers they include that a build without a C library lacks (the rest clang gives).</summary>
    private static readonly string[] LibcHeaders =
        ["assert.h", "ctype.h", "errno.h", "inttypes.h", "stdio.h", "stdlib.h", "string.h", "time.h"];

    /// <summary>OpenThread's folder: <see cref="Variable"/>'s, else setup's in the tools' folder.</summary>
    /// <exception cref="ChipSharpException">There is none, or it is not the version the port is for.</exception>
    public static string Find(TargetDescription target, Func<string, string?> environment)
    {
        var folder = Folder(target, environment, ToolId, Variable, "OpenThread", "src/core/CMakeLists.txt");
        var instance = Path.Combine(folder, "include", "openthread", "instance.h");
        var version = File.Exists(instance) ? ApiVersionLine().Match(File.ReadAllText(instance)).Groups["version"].Value : "";
        return version == ApiVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
            ? folder
            : throw WrongVersion(target, folder, "OpenThread", $"at interface version {ApiVersion} (commit cbb66cc0)", Variable);
    }

    /// <summary>mbedTLS's folder: <see cref="MbedTlsVariable"/>'s, else setup's in the tools' folder.</summary>
    /// <exception cref="ChipSharpException">There is none, or it is not <see cref="MbedTlsVersion"/>.</exception>
    public static string FindMbedTls(TargetDescription target, Func<string, string?> environment)
    {
        var folder = Folder(target, environment, MbedTlsToolId, MbedTlsVariable, "mbedTLS", "library/bignum.c");
        var info = Path.Combine(folder, "include", "mbedtls", "build_info.h");
        return File.Exists(info) && File.ReadAllText(info).Contains($"\"{MbedTlsVersion}\"", StringComparison.Ordinal)
            ? folder
            : throw WrongVersion(target, folder, "mbedTLS", MbedTlsVersion, MbedTlsVariable);
    }

    /// <summary>
    /// The folder of a source tree a Thread build needs: <paramref name="variable"/>'s, else that of the tool
    /// <paramref name="id"/>; <paramref name="proof"/> is a file it has.
    /// </summary>
    /// <exception cref="ChipSharpException">There is none, or it has no such file.</exception>
    public static string Folder(TargetDescription target, Func<string, string?> environment, string id, string variable,
        string name, string proof)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(proof);
        var named = environment(variable);
        var folder = !string.IsNullOrWhiteSpace(named) ? Path.GetFullPath(named.Trim().Trim('"'))
            : InstalledTools.Find(id, environment)?.Folder;
        return folder is null
            ? throw new ChipSharpException($"A program that uses ThreadNetwork on '{target.Name}' is built with {name}'s sources, " +
                $"which are not installed: run chipsharp setup -t {target.Name}, which downloads them, or point {variable} at a " +
                "folder with them.")
            : File.Exists(Path.Combine(folder, proof.Replace('/', Path.DirectorySeparatorChar))) ? folder
            : throw new ChipSharpException($"'{folder}' is not {name}'s folder (it has no {proof}): point {variable} at the folder " +
                $"its archive unpacks to, or run chipsharp setup -t {target.Name}.");
    }

    private static ChipSharpException WrongVersion(TargetDescription target, string folder, string name, string version,
        string variable) => new($"'{folder}' is not {name} {version}, the one ChipSharp's port is written for: point {variable} " +
            $"at that one, or run chipsharp setup -t {target.Name}.");

    /// <summary>
    /// The sources of OpenThread's core and of what it takes from its platform library, by full path: COMMON_SOURCES of its
    /// src/core/CMakeLists.txt, which both kinds of device are built from.
    /// </summary>
    /// <exception cref="ChipSharpException">The list is not there.</exception>
    public static IReadOnlyList<string> Core(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var core = Path.Combine(folder, "src", "core");
        var list = CommonSources().Match(File.ReadAllText(Path.Combine(core, "CMakeLists.txt"))).Groups["files"].Value
            .Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(file => file.EndsWith(".cpp", StringComparison.Ordinal)).ToList();
        return list.Count == 0
            ? throw new ChipSharpException($"'{core}' has no list of OpenThread's sources (COMMON_SOURCES in CMakeLists.txt).")
            : [.. list.Select(file => Path.Combine(core, file.Replace('/', Path.DirectorySeparatorChar))),
                Path.Combine(folder, "src", "lib", "platform", "exit_code.c")];
    }

    /// <summary>The sources of mbedTLS's library, by full path, in the order of their names.</summary>
    public static IReadOnlyList<string> MbedTls(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return [.. Directory.GetFiles(Path.Combine(folder, "library"), "*.c").Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What every file is compiled with, OpenThread's own and a chip's platform files: the kind of device, the core's
    /// configuration <paramref name="coreConfig"/> (a header in the build's folder, <c>-I.</c>), mbedTLS's as OpenThread has it,
    /// no date in the program, and the include folders.
    /// </summary>
    public static IReadOnlyList<string> Flags(string folder, string mbedTls, EspIdfThread parts, string coreConfig)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(mbedTls);
        ArgumentNullException.ThrowIfNull(parts);
        return
        [
            // smaller than the program's -O2: it is most of the program, and nothing in it is in a hurry but the radio driver
            "-Os", "-w",
            $"-DOPENTHREAD_FTD={(parts.Router ? 1 : 0)}", $"-DOPENTHREAD_MTD={(parts.Router ? 0 : 1)}", "-DOPENTHREAD_RADIO=0",
            $"-DCHIPSHARP_THREAD_CODES={(parts.Codes ? 1 : 0)}", $"-DCHIPSHARP_THREAD_ADDS={(parts.Adds ? 1 : 0)}",
            "-DPACKAGE_NAME=\"OPENTHREAD\"", "-DPACKAGE_VERSION=\"cbb66cc0\"",
            // instance_api.cpp puts the day and the time of the build here when nothing says otherwise: the same program would
            // be another image each time
            "-DOPENTHREAD_BUILD_DATETIME=\"ChipSharp\"",
            $"-DOPENTHREAD_PROJECT_CORE_CONFIG_FILE=\"{coreConfig}\"", "-DMBEDTLS_CONFIG_FILE=\"mbedtls-config.h\"",
            "-I.", .. new[] { "include", "src", "src/include", "src/core", "third_party/mbedtls" }.Select(path => Include(folder, path)),
            Include(mbedTls, "include"),
        ];
    }

    /// <summary><c>-I</c> and a folder, with forward slashes, which clang takes everywhere.</summary>
    public static string Include(string folder, string path)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return "-I" + (path.Length == 0 ? folder : folder.TrimEnd('/', '\\') + "/" + path).Replace('\\', '/');
    }

    /// <summary>The C library's part they use: <see cref="LibcHeader"/>, and a file for each header they include it by.</summary>
    public static IReadOnlyList<GeneratedFile> CLibrary { get; } =
    [
        new GeneratedFile(LibcHeader, Text(LibcHeader)),
        .. LibcHeaders.Select(name => new GeneratedFile(name, $"#include \"{LibcHeader}\"\n")),
    ];

    /// <summary><see cref="LibcSource"/>, for a part of the tree with <see cref="Flags"/>.</summary>
    public static GeneratedFile CLibrarySource { get; } = new(LibcSource, Text(LibcSource));

    /// <summary>
    /// What the headers in <paramref name="folders"/> are: a hash of each one's path and text (<see cref="SourceLibrary"/>'s
    /// digest). <paramref name="check"/> sees each header's text first.
    /// </summary>
    public static string Digest(IEnumerable<string> folders, Action<string, string>? check = null)
    {
        ArgumentNullException.ThrowIfNull(folders);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var folder in folders)
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.h*", SearchOption.AllDirectories)
                .Where(path => Path.GetExtension(path) is ".h" or ".hpp").Order(StringComparer.Ordinal))
            {
                var bytes = File.ReadAllBytes(path);
                check?.Invoke(path, Encoding.UTF8.GetString(bytes));
                hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(folder, path).Replace('\\', '/') + "\n"));
                hash.AppendData(SHA256.HashData(bytes));
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static string Text(string name)
    {
        using var stream = typeof(OpenThreadSources).Assembly.GetManifestResourceStream(name)
            ?? throw new ChipSharpException($"The runtime file '{name}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"^#define OPENTHREAD_API_VERSION \((?<version>\d+)\)", RegexOptions.Multiline)]
    private static partial Regex ApiVersionLine();

    [GeneratedRegex(@"^set\(COMMON_SOURCES(?<files>[^)]*)\)", RegexOptions.Multiline)]
    private static partial Regex CommonSources();
}
