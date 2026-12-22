// Ported to C# from tools/rp2040-sim/devices/buses.mjs (ChipSharp's own): the simulated devices on an RP2 chip's I2C
// and SPI buses, through its controllers' own hooks (RPI2C's onStart, onConnect, onWriteByte, onReadByte and onStop;
// RPSPI's onTransmit). The devices, and what an I2C bus prints, are chipsim's shared layer's (Devices/DeviceCatalog.cs,
// I2cBus.cs, SpiBus.cs: catalog.mjs in C#); the options are parsed by the runner (Rp2040Run's ParseBusOption, buses.mjs's
// parseBusOption). tools/rp2350-sim/run.mjs's attachBuses is the same, and so is this for the RP2350's model, but that its
// attachSpi hands the devices no clock (devices: false).

using System.Globalization;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// devices/buses.mjs's attachBuses in C#: the devices the options name on an <see cref="Rp2Chip"/>'s buses, each bus
/// answered by its devices, I2C0 then SPI0, then I2C1 then SPI1, as buses.mjs makes and wires them.
/// </summary>
public static class Rp2Buses
{
    /// <summary>
    /// Puts <paramref name="devices"/> on <paramref name="chip"/>'s buses (an ADS1115's inputs from
    /// <paramref name="analog"/>); returns what to call when the run ends: the devices print what they have not printed
    /// yet (an LCD that has not settled), a flash writes its file (buses.mjs's finish, each bus's devices in turn). With
    /// <paramref name="spiClockToDevices"/> false, an SPI device is given no clock (tools/rp2350-sim/run.mjs's attachSpi
    /// calls device.transfer(value, mode)): 0, which the devices take as that, as they take JavaScript's undefined; the
    /// settings line still says the clock.
    /// </summary>
    public static Action Attach(Rp2Chip chip, IReadOnlyList<BusDevice> devices, IReadOnlyList<DeviceAnalogInput> analog,
        bool spiClockToDevices = true)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(analog);
        var model = chip.Model;
        for (var bus = 0; bus < chip.I2cBuses.Count; bus++)
        {
            // makeI2cDevices, then attachI2c
            DeviceCatalog.Attach(chip, [.. devices.Where(device => device.Kind == "i2c" && device.Bus == bus)], [], analog, chip.Pin);
            AttachI2c(model, model.I2c[bus], chip.I2cBuses[bus]);

            // makeSpiDevices (a latch or chip select watched through the chip's pin changes: WatchLatch), then attachSpi
            if (bus < chip.SpiBuses.Count)
            {
                DeviceCatalog.Attach(chip, [.. devices.Where(device => device.Kind == "spi" && device.Bus == bus)], [], [], chip.Pin);
                AttachSpi(model, model.Spi[bus], chip.SpiBuses[bus], spiClockToDevices);
            }
        }

        return () =>
        {
            for (var bus = 0; bus < chip.I2cBuses.Count; bus++)
            {
                chip.I2cBuses[bus].Finish();
                if (bus < chip.SpiBuses.Count)
                {
                    chip.SpiBuses[bus].Finish();
                }
            }
        };
    }

    // Answers I2C<bus>'s transfers with the devices at their addresses, and prints each transfer.
    private static void AttachI2c(IRp2Model model, IRp2I2c controller, I2cBus i2c)
    {
        controller.OnStart = _ =>
        {
            i2c.Start();
            controller.CompleteStart();
        };

        controller.OnConnect = (target, mode) =>
        {
            var hertz = JsText.Round(model.ClkSys / (controller.SclHighPeriod + controller.SclLowPeriod));
            var answered = i2c.Connect(target, mode == I2CMode.Read, (int)hertz);
            if (answered is { } ack)
            {
                controller.CompleteConnect(ack);
            }
        };

        controller.OnWriteByte = value => controller.CompleteWrite(i2c.Write(unchecked((byte)value)));
        controller.OnReadByte = _ => controller.CompleteRead(i2c.Read());
        controller.OnStop = () =>
        {
            i2c.Stop();
            controller.CompleteStop();
        };
    }

    // Hands each byte SPI<bus> sends to its devices, and the byte the device selected sends back to the controller.
    private static void AttachSpi(IRp2Model model, IRp2Spi controller, SpiBus spi, bool clockToDevices)
    {
        string? settings = null;
        controller.OnTransmit = value =>
        {
            // SSPCR0: SPO, the clock's level when idle (bit 6), and SPH, the edge data is read on (bit 7); SCR, the divisor
            // less 1 (bits 15-8), after the prescale CPSDVSR
            var mode = ((controller.Control0 & 0x40) != 0 ? 2 : 0) + ((controller.Control0 & 0x80) != 0 ? 1 : 0);
            var divisor = controller.ClockDivisor * (1 + ((controller.Control0 >> 8) & 0xff));
            var hertz = divisor == 0 ? 0 : JsText.Round(model.ClkPeri / divisor);

            // the settings line and each device whose chip select is low (or that has none): SpiBus.Transfer, as
            // attachSpi's loop (a frame of more than 8 bits reaches the devices as its low byte: theirs take bytes)
            if (clockToDevices)
            {
                controller.CompleteTransmit(spi.Transfer(unchecked((byte)value), mode, (int)hertz));
                return;
            }

            // (rp2350-sim's: the same, but each device's transfer(value, mode) without the clock)
            var now = $"mode {mode.ToString(CultureInfo.InvariantCulture)}, {JsText.Number(hertz)} Hz";
            if (now != settings)
            {
                spi.Report(now);
                settings = now;
            }

            byte answer = 0;
            foreach (var (device, select) in spi.Devices)
            {
                if (select is not { } pin || pin.Port.Chip.DrivenLow(pin.Port, pin.Bit))
                {
                    answer = device.Transfer(unchecked((byte)value), mode, 0) ?? answer;
                }
            }

            controller.CompleteTransmit(answer);
        };
    }
}
