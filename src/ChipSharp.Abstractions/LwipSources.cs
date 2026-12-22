using System.Text.RegularExpressions;

namespace ChipSharp.Abstractions;

/// <summary>
/// lwIP 2.1.3's sources for a build that uses Ethernet or Net on a board whose own MAC runs under lwIP (native Ethernet B:
/// the STM32H743's ETH; <see cref="EthernetRuntime"/>). lwIP is not in the repository: <c>chipsharp setup -t &lt;board&gt;</c>
/// unpacks its release archive (setup/tools.json's "lwip", pinned by SHA-256) into the tools' folder, or
/// <see cref="Variable"/> names an lwIP 2.1.3 folder. Its licence (lwIP's COPYING: "Copyright (c) 2001, 2002 Swedish
/// Institute of Computer Science", three clauses) asks a binary to reproduce its notice: THIRD-PARTY-NOTICES's entry 28,
/// and docs/hardware/ethernet.md for the firmware users build.
/// <para>
/// The build compiles <see cref="Sources"/> (IPv4, ARP, TCP, UDP, DHCP, DNS, ICMP: what lwipopts.h turns on) with the
/// program, as the runtime's C files are. The clang toolchain takes files of plain names only, and lwIP's are in folders
/// (<c>#include "lwip/opt.h"</c>), so each file is read and given a flat name of its path (<see cref="FlatName"/>), and
/// every <c>#include</c> of one of them, in lwIP's files and in ChipSharp's own port (<see cref="Rewrite"/>), names the
/// flat name instead; lwIP's <c>arch/cc.h</c> is ChipSharp's chipsharp_lwip_arch.h, and the C library's headers lwIP
/// includes are chipsharp_lwip_libc.h (a freestanding build has no C library: clang gives stddef.h, stdint.h and
/// stdarg.h, which stay). The files' text is otherwise as lwIP wrote it.
/// </para>
/// </summary>
public static partial class LwipSources
{
    /// <summary>The version the build needs, setup/tools.json's.</summary>
    public const string Version = "2.1.3";

    /// <summary>The tool's id in setup/tools.json.</summary>
    public const string ToolId = "lwip";

    /// <summary>The environment variable that names an lwIP 2.1.3 folder (the one with src/ in it) instead.</summary>
    public const string Variable = "CHIPSHARP_LWIP";

    /// <summary>The files of lwIP's src/ the build compiles, relative to it.</summary>
    public static IReadOnlyList<string> Sources { get; } =
    [
        "core/def.c", "core/dns.c", "core/inet_chksum.c", "core/init.c", "core/ip.c", "core/mem.c", "core/memp.c",
        "core/netif.c", "core/pbuf.c", "core/stats.c", "core/sys.c", "core/tcp.c", "core/tcp_in.c", "core/tcp_out.c",
        "core/timeouts.c", "core/udp.c", "core/ipv4/dhcp.c", "core/ipv4/etharp.c", "core/ipv4/icmp.c", "core/ipv4/ip4.c",
        "core/ipv4/ip4_addr.c", "core/ipv4/ip4_frag.c", "netif/ethernet.c",
    ];

    /// <summary>ChipSharp's header in place of lwIP's arch/cc.h.</summary>
    public const string ArchHeader = "chipsharp_lwip_arch.h";

    /// <summary>ChipSharp's header in place of the C library's headers lwIP includes.</summary>
    public const string LibcHeader = "chipsharp_lwip_libc.h";

    /// <summary>The C library's headers lwIP includes that a freestanding build lacks (the rest clang gives).</summary>
    private static readonly HashSet<string> LibcHeaders =
        ["string.h", "stdlib.h", "stdio.h", "errno.h", "ctype.h", "limits.h", "unistd.h", "inttypes.h"];

    /// <summary>
    /// The folder of lwIP 2.1.3 (the one with src/ in it): <see cref="Variable"/>'s, else setup's in the tools' folder.
    /// </summary>
    /// <exception cref="ChipSharpException">There is none, or it is not lwIP's.</exception>
    public static string Find(TargetDescription target, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        var named = environment(Variable);
        var folder = !string.IsNullOrWhiteSpace(named) ? named.Trim().Trim('"') : InstalledTools.Find(ToolId, environment)?.Folder;
        if (folder is null)
        {
            throw new ChipSharpException($"A program that uses Ethernet or Net on '{target.Name}' is built with lwIP " +
                $"{Version}, which is not installed: run chipsharp setup -t {target.Name}, which downloads it, or point " +
                $"{Variable} at an lwIP {Version} folder.");
        }

        if (!File.Exists(Path.Combine(folder, "src", "core", "tcp.c")) || !File.Exists(Path.Combine(folder, "src", "include", "lwip", "init.h")))
        {
            throw new ChipSharpException($"'{folder}' is not lwIP's folder (it has no src/core/tcp.c): point {Variable} at " +
                $"the folder an lwIP {Version} archive unpacks to, or run chipsharp setup -t {target.Name}.");
        }

        var init = File.ReadAllText(Path.Combine(folder, "src", "include", "lwip", "init.h"));
        if (!VersionLine().IsMatch(init))
        {
            throw new ChipSharpException($"'{folder}' is not lwIP {Version} (its src/include/lwip/init.h): ChipSharp's " +
                $"port is for lwIP {Version}; point {Variable} at one, or run chipsharp setup -t {target.Name}.");
        }

        return folder;
    }

    /// <summary>
    /// lwIP's files for the build from <paramref name="folder"/> (<see cref="Find"/>'s): its headers (src/include's lwip/
    /// and netif/, but its apps') and <see cref="Sources"/>, each by its flat name, its includes rewritten.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Read(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var src = Path.Combine(folder, "src");
        var include = Path.Combine(src, "include");
        var headers = Headers(folder);
        var known = headers.ToHashSet(StringComparer.Ordinal);
        return
        [
            .. headers.Select(path => new GeneratedFile(FlatName(path),
                Rewrite(File.ReadAllText(Path.Combine(include, path)), known, FolderOf(path)))),
            .. Sources.Select(path => new GeneratedFile(FlatName("src/" + path),
                Rewrite(File.ReadAllText(Path.Combine(src, path)), known))),
        ];
    }

    /// <summary>
    /// lwIP's headers the build has, by their paths under src/include ("lwip/opt.h", "lwip/priv/tcp_priv.h",
    /// "netif/ethernet.h"): lwip/ and its folders but apps/, and netif/ and its folders (core/init.c includes
    /// netif/ppp/ppp_opts.h whatever PPP_SUPPORT says).
    /// </summary>
    public static IReadOnlyList<string> Headers(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var include = Path.Combine(folder, "src", "include");
        return
        [
            .. Directory.GetFiles(Path.Combine(include, "lwip"), "*.h", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(Path.Combine(include, "netif"), "*.h", SearchOption.AllDirectories))
                .Select(path => Path.GetRelativePath(include, path).Replace('\\', '/'))
                .Where(path => !path.StartsWith("lwip/apps/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The flat name of an lwIP file: a header by its path under src/include ("lwip/priv/tcp_priv.h":
    /// "lwip_lwip_priv_tcp_priv.h"), a source by its path under lwIP's folder ("src/core/tcp.c": "lwip_src_core_tcp.c").
    /// </summary>
    public static string FlatName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return "lwip_" + path.Replace('/', '_');
    }

    /// <summary>
    /// <paramref name="text"/> with each <c>#include "path"</c> of a header in <paramref name="known"/> (lwIP's, by their
    /// path under src/include) naming its flat name, lwIP's arch/cc.h naming <see cref="ArchHeader"/>, and each
    /// <c>#include &lt;string.h&gt;</c> and the like (<see cref="LibcHeaders"/>) naming <see cref="LibcHeader"/>. A quoted
    /// path is looked for first beside the including file, in <paramref name="folder"/> (its folder under src/include:
    /// lwip/ip6_addr.h's <c>#include "def.h"</c> is lwip/def.h), then as a path under src/include, as a C compiler looks.
    /// </summary>
    public static string Rewrite(string text, IReadOnlySet<string> known, string folder = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(folder);
        text = QuotedInclude().Replace(text, match =>
        {
            var path = match.Groups["path"].Value;
            var beside = Normal(folder.Length == 0 ? path : folder + "/" + path);
            return path == "arch/cc.h" ? $"{match.Groups["head"].Value}\"{ArchHeader}\""
                : folder.Length > 0 && known.Contains(beside) ? $"{match.Groups["head"].Value}\"{FlatName(beside)}\""
                : known.Contains(path) ? $"{match.Groups["head"].Value}\"{FlatName(path)}\""
                : match.Value;
        });
        return AngleInclude().Replace(text, match => LibcHeaders.Contains(match.Groups["path"].Value)
            ? $"{match.Groups["head"].Value}\"{LibcHeader}\""
            : match.Value);
    }

    /// <summary>A header's folder under src/include ("lwip/priv/tcp_priv.h": "lwip/priv").</summary>
    private static string FolderOf(string path) => path.LastIndexOf('/') is var cut and > 0 ? path[..cut] : "";

    /// <summary>A path with its "." and ".." parts taken out ("lwip/priv/../def.h": "lwip/def.h").</summary>
    private static string Normal(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/'))
        {
            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else if (part is not ("." or ""))
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    [GeneratedRegex(@"#define LWIP_VERSION_MAJOR\s+2\b[\s\S]*#define LWIP_VERSION_MINOR\s+1\b")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"(?<head>^[ \t]*#[ \t]*include[ \t]*)""(?<path>[^""]+)""", RegexOptions.Multiline)]
    private static partial Regex QuotedInclude();

    [GeneratedRegex(@"(?<head>^[ \t]*#[ \t]*include[ \t]*)<(?<path>[^>]+)>", RegexOptions.Multiline)]
    private static partial Regex AngleInclude();
}
