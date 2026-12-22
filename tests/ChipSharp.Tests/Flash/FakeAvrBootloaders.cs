namespace ChipSharp.Tests.Flash;

/// <summary>
/// What answers STK500 version 1 (Atmel's AVR061) at the other end of ChipSharp's own client: an Arduino's bootloader
/// (Optiboot 4.4 on the Uno, which erases each page as it writes it and starts the program when left) or an Arduino running
/// ArduinoISP (<see cref="Isp"/>: it programs a chip through ISP, whose flash takes a write only where it is erased, so a
/// program written without the chip erase first comes out wrong). Every command is its byte, its arguments and
/// Sync_CRC_EOP (0x20); every answer INSYNC (0x14), what it returns and OK (0x10); a command it does not know, or one
/// without its 0x20, gets NOSYNC (0x15). It keeps the chip's flash and every command, and can be made to stay silent for its
/// first GET_SYNCs, to give another signature or to change a byte as it writes.
/// </summary>
internal sealed class FakeStk500(byte[] signature, int flashBytes, bool isp = false) : ISerialDevice
{
    public const byte GetSync = 0x30, GetParameter = 0x41, SetDevice = 0x42, SetDeviceExt = 0x45, EnterProgmode = 0x50,
        LeaveProgmode = 0x51, LoadAddress = 0x55, Universal = 0x56, ProgPage = 0x64, ReadPage = 0x74, ReadSign = 0x75;

    private readonly List<byte> _in = [];
    private int _wordAddress;

    public bool Isp { get; } = isp;

    public byte[] Signature { get; set; } = signature;

    public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, flashBytes).ToArray();

    /// <summary>Every command, as its bytes.</summary>
    public List<byte[]> Commands { get; } = [];

    /// <summary>How many GET_SYNCs it lets pass unanswered (a bootloader that has not started yet).</summary>
    public int SilentSyncs { get; set; }

    /// <summary>False: it answers nothing at all.</summary>
    public bool Listening { get; set; } = true;

    /// <summary>A byte address whose byte it writes changed (a bit flipped on the way); -1 for none.</summary>
    public int Corrupt { get; set; } = -1;

    /// <summary>The software version GET_PARAMETER gives (0x81, 0x82): Optiboot 4.4, ArduinoISP's 1.18.</summary>
    public (byte Major, byte Minor) Software { get; set; } = (4, 4);

    /// <summary>The DTR and RTS changes it saw.</summary>
    public List<(bool? Dtr, bool? Rts)> LineChanges { get; } = [];

    /// <summary>The commands' first bytes, in hex, in order: "30 30 41 41 42 45 50 75 ...".</summary>
    public string Kinds => string.Join(' ', Commands.Select(command => command[0].ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

    public void Lines(bool? dtr, bool? rts) => LineChanges.Add((dtr, rts));

    public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
    {
        _in.AddRange(bytes.ToArray());
        while (_in.Count > 0 && Length(_in) is var length and > 0 && _in.Count >= length)
        {
            var command = _in.GetRange(0, length).ToArray();
            _in.RemoveRange(0, length);
            if (!Listening)
            {
                continue;
            }

            Commands.Add(command);
            if (command[^1] != 0x20)
            {
                send([0x15]);
                continue;
            }

            Handle(command, send);
        }

        if (_in.Count > 0 && Length(_in) == 0)
        {
            // a byte that starts no command: out of sync, as a bootloader is
            _in.Clear();
            if (Listening)
            {
                send([0x15]);
            }
        }
    }

    private void Handle(byte[] command, Action<byte[]> send)
    {
        void Answer(params byte[] data) => send([0x14, .. data, 0x10]);
        switch (command[0])
        {
            case GetSync:
                if (SilentSyncs > 0)
                {
                    SilentSyncs--;
                    return;
                }

                Answer();
                break;
            case GetParameter:
                Answer(command[1] switch { 0x80 => 3, 0x81 => Software.Major, 0x82 => Software.Minor, _ => 3 });
                break;
            case SetDevice or SetDeviceExt or EnterProgmode or LeaveProgmode:
                Answer();
                break;
            case LoadAddress:
                _wordAddress = command[1] | command[2] << 8;
                Answer();
                break;
            case Universal:
                if (Isp && command[1] == 0xAC && command[2] == 0x80)
                {
                    Array.Fill(Flash, (byte)0xFF);   // Chip Erase
                }

                Answer(0);
                break;
            case ProgPage:
                var length = command[1] << 8 | command[2];
                var address = 2 * _wordAddress;
                for (var i = 0; i < length; i++)
                {
                    var value = command[4 + i];
                    if (address + i == Corrupt)
                    {
                        value ^= 0x01;
                    }

                    // a bootloader erases the page as it writes it; ISP only clears bits of erased flash
                    Flash[address + i] = Isp ? (byte)(Flash[address + i] & value) : value;
                }

                Answer();
                break;
            case ReadPage:
                var count = command[1] << 8 | command[2];
                Answer(Flash.AsSpan(2 * _wordAddress, count).ToArray());
                break;
            case ReadSign:
                Answer(Signature);
                break;
            default:
                send([0x15]);
                break;
        }
    }

    /// <summary>The length of the command that starts the bytes (0 for a byte no command starts), when it can be told yet.</summary>
    private static int Length(List<byte> bytes) => bytes[0] switch
    {
        GetSync or EnterProgmode or LeaveProgmode or ReadSign => 2,
        GetParameter => 3,
        LoadAddress => 4,
        ReadPage => 5,
        Universal => 6,
        SetDeviceExt => 7,
        SetDevice => 22,
        ProgPage => bytes.Count >= 3 ? 5 + (bytes[1] << 8 | bytes[2]) : int.MaxValue,
        _ => 0,
    };
}

/// <summary>
/// Caterina, the ATmega32U4's bootloader on the Pro Micro, answering AVR109 (Atmel's AVR109, as Caterina.c's command loop
/// answers it): 'S' its name, "CATERIN"; 'V' "10"; 'b' 'Y' and its block size, high byte first; 't' its device codes up to
/// a 0; 'T', 'P', 'A', 'B', 'L', 'E' a carriage return; 's' the signature last byte first; 'g' the bytes asked for; '?' for
/// a command it does not know. A block of flash is written at the word address 'A' set, the page erased first.
/// </summary>
internal sealed class FakeCaterina(byte[] signature) : ISerialDevice
{
    private readonly List<byte> _in = [];
    private int _wordAddress;

    public byte[] Signature { get; set; } = signature;

    public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, 32 * 1024).ToArray();

    /// <summary>The block size 'b' gives.</summary>
    public int BlockSize { get; set; } = 128;

    public bool Listening { get; set; } = true;

    /// <summary>Every command, as its letter.</summary>
    public List<char> Commands { get; } = [];

    /// <summary>Every 'A', as the word address it set.</summary>
    public List<int> Addresses { get; } = [];

    public string Letters => new([.. Commands]);

    public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
    {
        _in.AddRange(bytes.ToArray());
        while (_in.Count > 0 && _in.Count >= Length(_in))
        {
            var length = Length(_in);
            var command = _in.GetRange(0, length).ToArray();
            _in.RemoveRange(0, length);
            if (Listening)
            {
                Handle(command, send);
            }
        }
    }

    private void Handle(byte[] command, Action<byte[]> send)
    {
        const byte Done = 0x0D;
        var letter = (char)command[0];
        Commands.Add(letter);
        switch (letter)
        {
            case 'S':
                send("CATERIN"u8.ToArray());
                break;
            case 'V':
                send("10"u8.ToArray());
                break;
            case 'b':
                send([(byte)'Y', (byte)(BlockSize >> 8), (byte)BlockSize]);
                break;
            case 't':
                send([0x44, 0x00]);
                break;
            case 'T' or 'P' or 'L' or 'E':
                send([Done]);
                break;
            case 'A':
                _wordAddress = command[1] << 8 | command[2];
                Addresses.Add(_wordAddress);
                send([Done]);
                break;
            case 's':
                send([Signature[2], Signature[1], Signature[0]]);
                break;
            case 'B':
                var length = command[1] << 8 | command[2];
                command.AsSpan(4, length).CopyTo(Flash.AsSpan(2 * _wordAddress));
                send([Done]);
                break;
            case 'g':
                var count = command[1] << 8 | command[2];
                send(Flash.AsSpan(2 * _wordAddress, count).ToArray());
                break;
            default:
                send([(byte)'?']);
                break;
        }
    }

    private static int Length(List<byte> bytes) => (char)bytes[0] switch
    {
        'T' => 2,
        'A' => 3,
        'g' => 4,
        'B' => bytes.Count >= 3 ? 4 + (bytes[1] << 8 | bytes[2]) : int.MaxValue,
        _ => 1,
    };
}
