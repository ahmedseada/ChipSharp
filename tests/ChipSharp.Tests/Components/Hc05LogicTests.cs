using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Hc05 on .NET: its logic, Hc05Core, against a model of an HC-05 (<see cref="Hc05Model"/>) on a
/// clock made of the driver's waits. Open raises KEY, waits for the module's OK (past an ERROR:(0)), keeps it a slave
/// and lowers KEY; without KEY it sends nothing; the name, the password (in quotes for firmware 3.0), the speed and a
/// restart, the address with its leading zeros left out; a silent module; the STATE pin; the commands refused while a
/// phone is connected; the data both ways in data mode.
/// </summary>
public sealed class Hc05LogicTests
{
    [Fact]
    public void Open_raises_KEY_waits_for_OK_checks_the_role_and_lowers_KEY()
    {
        var (module, core) = Made();

        Assert.True(core.Open());

        Assert.Equal(["AT", "AT+ROLE?"], module.Commands);
        Assert.Equal([false, true, false], module.Keys);             // data mode, command mode, data mode
        Assert.False(module.Key);
        Assert.Empty(module.Dropped);                                  // nothing went in data mode
    }

    [Fact]
    public void A_module_set_master_is_made_a_slave_again()
    {
        var (module, core) = Made();
        module.Role = 1;

        Assert.True(core.Open());

        Assert.Equal(["AT", "AT+ROLE?", "AT+ROLE=0"], module.Commands);
        Assert.Equal(0, module.Role);
    }

    [Fact]
    public void An_ERROR_to_the_first_AT_is_passed_over_and_AT_is_sent_again()
    {
        var (module, core) = Made();
        module.FirstError = true;

        Assert.True(core.Open());

        Assert.Equal(["AT", "AT", "AT+ROLE?"], module.Commands);
    }

    [Fact]
    public void Without_KEY_Open_says_true_and_sends_nothing_and_the_commands_say_false()
    {
        var (module, core) = Made();
        module.KeyWired = false;

        Assert.True(core.Open());
        Assert.False(core.Name("Robot"));
        Assert.False(core.Password("1234"));
        Assert.False(core.Baud(9600));
        Assert.False(core.Address(stackalloc byte[6]));
        Assert.False(core.Restart());

        Assert.Empty(module.Commands);
        Assert.Empty(module.Dropped);
        Assert.Equal(0, module.Now);
    }

    [Fact]
    public void A_silent_module_is_not_open_after_the_timeout_and_KEY_is_low_again()
    {
        var (module, core) = Made();
        module.QuietUntil = int.MaxValue;

        Assert.False(core.Open(timeoutMilliseconds: 1_000));

        Assert.InRange(module.Now, 1_000, 1_400);
        Assert.False(module.Key);
        var sent = module.Commands.Count;
        Assert.False(core.Name("Robot"));
        Assert.Equal(sent, module.Commands.Count);
        Assert.False(core.Open(timeoutMilliseconds: 0));
    }

    [Fact]
    public void Name_Password_and_Restart_each_in_command_mode_then_data_mode()
    {
        var (module, core) = Opened();

        Assert.True(core.Name("ChipSharp Robot"));
        Assert.True(core.Password("4321"));
        Assert.True(core.Restart());

        Assert.Equal(["AT", "AT+NAME=ChipSharp Robot", "AT", "AT+PSWD=4321", "AT", "AT+RESET"], module.Commands);
        Assert.Equal("ChipSharp Robot", module.Name);
        Assert.Equal("4321", module.Password);
        Assert.Equal(1, module.Restarts);
        Assert.Equal([true, false, true, false, true, false], module.Keys);
    }

    [Fact]
    public void Firmware_30_gets_the_password_in_quotes_when_the_plain_form_fails()
    {
        var (module, core) = Opened();
        module.Quotes = true;

        Assert.True(core.Password("0042"));

        Assert.Equal(["AT", "AT+PSWD=0042", "AT+PSWD=\"0042\""], module.Commands);
        Assert.Equal("0042", module.Password);
    }

    [Fact]
    public void Names_and_passwords_the_module_does_not_take_say_false_and_send_nothing()
    {
        var (module, core) = Opened();

        Assert.False(core.Name(new string('n', 21)));
        Assert.False(core.Name(""));
        Assert.False(core.Name(null!));
        Assert.False(core.Name("Gerät"));
        Assert.False(core.Password("123"));
        Assert.False(core.Password("12345"));
        Assert.False(core.Password("12a4"));
        Assert.False(core.Password(null!));
        Assert.False(core.Baud(14400));
        Assert.False(core.Baud(2400));

        Assert.Empty(module.Commands);
        Assert.Empty(module.Keys);
        Assert.True(core.Name(new string('n', 20)));
    }

    [Fact]
    public void Baud_sets_the_UART_starts_the_module_again_with_KEY_low_and_wants_Open_again()
    {
        var (module, core) = Opened();

        Assert.True(core.Baud(115200));

        Assert.Equal(["AT", "AT+UART=115200,0,0", "AT+RESET"], module.Commands);
        Assert.Equal(115200, module.Baud);
        Assert.Equal(1, module.Restarts);
        Assert.False(module.Key);
        Assert.False(core.Name("Robot"));
        Assert.True(core.Open());
        Assert.True(core.Name("Robot"));
    }

    [Fact]
    public void Address_reads_NAP_UAP_LAP_into_six_bytes_with_the_leading_zeros_put_back()
    {
        var (module, core) = Opened();
        Span<byte> address = stackalloc byte[6];

        Assert.True(core.Address(address));
        Assert.Equal(["AT", "AT+ADDR?"], module.Commands);
        Assert.Equal([0x98, 0xD3, 0x31, 0xFD, 0x12, 0x34], address.ToArray());

        module.Address = "14:3:5a4b";
        Assert.True(core.Address(address));
        Assert.Equal([0x00, 0x14, 0x03, 0x00, 0x5A, 0x4B], address.ToArray());

        module.Address = "nothing";
        Assert.False(core.Address(address));
        Assert.False(core.Address(stackalloc byte[4]));
    }

    [Fact]
    public void A_command_that_fails_says_false_and_KEY_is_low_again()
    {
        var (module, core) = Opened();
        module.Override = command => command.StartsWith("AT+NAME", StringComparison.Ordinal) ? "FAIL\r\n" : null;

        Assert.False(core.Name("Robot"));
        Assert.False(module.Key);

        module.Override = command => command.StartsWith("AT+NAME", StringComparison.Ordinal) ? "" : null;
        var started = module.Now;
        Assert.False(core.Name("Robot"));
        Assert.InRange(module.Now - started, 1_000, 1_100);
        Assert.False(module.Key);
    }

    [Fact]
    public void IsConnected_reads_the_STATE_pin_and_the_commands_wait_for_no_phone()
    {
        var (module, core) = Opened();
        Assert.False(core.IsConnected);

        module.Connected = true;
        Assert.True(core.IsConnected);
        Assert.False(core.Name("Robot"));
        Assert.False(core.Restart());
        Assert.Empty(module.Commands);
        Assert.Empty(module.Keys);                                     // KEY never went high

        var (unwired, unwiredCore) = Made();
        unwired.StateWired = false;
        unwired.Connected = true;
        Assert.False(unwiredCore.IsConnected);
    }

    [Fact]
    public void In_data_mode_the_bytes_go_both_ways_and_with_no_phone_the_module_drops_them()
    {
        var (module, core) = Opened();

        core.WriteByte((byte)'x');
        Assert.Equal("x", Encoding.ASCII.GetString([.. module.Dropped]));

        module.Connected = true;
        foreach (var b in "AT+NAME=no\r\n"u8)
        {
            core.WriteByte(b);                                         // data, not a command, with KEY low
        }

        module.Say("from the phone");
        var text = new StringBuilder();
        for (var c = core.ReadByte(); c >= 0; c = core.ReadByte())
        {
            text.Append((char)c);
        }

        Assert.Equal("AT+NAME=no\r\n", Encoding.ASCII.GetString([.. module.ToPhone]));
        Assert.Equal("from the phone", text.ToString());
        Assert.Empty(module.Commands);
        Assert.Equal("HC-05", module.Name);
    }

    [Fact]
    public void Before_Open_nothing_is_sent_and_the_static_part_reaches_the_board_only_on_a_chip()
    {
        var (module, core) = Made();
        Assert.False(core.Name("Robot"));
        Assert.False(core.Password("1234"));
        Assert.Empty(module.Commands);
        Assert.Empty(module.Keys);

        var bt = new Hc05(port: 1);
        Assert.False(bt.Name("Robot"));
        Assert.False(bt.IsConnected);
        Assert.Throws<PlatformNotSupportedException>(() => bt.WriteByte(1));
        Assert.Throws<PlatformNotSupportedException>(() => new Hc05(port: 1, key: 7));
    }

    private static (Hc05Model Module, Hc05Core<ModelPort, ModelPins> Core) Made()
    {
        var module = new Hc05Model { StateWired = true };
        return (module, new Hc05Core<ModelPort, ModelPins>(new ModelPort(module), new ModelPins(module)));
    }

    private static (Hc05Model Module, Hc05Core<ModelPort, ModelPins> Core) Opened()
    {
        var (module, core) = Made();
        Assert.True(core.Open());
        module.Commands.Clear();
        module.Keys.Clear();
        return (module, core);
    }
}
