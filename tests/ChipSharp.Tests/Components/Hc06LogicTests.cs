using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Hc06 on .NET: its logic, Hc06Core, against models of an HC-06 with the old firmware
/// (<see cref="LinvorModel"/>: commands ended by a pause of a second) and with firmware 3 (<see cref="Hc05Model"/> with no
/// KEY), on a clock made of the driver's waits. Open finds each; the name, the password and the speed in each one's
/// commands, a second between the starts of two of the old firmware's; the address (firmware 3 only); a silent module;
/// the STATE pin, steady or blinking with the LED; the commands refused while a phone is connected; the data both ways.
/// </summary>
public sealed class Hc06LogicTests
{
    [Fact]
    public void Open_finds_the_old_firmware_by_its_OK_after_the_pause()
    {
        var (module, core) = Made();

        Assert.True(core.Open());

        Assert.Equal(Hc06Variant.Linvor, core.Variant);
        Assert.Equal(["AT"], module.Commands);
        Assert.InRange(module.Now, 1_000, 1_100);                     // the module answered once the pause had ended the AT
    }

    [Fact]
    public void Name_Password_and_Baud_in_the_old_firmwares_commands_a_second_apart()
    {
        var (module, core) = Made();
        Assert.True(core.Open());

        Assert.True(core.Name("ChipSharp"));
        Assert.True(core.Password("4321"));
        Assert.True(core.Baud(115200));

        Assert.Equal(["AT", "AT+NAMEChipSharp", "AT+PIN4321", "AT+BAUD8"], module.Commands);
        Assert.Equal("ChipSharp", module.Name);
        Assert.Equal("4321", module.Password);
        Assert.Equal(115200, module.Baud);
        Assert.All(module.Times.Zip(module.Times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 1_000));

        // the new speed at once: Open again before the next command
        Assert.False(core.Name("Robot"));
        Assert.True(core.Open());
        Assert.True(core.Baud(1382400));
        Assert.Equal("AT+BAUDC", module.Commands[^1]);
    }

    [Fact]
    public void The_old_firmware_has_no_address_and_takes_no_other_speed_or_name()
    {
        var (module, core) = Made();
        Assert.True(core.Open());
        module.Commands.Clear();

        Assert.False(core.Address(stackalloc byte[6]));
        Assert.False(core.Baud(14400));
        Assert.False(core.Name(new string('n', 21)));
        Assert.False(core.Password("1"));
        Assert.Empty(module.Commands);

        module.Override = command => command.StartsWith("AT+BAUD", StringComparison.Ordinal) ? "OK1200" : null;
        Assert.False(core.Baud(9600));                                 // OK, but another speed
    }

    [Fact]
    public void Open_finds_firmware_3_by_AT_and_CR_LF_and_gives_it_the_HC05s_commands()
    {
        var module = new Hc05Model(hc06: true) { StateWired = true };
        var core = new Hc06Core<ModelPort, ModelPins>(new ModelPort(module), new ModelPins(module));

        Assert.True(core.Open());
        Assert.Equal(Hc06Variant.Version3, core.Variant);
        Assert.Equal(["AT", "AT"], module.Commands);                  // the bare AT with CR LF after it; then its core's AT
        module.Commands.Clear();

        module.Quotes = true;
        Assert.True(core.Name("ChipSharp"));
        Assert.True(core.Password("4321"));
        Span<byte> address = stackalloc byte[6];
        Assert.True(core.Address(address));
        Assert.Equal([0x98, 0xD3, 0x31, 0xFD, 0x12, 0x34], address.ToArray());
        Assert.True(core.Baud(38400));

        Assert.Equal(["AT", "AT+NAME=ChipSharp", "AT", "AT+PSWD=4321", "AT+PSWD=\"4321\"", "AT", "AT+ADDR?", "AT",
            "AT+UART=38400,0,0", "AT+RESET"], module.Commands);
        Assert.Equal(38400, module.Baud);
        Assert.Empty(module.Keys);                                     // no KEY
        Assert.False(core.Name("Robot"));
    }

    [Fact]
    public void Open_told_the_firmware_tries_only_its_form()
    {
        var (module, core) = Made();
        Assert.False(core.Open(Hc06Variant.Version3, timeoutMilliseconds: 1_000));
        Assert.DoesNotContain("AT", module.Commands);                 // AT with CR LF: a command of one burst the old one ignores
        Assert.True(core.Open(Hc06Variant.Linvor));

        var three = new Hc05Model(hc06: true);
        var threeCore = new Hc06Core<ModelPort, ModelPins>(new ModelPort(three), new ModelPins(three));
        Assert.False(threeCore.Open(Hc06Variant.Linvor, timeoutMilliseconds: 1_000));
        Assert.Empty(three.Commands);                                  // a bare AT is no line
        Assert.False(threeCore.Open((Hc06Variant)5));
        Assert.False(threeCore.Open(timeoutMilliseconds: 0));
    }

    [Fact]
    public void A_silent_module_is_not_open_after_the_timeout_and_then_nothing_is_sent()
    {
        var (module, core) = Made();
        module.QuietUntil = int.MaxValue;

        Assert.False(core.Open(timeoutMilliseconds: 3_000));

        Assert.InRange(module.Now, 3_000, 5_000);
        Assert.Equal(Hc06Variant.Auto, core.Variant);
        var sent = module.Commands.Count;
        Assert.False(core.Name("Robot"));
        Assert.False(core.Baud(9600));
        Assert.Equal(sent, module.Commands.Count);
    }

    [Fact]
    public void IsConnected_wants_the_STATE_pin_high_for_120_ms_not_the_LEDs_square_wave()
    {
        var (module, core) = Made();
        Assert.False(core.IsConnected);                                // not wired

        module.StateWired = true;
        for (var i = 0; i < 20; i++)
        {
            Assert.False(core.IsConnected);                            // 51 ms high, 51 ms low: never 120 high
            module.Wait(7);
        }

        module.Connected = true;
        var before = module.Now;
        Assert.True(core.IsConnected);
        Assert.InRange(module.Now - before, 120, 121);                 // it read the pin that long
    }

    [Fact]
    public void While_a_phone_is_connected_the_commands_are_refused_and_the_bytes_go_both_ways()
    {
        var (module, core) = Made();
        module.StateWired = true;
        Assert.True(core.Open());
        module.Commands.Clear();
        module.Connected = true;

        Assert.False(core.Name("Robot"));
        Assert.False(core.Password("1234"));
        Assert.False(core.Baud(9600));
        Assert.Empty(module.ToPhone);                                  // no command went to the phone

        foreach (var b in "hi\n"u8)
        {
            core.WriteByte(b);
        }

        module.Say("yo");
        var text = new StringBuilder();
        for (var c = core.ReadByte(); c >= 0; c = core.ReadByte())
        {
            text.Append((char)c);
        }

        Assert.Equal("hi\n", Encoding.ASCII.GetString([.. module.ToPhone]));
        Assert.Equal("yo", text.ToString());
        Assert.Empty(module.Commands);
    }

    [Fact]
    public void Before_Open_nothing_is_sent_and_the_static_part_reaches_the_board_only_on_a_chip()
    {
        var (module, core) = Made();
        Assert.False(core.Name("Robot"));
        Assert.Equal(Hc06Variant.Auto, core.Variant);
        Assert.Empty(module.Commands);

        var bt = new Hc06(port: 1);
        Assert.False(bt.Name("Robot"));
        Assert.False(bt.IsConnected);
        Assert.Throws<PlatformNotSupportedException>(() => bt.ReadByte());
        Assert.Throws<PlatformNotSupportedException>(() => new Hc06(port: 1, state: 6));
    }

    private static (LinvorModel Module, Hc06Core<ModelPort, ModelPins> Core) Made()
    {
        var module = new LinvorModel();
        return (module, new Hc06Core<ModelPort, ModelPins>(new ModelPort(module), new ModelPins(module)));
    }
}
