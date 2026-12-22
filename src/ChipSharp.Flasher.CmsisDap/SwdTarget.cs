using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Flasher.StLink;

namespace ChipSharp.Flasher.CmsisDap;

/// <summary>
/// The Arm chip on a CMSIS-DAP probe's SWD wires, as the STM32 code drives it (<see cref="IArmTarget"/>): its SW-DP and
/// the MEM-AP behind it (access port 0, the AHB-AP onto the core's bus on an STM32F1, F4 and H7, the one an ST-LINK's
/// memory commands use too), driven through the probe's DAP_Transfer and DAP_TransferBlock (<see cref="DapClient"/>), as
/// Arm's Debug Interface Architecture Specification, ADIv5 (IHI 0031), lays them out:
/// <list type="bullet">
/// <item>Attaching (<see cref="Attach"/>): a line reset (at least 50 cycles with SWDIO high), the JTAG-to-SWD sequence
/// 0xE79E, a line reset and idle cycles (the SWJ-DP's switch from JTAG to SWD), then a read of DPIDR (IDCODE), which a
/// line reset must be followed by (the SW-DP's line reset); the sticky errors cleared through ABORT; SELECT at access
/// port 0; the debug and system power asked for in CTRL/STAT (CDBGPWRUPREQ, CSYSPWRUPREQ, bits 28 and 30) and their
/// acknowledges awaited (bits 29 and 31); the access port's IDR read (bank 15, register 12), which must name one.</item>
/// <item>Memory (the MEM-AP's CSW, TAR and DRW): CSW (access port register 0) sets the size of each access (8, 16 or 32
/// bits, bits 2-0) and the address's single increment (bits 5-4 = 01), with the Prot bits (30-24) at 0x23, a Cortex-M
/// AHB-AP's reset value (privileged data accesses by the debugger); TAR (register 4) the address; DRW (register 12) each
/// word, read or written. A 16-bit access takes the byte lanes its address gives (a half-word at an address 2 above a
/// word's is DRW's bits 31-16). The address increments only within 1 KB ("automatic address increment": only TAR's bits
/// 9-0 are sure to), so a transfer is split at each 1 KB boundary and TAR written again there.</item>
/// <item>Errors: a FAULT sets the debug port's sticky error flag (CTRL/STAT's STICKYERR), which fails every later access
/// until ABORT's STKERRCLR clears it; a WAIT the probe gave up on leaves the access port's transfer in flight, which
/// ABORT's DAPABORT abandons; no acknowledge, or a garbled one, may mean the wire is out of step, which a line reset and a
/// read of DPIDR bring back. Each is put right before the failure is thrown on, so that the next access works.</item>
/// </list>
/// SELECT and CSW are written only when they change; after a failure they are written again. The debug port registers'
/// addresses are also the reference firmware's (CMSIS-DAP's Firmware/Include/DAP.h: DP_IDCODE, DP_ABORT, DP_CTRL_STAT,
/// DP_SELECT, DP_RDBUFF).
/// </summary>
internal sealed class SwdTarget(DapClient dap, Action<int> sleep) : IArmTarget
{
    // the debug port's registers: A[3:2] in a transfer request's bits 3-2 (DPIDR/ABORT 0x0, CTRL/STAT 0x4, SELECT/RESEND
    // 0x8, RDBUFF 0xC)
    internal const byte DpIdcode = 0x0, DpAbort = 0x0, DpCtrlStat = 0x4, DpSelect = 0x8, DpRdbuff = 0xC;

    // a MEM-AP's registers in bank 0 (CSW 0x00, TAR 0x04, DRW 0x0C), and IDR (0xFC: bank 15, register 0xC)
    internal const byte ApCsw = 0x0, ApTar = 0x4, ApDrw = 0xC, ApIdr = 0xC;
    internal const uint IdrBank = 0xF0;

    /// <summary>ABORT: DAPABORT (bit 0), and STKCMPCLR, STKERRCLR, WDERRCLR, ORUNERRCLR (bits 1 to 4), which clear the sticky flags.</summary>
    internal const uint DapAbort = 1u << 0, ClearStickies = (1u << 1) | (1u << 2) | (1u << 3) | (1u << 4);

    /// <summary>CTRL/STAT: CDBGPWRUPREQ (bit 28) and CSYSPWRUPREQ (bit 30), acknowledged by bits 29 and 31.</summary>
    internal const uint PowerUpRequest = (1u << 28) | (1u << 30), PowerUpAcknowledge = (1u << 29) | (1u << 31);

    /// <summary>CSW: Prot 0x23 (bits 30-24), the single address increment (bits 5-4 = 01); the size in bits 2-0.</summary>
    internal const uint CswBase = 0x23000000 | 0x10;

    internal const uint Size16 = 1, Size32 = 2;

    /// <summary>How long the debug port may take to power up (milliseconds, polled every one).</summary>
    public const int PowerUpTimeout = 100;

    /// <summary>
    /// How many times the probe retries a transfer the chip answers WAIT (DAP_TransferConfigure): enough for an STM32F1's
    /// half-word program (70 µs at most: DS5319's tPROG) at any clock, and for an STM32H7's write queue, while still
    /// giving up well within a USB timeout.
    /// </summary>
    public const ushort WaitRetries = 1000;

    /// <summary>The line reset, the JTAG-to-SWD switch and the line reset again (ADIv5's SWJ-DP), then 8 idle cycles: 136 bits.</summary>
    internal static readonly byte[] SwitchToSwd =
    [
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,   // 56 cycles with SWDIO high: a line reset
        0x9E, 0xE7,                                 // 0xE79E, least significant bit first: JTAG to SWD
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,   // a line reset
        0x00,                                       // 8 idle cycles
    ];

    /// <summary>The line reset alone, then 8 idle cycles (64 bits): after a garbled answer.</summary>
    internal static readonly byte[] LineReset = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    private uint? _select;
    private uint? _csw;

    public string ProbeName => "CMSIS-DAP probe";

    /// <summary>1 KB: the span over which TAR increments (ADIv5); an STM32F4's flash block.</summary>
    public int MaxTransfer => 1024;

    /// <summary>64 bytes, an STM32F1's flash block, as with an ST-LINK: 32 half-words, the flash controller checked after each block.</summary>
    public int MaxWrite16 => 64;

    /// <summary>The debug port's id (DPIDR), once <see cref="Attach"/> has read it: 0x1BA01477 a Cortex-M3's SW-DP.</summary>
    public uint DebugPortId { get; private set; }

    /// <summary>Access port 0's id (IDR), once <see cref="Attach"/> has read it: 0x24770011 for a Cortex-M3 or M4's AHB-AP.</summary>
    public uint AccessPortId { get; private set; }

    /// <summary>
    /// Brings the chip's debug port up over SWD, as the class's summary lists; throws a <see cref="DapException"/> when no
    /// chip answers (no acknowledge, a garbled one), when its debug port does not power up, or when it has no access port 0.
    /// </summary>
    public void Attach()
    {
        _select = _csw = null;
        dap.Sequence(136, SwitchToSwd);
        DebugPortId = dap.Transfer([(Read(DpIdcode), 0)])[0];
        dap.Transfer([(Write(DpAbort), ClearStickies), (Write(DpSelect), 0), (Write(DpCtrlStat), PowerUpRequest)]);
        _select = 0;
        for (var waited = 0; ; waited++)
        {
            if ((dap.Transfer([(Read(DpCtrlStat), 0)])[0] & PowerUpAcknowledge) == PowerUpAcknowledge)
            {
                break;
            }

            if (waited >= PowerUpTimeout)
            {
                throw new DapException(DapFailure.Fault, "DAP_Transfer", string.Create(CultureInfo.InvariantCulture,
                    $"the chip's debug port did not power up within {PowerUpTimeout} ms (CTRL/STAT's power-up acknowledges stayed clear)"));
            }

            sleep(1);
        }

        AccessPortId = dap.Transfer([(Write(DpSelect), IdrBank), (Read(ApIdr, accessPort: true), 0)])[0];
        _select = IdrBank;
        if (AccessPortId == 0)
        {
            throw new DapException(DapFailure.Other, "DAP_Transfer",
                "the chip's debug port has no access port 0 (its IDR reads 0), through which an STM32's memory is reached");
        }
    }

    public uint ReadWord(uint address) => Run(transfers =>
    {
        Prepare(transfers, Size32);
        transfers.Add((Write(ApTar, accessPort: true), address));
        transfers.Add((Read(ApDrw, accessPort: true), 0));
    })[0];

    public void WriteWord(uint address, uint value) => Run(transfers =>
    {
        Prepare(transfers, Size32);
        transfers.Add((Write(ApTar, accessPort: true), address));
        transfers.Add((Write(ApDrw, accessPort: true), value));
    });

    /// <summary>
    /// Reads with 32-bit accesses: for each piece within 1 KB, TAR written (DAP_Transfer), then DRW read as many times as
    /// the piece has words, in DAP_TransferBlocks of as many words as a response packet holds.
    /// </summary>
    public void Read(uint address, Span<byte> data)
    {
        Aligned(address, data.Length, 4);
        foreach (var (offset, length) in Pieces(address, data.Length))
        {
            Address(address + (uint)offset, Size32);
            var words = new uint[length / 4];
            for (var done = 0; done < words.Length;)
            {
                var count = dap.ReadCount(words.Length - done);
                Guard(() => dap.ReadBlock(Ap(ApDrw), words.AsSpan(done, count)));
                done += count;
            }

            for (var i = 0; i < words.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data[(offset + 4 * i)..], words[i]);
            }
        }
    }

    /// <summary>Writes with 32-bit accesses: for each piece within 1 KB, TAR written, then the words into DRW in DAP_TransferBlocks.</summary>
    public void Write32(uint address, ReadOnlySpan<byte> data)
    {
        Aligned(address, data.Length, 4);
        foreach (var (offset, length) in Pieces(address, data.Length))
        {
            var words = new uint[length / 4];
            for (var i = 0; i < words.Length; i++)
            {
                words[i] = BinaryPrimitives.ReadUInt32LittleEndian(data[(offset + 4 * i)..]);
            }

            Address(address + (uint)offset, Size32);
            WriteWords(words);
        }
    }

    /// <summary>Writes with 16-bit accesses (CSW's size 1): each half-word into DRW on the byte lanes its address gives.</summary>
    public void Write16(uint address, ReadOnlySpan<byte> data)
    {
        Aligned(address, data.Length, 2);
        foreach (var (offset, length) in Pieces(address, data.Length))
        {
            var at = address + (uint)offset;
            var words = new uint[length / 2];
            for (var i = 0; i < words.Length; i++)
            {
                var half = (uint)BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + 2 * i)..]);
                words[i] = half << (int)(8 * ((at + 2 * (uint)i) & 2));
            }

            Address(at, Size16);
            WriteWords(words);
        }
    }

    /// <summary>
    /// The reset pin (DAP_SWJ_Pins, nRESET only): driven low to hold the chip in reset, or let go (the probe's pin goes
    /// high or floats, as its design has it).
    /// </summary>
    public void Reset(bool hold) => dap.Pins(hold ? (byte)0 : DapClient.ResetPin, DapClient.ResetPin, 0);

    public ArmFailure? Failure(Exception exception) => exception switch
    {
        DapException { Failure: DapFailure.Wait } => ArmFailure.Wait,
        DapException { Failure: DapFailure.Fault or DapFailure.NoAnswer or DapFailure.Garbled } => ArmFailure.Fault,
        DapException { Failure: DapFailure.Unknown } => ArmFailure.Unsupported,
        DapException => ArmFailure.Other,
        _ => null,
    };

    /// <summary>The pieces of a transfer of <paramref name="length"/> bytes at <paramref name="address"/>, none across a 1 KB boundary.</summary>
    internal static IEnumerable<(int Offset, int Length)> Pieces(uint address, int length)
    {
        for (var offset = 0; offset < length;)
        {
            var room = MaxPiece - (int)((address + (uint)offset) % MaxPiece);
            var piece = Math.Min(room, length - offset);
            yield return (offset, piece);
            offset += piece;
        }
    }

    private const int MaxPiece = 1024;

    private void WriteWords(uint[] words)
    {
        for (var done = 0; done < words.Length;)
        {
            var count = Math.Min(words.Length - done, dap.MostWritten);
            var from = done;
            Guard(() => dap.WriteBlock(Ap(ApDrw), words.AsSpan(from, count)));
            done += count;
        }
    }

    /// <summary>SELECT (access port 0, bank 0) and CSW (<paramref name="size"/>) when they are not so, then TAR: the address of what follows.</summary>
    private void Address(uint address, uint size) => Run(transfers =>
    {
        Prepare(transfers, size);
        transfers.Add((Write(ApTar, accessPort: true), address));
    });

    private void Prepare(List<(byte Request, uint Value)> transfers, uint size)
    {
        if (_select != 0)
        {
            transfers.Add((Write(DpSelect), 0));
        }

        var csw = CswBase | size;
        if (_csw != csw)
        {
            transfers.Add((Write(ApCsw, accessPort: true), csw));
        }
    }

    /// <summary>One DAP_Transfer of the transfers <paramref name="build"/> lists; SELECT and CSW remembered as written, once it went well.</summary>
    private uint[] Run(Action<List<(byte Request, uint Value)>> build)
    {
        var transfers = new List<(byte Request, uint Value)>();
        build(transfers);
        uint[] words = [];
        Guard(() => words = dap.Transfer(transfers));
        foreach (var (request, value) in transfers)
        {
            if (request == Write(DpSelect))
            {
                _select = value;
            }
            else if (request == Write(ApCsw, accessPort: true))
            {
                _csw = value;
            }
        }

        return words;
    }

    /// <summary>A transfer whose failure is put right (<see cref="Recover"/>) before it is thrown on.</summary>
    private void Guard(Action transfer)
    {
        try
        {
            transfer();
        }
        catch (DapException e) when (e.Failure is DapFailure.Wait or DapFailure.Fault or DapFailure.NoAnswer or DapFailure.Garbled)
        {
            Recover(e.Failure);
            throw;
        }
    }

    /// <summary>
    /// After a failed transfer: a FAULT's sticky flags cleared (ABORT's STKERRCLR and the others); a WAIT's transfer
    /// abandoned too (DAPABORT); after no acknowledge or a garbled one, a line reset and DPIDR read first. SELECT and CSW
    /// are written again before the next access. A failure here is left: the one being thrown is what matters.
    /// </summary>
    private void Recover(DapFailure failure)
    {
        _select = _csw = null;
        try
        {
            if (failure is DapFailure.NoAnswer or DapFailure.Garbled)
            {
                dap.Sequence(64, LineReset);
                dap.Transfer([(Read(DpIdcode), 0)]);
            }

            dap.WriteAbort(failure == DapFailure.Wait ? DapAbort | ClearStickies : ClearStickies);
        }
        catch (DapException)
        {
            // the chip still does not answer: the failure being thrown says so
        }
    }

    private static byte Read(byte register, bool accessPort = false) =>
        (byte)(register | DapClient.ReadRequest | (accessPort ? DapClient.AccessPort : 0));

    private static byte Write(byte register, bool accessPort = false) =>
        (byte)(register | (accessPort ? DapClient.AccessPort : 0));

    private static byte Ap(byte register) => (byte)(register | DapClient.AccessPort);

    private static void Aligned(uint address, int length, int unit)
    {
        if (address % unit != 0 || length % unit != 0)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"A {unit * 8}-bit transfer must start at, and be, a multiple of {unit} bytes ({length} at {address})."));
        }
    }
}
