// The C# side: each case on a fresh scratch chip, its state written after every step in renode/step.py's format.
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Renode.Peripherals.CPU;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;

namespace ArmV7MDiff;

internal static class CoreRun
{
    private static readonly FieldInfo ActiveIrqs = Private("activeIRQs");
    private static readonly FieldInfo PendingIrqs = Private("pendingIRQs");
    private static readonly FieldInfo MaskedInterrupt = Private("maskedInterruptPresent");

    public static int Run(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: armv7mdiff run <cases.txt> <trace.txt>");
            return 2;
        }

        using var writer = new StreamWriter(args[1], false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var c in Case.Read(args[0]))
        {
            try
            {
                RunCase(c, writer);
            }
            catch (Exception e)
            {
                writer.WriteLine("ERROR " + e.GetType().Name + ": " + e.Message.Replace('\n', ' '));
            }
        }

        writer.WriteLine("END");
        return 0;
    }

    private static void RunCase(Case c, TextWriter writer)
    {
        var chip = new ScratchChip(c.Cpu);
        var core = chip.Core;
        var regs = core.Regs;
        var cpu = (ICortexM)core;
        foreach (var (address, bytes) in c.Memory)
        {
            chip.Load(address, bytes);
        }

        // as step.py sets them: VTOR, the PC (Renode's PC property sets the Thumb bit), then the rest
        foreach (var (name, value) in c.Registers.Where(r => r.Name == "vtor"))
        {
            cpu.VectorTableOffset = value;
        }

        foreach (var (name, value) in c.Registers.Where(r => r.Name == "pc"))
        {
            regs.Pc = value & ~1u;
            regs.Xpsr |= M33Registers.XPSR_T;
        }

        foreach (var (name, value) in c.Registers.Where(r => r.Name is not ("vtor" or "pc")))
        {
            switch (name)
            {
                case "xpsr":
                    regs.Xpsr = value;
                    break;
                case "fpscr":
                    regs.Fpscr = value;
                    break;
                case "msp":
                    regs.Msp = value;
                    if (!regs.ActiveSpIsPsp())
                    {
                        regs.Sp = value;
                    }

                    break;
                case "psp":
                    regs.Psp = value;
                    if (regs.ActiveSpIsPsp())
                    {
                        regs.Sp = value;
                    }

                    break;
                case "sp":
                    regs.Sp = value;
                    break;
                case "lr":
                    regs.Lr = value;
                    break;
                default:
                    if (name.StartsWith('s'))
                    {
                        regs.S[int.Parse(name[1..], CultureInfo.InvariantCulture)] = BitConverter.UInt32BitsToSingle(value);
                    }
                    else
                    {
                        regs.R[int.Parse(name[1..], CultureInfo.InvariantCulture)] = value;
                    }

                    break;
            }
        }

        chip.Machine.Bus.CurrentCPU = core;
        writer.WriteLine("CASE " + c.Name);
        writer.WriteLine(State(chip, 0, c.Cpu == "cortex-m4f"));
        for (var step = 1; step <= c.Steps; step++)
        {
            if (c.Events.TryGetValue(step, out var events))
            {
                foreach (var (line, level) in events)
                {
                    chip.Nvic.OnGPIO(line, level);
                }
            }

            if (c.Range is var (start, end) && (regs.Pc < start || regs.Pc >= end))
            {
                regs.Pc = start;
                writer.WriteLine($"R {start:x}");
            }

            int units;
            try
            {
                units = core.ExecuteInstruction();
                chip.Advance(10.0 * units);
            }
            catch (IndexOutOfRangeException e) when (e.StackTrace?.Contains("NVIC", StringComparison.Ordinal) == true)
            {
                // Renode's NVIC throws for a byte or halfword written past its priorities, which ends Renode: the case
                // ends there, as the Renode side's ends (Program.RunRenode)
                writer.WriteLine("X the NVIC threw");
                return;
            }

            writer.WriteLine(State(chip, step, c.Cpu == "cortex-m4f"));
        }

        foreach (var (address, length) in c.Hashes)
        {
            var hash = 0x811c9dc5u;
            for (var i = 0u; i < length; i++)
            {
                hash = (hash ^ chip.ReadUint8(address + i)) * 0x01000193;
            }

            writer.WriteLine($"M {address:x} {hash:x}");
        }
    }

    private static string State(ScratchChip chip, int step, bool fpu)
    {
        var core = chip.Core;
        var regs = core.Regs;
        var cpu = (ICortexM)core;
        var nvic = chip.Nvic;
        var s = new StringBuilder("S ");
        s.Append(step.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < 16; i++)
        {
            s.Append(' ').Append(Hex(regs.R[i]));
        }

        var onPsp = regs.ActiveSpIsPsp();
        s.Append(" x=").Append(Hex(regs.Xpsr));
        s.Append(" pm=").Append(Hex((uint)regs.Primask));
        s.Append(" bp=").Append(Hex((uint)regs.Basepri));
        s.Append(" fm=").Append(Hex((uint)regs.Faultmask));
        s.Append(" ct=").Append(Hex((uint)regs.Control));
        s.Append(" msp=").Append(Hex(onPsp ? unchecked((uint)regs.Msp) : regs.Sp));
        s.Append(" psp=").Append(Hex(onPsp ? regs.Sp : unchecked((uint)regs.Psp)));
        if (fpu)
        {
            s.Append(" fp=").Append(Hex(regs.Fpscr));
            s.Append(" s=").Append(string.Join(",", regs.S.Select(f => Hex(BitConverter.SingleToUInt32Bits(f)))));
            s.Append(" fpccr=").Append(Hex(cpu.FPCCR));
            s.Append(" fpcar=").Append(Hex(cpu.FPCAR));
        }

        s.Append(" t=").Append(((long)Math.Round(chip.Nanoseconds)).ToString(CultureInfo.InvariantCulture));
        s.Append(" n=").Append(core.ExecutedInstructions.ToString(CultureInfo.InvariantCulture));
        var active = ((IEnumerable)ActiveIrqs.GetValue(nvic)!).Cast<int>().Reverse();
        var pending = ((IEnumerable)PendingIrqs.GetValue(nvic)!).Cast<int>();
        s.Append(" a=").Append(string.Join(",", active.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        s.Append(" p=").Append(string.Join(",", pending.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        s.Append(" irq=").Append(nvic.IRQ.IsSet ? '1' : '0');
        s.Append(" wk=").Append((bool)MaskedInterrupt.GetValue(nvic)! ? '1' : '0');
        s.Append(" cfsr=").Append(Hex(cpu.FaultStatus));
        // read as Renode's monitor reads them, not as the CPU
        var current = chip.Machine.Bus.CurrentCPU;
        chip.Machine.Bus.CurrentCPU = null;
        s.Append(" hfsr=").Append(Hex(nvic.ReadDoubleWord(0xd2c)));
        s.Append(" shcsr=").Append(Hex(nvic.ReadDoubleWord(0xd24)));
        chip.Machine.Bus.CurrentCPU = current;
        return s.ToString();
    }

    private static string Hex(uint value) => value.ToString("x", CultureInfo.InvariantCulture);

    private static FieldInfo Private(string name) =>
        typeof(NVIC).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new MissingFieldException(nameof(NVIC), name);
}
