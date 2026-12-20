using System.Reflection;
using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Hm10 on .NET: its logic, Hm10Core, against models of an HM-10, a JDY-08 and a CC41-A
/// (<see cref="BleModuleModel"/>) on a clock made of the driver's waits, so no test depends on the PC's time. Open finds
/// each kind (and a JDY-08 that answers OK when named), waits for one that starts late and gives up on a silent one;
/// the name, the address and the speed in each kind's commands, and their limits; the notices taken out of the phone's
/// bytes and followed by IsConnected, bytes that only look like a notice, the phone's address after one; the STATE pin;
/// a phone connected at Open let go; the commands refused while one is connected; sleep and wake; a restart.
/// </summary>
public sealed class Hm10LogicTests
{
    [Fact]
    public void Open_finds_an_HM10_by_its_OK_and_turns_its_notices_on()
    {
        var (module, core) = Made(Hm10Variant.Hm10);

        Assert.True(core.Open());

        Assert.Equal(Hm10Variant.Hm10, core.Variant);
        Assert.Equal(["AT", "AT+NOTI1"], module.Commands);
        Assert.True(module.Noti);
        Assert.False(module.Pio11);                                    // no STATE pin: PIO1 left as it is
        Assert.False(core.IsConnected);
    }

    [Fact]
    public void With_the_STATE_pin_wired_Open_makes_an_HM10s_PIO1_steady_and_IsConnected_reads_the_pin()
    {
        var (module, core) = Made(Hm10Variant.Hm10, state: true);

        Assert.True(core.Open());

        Assert.Equal(["AT", "AT+NOTI1", "AT+PIO11"], module.Commands);
        Assert.False(core.IsConnected);
        module.Connected = true;                                       // the pin, not a notice
        Assert.True(core.IsConnected);
        module.Connected = false;
        Assert.False(core.IsConnected);
    }

    [Fact]
    public void Open_finds_a_JDY08_by_its_plus_OK_and_a_CC41_by_AT_and_CR_LF()
    {
        var (jdy, jdyCore) = Made(Hm10Variant.Jdy08);
        Assert.True(jdyCore.Open());
        Assert.Equal(Hm10Variant.Jdy08, jdyCore.Variant);
        Assert.Equal(["AT"], jdy.Commands);                           // no notices to turn on

        var (cc41, ccCore) = Made(Hm10Variant.Cc41);
        Assert.True(ccCore.Open());
        Assert.Equal(Hm10Variant.Cc41, ccCore.Variant);
        Assert.Equal(["AT"], cc41.Commands);                          // AT, no answer, then CR LF: one line
        Assert.True(cc41.Now >= 300);                                 // it waited for an answer to the bare AT first
    }

    [Fact]
    public void A_JDY08_that_answers_a_bare_AT_with_OK_is_taken_for_an_HM10_unless_Open_is_told()
    {
        var (module, core) = Made(Hm10Variant.Jdy08);
        module.PlainOk = true;
        Assert.False(core.Open());                                     // taken for an HM-10, its AT+NOTI1 got no OK+Set:1
        Assert.Equal(Hm10Variant.Auto, core.Variant);
        Assert.Equal(["AT", "AT+NOTI1"], module.Commands);

        var (named, namedCore) = Made(Hm10Variant.Jdy08);
        named.PlainOk = true;
        Assert.True(namedCore.Open(Hm10Variant.Jdy08));
        Assert.Equal(Hm10Variant.Jdy08, namedCore.Variant);
        Assert.True(namedCore.Name("Robot"));
        Assert.Equal(["AT", "AT+NAMERobot"], named.Commands);
    }

    [Fact]
    public void An_HM10_whose_AT_NOTI1_fails_is_not_open()
    {
        var (module, core) = Made(Hm10Variant.Hm10);
        module.Override = command => command == "AT+NOTI1" ? "" : null;

        Assert.False(core.Open());
        Assert.Equal(Hm10Variant.Auto, core.Variant);
        Assert.False(core.Name("Robot"));
    }

    [Fact]
    public void Open_waits_for_a_module_that_starts_late_and_gives_up_on_a_silent_one_after_its_timeout()
    {
        var (late, lateCore) = Made(Hm10Variant.Hm10);
        late.QuietUntil = 1_000;                                       // starting: no answer for a second
        Assert.True(lateCore.Open());
        Assert.Equal(Hm10Variant.Hm10, lateCore.Variant);
        Assert.Contains(late.Commands.Skip(1), command => command == "AT");

        var (silent, silentCore) = Made(Hm10Variant.Hm10);
        silent.QuietUntil = int.MaxValue;
        Assert.False(silentCore.Open(timeoutMilliseconds: 2_000));
        Assert.InRange(silent.Now, 2_000, 2_700);                     // the driver's own clock: its waits
        Assert.Equal(Hm10Variant.Auto, silentCore.Variant);

        // and then the commands send nothing
        var sent = silent.Commands.Count;
        Assert.False(silentCore.Name("Robot"));
        Span<byte> address = stackalloc byte[6];
        Assert.False(silentCore.Address(address));
        Assert.False(silentCore.Baud(9600));
        Assert.False(silentCore.Restart());
        Assert.False(silentCore.Sleep());
        Assert.Equal(sent, silent.Commands.Count);
        Assert.False(silentCore.Open(timeoutMilliseconds: 0));
        Assert.False(silentCore.Open((Hm10Variant)7));
    }

    [Fact]
    public void Name_sends_each_kinds_command_and_waits_for_its_reply()
    {
        var (hm10, hmCore) = Opened(Hm10Variant.Hm10);
        Assert.True(hmCore.Name("ChipSharp"));
        Assert.Equal(["AT+NAMEChipSharp"], hm10.Commands);
        Assert.Equal("ChipSharp", hm10.Name);

        var (jdy, jdyCore) = Opened(Hm10Variant.Jdy08);
        Assert.True(jdyCore.Name("ChipSharp"));
        Assert.Equal(["AT+NAMEChipSharp"], jdy.Commands);

        var (cc41, ccCore) = Opened(Hm10Variant.Cc41);
        Assert.True(ccCore.Name("ChipSharp"));
        Assert.Equal(["AT+NAMEChipSharp"], cc41.Commands);           // with CR LF: the model took it as a line
        Assert.Equal("ChipSharp", cc41.Name);
    }

    [Fact]
    public void A_name_the_modules_do_not_take_says_false_at_once_and_sends_nothing()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        Assert.True(core.Name("123456789012"));                       // 12: the most
        module.Commands.Clear();

        Assert.False(core.Name("1234567890123"));
        Assert.False(core.Name(""));
        Assert.False(core.Name(null!));
        Assert.False(core.Name("Café"));
        Assert.False(core.Name("a\r\nb"));
        Assert.Empty(module.Commands);
    }

    [Fact]
    public void A_reply_that_does_not_come_is_false_after_the_commands_limit()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        module.Override = command => command.StartsWith("AT+NAME", StringComparison.Ordinal) ? "" : null;
        var started = module.Now;

        Assert.False(core.Name("Robot"));

        Assert.InRange(module.Now - started, 1_000, 1_100);
        module.Override = command => command.StartsWith("AT+NAME", StringComparison.Ordinal) ? "OK+Set:Other" : null;
        Assert.False(core.Name("Robot"));                              // a reply with another name is no OK either
    }

    [Fact]
    public void Address_reads_each_kinds_reply_into_six_bytes_most_significant_first()
    {
        Span<byte> address = stackalloc byte[6];

        var (hm10, hmCore) = Opened(Hm10Variant.Hm10);
        Assert.True(hmCore.Address(address));
        Assert.Equal(["AT+ADDR?"], hm10.Commands);
        Assert.Equal([0x60, 0x64, 0x05, 0xD1, 0x38, 0xA3], address.ToArray());

        var (jdy, jdyCore) = Opened(Hm10Variant.Jdy08);
        Assert.True(jdyCore.Address(address));
        Assert.Equal(["AT+MAC"], jdy.Commands);
        Assert.Equal([0x00, 0x18, 0x30, 0xEA, 0x06, 0x62], address.ToArray());

        var (cc41, ccCore) = Opened(Hm10Variant.Cc41);
        address.Clear();
        Assert.True(ccCore.Address(address));
        Assert.Equal(["AT+LADDR"], cc41.Commands);
        Assert.Equal([0x00, 0x18, 0x30, 0xEA, 0x06, 0x62], address.ToArray());

        Assert.False(ccCore.Address(stackalloc byte[5]));
        cc41.Override = command => command == "AT+LADDR" ? "+LADDR=0018\r\nOK\r\n" : null;
        Assert.False(ccCore.Address(address));                         // OK, but no address in it
    }

    [Fact]
    public void Baud_sends_each_kinds_code_starts_the_module_again_and_wants_Open_before_the_next_command()
    {
        var (hm10, hmCore) = Opened(Hm10Variant.Hm10);
        Assert.True(hmCore.Baud(115200));
        Assert.Equal(["AT+BAUD4", "AT+RESET"], hm10.Commands);
        Assert.Equal('4', hm10.Code);
        Assert.Equal(1, hm10.Restarts);
        Assert.False(hmCore.Name("Robot"));                            // the UART is at the old speed: Open again
        hm10.Wait(500);
        Assert.True(hmCore.Open());
        Assert.True(hmCore.Name("Robot"));

        var (jdy, jdyCore) = Opened(Hm10Variant.Jdy08);
        Assert.True(jdyCore.Baud(9600));
        Assert.Equal(["AT+BOUD4", "AT+RST"], jdy.Commands);

        var (cc41, ccCore) = Opened(Hm10Variant.Cc41);
        Assert.True(ccCore.Baud(38400));
        Assert.Equal(["AT+BAUD6", "AT+RESET"], cc41.Commands);
        Assert.Equal('6', cc41.Code);
    }

    [Fact]
    public void A_speed_a_module_does_not_have_says_false_and_sends_nothing()
    {
        var (hm10, hmCore) = Opened(Hm10Variant.Hm10);
        Assert.False(hmCore.Baud(1200));                               // code 7: after a start at it the HM-10 takes no command
        Assert.False(hmCore.Baud(14400));
        Assert.False(hmCore.Baud(-1));
        Assert.Empty(hm10.Commands);
        Assert.True(hmCore.Baud(230400));
        Assert.Equal("AT+BAUD8", hm10.Commands[0]);

        var (jdy, jdyCore) = Opened(Hm10Variant.Jdy08);
        Assert.False(jdyCore.Baud(230400));
        Assert.False(jdyCore.Baud(4800));
        Assert.Empty(jdy.Commands);

        var (cc41, ccCore) = Opened(Hm10Variant.Cc41);
        Assert.True(ccCore.Baud(1200));
        Assert.Equal("AT+BAUD1", cc41.Commands[0]);
    }

    [Fact]
    public void The_notices_are_taken_out_of_the_phones_bytes_and_IsConnected_follows_them()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);

        module.Connect();
        Assert.True(core.IsConnected);                                 // read while none was connected: only notices come
        module.Say("hello");
        Assert.Equal("hello", Read(ref core));

        module.Say("bye");
        module.Disconnect();
        Assert.True(core.IsConnected);                                 // not yet read: OK+LOST waits behind the data
        Assert.Equal("bye", Read(ref core));
        Assert.False(core.IsConnected);

        module.Connect();
        module.Say("again");
        Assert.Equal("again", Read(ref core));                        // OK+CONN and the data in one read
        Assert.True(core.IsConnected);
    }

    [Fact]
    public void Bytes_that_only_look_like_a_notice_come_as_they_were()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        module.Connect();
        Assert.True(core.IsConnected);

        foreach (var text in new[] { "OK", "OKAY", "OK+", "OK+COOL", "OK+LOS", "OK+CON\n", "O", "xOKOK+LOSy", "OK+CONNECT" })
        {
            module.Say(text);
            var read = Read(ref core);
            if (text == "OK+CONNECT")
            {
                Assert.Equal("ECT", read);                             // OK+CONN is a notice wherever it comes
            }
            else
            {
                Assert.Equal(text, read);
            }

            Assert.True(core.IsConnected);
        }
    }

    [Fact]
    public void A_lone_O_is_held_at_most_20_ms_for_the_rest_of_a_notice()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        module.Connect();
        Assert.True(core.IsConnected);
        module.Say("O");
        var before = module.Now;

        Assert.Equal('O', core.ReadByte());

        Assert.InRange(module.Now - before, 20, 21);
        Assert.Equal(-1, core.ReadByte());
    }

    [Fact]
    public void With_AT_NOTP1_the_phones_address_after_OK_CONN_is_taken_out_too()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        module.Notp = true;

        module.Connect();
        module.Say("hi");

        Assert.Equal("hi", Read(ref core));
        Assert.True(core.IsConnected);
    }

    [Fact]
    public void A_CC41_and_a_JDY08_pass_every_byte_and_say_connected_only_by_the_STATE_pin()
    {
        var (cc41, ccCore) = Opened(Hm10Variant.Cc41);
        cc41.Connected = true;
        cc41.Say("OK+CONNx");
        Assert.Equal("OK+CONNx", Read(ref ccCore));
        Assert.False(ccCore.IsConnected);                              // no pin, no notices

        var (jdy, jdyCore) = Made(Hm10Variant.Jdy08, state: true);
        Assert.True(jdyCore.Open());
        Assert.Equal(["AT"], jdy.Commands);                           // no AT+PIO11: its P16 is steady
        jdy.Connected = true;
        Assert.True(jdyCore.IsConnected);
    }

    [Fact]
    public void Pass_through_sends_the_programs_bytes_to_the_phone()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        module.Connect();
        Assert.True(core.IsConnected);

        foreach (var b in "temp=21.5\n"u8)
        {
            core.WriteByte(b);
        }

        Assert.Equal("temp=21.5\n", Encoding.ASCII.GetString([.. module.ToPhone]));
        Assert.Empty(module.Commands);
    }

    [Fact]
    public void While_a_phone_is_connected_the_commands_are_refused_and_send_nothing()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        module.Connect();

        Assert.False(core.Name("Robot"));
        Assert.False(core.Address(stackalloc byte[6]));
        Assert.False(core.Baud(9600));
        Assert.False(core.Restart());
        Assert.False(core.Sleep());

        Assert.Empty(module.Commands);
        Assert.Empty(module.ToPhone);                                  // and no bare AT that would end the connection
        Assert.True(core.IsConnected);
    }

    [Fact]
    public void Open_with_a_phone_connected_to_an_HM10_lets_it_go_with_the_bare_AT()
    {
        var (module, core) = Made(Hm10Variant.Hm10);
        module.Noti = true;
        module.Connect();
        module.Say("data");                                            // the phone's, before Open

        Assert.True(core.Open());

        Assert.False(module.Connected);
        Assert.Equal(Hm10Variant.Hm10, core.Variant);
        Assert.Equal(["AT+NOTI1"], module.Commands);                  // the AT went in while connected: it ended it
        Assert.False(core.IsConnected);
        Assert.True(core.Name("Robot"));
    }

    [Fact]
    public void Sleep_and_Wake_on_an_HM10_with_new_firmware_and_with_old()
    {
        var (module, core) = Opened(Hm10Variant.Hm10);
        Assert.True(core.Sleep());
        Assert.Equal(["AT+SLEEP"], module.Commands);
        Assert.True(module.Asleep);
        Assert.False(core.Name("Robot"));                              // asleep: no commands
        Assert.True(core.Wake());
        Assert.False(module.Asleep);
        Assert.True(core.Name("Robot"));
        Assert.False(core.Wake());                                     // awake already

        var (old, oldCore) = Opened(Hm10Variant.Hm10);
        old.OldWake = true;
        Assert.True(oldCore.Sleep());
        Assert.True(oldCore.Wake());                                   // 3 bytes did not: 1100 did
        Assert.False(old.Asleep);
        Assert.True(old.Now >= 1_000);

        var (cc41, ccCore) = Opened(Hm10Variant.Cc41);
        Assert.False(ccCore.Sleep());
        var (jdy, jdyCore) = Opened(Hm10Variant.Jdy08);
        Assert.False(jdyCore.Sleep());
        Assert.Empty(cc41.Commands);
        Assert.Empty(jdy.Commands);
    }

    [Fact]
    public void Restart_sends_each_kinds_command_and_waits_until_the_module_answers_again()
    {
        foreach (var (kind, command) in new[] { (Hm10Variant.Hm10, "AT+RESET"), (Hm10Variant.Jdy08, "AT+RST"), (Hm10Variant.Cc41, "AT+RESET") })
        {
            var (module, core) = Opened(kind);

            Assert.True(core.Restart());

            Assert.Equal(command, module.Commands[0]);
            Assert.Equal(1, module.Restarts);
            Assert.True(module.Now >= 500);                            // silent while starting
            Assert.Equal("AT", module.Commands[^1]);
            Assert.True(core.Name("Robot"));
        }
    }

    [Fact]
    public void Before_Open_nothing_is_sent_and_the_static_part_reaches_the_board_only_on_a_chip()
    {
        var module = new BleModuleModel(Hm10Variant.Hm10);
        var core = new Hm10Core<ModelPort, ModelPins>(new ModelPort(module), new ModelPins(module));
        Assert.False(core.Name("Robot"));
        Assert.False(core.IsConnected);
        Assert.Equal(Hm10Variant.Auto, core.Variant);
        Assert.Empty(module.Commands);

        // the board's part: no pins, nothing reaches the board until a byte moves
        var ble = new Hm10(port: 1);
        Assert.False(ble.Name("Robot"));
        Assert.False(ble.IsConnected);
        var error = Assert.Throws<PlatformNotSupportedException>(() => ble.ReadByte());
        Assert.StartsWith("ChipSharp.Hardware.Uart.", error.Message);
        Assert.Throws<PlatformNotSupportedException>(() => new Hm10(port: 1, state: 6));
    }

    [Fact]
    public void The_parts_are_serial_ports_and_none_of_their_members_is_named_Set()
    {
        foreach (var type in new[] { typeof(Hm10), typeof(Hc05), typeof(Hc06), typeof(Hm10Core<ModelPort, ModelPins>),
            typeof(Hc05Core<ModelPort, ModelPins>), typeof(Hc06Core<ModelPort, ModelPins>) })
        {
            Assert.True(type.IsValueType);
            Assert.Contains(typeof(ISerialPort), type.GetInterfaces());
            Assert.DoesNotContain(type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
                member => member.Name.StartsWith("Set", StringComparison.Ordinal));
        }
    }

    /// <summary>A model of <paramref name="kind"/> (its STATE pin wired with <paramref name="state"/>) and a core over it.</summary>
    private static (BleModuleModel Module, Hm10Core<ModelPort, ModelPins> Core) Made(Hm10Variant kind, bool state = false)
    {
        var module = new BleModuleModel(kind) { StateWired = state };
        return (module, new Hm10Core<ModelPort, ModelPins>(new ModelPort(module), new ModelPins(module)));
    }

    /// <summary>As <see cref="Made"/>, opened, its commands so far forgotten.</summary>
    private static (BleModuleModel Module, Hm10Core<ModelPort, ModelPins> Core) Opened(Hm10Variant kind)
    {
        var (module, core) = Made(kind);
        Assert.True(core.Open());
        Assert.Equal(kind, core.Variant);
        module.Commands.Clear();
        module.Times.Clear();
        return (module, core);
    }

    /// <summary>The bytes the core gives until it has none.</summary>
    private static string Read(ref Hm10Core<ModelPort, ModelPins> core)
    {
        var text = new StringBuilder();
        for (var c = core.ReadByte(); c >= 0; c = core.ReadByte())
        {
            text.Append((char)c);
        }

        return text.ToString();
    }
}
