using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.Nrf52840;

/// <summary>
/// What a program that uses ChipSharp.Hardware.ThreadNetwork is built with on the nRF52840 (<see cref="ThreadBuild"/>):
/// OpenThread and mbedTLS (<see cref="OpenThreadSources"/>), and of github.com/openthread/ot-nrf528xx (setup/tools.json's
/// "ot-nrf528xx", or the folder <see cref="Variable"/> names) OpenThread's platform files for the chip, Nordic's IEEE
/// 802.15.4 radio driver, nrfx's register layer and Arm's CMSIS headers, all BSD-3-Clause; ChipSharp's shared Thread core and
/// its port (chipsharp_thread.c, chipsharp_thread_openthread.c), and the chip's file under it (<see cref="SourceFileName"/>).
/// <para>
/// That repository also has files of Nordic's SDK whose licence allows them on Nordic's chips only ("must only be used with a
/// Nordic Semiconductor ASA integrated circuit") and forbids taking the program apart. They must not get into a program that
/// ChipSharp's users give away under terms of their own: setup does not unpack them (the entry's "exclude"), nothing here
/// names one, and the build refuses a file with that clause wherever it comes from (<see cref="Refuse"/>). ChipSharp's own
/// headers in thread/ take the places of those the platform files include.
/// </para>
/// </summary>
internal static class Nrf52840Thread
{
    /// <summary>The sources' id in setup/tools.json.</summary>
    public const string ToolId = "ot-nrf528xx";

    /// <summary>The environment variable that names an ot-nrf528xx folder instead.</summary>
    public const string Variable = "CHIPSHARP_OT_NRF528XX";

    /// <summary>The C file with the start, the loop and the lock.</summary>
    public const string SourceFileName = "nrf52840_thread.c";

    /// <summary>The words that only Nordic's own licence has.</summary>
    private const string NordicOnly = "must only be used with a";

    private const string Nordic = "third_party/NordicSemiconductor";

    private const string ConfigFileName = "nrf52840_openthread_config.h";

    /// <summary>ChipSharp's headers for them, embedded as thread/&lt;name&gt;.</summary>
    private static readonly string[] OwnHeaders =
    [
        ConfigFileName, "nrf52840_radio_config.h", "platform-config.h", "transport-config.h", "nrf_drv_clock.h", "nrf_error.h",
        "nrfx_config.h", "nrfx_glue.h",
    ];

    /// <summary>
    /// The radio driver's files, relative to its folder: what the repository's CMakeLists.txt lists for one protocol on the
    /// radio, but its clock (nrf52840_thread.c's instead) and its amplifiers' pins (there is none).
    /// </summary>
    private static readonly string[] Driver =
    [
        "fal/nrf_802154_fal.c", "mac_features/ack_generator/nrf_802154_ack_data.c",
        "mac_features/ack_generator/nrf_802154_ack_generator.c", "mac_features/ack_generator/nrf_802154_enh_ack_generator.c",
        "mac_features/ack_generator/nrf_802154_imm_ack_generator.c", "mac_features/nrf_802154_csma_ca.c",
        "mac_features/nrf_802154_delayed_trx.c", "mac_features/nrf_802154_filter.c", "mac_features/nrf_802154_frame_parser.c",
        "mac_features/nrf_802154_precise_ack_timeout.c", "nrf_802154.c", "nrf_802154_core.c", "nrf_802154_core_hooks.c",
        "nrf_802154_critical_section.c", "nrf_802154_debug.c", "nrf_802154_notification_direct.c", "nrf_802154_pib.c",
        "nrf_802154_priority_drop_direct.c", "nrf_802154_request_direct.c", "nrf_802154_rssi.c", "nrf_802154_rx_buffer.c",
        "nrf_802154_timer_coord.c", "platform/coex/nrf_802154_wifi_coex_none.c", "platform/hp_timer/nrf_802154_hp_timer.c",
        "rsch/nrf_802154_rsch.c", "rsch/nrf_802154_rsch_crit_sect.c", "rsch/raal/single_phy/single_phy.c",
        "timer_scheduler/nrf_802154_timer_sched.c",
    ];

    /// <summary>The driver's folders its files include headers from.</summary>
    private static readonly string[] DriverIncludes =
    [
        "", "/fem", "/mac_features", "/mac_features/ack_generator", "/platform/clock", "/platform/lp_timer",
        "/platform/temperature", "/rsch", "/rsch/raal",
    ];

    /// <summary>OpenThread's platform files for the chip (ot-nrf528xx's src/src).</summary>
    private static readonly string[] Platform =
        ["alarm.c", "entropy.c", "flash.c", "flash_nosd.c", "misc.c", "radio.c", "temp.c"];

    /// <summary>What they use of OpenThread's helpers for platforms (its examples/platforms/utils).</summary>
    private static readonly string[] PlatformUtilities = ["link_metrics.cpp", "mac_frame.cpp", "soft_source_match_table.c"];

    /// <summary>Arm's CMSIS headers for the Cortex-M4.</summary>
    private static readonly string[] Cmsis = ["cmsis_gcc.h", "core_cm4.h", "core_cmFunc.h", "core_cmInstr.h", "core_cmSimd.h"];

    /// <summary>The sources and how they are compiled, for <paramref name="target"/>, a <see cref="ThreadBuild.On"/> copy.</summary>
    public static SourceLibrary Library(TargetDescription target, Func<string, string?> environment)
    {
        var openThread = OpenThreadSources.Find(target, environment);
        var mbedTls = OpenThreadSources.FindMbedTls(target, environment);
        var chip = OpenThreadSources.Folder(target, environment, ToolId, Variable, "ot-nrf528xx", Nordic + "/drivers/radio/nrf_802154.c");
        string InChip(string path) => Path.Combine(chip, path.Replace('/', Path.DirectorySeparatorChar));
        string InOpenThread(string path) => Path.Combine(openThread, path.Replace('/', Path.DirectorySeparatorChar));

        var flags = OpenThreadSources.Flags(openThread, mbedTls, ThreadBuild.Parts(target), ConfigFileName);
        List<string> driver =
        [
            .. flags, "-DNRF52840_XXAA", "-DNRF_802154_PROJECT_CONFIG=\"nrf52840_radio_config.h\"", "-DRAAL_SINGLE_PHY=1",
            "-DENABLE_FEM=0", "-DNDEBUG",
            .. DriverIncludes.Select(folder => OpenThreadSources.Include(chip, $"{Nordic}/drivers/radio{folder}")),
            .. new[] { "", "/hal", "/mdk", "/soc" }.Select(folder => OpenThreadSources.Include(chip, $"{Nordic}/nrfx{folder}")),
        ];
        List<string> platform =
        [
            .. driver, "-DNRFX_NVMC_ENABLED=1", OpenThreadSources.Include(chip, "src/src"),
            OpenThreadSources.Include(openThread, "examples/platforms"),
            OpenThreadSources.Include(chip, $"{Nordic}/nrfx/drivers/include"),
        ];

        List<string> driverSources = [.. Driver.Select(file => InChip($"{Nordic}/drivers/radio/{file}"))];
        List<string> platformSources =
        [
            .. Platform.Select(file => InChip("src/src/" + file)), InChip($"{Nordic}/nrfx/drivers/src/nrfx_nvmc.c"),
        ];
        foreach (var source in driverSources.Concat(platformSources))
        {
            Refuse(source, File.ReadAllText(source));
        }

        string[] chipHeaders = ["src/src", $"{Nordic}/cmsis", $"{Nordic}/drivers/radio", $"{Nordic}/nrfx"];
        var digest = OpenThreadSources.Digest(chipHeaders.Select(InChip), Refuse) + OpenThreadSources.Digest(
        [
            InOpenThread("include"), InOpenThread("src"), InOpenThread("third_party/mbedtls"), InOpenThread("examples/platforms"),
            Path.Combine(mbedTls, "include"), Path.Combine(mbedTls, "library"),
        ]);
        return new SourceLibrary("openthread", digest,
            [
                .. OpenThreadSources.CLibrary,
                .. OwnHeaders.Select(name => new GeneratedFile(name, EmbeddedText.Read(typeof(Nrf52840Thread), "thread/" + name))),
                .. Cmsis.Select(name => new GeneratedFile(name, ForClang(File.ReadAllText(InChip($"{Nordic}/cmsis/{name}"))))),
            ],
            [
                new SourceLibraryPart(flags, [.. OpenThreadSources.Core(openThread), .. OpenThreadSources.MbedTls(mbedTls)],
                    [OpenThreadSources.CLibrarySource, Nrf52840Runtime.Source("chipsharp_thread.c"),
                        Nrf52840Runtime.Source("chipsharp_thread_openthread.c")]),
                new SourceLibraryPart(driver, driverSources, []),
                new SourceLibraryPart(platform,
                    [.. platformSources, .. PlatformUtilities.Select(file => InOpenThread("examples/platforms/utils/" + file))],
                    [Nrf52840Runtime.Source(SourceFileName)]),
            ]);
    }

    /// <summary>
    /// CMSIS's cmsis_gcc.h names the FPU's status register "vfpcc" in what __set_FPSCR changes, a name only GCC knows: clang
    /// stops at it. Without it the instruction is the same, and nothing here calls that function. The five headers are files
    /// of the build's folder for this one word, as they include each other from their own folder first.
    /// </summary>
    internal static string ForClang(string header) => header.Replace(" : \"vfpcc\"", "", StringComparison.Ordinal);

    /// <summary>Stops the build at a file under Nordic's own licence (see the class).</summary>
    /// <exception cref="ChipSharpException"><paramref name="text"/> has the clause.</exception>
    internal static void Refuse(string path, string text)
    {
        if (text.Contains(NordicOnly, StringComparison.Ordinal))
        {
            throw new ChipSharpException($"'{path}' is under Nordic's own licence, which allows it on Nordic's chips only: " +
                "ChipSharp builds no program with it. It needs ot-nrf528xx's BSD-3-Clause files alone, which chipsharp setup " +
                $"unpacks, or the folder {Variable} names.");
        }
    }
}
