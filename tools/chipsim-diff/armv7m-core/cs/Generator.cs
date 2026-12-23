// The cases: programs assembled with LLVM (setup's llvm-mc and ld.lld), laid out as program.s says, run from a random
// state. Suites (README.md): directed (cases/*.s, each on both CPUs), int (random Thumb-2), exc (random Thumb-2 with
// exceptions: SysTick, PendSV, SVC, interrupt lines, priorities, masks, nesting, sleep), fault (random Thumb-2 with
// faults: UNDEFINED encodings, UDF, BKPT, alignment, division by 0, coprocessors, bad exception returns, escalation),
// fpu (the Cortex-M4F's FPU, lazy stacking).
using System.Globalization;
using System.Text;

namespace ArmV7MDiff;

internal static partial class Generator
{
    public const uint BodyStart = 0x08000400;

    public static void Write(string suite, int seed, int count, string path)
    {
        var cases = suite switch
        {
            "directed" => Directed(),
            "int" or "exc" or "fault" or "fpu" => Random(suite, seed, count),
            _ => throw new ArgumentException($"no suite {suite}"),
        };
        Case.WriteAll(path, cases);
    }

    // every cases/*.s on both CPUs (a file whose first line says "m4f only" on the Cortex-M4F alone): its text is the
    // body of the common program (Skeleton, with the handlers of the int suite), run for 400 steps or as many as a
    // line "@ steps <n>" says
    private static List<Case> Directed()
    {
        var cases = new List<Case>();
        foreach (var file in Directory.GetFiles(Tools.CasesFolder, "*.s").Order(StringComparer.Ordinal))
        {
            var text = File.ReadAllText(file);
            var source = Skeleton(RandomProgram.SimpleHandlers, text);
            foreach (var cpu in new[] { "cortex-m3", "cortex-m4f" })
            {
                if (cpu == "cortex-m3" && text.StartsWith("@ m4f only", StringComparison.Ordinal))
                {
                    continue;
                }

                var image = Assemble(source, cpu);
                var steps = text.Split('\n').Select(line => line.Split(' ')).Where(w => w.Length == 3 && w[0] == "@" && w[1] == "steps")
                    .Select(w => int.Parse(w[2], CultureInfo.InvariantCulture)).DefaultIfEmpty(400).First();
                var c = new Case { Name = Path.GetFileNameWithoutExtension(file) + "-" + cpu, Cpu = cpu, Steps = steps };
                c.Memory.Add((ScratchChip.FlashBase, image));
                c.Registers.Add(("vtor", ScratchChip.FlashBase));
                c.Registers.Add(("msp", 0x20010000));
                c.Registers.Add(("xpsr", 0x01000000));
                c.Registers.Add(("pc", BodyStart));
                c.Hashes.Add((0x20000000, 0x10000));
                cases.Add(c);
            }
        }

        return cases;
    }

    /// <summary>
    /// Assembles a program for the CPU (thumbv7m, or thumbv7em with FPv4-SP) and links it at the flash's start: the
    /// image's bytes. The program puts its vector table first and its `body` at <see cref="BodyStart"/>.
    /// </summary>
    public static byte[] Assemble(string source, string cpu, IEnumerable<string>? defines = null)
    {
        var bin = Tools.LlvmBin;
        var work = Path.Combine(Tools.OutFolder, "asm", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(work);
        try
        {
            var asm = Path.Combine(work, "p.s");
            File.WriteAllText(asm, source);
            var args = new List<string>
            {
                cpu == "cortex-m3" ? "-triple=thumbv7m-none-eabi" : "-triple=thumbv7em-none-eabi",
                cpu == "cortex-m3" ? "-mcpu=cortex-m3" : "-mcpu=cortex-m4",
                "-filetype=obj", asm, "-o", Path.Combine(work, "p.o"),
            };
            foreach (var define in defines ?? [])
            {
                args.Add("--defsym");
                args.Add(define);
            }

            Tools.Run(Path.Combine(bin, "llvm-mc"), args);
            Tools.Run(Path.Combine(bin, "ld.lld"),
                ["-Ttext=0x08000000", "--entry=0x08000000", Path.Combine(work, "p.o"), "-o", Path.Combine(work, "p.elf")]);
            Tools.Run(Path.Combine(bin, "llvm-objcopy"), ["-O", "binary", Path.Combine(work, "p.elf"), Path.Combine(work, "p.bin")]);
            return File.ReadAllBytes(Path.Combine(work, "p.bin"));
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }

    // ---- the random suites ----

    private static List<Case> Random(string suite, int seed, int count)
    {
        var cases = new Case[count];
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var caseSeed = seed * 100003 + i;
            var random = new Random(caseSeed);
            var cpu = suite == "fpu" || random.Next(2) == 1 ? "cortex-m4f" : "cortex-m3";
            cases[i] = new RandomProgram(random, suite, cpu).Build($"{suite}-{seed}-{i}");
        });
        return [.. cases];
    }

    /// <summary>The common part of every program: the vector table and the handlers (program.s's layout).</summary>
    public static string Skeleton(string handlers, string body) => string.Create(CultureInfo.InvariantCulture, $$"""
            .syntax unified
            .thumb
            .section .text
        vectors:
            .word 0x20010000
            .word body
            .word nmi
            .word fault
            .word fault
            .word fault
            .word fault
            .word fault
            .word fault
            .word fault
            .word fault
            .word svc
            .word fault
            .word fault
            .word pendsv
            .word systick
            .irp n,0,1,2,3,4,5,6,7
            .word irq\n
            .endr
            .rept 24
            .word irq0
            .endr
        {{handlers}}
            .org 0x400
            .thumb_func
        body:
        {{body}}
        end:
            b end
        """);
}
