using System.Runtime.CompilerServices;
using ChipSharp.Components;
using M = ChipSharp.Tests.Components.Nrf24Model;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Nrf24 on .NET: its logic, Nrf24Core, over a model of the radio (<see cref="Nrf24Model"/>,
/// the product specification's commands and registers). Open's settings against the RF24 library's defaults, register by
/// register, on an nRF24L01+ and an nRF24L01 (no 250 kbps; ACTIVATE for dynamic payloads), the rates, no radio, what it
/// refuses; the address and the pipes; a send acknowledged, one that reaches MAX_RT and is flushed, CE's pulse, static
/// payloads padded to 32 and dynamic ones of their length; a receive of each, into a short span, a width of 33 flushed;
/// listening, and a send while listening. And the part itself: its size and members, made with default it finds no
/// radio, made with pins it reaches ChipSharp.Hardware, which runs on a chip only.
/// </summary>
public sealed class Nrf24LogicTests
{
    [Fact]
    public void Open_sets_RF24s_defaults_register_by_register_and_powers_up_into_standby()
    {
        var (radio, core) = Opened(new M());

        Assert.True(core.Plus);
        Assert.Equal(0x5F, radio[M.SetupRetr]);                        // 1500 us, 15 retries
        Assert.Equal(0x07, radio[M.RfSetup]);                          // 1 Mbps, 0 dBm (the reset value's power)
        Assert.Equal(0x3F, radio[M.EnAa]);
        Assert.Equal(0x03, radio[M.EnRxAddr]);
        Assert.All(Enumerable.Range(0, 6), pipe => Assert.Equal(32, radio[M.RxPwP0 + pipe]));
        Assert.Equal(0x03, radio[M.SetupAw]);                          // 5-byte addresses
        Assert.Equal(76, radio[M.RfCh]);
        Assert.Equal(0x00, radio[M.Feature]);
        Assert.Equal(0x00, radio[M.Dynpd]);
        Assert.Equal(0x0E, radio[M.Config]);                           // EN_CRC, CRCO (16 bits), PWR_UP; PRIM_RX 0
        Assert.Equal(0x0E, radio[M.Status]);                           // no flags; RX_P_NO 7: empty
        Assert.False(radio.Ce);

        // CE low and RF24's 5 ms first; W_REGISTER SETUP_RETR is 0x20 | 0x04; CONFIG read back, then PWR_UP and 5 ms
        Assert.Equal(["CE low", "wait 5000", "245F"], radio.Log.Take(3));
        Assert.Equal(["200C", "00FF", "200E", "wait 5000"], radio.Log.TakeLast(4));
        Assert.Contains("E2", radio.Log);                              // FLUSH_RX
        Assert.Contains("E1", radio.Log);                              // FLUSH_TX
        Assert.DoesNotContain("5073", radio.Log);                      // no ACTIVATE on the +
    }

    [Theory]
    [InlineData(2000, 0x0F)]
    [InlineData(250, 0x27)]
    [InlineData(1000, 0x07)]
    public void The_rate_is_RF_SETUPs_two_bits_and_the_channel_RF_CH(int rate, int setup)
    {
        var radio = new M();
        var core = new Nrf24Core<FakeSpi>(new FakeSpi(radio));
        Assert.True(core.Open(channel: 125, rate: rate));
        Assert.Equal(setup, radio[M.RfSetup]);
        Assert.Equal(125, radio[M.RfCh]);
    }

    [Theory]
    [InlineData(126, 1000)]
    [InlineData(-1, 1000)]
    [InlineData(76, 500)]
    [InlineData(76, 0)]
    public void A_channel_above_125_or_a_rate_it_has_not_says_false_and_sends_nothing(int channel, int rate)
    {
        var radio = new M();
        var core = new Nrf24Core<FakeSpi>(new FakeSpi(radio));
        Assert.False(core.Open(channel, rate));
        Assert.Empty(radio.Log);
    }

    [Fact]
    public void An_nRF24L01_has_no_250_kbps_and_gets_ACTIVATE_once_for_dynamic_payloads()
    {
        var radio = new M { Plus = false };
        var core = new Nrf24Core<FakeSpi>(new FakeSpi(radio));

        Assert.True(core.Open());
        Assert.False(core.Plus);
        Assert.Equal(0x07, radio[M.RfSetup]);
        Assert.False(core.Open(rate: 250));

        Assert.True(core.Open(dynamic: true));
        Assert.Single(radio.Log, line => line == "5073");
        Assert.Equal(0x04, radio[M.Feature]);                          // EN_DPL
        Assert.Equal(0x3F, radio[M.Dynpd]);

        // on again, the features are on already: a second ACTIVATE would turn them off
        radio.Log.Clear();
        Assert.True(core.Open(dynamic: true));
        Assert.DoesNotContain("5073", radio.Log);
        Assert.Equal(0x04, radio[M.Feature]);

        // the + takes FEATURE straight away
        var plus = new M();
        Assert.True(new Nrf24Core<FakeSpi>(new FakeSpi(plus)).Open(dynamic: true));
        Assert.DoesNotContain("5073", plus.Log);
        Assert.Equal(0x04, plus[M.Feature]);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_radio_Open_says_false_and_the_rest_do_nothing(int level)
    {
        var radio = new M { Absent = (byte)level };
        var core = new Nrf24Core<FakeSpi>(new FakeSpi(radio));

        Assert.False(core.Address("1Node"u8));
        Assert.False(core.Send([1]));
        Assert.False(core.Available(out var pipe));
        Assert.Equal(-1, pipe);
        Assert.Equal(0, core.Receive(new byte[32]));
        Assert.Equal(0, core.Status);
        core.StartListening();
        Assert.Empty(radio.Log);                                       // before Open nothing goes to the radio

        Assert.False(core.Open());
        Assert.False(core.Send([1]));
    }

    [Fact]
    public void A_send_acknowledged_is_the_payload_padded_to_32_a_pulse_of_CE_and_TX_DS()
    {
        var (radio, core) = Opened(new M());
        Assert.True(core.Address("1Node"u8));
        Assert.Equal("1Node"u8.ToArray(), radio.Addresses[M.TxAddr]);
        Assert.Equal("1Node"u8.ToArray(), radio.Addresses[M.RxAddrP0]);   // where the acknowledgement comes
        radio.Log.Clear();

        Assert.True(core.Send([1, 2, 3]));

        Assert.Equal([1, 2, 3, .. new byte[29]], Assert.Single(radio.OnAir));
        var payload = radio.Log.FindIndex(line => line.StartsWith("A0", StringComparison.Ordinal));
        Assert.Equal("A0010203" + new string('0', 58), radio.Log[payload]);
        Assert.Equal(["CE high", "wait 15", "CE low", "FF", "2730"], radio.Log.Skip(payload + 1));
        Assert.Equal(0, radio[M.Status] & 0x70);                       // the flags cleared
        Assert.False(radio.Ce);
    }

    [Fact]
    public void A_send_no_one_acknowledges_reaches_MAX_RT_says_false_and_flushes_the_packet()
    {
        var (radio, core) = Opened(new M { Acks = false });
        Assert.True(core.Address("1Node"u8));

        Assert.False(core.Send("hello"u8));

        Assert.Empty(radio.OnAir);
        Assert.Empty(radio.Transmit);
        Assert.Equal("E1", radio.Log[^1]);
        Assert.Equal(0, radio[M.Status] & 0x70);

        radio.Acks = true;
        Assert.True(core.Send("hello"u8));
        Assert.Equal("hello"u8.ToArray(), Assert.Single(radio.OnAir)[..5]);
    }

    [Fact]
    public void A_payload_of_0_or_more_than_32_bytes_says_false_and_a_dynamic_one_goes_with_its_own_length()
    {
        var (radio, core) = Opened(new M());
        Assert.False(core.Send([]));
        Assert.False(core.Send(new byte[33]));
        Assert.True(core.Send(new byte[32]));

        var (dynamicRadio, dynamic) = Opened(new M(), dynamic: true);
        Assert.True(dynamic.Send([9, 8, 7]));
        Assert.Equal([9, 8, 7], Assert.Single(dynamicRadio.OnAir));
        Assert.Single(radio.OnAir);
    }

    [Fact]
    public void Listening_on_pipe_1_a_static_payload_comes_with_its_pipe_and_clears_RX_DR()
    {
        var (radio, core) = Opened(new M());
        Assert.True(core.Listen(1, "2Node"u8));
        Assert.Equal("2Node"u8.ToArray(), radio.Addresses[M.RxAddrP1]);

        core.StartListening();
        Assert.Equal(0x0F, radio[M.Config]);                           // PRIM_RX
        Assert.True(radio.Ce);
        Assert.Equal(0x02, radio[M.EnRxAddr]);                         // pipe 0 closed while listening, as RF24 does
        Assert.False(core.Available(out var pipe));
        Assert.Equal(-1, pipe);

        var sent = Enumerable.Range(100, 32).Select(b => (byte)b).ToArray();
        radio.Receive(1, sent);
        Assert.True(core.Available(out pipe));
        Assert.Equal(1, pipe);
        var payload = new byte[32];
        Assert.Equal(32, core.Receive(payload));
        Assert.Equal(sent, payload);
        Assert.Equal(0, radio[M.Status] & 0x40);                       // RX_DR cleared
        Assert.False(core.Available(out _));

        // a short span takes what fits; with nothing waiting, 0
        radio.Receive(1, sent);
        var eight = new byte[8];
        Assert.Equal(8, core.Receive(eight));
        Assert.Equal(sent[..8], eight);
        Assert.Equal(0, core.Receive(payload));

        core.StopListening();
        Assert.False(radio.Ce);
        Assert.Equal(0x0E, radio[M.Config]);
        Assert.Equal(0x03, radio[M.EnRxAddr]);                         // pipe 0 again, for the acknowledgements
    }

    [Fact]
    public void A_dynamic_payload_comes_with_its_width_and_a_width_over_32_flushes_the_FIFO()
    {
        var (radio, core) = Opened(new M(), dynamic: true);
        core.StartListening();

        radio.Receive(2, 5, 4, 3, 2, 1);
        Assert.True(core.Available(out var pipe));
        Assert.Equal(2, pipe);
        var payload = new byte[32];
        Assert.Equal(5, core.Receive(payload));
        Assert.Equal([5, 4, 3, 2, 1], payload[..5]);

        radio.Receive(1, 1, 2, 3);
        radio.Receive(1, 4, 5, 6);
        radio.Width = 33;
        Assert.Equal(0, core.Receive(payload));
        Assert.Empty(radio.Received);                                  // FLUSH_RX
        Assert.Contains("E2", radio.Log);
        Assert.Equal(0, radio[M.Status] & 0x40);
    }

    [Fact]
    public void Pipes_2_to_5_take_the_addresses_first_byte_and_a_wrong_pipe_or_length_says_false()
    {
        var (radio, core) = Opened(new M());

        Assert.True(core.Listen(3, "3Node"u8));
        Assert.Equal('3', radio[0x0D]);                                // RX_ADDR_P3: one byte
        Assert.Equal(0x0B, radio[M.EnRxAddr]);                         // pipes 0, 1 and 3
        Assert.True(core.Listen(5, "5Node"u8));
        Assert.Equal('5', radio[0x0F]);

        Assert.False(core.Listen(0, "0Node"u8));
        Assert.False(core.Listen(6, "6Node"u8));
        Assert.False(core.Listen(1, "abcd"u8));
        Assert.False(core.Address("abcdef"u8));
    }

    [Fact]
    public void A_send_while_listening_stops_listening_for_it_and_listens_again_after()
    {
        var (radio, core) = Opened(new M());
        Assert.True(core.Address("1Node"u8));
        core.StartListening();
        radio.Log.Clear();

        Assert.True(core.Send([42]));                                  // the model refuses a register write with CE high

        Assert.Equal(["CE low", "wait 130"], radio.Log.Take(2));
        Assert.Equal([42, .. new byte[31]], Assert.Single(radio.OnAir));
        Assert.True(radio.Ce);
        Assert.Equal(0x0F, radio[M.Config]);
        Assert.Equal(0x0E, core.Status);
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_the_members_the_README_lists()
    {
        Assert.Equal(5, Unsafe.SizeOf<Nrf24>());
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 ce)", "Address(ReadOnlySpan`1 five)", "Available(Int32& pipe)",
                "Listen(Int32 pipe, ReadOnlySpan`1 address)", "Open(Int32 channel = 76, Int32 rate = 1000, Boolean dynamic = False)",
                "Receive(Span`1 payload)", "Send(ReadOnlySpan`1 payload)", "StartListening()", "StopListening()", "get_Plus()",
                "get_Status()",
            ],
            RadioMembers.Of(typeof(Nrf24)));
    }

    [Fact]
    public void Made_with_default_it_finds_no_radio_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(Nrf24);
        Assert.False(none.Open());
        Assert.False(none.Send([1]));
        Assert.Equal(0, none.Status);

        var error = Assert.Throws<PlatformNotSupportedException>(() => new Nrf24(bus: 0, cs: 17, ce: 20));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    private static (M Radio, Nrf24Core<FakeSpi> Core) Opened(M radio, bool dynamic = false)
    {
        var core = new Nrf24Core<FakeSpi>(new FakeSpi(radio));
        Assert.True(core.Open(dynamic: dynamic));
        return (radio, core);
    }
}
