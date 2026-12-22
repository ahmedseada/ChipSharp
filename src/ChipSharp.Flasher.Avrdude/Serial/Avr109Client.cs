using System.Globalization;
using System.Text;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Avrdude.Serial;

/// <summary>
/// ChipSharp's own client of the AVR109 protocol (Atmel's AVR109 application note, "Self-programming", its boot loader's
/// commands; avrdude's programmer "avr109", butterfly.c), which Caterina speaks, the ATmega32U4's bootloader on the Pro
/// Micro and the Leonardo (Caterina.c's command loop). A command is a letter and its arguments; most answer a carriage
/// return (0D), unknown ones '?'. The order is avrdude's (butterfly_initialize, butterfly_paged_write and
/// butterfly_paged_load): the bootloader's name, its block size, the chip's signature, then each page set by its word
/// address ('A') and written ('B') or read ('g') as one block of flash ('F'); Caterina erases a page before it writes
/// it. 'L' leaves programming, 'E' leaves the bootloader, which then starts the program.
/// </summary>
public sealed class Avr109Client
{
    private const byte Done = 0x0D;
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(2);
    private readonly ISerialLink _link;
    private readonly byte[] _one = new byte[1];

    public Avr109Client(ISerialLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        _link = link;
    }

    /// <summary>
    /// 'S', the bootloader's name: seven letters ("CATERIN"); a <see cref="AvrSerialException"/> with NoAnswer when
    /// nothing answers. Tried a few times: a bootloader that has just come up may lose the first bytes.
    /// </summary>
    public string Identify()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _link.DiscardInput();
            _link.Write("S"u8);
            var name = new byte[7];
            var count = 0;
            while (count < name.Length && ReadByte(TimeSpan.FromMilliseconds(500)) is >= 0 and var value)
            {
                name[count++] = (byte)value;
            }

            if (count == name.Length)
            {
                return Encoding.ASCII.GetString(name);
            }
        }

        throw new AvrSerialException($"{_link.Name}: nothing answered AVR109's 'S' (the bootloader's name).", noAnswer: true);
    }

    /// <summary>'V': the bootloader's version, two digits ("10" for 1.0).</summary>
    public string Version() => Encoding.ASCII.GetString(Read("V"u8, 2));

    /// <summary>'b': the block size, when the bootloader writes blocks ('Y' and its size, high byte first); else 0.</summary>
    public int BlockSize()
    {
        var answer = Read("b"u8, 1);
        return answer[0] == (byte)'Y' && Read([], 2) is var size ? (size[0] << 8) | size[1] : 0;
    }

    /// <summary>'t' (the device codes it supports, up to a 0), then 'T' with the first: its programming mode for that chip.</summary>
    public void SelectDevice()
    {
        _link.Write("t"u8);
        var first = -1;
        for (var i = 0; i < 64; i++)
        {
            var code = ReadByte(Answer);
            if (code <= 0)
            {
                break;
            }

            first = first < 0 ? code : first;
        }

        Expect([(byte)'T', (byte)Math.Max(first, 0)], "'T' (the device)");
    }

    /// <summary>'P': into programming mode.</summary>
    public void EnterProgramming() => Expect("P"u8, "'P' (programming mode)");

    /// <summary>'s': the chip's signature, which comes last byte first; returned byte 0 first.</summary>
    public byte[] Signature()
    {
        var answer = Read("s"u8, 3);
        return [answer[2], answer[1], answer[0]];
    }

    /// <summary>'A' with the word address of <paramref name="address"/>, then 'B': <paramref name="data"/> written as one block of flash.</summary>
    public void WriteBlock(int address, ReadOnlySpan<byte> data)
    {
        SetAddress(address);
        var command = new byte[data.Length + 4];
        command[0] = (byte)'B';
        command[1] = (byte)(data.Length >> 8);
        command[2] = (byte)data.Length;
        command[3] = (byte)'F';
        data.CopyTo(command.AsSpan(4));
        Expect(command, string.Create(CultureInfo.InvariantCulture, $"'B' (a block of flash at {address})"));
    }

    /// <summary>'A', then 'g': <paramref name="count"/> bytes of flash from <paramref name="address"/>.</summary>
    public byte[] ReadBlock(int address, int count)
    {
        SetAddress(address);
        return Read([(byte)'g', (byte)(count >> 8), (byte)count, (byte)'F'], count);
    }

    /// <summary>'L', then 'E': out of programming mode, then out of the bootloader, which starts the program.</summary>
    public void Leave()
    {
        Expect("L"u8, "'L' (leave programming mode)");
        Expect("E"u8, "'E' (leave the bootloader)");
    }

    /// <summary>'A' takes the flash's word address, high byte first.</summary>
    private void SetAddress(int address)
    {
        var word = address / 2;
        Expect([(byte)'A', (byte)(word >> 8), (byte)word], "'A' (an address)");
    }

    private void Expect(ReadOnlySpan<byte> command, string what)
    {
        _link.Write(command);
        var answer = ReadByte(Answer);
        if (answer != Done)
        {
            throw new AvrSerialException(answer switch
            {
                -1 => $"{_link.Name}: no answer to AVR109's {what}.",
                '?' => $"{_link.Name}: the bootloader does not know AVR109's {what} ('?').",
                _ => $"{_link.Name}: {answer:X2} in answer to AVR109's {what}, not a carriage return.",
            }, noAnswer: answer == -1);
        }
    }

    private byte[] Read(ReadOnlySpan<byte> command, int count)
    {
        if (!command.IsEmpty)
        {
            _link.Write(command);
        }

        var data = new byte[count];
        for (var i = 0; i < count; i++)
        {
            var value = ReadByte(Answer);
            data[i] = value >= 0
                ? (byte)value
                : throw new AvrSerialException(string.Create(CultureInfo.InvariantCulture,
                    $"{_link.Name}: the answer to AVR109's '{(command.IsEmpty ? "" : (char)command[0])}' stopped after {i} of {count} bytes."),
                    noAnswer: i == 0);
        }

        return data;
    }

    private int ReadByte(TimeSpan timeout) => _link.Read(_one, timeout) == 1 ? _one[0] : -1;
}
