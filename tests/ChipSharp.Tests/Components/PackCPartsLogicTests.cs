using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack C's serial and bus parts (wave 3) on .NET, each <c>XxxCore&lt;T&gt;</c> over a line or an SPI device of the tests'
/// own (<see cref="FakeWire"/>, <see cref="FakeChip"/>) that answers as the datasheet says: Modbus's CRC against its
/// published values; the DFPlayer's messages and checksum, its Open (on its own, asked, no card, silent), the arguments it
/// refuses without a byte sent, and what it says by itself; the TMC2209's CRC (the datasheet's), its registers for a
/// current in either range and their ends, the microsteps and the stall threshold, a spoilt answer and a lost write retried,
/// and another address; the MCP2515's bit timings, each giving its bitrate exactly from either crystal by the datasheet's
/// rules, and those it refuses; the SX1276's registers for a frequency in each band, its time on air, and the settings it
/// refuses. And their sizes. (ModbusMaster has tests of its own; runs on the simulated Pico are
/// <see cref="PackCPartsProgramTests"/>.)
/// </summary>
public sealed class PackCPartsLogicTests
{
    // ---- CRC-16 of Modbus (the specification's appendix B: 0xFFFF, polynomial 0xA001, the low byte sent first)

    [Fact]
    public void Modbus_CRC_has_its_published_values_and_a_message_with_its_own_CRC_gives_0()
    {
        Assert.Equal(4673, Crc16.Modbus(2, 7));                       // 0x1241: the specification's example, 12 41 on the line
        Assert.Equal(19255, Crc16.Modbus("123456789"u8));            // 0x4B37: CRC-16/MODBUS's check value
        Assert.Equal(0xFFFF, Crc16.Modbus([]));
        byte[] request = [17, 3, 0, 107, 0, 3];                      // the specification's read of 3 registers from 108
        var crc = Crc16.Modbus(request);
        Assert.Equal(0x8776, crc);                                   // 76 87 on the line
        Assert.Equal(0, Crc16.Modbus([.. request, (byte)crc, (byte)(crc >> 8)]));
        var running = Crc16.ModbusStart;
        foreach (var value in request)
        {
            running = Crc16.Modbus(running, value);
        }

        Assert.Equal(crc, running);
    }

    // ---- DFPlayer Mini (FN-M16P datasheet, 3.1 to 3.7)

    /// <summary>A message as the datasheet has it: 7E FF 06, the command, whether an answer is wanted, the parameter, its checksum, EF.</summary>
    private static byte[] DfMessage(int command, int parameter, bool answer = false)
    {
        var sum = 0xFF + 6 + command + (answer ? 1 : 0) + (parameter >> 8) + (parameter & 0xFF);
        var check = -sum & 0xFFFF;
        return [0x7E, 0xFF, 6, (byte)command, (byte)(answer ? 1 : 0), (byte)(parameter >> 8), (byte)parameter, (byte)(check >> 8),
            (byte)check, 0xEF];
    }

    /// <summary>A DFPlayer of the test's: hands each whole message the driver sends to <paramref name="answer"/>.</summary>
    private static (FakeWire Wire, DfPlayerCore<FakeLine> Player, List<(int Command, int Parameter, bool Answer)> Heard) DfPlayer(
        Action<FakeWire, int, int, bool>? answer)
    {
        var wire = new FakeWire();
        var heard = new List<(int, int, bool)>();
        var message = new List<byte>();
        wire.Device = (line, value) =>
        {
            message.Add(value);
            if (message.Count == 10)
            {
                var (command, parameter, wanted) = (message[3], message[5] << 8 | message[6], message[4] == 1);
                message.Clear();
                heard.Add((command, parameter, wanted));
                answer?.Invoke(line, command, parameter, wanted);
            }
        };
        return (wire, new DfPlayerCore<FakeLine>(wire.Line), heard);
    }

    [Fact]
    public void A_DFPlayer_message_is_the_datasheets_with_an_answer_asked_for_each_command()
    {
        Assert.Equal([0x7E, 0xFF, 0x06, 0x03, 0x00, 0x00, 0x01, 0xFE, 0xF7, 0xEF], DfMessage(3, 1));   // the datasheet's "play track 1"

        var (wire, player, _) = DfPlayer((line, command, _, wanted) =>
        {
            if (wanted)
            {
                line.Send(15_000, DfMessage(0x41, 0));
            }
            else
            {
                line.Send(15_000, DfMessage(command, 2));
            }
        });
        Assert.True(player.Play(1));
        // an answer asked for: its fifth byte 1, and the checksum one lower
        Assert.Equal([0x7E, 0xFF, 0x06, 0x03, 0x01, 0x00, 0x01, 0xFE, 0xF6, 0xEF], wire.Written);
        wire.Written.Clear();
        Assert.Equal(2, player.Folders);
        Assert.Equal([0x7E, 0xFF, 0x06, 0x4F, 0x00, 0x00, 0x00, 0xFE, 0xAC, 0xEF], wire.Written);   // a question asks for none
        wire.Written.Clear();
        Assert.True(player.PlayFolder(2, 7));
        Assert.True(player.PlayLargeFolder(3, 1000));
        Assert.True(player.RepeatCurrent(true));
        Assert.Equal(DfMessage(0x0F, 2 << 8 | 7, true).Concat(DfMessage(0x14, 3 << 12 | 1000, true)).Concat(DfMessage(0x19, 0, true)),
            wire.Written);
        Assert.Equal(DfPlayerError.None, player.Error);
    }

    [Fact]
    public void A_DFPlayer_is_open_when_it_says_so_by_itself_or_when_asked_and_not_without_a_card_or_an_answer()
    {
        // its power came with the board's: it says what it can play from, the card, within the time
        var (wire, player, heard) = DfPlayer(null);
        wire.Send(900_000, DfMessage(0x3F, 2));
        Assert.True(player.Open());
        Assert.Equal((DfPlayerSources.Card, DfPlayerError.None), (player.Sources, player.Error));
        Assert.Empty(heard);
        Assert.InRange(wire.Now, 900_000, 1_000_000);

        // on before the program: asked after the 2 s
        (wire, player, heard) = DfPlayer((line, command, _, _) => line.Send(15_000, DfMessage(command, 3)));
        Assert.True(player.Open());
        Assert.Equal([(0x3F, 0, false)], heard);
        Assert.Equal(DfPlayerSources.Usb | DfPlayerSources.Card, player.Sources);
        Assert.InRange(wire.Now, 2_000_000, 2_100_000);

        // no card in it
        (wire, player, _) = DfPlayer((line, command, _, _) => line.Send(15_000, DfMessage(command, 0)));
        Assert.False(player.Open());
        Assert.Equal((DfPlayerSources.None, DfPlayerError.NoSource), (player.Sources, player.Error));

        // a chip that never answers: 2 s, and half a second more for its answer
        (wire, player, _) = DfPlayer(null);
        Assert.False(player.Open());
        Assert.Equal(DfPlayerError.NoAnswer, player.Error);
        Assert.InRange(wire.Now, 2_500_000, 2_600_000);
    }

    [Fact]
    public void A_DFPlayer_refuses_what_is_out_of_range_without_a_byte_sent()
    {
        var (wire, player, _) = DfPlayer(null);

        foreach (var refused in new Func<bool>[]
        {
            () => player.Volume(31), () => player.Volume(-1), () => player.Play(0), () => player.Play(3001), () => player.PlayMp3(0),
            () => player.PlayFolder(0, 1), () => player.PlayFolder(100, 1), () => player.PlayFolder(1, 256), () => player.PlayFolder(1, 0),
            () => player.PlayLargeFolder(16, 1), () => player.PlayLargeFolder(1, 3001), () => player.Announce(0),
            () => player.RepeatTrack(3001), () => player.RepeatFolder(0), () => player.RepeatFolder(100),
            () => player.Equalizer((DfPlayerEqualizer)6), () => player.Use(DfPlayerSources.Computer), () => player.Use(DfPlayerSources.None),
            () => player.Command(0), () => player.Command(0x1B), () => player.Command(3, 65536), () => player.TracksIn(0) >= 0,
            () => player.TracksIn(100) >= 0, () => player.Query(0x3E) >= 0, () => player.Query(0x50) >= 0, () => player.Query(0x42, -1) >= 0,
        })
        {
            Assert.False(refused());
            Assert.Equal(DfPlayerError.Argument, player.Error);
        }

        Assert.Empty(wire.Written);
    }

    [Fact]
    public void A_DFPlayer_tells_a_missing_file_a_tracks_end_a_card_in_and_out_and_a_restart()
    {
        // a file that is not there: taken (41), then 40 6
        var (wire, player, _) = DfPlayer((line, command, parameter, wanted) =>
        {
            if (command == 0x03)
            {
                line.Send(15_000, DfMessage(0x41, 0));
                if (parameter > 5)
                {
                    line.Send(40_000, DfMessage(0x40, 6));
                }
            }
            else if (command == 0x4E)
            {
                line.Send(15_000, parameter == 1 ? DfMessage(0x4E, 3) : DfMessage(0x40, 6));    // an empty folder
            }
            else if (command == 0x13)
            {
                line.Send(15_000, DfMessage(0x40, 7));          // an announcement while nothing plays
            }
            else if (command == 0x01)
            {
                line.Send(15_000, DfMessage(0x40, 1));          // busy
            }
        });

        Assert.True(player.Play(9));
        Assert.Equal(DfPlayerEvent.None, player.Poll(out var value));
        wire.Now += 100_000;
        Assert.Equal((DfPlayerEvent.Failed, 6), (player.Poll(out value), value));
        Assert.Equal(DfPlayerEvent.None, player.Poll(out _));

        Assert.True(player.Play(3));
        wire.Send(300_000, DfMessage(0x3D, 3));                  // its end
        wire.Now += 400_000;
        Assert.Equal((DfPlayerEvent.Finished, 3), (player.Poll(out value), value));

        Assert.Equal(3, player.TracksIn(1));
        Assert.Equal(-1, player.TracksIn(5));
        Assert.Equal(DfPlayerError.NotFound, player.Error);
        Assert.False(player.Announce(1));
        Assert.Equal(DfPlayerError.Insertion, player.Error);
        Assert.False(player.Next());
        Assert.Equal(DfPlayerError.Busy, player.Error);

        // what it says by itself: a USB stick in, the card out, started again with only the card
        wire.Send(0, DfMessage(0x3A, 1));
        wire.Now += 20_000;
        Assert.Equal((DfPlayerEvent.Inserted, 1), (player.Poll(out value), value));
        Assert.Equal(DfPlayerSources.Usb, player.Sources);
        wire.Send(0, DfMessage(0x3B, 1));
        wire.Now += 20_000;
        Assert.Equal(DfPlayerEvent.Removed, player.Poll(out _));
        Assert.Equal(DfPlayerSources.None, player.Sources);
        wire.Send(0, DfMessage(0x3F, 2));
        wire.Now += 20_000;
        Assert.Equal((DfPlayerEvent.Restarted, 2), (player.Poll(out value), value));
        Assert.Equal(DfPlayerSources.Card, player.Sources);
        // a message with a wrong checksum is none
        var spoilt = DfMessage(0x3D, 4);
        spoilt[8] ^= 1;
        wire.Send(0, spoilt);
        wire.Now += 20_000;
        Assert.Equal(DfPlayerEvent.None, player.Poll(out _));
    }

    // ---- TMC2209 (datasheet 4.1, 4.2, chapter 5)

    /// <summary>The datasheet's CRC (4.2, its C code): each byte's lowest bit first through x^8 + x^2 + x + 1.</summary>
    private static byte DatasheetCrc(ReadOnlySpan<byte> datagram)
    {
        var crc = 0;
        foreach (var value in datagram)
        {
            var current = value;
            for (var j = 0; j < 8; j++)
            {
                crc = (((crc >> 7) ^ (current & 1)) != 0 ? crc << 1 ^ 0x07 : crc << 1) & 0xFF;
                current >>= 1;
            }
        }

        return (byte)crc;
    }

    /// <summary>A TMC2209 of the test's at <paramref name="address"/>: its registers, IFCNT counting the writes it takes.</summary>
    private sealed class FakeTmc2209
    {
        public Dictionary<int, uint> Registers { get; } = new()
        {
            [0x00] = 0x101, [0x01] = 1, [0x02] = 0, [0x03] = 0, [0x06] = 0x21000040, [0x10] = 0x1F00, [0x12] = 0xFFFFF, [0x41] = 300,
            [0x6C] = 0x10000053, [0x6F] = 0xC01F0000,
        };

        public int Address { get; init; }

        public int SpoilAnswer { get; set; } = -1;   // which answer from now (0 the next) has a bit wrong

        public int LoseWrite { get; set; } = -1;     // which write from now is lost

        public int Writes { get; private set; }

        private readonly List<byte> _bytes = [];

        public void Hear(FakeWire wire, byte value)
        {
            if (_bytes.Count == 0 && value != 5)
            {
                return;
            }

            _bytes.Add(value);
            if (_bytes.Count >= 3 && _bytes[1] != Address)
            {
                _bytes.Clear();
                return;
            }

            var write = _bytes.Count >= 3 && (_bytes[2] & 0x80) != 0;
            if (_bytes.Count < (write ? 8 : 4))
            {
                return;
            }

            var message = _bytes.ToArray();
            _bytes.Clear();
            Assert.Equal(DatasheetCrc(message.AsSpan(0, message.Length - 1)), message[^1]);
            var register = message[2] & 0x7F;
            if (write)
            {
                if (LoseWrite-- == 0)
                {
                    return;
                }

                Writes++;
                Registers[0x02] = (Registers[0x02] + 1) & 0xFF;
                var data = (uint)(message[3] << 24 | message[4] << 16 | message[5] << 8 | message[6]);
                Registers[register] = register == 0x01 ? Registers[0x01] & ~data : data;
                return;
            }

            var held = Registers.GetValueOrDefault(register);
            byte[] answer = [5, 0xFF, (byte)register, (byte)(held >> 24), (byte)(held >> 16), (byte)(held >> 8), (byte)held, 0];
            answer[7] = DatasheetCrc(answer.AsSpan(0, 7));
            if (SpoilAnswer-- == 0)
            {
                answer[5] ^= 0x10;
            }

            wire.Send(800, answer);
        }
    }

    private static (FakeWire Wire, FakeTmc2209 Chip, Tmc2209Core<FakeLine> Driver) Tmc2209(int address = 0, int chipAddress = 0,
        int sense = 110)
    {
        var chip = new FakeTmc2209 { Address = chipAddress };
        var wire = new FakeWire { Device = chip.Hear };
        return (wire, chip, new Tmc2209Core<FakeLine>(wire.Line, (Tmc2209Address)address, sense));
    }

    [Fact]
    public void Tmc2209s_CRC_is_the_datasheets()
    {
        Assert.Equal(143, global::ChipSharp.Components.Tmc2209.Crc(5, 0, 2));
        var random = new Random(2209);
        for (var i = 0; i < 200; i++)
        {
            var message = new byte[random.Next(1, 8)];
            random.NextBytes(message);
            Assert.Equal(DatasheetCrc(message), global::ChipSharp.Components.Tmc2209.Crc(message));
        }
    }

    [Fact]
    public void A_TMC2209_opens_by_its_version_and_sets_up_its_serial_port()
    {
        var (_, chip, driver) = Tmc2209();

        Assert.True(driver.Open());
        Assert.Equal(0x1C0u, chip.Registers[0x00]);         // the trimmer off (bit 0), PDN_UART the port (6), MSTEP_REG_SELECT (7)
        Assert.Equal(0x200u, chip.Registers[0x03]);         // SENDDELAY 2: 3 x 8 bit times
        Assert.Equal(0u, chip.Registers[0x01]);             // the reset flag cleared
        Assert.False(driver.Restarted);
        chip.Registers[0x01] = 1;                           // its motor supply went away and came back
        Assert.True(driver.Restarted);
        Assert.False(driver.Restarted);

        // not a TMC2209: another version in IOIN
        (_, chip, driver) = Tmc2209();
        chip.Registers[0x06] = 0x20000040;
        Assert.False(driver.Open());
    }

    [Theory]
    [InlineData(600, 50, true, 0x00021208u)]       // 19 x 3978 / 130: 581 mA, IRUN 18, IHOLD 8, the fine range
    [InlineData(1767, 50, false, 0x00021E0Eu)]     // the most: 31 x 7182 / 130 = 1713 mA, the normal range
    [InlineData(31, 50, true, 0x00020000u)]        // the least: IRUN 0
    [InlineData(600, 100, true, 0x00021212u)]
    [InlineData(600, 0, true, 0x00021200u)]
    public void A_TMC2209_sets_a_current_in_the_finer_of_its_two_ranges(int milliamperes, int hold, bool fine, uint levels)
    {
        var (_, chip, driver) = Tmc2209();

        Assert.True(driver.Current(milliamperes, hold));
        Assert.Equal(levels, chip.Registers[0x10]);
        Assert.Equal(fine, (chip.Registers[0x6C] & 1 << 17) != 0);          // VSENSE
        Assert.Equal(0x10000053u, chip.Registers[0x6C] & ~(1u << 17));     // the rest of CHOPCONF kept
    }

    [Fact]
    public void A_TMC2209_refuses_a_current_microsteps_and_a_stall_threshold_it_cannot_have_without_a_write()
    {
        var (_, chip, driver) = Tmc2209();

        Assert.False(driver.Current(1768));
        Assert.False(driver.Current(30));
        Assert.False(driver.Current(0));
        Assert.False(driver.Current(600, 101));
        Assert.False(driver.Current(600, -1));
        Assert.False(driver.Microsteps(3));
        Assert.False(driver.Microsteps(0));
        Assert.False(driver.Microsteps(512));
        Assert.False(driver.StallThreshold(256));
        Assert.False(driver.StallThreshold(-1));
        Assert.False(driver.StallThreshold(100, 1_048_576));
        Assert.False(driver.Write(0x80, 1));
        Assert.False(driver.Read(0x80, out _));
        Assert.Equal(0, chip.Writes);
        Assert.False(Tmc2209(sense: 0).Driver.Current(600));                 // no sense resistor given: no current
    }

    [Fact]
    public void A_TMC2209_sets_its_microsteps_and_stall_threshold_and_reads_its_state()
    {
        var (_, chip, driver) = Tmc2209();

        Assert.True(driver.Microsteps(16));
        Assert.Equal(4u, chip.Registers[0x6C] >> 24 & 0xF);                  // MRES 4: 256 >> 4
        Assert.True(driver.Microsteps(256));
        Assert.Equal(0u, chip.Registers[0x6C] >> 24 & 0xF);
        Assert.True(driver.Microsteps(1));
        Assert.Equal(8u, chip.Registers[0x6C] >> 24 & 0xF);
        Assert.Equal(0x53u, chip.Registers[0x6C] & 0xFFFFFF);
        Assert.True(driver.SpreadCycle(true));
        Assert.Equal(0x105u, chip.Registers[0x00]);
        Assert.True(driver.SpreadCycle(false));
        Assert.Equal(0x101u, chip.Registers[0x00]);

        Assert.True(driver.StallThreshold(100));
        Assert.Equal((100u, 0xFFFFFu), (chip.Registers[0x40], chip.Registers[0x14]));
        Assert.True(driver.StallThreshold(255, 500));
        Assert.Equal((255u, 500u), (chip.Registers[0x40], chip.Registers[0x14]));
        Assert.Equal(300, driver.StallGuard);
        Assert.Equal(1_048_575, driver.StepTime);
        Assert.Equal(Tmc2209Status.Standing, driver.Status);                 // DRV_STATUS's stst
        chip.Registers[0x6F] = 0x0000_00C3;                                   // warm, too hot, open on A and on B
        Assert.Equal(Tmc2209Status.Hot | Tmc2209Status.Overheated | Tmc2209Status.OpenA | Tmc2209Status.OpenB, driver.Status);
    }

    [Fact]
    public void A_TMC2209_tries_again_after_a_spoilt_answer_or_a_lost_write_and_another_address_answers_nothing()
    {
        var (wire, chip, driver) = Tmc2209();
        chip.SpoilAnswer = 0;
        Assert.Equal(300, driver.StallGuard);
        chip.LoseWrite = 0;
        Assert.True(driver.StallThreshold(42));
        Assert.Equal(42u, chip.Registers[0x40]);
        Assert.Equal(2, chip.Writes);

        // a driver at address 2 (MS2 high), and one at 1 that the program thinks is at 0
        (_, chip, driver) = Tmc2209(address: 2, chipAddress: 2);
        Assert.True(driver.Open());
        (wire, chip, driver) = Tmc2209(address: 0, chipAddress: 1);
        Assert.False(driver.Open());
        Assert.Equal(-1, driver.StallGuard);
        Assert.Equal(-1, driver.StepTime);
        Assert.Equal(Tmc2209Status.NoAnswer, driver.Status);
        Assert.False(driver.Current(600));
        Assert.InRange(wire.Now, 4 * 2 * 30_000, 10 * 2 * 30_000);             // each read tried twice, 30 ms each, and no longer
    }

    // ---- MCP2515 (DS20001801J, section 5)

    /// <summary>An MCP2515's registers, enough for Open: RESET, READ, WRITE, BIT MODIFY, READ STATUS, the modes.</summary>
    private static (FakeChip Chip, byte[] Registers) Mcp2515()
    {
        var registers = new byte[128];
        var chip = new FakeChip();
        chip.Device = bytes =>
        {
            switch (bytes[0])
            {
                case 0xC0:
                    Array.Clear(registers);
                    registers[0x0E] = 0x80;          // CANSTAT: configuration mode
                    registers[0x0F] = 0x87;
                    break;
                case 0x03:
                    for (var i = 2; i < bytes.Length; i++)
                    {
                        bytes[i] = registers[(bytes[1] + i - 2) & 0x7F];
                    }

                    break;
                case 0x02:
                    for (var i = 2; i < bytes.Length; i++)
                    {
                        var register = (bytes[1] + i - 2) & 0x7F;
                        registers[register] = bytes[i];
                        if (register == 0x0F)
                        {
                            registers[0x0E] = (byte)(registers[0x0E] & 0x1F | bytes[i] & 0xE0);
                        }
                    }

                    break;
                case 0x05:
                    registers[bytes[1]] = (byte)(registers[bytes[1]] & ~bytes[2] | bytes[3] & bytes[2]);
                    break;
                case 0xA0:
                    bytes[1] = 0;
                    break;
            }
        };
        return (chip, registers);
    }

    [Theory]
    [InlineData(16_000_000, 1_000_000)]
    [InlineData(16_000_000, 800_000)]
    [InlineData(16_000_000, 500_000)]
    [InlineData(16_000_000, 250_000)]
    [InlineData(16_000_000, 125_000)]
    [InlineData(16_000_000, 100_000)]
    [InlineData(16_000_000, 50_000)]
    [InlineData(16_000_000, 20_000)]
    [InlineData(16_000_000, 10_000)]
    [InlineData(8_000_000, 500_000)]
    [InlineData(8_000_000, 250_000)]
    [InlineData(8_000_000, 125_000)]
    [InlineData(8_000_000, 100_000)]
    [InlineData(8_000_000, 50_000)]
    [InlineData(8_000_000, 20_000)]
    [InlineData(8_000_000, 10_000)]
    public void An_MCP2515s_bit_timing_gives_its_bitrate_exactly_by_the_datasheets_rules(int crystal, int bitrate)
    {
        var (chip, registers) = Mcp2515();
        var bus = new Mcp2515Core<FakeSpiChip>(chip.Spi);

        Assert.True(bus.Open(bitrate, crystal));

        // CNF1 (0x2A): SJW, BRP; CNF2 (0x29): BTLMODE, SAM, PHSEG1, PRSEG; CNF3 (0x28): PHSEG2 (5.5, registers 5-1 to 5-3)
        var (cnf1, cnf2, cnf3) = (registers[0x2A], registers[0x29], registers[0x28]);
        var prescaler = (cnf1 & 0x3F) + 1;
        var jump = (cnf1 >> 6) + 1;
        var propagation = (cnf2 & 7) + 1;
        var phase1 = (cnf2 >> 3 & 7) + 1;
        var phase2 = (cnf3 & 7) + 1;
        var quanta = 1 + propagation + phase1 + phase2;
        Assert.Equal(crystal, bitrate * quanta * 2 * prescaler);              // TQ = 2 x BRP / Fosc
        Assert.True((cnf2 & 0x80) != 0, "BTLMODE: phase 2 from CNF3");
        Assert.True(propagation + phase1 >= phase2, "PRSEG + PHSEG1 >= PHSEG2");
        Assert.True(phase2 > jump, "PHSEG2 > SJW");
        Assert.True(phase2 >= 2, "PHSEG2 of 2 quanta at least");
        Assert.InRange(quanta, 8, 25);
        Assert.Equal(0, registers[0x0E] & 0xE0);                              // normal mode
        Assert.Equal(3, registers[0x2B]);                                     // CANINTE: RX0IE, RX1IE
        Assert.Equal(0x04, registers[0x60]);                                  // BUKT
    }

    [Theory]
    [InlineData(400_000, 16_000_000)]
    [InlineData(1_000_000, 8_000_000)]
    [InlineData(500_000, 12_000_000)]
    [InlineData(0, 16_000_000)]
    public void An_MCP2515_refuses_a_bitrate_it_has_no_timing_for_without_touching_the_chip(int bitrate, int crystal)
    {
        var (chip, _) = Mcp2515();
        var bus = new Mcp2515Core<FakeSpiChip>(chip.Spi);

        Assert.False(bus.Open(bitrate, crystal));
        Assert.Empty(chip.Sent);
        Assert.False(bus.Send(1, 2));
        Assert.False(bus.Receive(out _));
        Assert.Equal((0, CanState.Active, 0, 0), (bus.Available, bus.State, bus.TransmitErrors, bus.ReceiveErrors));
    }

    [Fact]
    public void An_MCP2515_that_does_not_answer_is_not_open()
    {
        var bus = new Mcp2515Core<FakeSpiChip>(new FakeChip().Spi);    // reads 0: no configuration mode after the reset
        Assert.False(bus.Open(500_000, 8_000_000));
        Assert.Equal(6, bus.FilterCount);
    }

    // ---- SX1276 (Rev. 4, 4.1.1.7, 6.4)

    private static (FakeChip Chip, byte[] Registers) Sx1276()
    {
        var registers = new byte[128];
        registers[0x42] = 0x12;      // RegVersion
        registers[0x01] = 0x09;      // and the reset values the driver may leave
        registers[0x0C] = 0x20;
        var chip = new FakeChip();
        chip.Device = bytes =>
        {
            var register = bytes[0] & 0x7F;
            for (var i = 1; i < bytes.Length; i++)
            {
                if ((bytes[0] & 0x80) != 0)
                {
                    registers[register] = bytes[i];
                }
                else
                {
                    bytes[i] = registers[register];
                }

                register = register == 0 ? 0 : register + 1;
            }
        };
        return (chip, registers);
    }

    [Fact]
    public void An_SX1276_takes_a_frequency_in_steps_of_61_hertz_in_its_band()
    {
        var (chip, registers) = Sx1276();
        var radio = new Sx1276Core<FakeSpiChip>(chip.Spi);

        Assert.True(radio.Open(868_100_000));
        Assert.Equal([0xD9, 0x06, 0x66], registers[6..9]);                   // LoRaWAN's 868.1 MHz
        Assert.Equal(0x81, registers[0x01]);                                  // LoRa, standing by, the high band
        Assert.Equal(0x80, registers[0x09]);                                  // PA_BOOST at 2 dBm
        Assert.Equal(0x23, registers[0x0C]);                                  // the highest gain
        Assert.Equal((0x72, 0x74, 0x04, 0x12), (registers[0x1D], registers[0x1E], registers[0x26], registers[0x39]));
        Assert.True(chip.Enabled);                                            // out of its reset

        (chip, registers) = Sx1276();
        radio = new Sx1276Core<FakeSpiChip>(chip.Spi);
        Assert.True(radio.Open(433_000_000, 12, LoRaBandwidth.Khz125, 8, 17));
        Assert.Equal([0x6C, 0x40, 0x00], registers[6..9]);
        Assert.Equal(0x89, registers[0x01]);                                  // the low band's registers
        Assert.Equal(0x8F, registers[0x09]);                                  // 17 dBm
        Assert.Equal(0x20, registers[0x0C]);                                  // left as it was in the low band
        Assert.Equal((0x78, 0xC4, 0x0C), (registers[0x1D], registers[0x1E], registers[0x26]));   // 4/8, SF12, slow symbols
    }

    [Fact]
    public void An_SX1276s_time_on_air_is_the_datasheets()
    {
        var (chip, _) = Sx1276();
        var radio = new Sx1276Core<FakeSpiChip>(chip.Spi);
        Assert.Equal(0, radio.TimeOnAir(10));                                 // before Open: none

        Assert.True(radio.Open(868_100_000));
        Assert.Equal((41_216, 399_616), (radio.TimeOnAir(10), radio.TimeOnAir(255)));
        Assert.Equal((0, 0), (radio.TimeOnAir(0), radio.TimeOnAir(256)));
        Assert.True(radio.Open(868_100_000, 12, LoRaBandwidth.Khz125, 8));
        Assert.Equal(1_187_840, radio.TimeOnAir(10));
    }

    [Theory]
    [InlineData(600_000_000, 7, LoRaBandwidth.Khz125, 5, 2)]
    [InlineData(868_100_000, 6, LoRaBandwidth.Khz125, 5, 2)]
    [InlineData(868_100_000, 13, LoRaBandwidth.Khz125, 5, 2)]
    [InlineData(868_100_000, 7, LoRaBandwidth.Khz125, 9, 2)]
    [InlineData(868_100_000, 7, LoRaBandwidth.Khz125, 4, 2)]
    [InlineData(868_100_000, 7, LoRaBandwidth.Khz125, 5, 20)]
    [InlineData(868_100_000, 7, LoRaBandwidth.Khz125, 5, 1)]
    [InlineData(868_100_000, 7, (LoRaBandwidth)10, 5, 2)]
    [InlineData(1_021_000_000, 7, LoRaBandwidth.Khz125, 5, 2)]
    public void An_SX1276_refuses_what_it_cannot_do_without_touching_the_chip(int frequency, int spreading, LoRaBandwidth bandwidth,
        int coding, int power)
    {
        var (chip, _) = Sx1276();
        var radio = new Sx1276Core<FakeSpiChip>(chip.Spi);

        Assert.False(radio.Open(frequency, spreading, bandwidth, coding, power));
        Assert.Empty(chip.Sent);
        Assert.False(radio.SyncWord(52));
        Assert.False(radio.Send(1, 2, 3));
        Assert.False(radio.Available);
        Assert.Equal((0, 0, 0, 0), (radio.Receive(new byte[8]), radio.Rssi, radio.Snr, radio.Damaged));
    }

    [Fact]
    public void An_SX1276_that_is_not_there_is_not_open()
    {
        var (chip, registers) = Sx1276();
        registers[0x42] = 0;
        Assert.False(new Sx1276Core<FakeSpiChip>(chip.Spi).Open(868_100_000));
    }

    [Fact]
    public void Each_part_is_a_struct_of_the_size_its_page_gives()
    {
        Assert.Equal(16, Unsafe.SizeOf<DfPlayer>());
        Assert.Equal(8, Unsafe.SizeOf<global::ChipSharp.Components.Tmc2209>());
        Assert.Equal(64, Unsafe.SizeOf<Mcp2515>());
        Assert.Equal(16, Unsafe.SizeOf<Sx1276>());
    }
}
