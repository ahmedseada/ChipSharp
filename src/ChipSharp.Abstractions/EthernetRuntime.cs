using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's Ethernet files under lwIP (<see cref="IEthernetRuntime"/>, native Ethernet B: the
/// STM32H743's ETH): those whose code calls a function of ChipSharp.Hardware.Ethernet's or Net's
/// (ChipSharp_Runtime_EthernetConnect, ChipSharp_Runtime_NetConnect and the others), on a board whose file says
/// <c>"ethernet": true</c> among its capabilities. Such a program gets the Net core every port shares (chipsharp_net.c),
/// ChipSharp's lwIP port (chipsharp_lwip.c with lwipopts.h and its headers: <see cref="SharedFiles"/>), lwIP's own files
/// (<see cref="LwipSources"/>, from the tools' folder) and the chip's driver. A build adds them for such a program only, so
/// every other program is compiled from exactly the files it was before, to the byte.
/// </summary>
public static class EthernetRuntime
{
    /// <summary>What the names of Ethernet's runtime functions start with, as the TIR names them.</summary>
    public const string EthernetPrefix = "ChipSharp.Runtime.Ethernet";

    /// <summary>What the names of Net's runtime functions start with.</summary>
    public const string NetPrefix = "ChipSharp.Runtime.Net";

    /// <summary>
    /// ChipSharp's files every chip's lwIP build has (src/ChipSharp.Runtime.Shared): the Net core, the port over lwIP, its
    /// options, its arch header, its C library header and functions, the driver's interface.
    /// </summary>
    public static IReadOnlyList<string> SharedFiles { get; } =
    [
        "chipsharp_eth.h", "lwipopts.h", LwipSources.ArchHeader, LwipSources.LibcHeader, "chipsharp_lwip_libc.c",
        "chipsharp_lwip.c", "chipsharp_net.c",
    ];

    /// <summary>True when <paramref name="module"/> calls a function of Ethernet's or Net's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && (function.Name.StartsWith(EthernetPrefix, StringComparison.Ordinal)
                || function.Name.StartsWith(NetPrefix, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The Ethernet files for <paramref name="target"/> when <paramref name="module"/> uses Ethernet or Net, the target has
    /// its port and its runtime has them: <see cref="SharedFiles"/> (their includes of lwIP's headers by lwIP's flat names),
    /// lwIP's, then the chip's; none otherwise.
    /// </summary>
    /// <exception cref="ChipSharpException">lwIP is not installed (<see cref="LwipSources.Find"/>).</exception>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target,
        Func<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        if (runtime is not IEthernetRuntime ethernet || !HardwareContract.Has(target, "ethernet") || !UsedBy(module))
        {
            return [];
        }

        var folder = LwipSources.Find(target, environment ?? Environment.GetEnvironmentVariable);
        var headers = LwipSources.Headers(folder).ToHashSet(StringComparer.Ordinal);
        var lwip = LwipSources.Read(folder);
        return
        [
            .. SharedFiles.Select(name => new GeneratedFile(name, LwipSources.Rewrite(Text(name), headers))),
            .. lwip,
            .. ethernet.Ethernet(target).Files,
        ];
    }

    private static string Text(string name)
    {
        using var stream = typeof(EthernetRuntime).Assembly.GetManifestResourceStream(name)
            ?? throw new ChipSharpException($"The runtime file '{name}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
