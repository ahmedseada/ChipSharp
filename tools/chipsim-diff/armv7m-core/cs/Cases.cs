// The cases file both sides read (renode/step.py and this runner): a list of cases, each a CPU, its memory, its
// registers, the interrupt lines raised and lowered before given steps, and the steps to run.
//
//   case <name> <cortex-m3|cortex-m4f>
//   mem <address> <bytes in hexadecimal>         loaded after the memory is cleared
//   reg <name> <value>                           vtor, pc, xpsr, msp, psp, r0 to r12, lr, sp, fpscr, s0 to s31
//   irq <step> <line> <0|1>                      the NVIC's external line, set before that step
//   range <start> <end>                          a PC outside it goes back to start before a step
//   hash <address> <length>                      the memory's FNV-1a hash written at the end
//   steps <n>
//   end
using System.Globalization;
using System.Text;

namespace ArmV7MDiff;

internal sealed class Case
{
    public required string Name { get; init; }

    public required string Cpu { get; init; }

    public List<(uint Address, byte[] Bytes)> Memory { get; } = [];

    public List<(string Name, uint Value)> Registers { get; } = [];

    public SortedDictionary<int, List<(int Line, bool Level)>> Events { get; } = [];

    public (uint Start, uint End)? Range { get; set; }

    public List<(uint Address, uint Length)> Hashes { get; } = [];

    public int Steps { get; set; }

    public static List<Case> Read(string path)
    {
        var cases = new List<Case>();
        Case? current = null;
        foreach (var line in File.ReadLines(path))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0].StartsWith('#'))
            {
                continue;
            }

            switch (words[0])
            {
                case "case":
                    current = new Case { Name = words[1], Cpu = words[2] };
                    break;
                case "mem":
                    current!.Memory.Add((Hex(words[1]), Convert.FromHexString(words[2])));
                    break;
                case "reg":
                    current!.Registers.Add((words[1], Hex(words[2])));
                    break;
                case "irq":
                    var step = int.Parse(words[1], CultureInfo.InvariantCulture);
                    if (!current!.Events.TryGetValue(step, out var list))
                    {
                        current.Events[step] = list = [];
                    }

                    list.Add((int.Parse(words[2], CultureInfo.InvariantCulture), words[3] != "0"));
                    break;
                case "range":
                    current!.Range = (Hex(words[1]), Hex(words[2]));
                    break;
                case "hash":
                    current!.Hashes.Add((Hex(words[1]), Hex(words[2])));
                    break;
                case "steps":
                    current!.Steps = int.Parse(words[1], CultureInfo.InvariantCulture);
                    break;
                case "end":
                    cases.Add(current!);
                    current = null;
                    break;
            }
        }

        return cases;
    }

    public void Write(TextWriter writer)
    {
        writer.WriteLine($"case {Name} {Cpu}");
        foreach (var (address, bytes) in Memory)
        {
            writer.WriteLine($"mem {address:x} {Convert.ToHexString(bytes).ToLowerInvariant()}");
        }

        foreach (var (name, value) in Registers)
        {
            writer.WriteLine($"reg {name} {value:x}");
        }

        foreach (var (step, events) in Events)
        {
            foreach (var (line, level) in events)
            {
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"irq {step} {line} {(level ? 1 : 0)}"));
            }
        }

        if (Range is var (start, end))
        {
            writer.WriteLine($"range {start:x} {end:x}");
        }

        foreach (var (address, length) in Hashes)
        {
            writer.WriteLine($"hash {address:x} {length:x}");
        }

        writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"steps {Steps}"));
        writer.WriteLine("end");
    }

    public static void WriteAll(string path, IEnumerable<Case> cases)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var c in cases)
        {
            c.Write(writer);
        }
    }

    private static uint Hex(string text) => uint.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
