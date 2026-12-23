// A random program: random handlers, a prologue that sets the PPB, the stacks, the masks and the registers up, then a
// random body of Thumb-2 instructions (raw encodings from the templates below, valid ARMv7-M, never UNPREDICTABLE:
// no SP or PC where the architecture forbids them), with the exceptions, faults or FPU work of its suite.
using System.Globalization;
using System.Text;

namespace ArmV7MDiff;

internal sealed partial class RandomProgram
{
    private const uint Counters = 0x20000000; // the handlers count each exception here, one word for each number
    private const uint Data = 0x20000100; // random data the loads and stores reach
    private const uint DataSize = 0x7f00;

    private readonly Random r;
    private readonly string suite;
    private readonly string cpu;
    private readonly bool dsp;
    private readonly bool fpu;
    private readonly StringBuilder body = new();
    private int itLeft; // instructions left in an IT block being written
    private int lines; // body instructions written

    public RandomProgram(Random random, string suite, string cpu)
    {
        r = random;
        this.suite = suite;
        this.cpu = cpu;
        dsp = true; // Renode's Cortex-M3 runs the DSP extension's instructions too (CortexMProfile.CortexM3)
        fpu = cpu == "cortex-m4f";
    }

    public Case Build(string name)
    {
        var handlers = Handlers();
        Prologue();
        var count = suite == "int" ? r.Next(150, 400) : r.Next(100, 250);
        for (var i = 0; i < count; i++)
        {
            Instruction();
        }

        while (itLeft > 0)
        {
            Emit16(0xbf00); // NOP, the IT block's rest
        }

        var source = Generator.Skeleton(handlers, body.ToString());
        var image = Generator.Assemble(source, cpu);
        var c = new Case { Name = name, Cpu = cpu, Steps = suite == "int" ? 500 : 700 };
        c.Memory.Add((ScratchChip.FlashBase, image));
        var data = new byte[DataSize];
        r.NextBytes(data);
        c.Memory.Add((Data, data));
        c.Registers.Add(("vtor", ScratchChip.FlashBase));
        c.Registers.Add(("msp", 0x20010000));
        c.Registers.Add(("xpsr", 0x01000000));
        c.Registers.Add(("pc", Generator.BodyStart));
        if (fpu)
        {
            c.Registers.Add(("fpscr", RandomFpscr()));
            for (var i = 0; i < 32; i++)
            {
                c.Registers.Add(("s" + i.ToString(CultureInfo.InvariantCulture), RandomFloat()));
            }
        }

        // a PC outside the image's code goes back to the body's start
        c.Range = (0x080000c0, ScratchChip.FlashBase + (uint)image.Length);
        if (suite != "int")
        {
            // pulses on the interrupt lines 0 to 7
            for (var i = r.Next(0, 6); i > 0; i--)
            {
                var step = r.Next(30, c.Steps - 10);
                var line = r.Next(8);
                AddEvent(c, step, line, true);
                AddEvent(c, step + r.Next(1, 30), line, false);
            }
        }

        c.Hashes.Add((0x20000000, 0x10000));
        return c;
    }

    private static void AddEvent(Case c, int step, int line, bool level)
    {
        if (!c.Events.TryGetValue(step, out var list))
        {
            c.Events[step] = list = [];
        }

        list.Add((line, level));
    }

    // ---- the prologue: the PPB, the stacks, CONTROL and the masks, the registers ----

    private void Prologue()
    {
        var ccr = (r.Next(2) == 0 ? 0x200u : 0) | (suite == "fault" && r.Next(3) == 0 ? 0x10u : 0)
            | (suite == "fault" && r.Next(4) == 0 ? 0x8u : 0);
        Store(0xe000ed14, ccr); // CCR: STKALIGN, DIV_0_TRP, UNALIGN_TRP
        if (suite != "int")
        {
            Store(0xe000ed24, (uint)r.Next(8) << 16); // SHCSR: MEMFAULTENA, BUSFAULTENA, USGFAULTENA
            Store(0xe000ed0c, 0x05fa0000 | ((uint)r.Next(8) << 8)); // AIRCR: PRIGROUP
            Store(0xe000ed18, Priority() | (Priority() << 8) | (Priority() << 16)); // SHPR1
            Store(0xe000ed1c, Priority() << 24); // SHPR2: SVCall
            Store(0xe000ed20, (Priority() << 16) | (Priority() << 24)); // SHPR3: PendSV, SysTick
            Store(0xe000e400, Priority() | (Priority() << 8) | (Priority() << 16) | (Priority() << 24)); // IPR0
            Store(0xe000e404, Priority() | (Priority() << 8) | (Priority() << 16) | (Priority() << 24)); // IPR1
            Store(0xe000e100, (uint)r.Next(256)); // ISER0: interrupts 0 to 7
            if (r.Next(3) != 0)
            {
                // SysTick: RELOAD, CURRENT written (Renode's loads RELOAD at once), enabled with its interrupt
                Store(0xe000e014, (uint)r.Next(20, 300));
                Store(0xe000e018, 0);
                Store(0xe000e010, 7);
            }

            if (r.Next(4) == 0)
            {
                Store(0xe000ed10, (uint)(r.Next(2) << 4)); // SCR: SEVONPEND
            }
        }

        if (fpu)
        {
            // CPACR: the FPU on (most cases) or off; FPCCR: ASPEN and LSPEN, each on or off
            Store(0xe000ed88, r.Next(6) == 0 ? 0u : r.Next(5) == 0 ? 0x500000u : 0xf00000u);
            Store(0xe000ef34, ((uint)r.Next(4)) << 30);
        }

        // the process stack, and Thread mode on it, or unprivileged, sometimes
        Line("movw r0, #0xc000");
        Line("movt r0, #0x2000");
        Line("msr psp, r0");
        var control = (r.Next(3) == 0 ? 2u : 0) | (suite != "int" && r.Next(5) == 0 ? 1u : 0);
        Line($"movs r0, #{control}");
        Line("msr control, r0");
        Line("isb");
        for (var i = 0; i <= 12; i++)
        {
            Load(i, RandomValue());
        }

        Load(14, RandomValue());
        Load(0, (uint)r.Next(32) << 27);
        Line("msr apsr_nzcvq, r0");
        if (dsp)
        {
            Load(0, (uint)r.Next(16) << 16);
            Line(".inst.w 0xf3808400 @ msr apsr_g, r0");
        }

        Load(0, RandomValue());
    }

    private uint Priority() => r.Next(4) == 0 ? (uint)r.Next(256) : (uint)r.Next(16) << 4;

    private void Store(uint address, uint value)
    {
        Load(0, address);
        Load(1, value);
        Line("str r1, [r0]");
    }

    private void Load(int register, uint value)
    {
        Line($"movw r{register}, #0x{value & 0xffff:x}");
        Line($"movt r{register}, #0x{value >> 16:x}");
    }

    private uint RandomValue() => r.Next(8) switch
    {
        0 or 1 or 2 => Data + (uint)r.Next((int)DataSize - 64) & (r.Next(4) == 0 ? ~0u : ~3u),
        3 => (uint)r.Next(256),
        4 => new[] { 0u, 0xffffffffu, 0x80000000u, 0x7fffffffu, 1u, 0x8000u, 0xffff8000u }[r.Next(7)],
        _ => (uint)r.NextInt64(1L << 32),
    };

    private void Line(string text) => body.Append("    ").Append(text).Append('\n');

    private void Emit16(uint hw)
    {
        body.Append(CultureInfo.InvariantCulture, $"    .inst.n 0x{hw:x4}\n");
        lines++;
        if (itLeft > 0)
        {
            itLeft--;
        }
    }

    private void Emit32(uint hw0, uint hw1)
    {
        body.Append(CultureInfo.InvariantCulture, $"    .inst.w 0x{hw0:x4}{hw1:x4}\n");
        lines++;
        if (itLeft > 0)
        {
            itLeft--;
        }
    }

    // ---- the body ----

    private void Instruction()
    {
        if (itLeft == 0 && r.Next(12) == 0)
        {
            // an IT block: 1 to 4 instructions, each Then or Else
            var count = r.Next(1, 5);
            var cond = (uint)r.Next(14);
            var mask = 1u << (4 - count);
            for (var i = 1; i < count; i++)
            {
                if (r.Next(2) == 0)
                {
                    mask |= 1u << (4 - i);
                }
            }

            // the mask's bits are relative to firstcond's bit 0
            if ((cond & 1) == 0)
            {
                mask ^= (0xfu << (5 - count)) & 0xf;
            }

            Emit16(0xbf00 | (cond << 4) | (mask & 0xf));
            itLeft = count;
            return;
        }

        if (itLeft == 0 && r.Next(25) == 0)
        {
            // a base register back into the data
            var reg = r.Next(13);
            var value = Data + (uint)r.Next((int)DataSize - 256) & ~3u;
            Emit32(0xf240 | ((value >> 1) & 0x400) | ((value >> 12) & 0xf), ((value << 4) & 0x7000) | ((uint)reg << 8) | (value & 0xff));
            Emit32(0xf2c0 | ((value >> 17) & 0x400) | ((value >> 28) & 0xf), ((value >> 12) & 0x7000) | ((uint)reg << 8) | ((value >> 16) & 0xff));
            return;
        }

        switch (suite)
        {
            case "exc" when itLeft == 0 && r.Next(8) == 0:
                ExceptionAction();
                return;
            case "fault" when itLeft == 0 && r.Next(10) == 0:
                FaultAction();
                return;
            case "fpu" when r.Next(2) == 0:
                FpuInstruction();
                return;
        }

        if (r.Next(2) == 0)
        {
            Thumb16();
        }
        else
        {
            Thumb32();
        }
    }

    private int Reg() => r.Next(13);

    private int LowReg() => r.Next(8);

    // R0 to R12 or LR
    private int RegOrLr() => r.Next(14) is var x && x == 13 ? 14 : x;

    private bool LastInIt => itLeft == 1;

    private bool InIt => itLeft > 0;
}
