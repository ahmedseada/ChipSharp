// The C# side of the Cortex-M33 differentials: each command runs chipsim's port of rp2350js on what the Node side ran
// (its cases file, or the same seed) and writes the same trace, or compares with the Node side's results itself.
// scripts/diff.mjs runs both sides and compares; the README says what each command checks.
namespace M33Diff;

internal static class Program
{
    private const string Usage = """
        usage: m33diff <command> ...
          core <cases.json> <trace.txt>              the core, Thumb-16, exceptions, the PPB: js/core.mjs's trace
          units <ops.json> <trace.txt>               Timer32 and the unimplemented peripheral: js/units.mjs's trace
          fpu-helpers <cases> <seed> <results>       FpuHelpers, compared with js/fpu-helpers.mjs's results
          thumb32 <cases> [<second run>] [-v]        one Thumb-32 instruction a case, compared with js/thumb32.mjs's
          programs <programs> [-c] [-v]              random programs through the core's step, compared with js/programs.mjs's
          chip <image.uf2> <out.txt> [options]       the chip from reset: js/chip.mjs's trace (its options)

        """;

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.Write(Usage);
            return 2;
        }

        var rest = args[1..];
        switch (args[0])
        {
            case "core": return CoreDiff.Run(rest);
            case "units": return UnitsDiff.Run(rest);
            case "fpu-helpers": return FpuHelpersDiff.Run(rest);
            case "thumb32": return Thumb32Diff.Run(rest);
            case "programs": return ProgramsDiff.Run(rest);
            case "chip": return ChipDiff.Run(rest);
            default:
                Console.Error.Write(Usage);
                return 2;
        }
    }
}
