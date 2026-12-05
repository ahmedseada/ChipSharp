namespace ChipSharp.Tests.Components;

/// <summary>
/// A model of a Winbond W25Q serial flash, for <see cref="W25qLogicTests"/> and <see cref="W25qBlocksLogicTests"/>: each
/// SPI transfer one instruction with chip select low around it, decoded as the W25Q16JV to W25Q128JV datasheets have
/// them (Instruction Set Table 1): Read Data 03h and Fast Read 0Bh (a dummy byte), Page Program 02h (bits from 1 to 0
/// only, the address wrapping within its 256-byte page, 8.2.13), Sector, 32 KB and 64 KB Block and Chip Erase (20h, 52h,
/// D8h, C7h/60h: to FFh), Write Enable and Disable (06h, 04h), the three status registers' reads and writes (05h, 35h,
/// 15h; 01h, 31h, 11h), Power-down B9h and Release ABh, the JEDEC ID 9Fh. A program, erase or status write needs WEL,
/// then shows BUSY for <see cref="BusyReads"/> status reads (all but a status read is ignored meanwhile) and clears WEL.
/// Protection: BP2-BP0 111 with CMP 0, or 000 with CMP 1, protect the whole array (the protection tables); a program or
/// erase there is ignored, leaving WEL set unless <see cref="ClearsWelWhenRefused"/>. Other BP settings are not modelled
/// and throw.
/// </summary>
internal sealed class W25qModel : ISpiModel
{
    private int _busyLeft;
    private bool _wel;

    public W25qModel(int capacity = 0x16, int maker = 0xEF, int type = 0x40)
    {
        Memory = new byte[1 << capacity];
        Array.Fill(Memory, (byte)0xFF);
        Id = [(byte)maker, (byte)type, (byte)capacity];
        Erases = new int[Memory.Length / 4096];
    }

    /// <summary>The array's bytes.</summary>
    public byte[] Memory { get; }

    /// <summary>What the JEDEC ID answers: maker, memory type, capacity.</summary>
    public byte[] Id { get; }

    /// <summary>When set, no chip: every byte back is this (0x00 a bus pulled low, 0xFF one floating high).</summary>
    public byte? Absent { get; init; }

    /// <summary>How many status reads show BUSY after a program, an erase or a status write.</summary>
    public int BusyReads { get; set; } = 2;

    /// <summary>When set, BUSY never clears.</summary>
    public bool Stuck { get; set; }

    /// <summary>When set, a program or erase refused for protection clears WEL as one that ran does.</summary>
    public bool ClearsWelWhenRefused { get; set; }

    /// <summary>The /WP pin low: with SRP set the status registers are locked.</summary>
    public bool WriteProtectLow { get; set; }

    /// <summary>Status Register-1's written bits (SRP, SEC, TB, BP2-BP0); BUSY and WEL come from the state.</summary>
    public int Status1 { get; set; }

    /// <summary>Status Register-2 (SUS, CMP, LB3-LB1, QE, SRL); QE fixed at 1, as on the IQ and JQ parts.</summary>
    public int Status2 { get; set; } = 0x02;

    /// <summary>Status Register-3 (DRV1, DRV0, WPS); DRV 11 (25 %) as the W25Q128JV's default.</summary>
    public int Status3 { get; set; } = 0x60;

    public bool PoweredDown { get; private set; }

    public bool Busy => Stuck || _busyLeft > 0;

    public bool WriteEnabled => _wel;

    /// <summary>The erases each 4 KB sector has had (a block or chip erase counts for each sector in it).</summary>
    public int[] Erases { get; }

    /// <summary>The Page Programs run.</summary>
    public int Programs { get; private set; }

    /// <summary>Every transfer: its first bytes in hex (the instruction and the address), then its length.</summary>
    public List<string> Log { get; } = [];

    /// <summary>The microseconds waited.</summary>
    public long Waited { get; set; }

    /// <summary>Whether all the array is protected; throws for a setting this model does not have.</summary>
    public bool AllProtected
    {
        get
        {
            var bp = Status1 >> 2 & 7;
            var cmp = (Status2 & 0x40) != 0;
            return (bp, cmp) switch
            {
                (7, false) or (0, true) => true,
                (0, false) or (7, true) => false,
                _ => throw new NotSupportedException($"BP {bp} with CMP {cmp} is not modelled"),
            };
        }
    }

    public void Transfer(Span<byte> bytes)
    {
        Log.Add($"{Convert.ToHexString(bytes[..Math.Min(bytes.Length, 4)])}/{bytes.Length}");
        if (Absent is { } level)
        {
            bytes.Fill(level);
            return;
        }

        var instruction = bytes[0];
        var sent = bytes.ToArray();
        bytes.Fill(0xFF);                                      // DO not driven: the pull-up's level
        if (PoweredDown)
        {
            if (instruction == 0xAB)
            {
                PoweredDown = false;
            }

            return;
        }

        if (Busy)
        {
            if (instruction is 0x05 or 0x35 or 0x15)
            {
                bytes[1..].Fill((byte)StatusOf(instruction));
                if (!Stuck && --_busyLeft == 0)
                {
                    _wel = false;
                }
            }

            return;
        }

        switch (instruction)
        {
            case 0x06:
                _wel = true;
                break;
            case 0x04:
                _wel = false;
                break;
            case 0x05 or 0x35 or 0x15:
                bytes[1..].Fill((byte)StatusOf(instruction));
                break;
            case 0x01 or 0x31 or 0x11:
                Assert.Equal(2, sent.Length);
                if (_wel && !((Status1 & 0x80) != 0 && WriteProtectLow) && (Status2 & 0x01) == 0)
                {
                    var value = sent[1];
                    if (instruction == 0x01)
                    {
                        Status1 = value & 0xFC;
                    }
                    else if (instruction == 0x31)
                    {
                        // CMP, SRL writable; LB3-LB1 one-time; QE fixed
                        Status2 = (Status2 & 0x38) | (value & 0x79) | 0x02;
                    }
                    else
                    {
                        Status3 = value & 0x64;
                    }

                    Start();
                }

                break;
            case 0x03 or 0x0B:
            {
                var header = instruction == 0x03 ? 4 : 5;
                Assert.True(sent.Length > header);
                var address = Address(sent);
                for (var i = header; i < sent.Length; i++)
                {
                    bytes[i] = Memory[(address + i - header) % Memory.Length];
                }

                break;
            }

            case 0x02:
            {
                Assert.True(sent.Length >= 5 && sent.Length <= 4 + 256, $"a page program of {sent.Length - 4} bytes");
                if (!_wel || Refused())
                {
                    break;
                }

                // within the page: past its end the address wraps to its start (8.2.13)
                var address = Address(sent);
                var page = address & ~0xFF;
                for (var i = 4; i < sent.Length; i++)
                {
                    Memory[page + ((address + i - 4) & 0xFF)] &= sent[i];
                }

                Programs++;
                Start();
                break;
            }

            case 0x20 or 0x52 or 0xD8:
            {
                Assert.Equal(4, sent.Length);
                if (!_wel || Refused())
                {
                    break;
                }

                var size = instruction == 0x20 ? 4096 : instruction == 0x52 ? 32768 : 65536;
                Erase(Address(sent) & ~(size - 1), size);
                Start();
                break;
            }

            case 0xC7 or 0x60:
                Assert.Single(sent);
                if (!_wel || Refused())
                {
                    break;
                }

                Erase(0, Memory.Length);
                Start();
                break;
            case 0xB9:
                PoweredDown = true;
                break;
            case 0xAB:
                break;
            case 0x9F:
                for (var i = 1; i < sent.Length && i <= 3; i++)
                {
                    bytes[i] = Id[i - 1];
                }

                break;
            default:
                Assert.Fail($"instruction {instruction:X2}h is not one the driver sends");
                break;
        }
    }

    public void Enable(bool high) => Log.Add(high ? "enable high" : "enable low");

    public void Wait(int microseconds) => Waited += microseconds;

    /// <summary>The status register an instruction reads, as the chip has it now.</summary>
    public int StatusOf(int instruction) => instruction switch
    {
        0x05 => Status1 | (_wel ? 0x02 : 0) | (Busy ? 0x01 : 0),
        0x35 => Status2,
        _ => Status3,
    };

    private static int Address(byte[] sent) => sent[1] << 16 | sent[2] << 8 | sent[3];

    /// <summary>A program or erase the protection refuses: ignored, WEL left set unless the model says otherwise.</summary>
    private bool Refused()
    {
        if (!AllProtected)
        {
            return false;
        }

        if (ClearsWelWhenRefused)
        {
            _wel = false;
        }

        return true;
    }

    private void Erase(int start, int size)
    {
        Array.Fill(Memory, (byte)0xFF, start, size);
        for (var sector = start / 4096; sector < (start + size) / 4096; sector++)
        {
            Erases[sector]++;
        }
    }

    /// <summary>The self-timed cycle starts: BUSY for the next status reads, WEL set until it ends.</summary>
    private void Start()
    {
        _busyLeft = BusyReads;
        if (_busyLeft == 0)
        {
            _wel = false;
        }
    }
}
