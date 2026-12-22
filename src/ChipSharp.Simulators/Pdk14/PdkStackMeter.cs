using System.Globalization;

namespace ChipSharp.Simulators.Pdk14;

/// <summary>
/// How deep a Padauk program's stack went in a run: what chipsim's --stack prints, and what a test reads to prove a
/// program's stack fits its chip's RAM (the 64 bytes of a PMS150C leave little room). The stack grows up from where the
/// program set SP first (SDCC's start-up: the end of the variables) to the end of RAM; each call and the interrupt push 2
/// bytes, push af 2, and a reentrant function's frame its bytes. The meter reads SP after every instruction and after the
/// interrupt's push, and keeps, as the research's stack meter did (the padauk-cores handoff, 11.2): the deepest SP of
/// all; the deepest SP of the program outside the interrupt while interrupts are enabled (where an interrupt can come on
/// top); the most the interrupt took above the SP it came at; and so an upper bound of what the stack can need, the
/// larger of the deepest seen and the deepest outside the interrupt with the deepest interrupt on top. The interrupt runs
/// from its push until SP is back at or below where it came (its reti).
/// </summary>
public sealed class PdkStackMeter
{
    private int _entry = -1;

    /// <summary>
    /// Where the stack starts: the SP the program set first (mov sp, a), or null before it has (and in a run too short to
    /// reach SDCC's start-up).
    /// </summary>
    public int? Start { get; private set; }

    /// <summary>The deepest SP the run saw, the interrupt's included (0 before anything ran).</summary>
    public int Deepest { get; private set; }

    /// <summary>The deepest SP outside the interrupt while interrupts were enabled: where an interrupt can push on top.</summary>
    public int DeepestWithInterruptsOn { get; private set; }

    /// <summary>The most bytes the interrupt took, above the SP it came at (its own push of the PC included).</summary>
    public int DeepestInterrupt { get; private set; }

    /// <summary>How many times the interrupt was taken.</summary>
    public int Interrupts { get; private set; }

    /// <summary>
    /// The deepest SP the stack can reach, as far as the run shows: the deepest seen, or the deepest with interrupts on
    /// plus the deepest interrupt, whichever is larger.
    /// </summary>
    public int WorstCase => Math.Max(Deepest, DeepestWithInterruptsOn + DeepestInterrupt);

    /// <summary>The bytes the stack took at its deepest, from <see cref="Start"/>; null before the program set SP.</summary>
    public int? DeepestBytes => Start is { } start ? Deepest - start : null;

    /// <summary>The bytes of <see cref="WorstCase"/>, from <see cref="Start"/>; null before the program set SP.</summary>
    public int? WorstCaseBytes => Start is { } start ? WorstCase - start : null;

    /// <summary>
    /// The line chipsim's --stack prints, for a chip of <paramref name="ramBytes"/> of RAM: "stack: 28 bytes at its
    /// deepest (SP 0x0c to 0x28), 40 at worst (18 for the interrupt on 0x22, the deepest with interrupts on), 12 of 64
    /// bytes of RAM left at worst; 3 interrupts" (the button on a PMS150C), or with no interrupt "stack: 18 bytes at its
    /// deepest (SP 0x0a to 0x1c), 36 of 64 bytes of RAM left; no interrupt came".
    /// </summary>
    public string Describe(int ramBytes) => Start is not { } start
        ? string.Create(CultureInfo.InvariantCulture,
            $"stack: the program never set SP (the deepest SP 0x{Deepest:x2}), {ramBytes} bytes of RAM")
        : Interrupts == 0
            ? string.Create(CultureInfo.InvariantCulture,
                $"stack: {Deepest - start} bytes at its deepest (SP 0x{start:x2} to 0x{Deepest:x2}), {ramBytes - Deepest} of " +
                $"{ramBytes} bytes of RAM left; no interrupt came")
            : string.Create(CultureInfo.InvariantCulture,
                $"stack: {Deepest - start} bytes at its deepest (SP 0x{start:x2} to 0x{Deepest:x2}), {WorstCase - start} at " +
                $"worst ({DeepestInterrupt} for the interrupt on 0x{DeepestWithInterruptsOn:x2}, the deepest with interrupts " +
                $"on), {ramBytes - WorstCase} of {ramBytes} bytes of RAM left at worst; {Interrupts} interrupt" +
                $"{(Interrupts == 1 ? "" : "s")}");

    /// <summary>The CPU has run an instruction: SP and the global interrupt enable after it.</summary>
    internal void Instruction(Pdk14Cpu cpu)
    {
        Start ??= cpu.StackStart;
        int sp = cpu.Sp;
        if (_entry >= 0 && sp <= _entry)
        {
            _entry = -1; // reti: the interrupt is over
        }

        Record(sp, cpu.InterruptsEnabled);
    }

    /// <summary>The CPU has taken the interrupt, at <paramref name="spBefore"/> (before its push).</summary>
    internal void Interrupt(Pdk14Cpu cpu, int spBefore)
    {
        if (_entry < 0)
        {
            _entry = spBefore;
            Interrupts++;
        }

        Record(cpu.Sp, cpu.InterruptsEnabled);
    }

    private void Record(int sp, bool interruptsOn)
    {
        Deepest = Math.Max(Deepest, sp);
        if (_entry >= 0)
        {
            DeepestInterrupt = Math.Max(DeepestInterrupt, sp - _entry);
        }
        else if (interruptsOn)
        {
            DeepestWithInterruptsOn = Math.Max(DeepestWithInterruptsOn, sp);
        }
    }
}
