using System.IO.Ports;

namespace ChipSharp.Flasher.Shared;

/// <summary>
/// The 1200-baud touch, as PlatformIO's and the Arduino IDE's: the port opened at 1200 baud with DTR on, DTR off, and
/// closed, so that the board sees the line coding 1200 and DTR fall, which a USB console's program answers with a
/// reset into its boot loader: the ATmega32U4's Caterina (atmega32u4_usb.c, Arduino's CDC.cpp), the RP2040's and the
/// RP2350's BOOTSEL drive (chipsharp_usb_cdc.c). Shared by the flashers that do it: avrdude's (CaterinaPorts) and
/// uf2-copy's (Uf2Touch).
/// </summary>
public static class SerialTouch
{
    /// <summary>The touch of <paramref name="port"/>: true when the port opened.</summary>
    public static bool Touch1200(string port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        try
        {
            using var serial = new SerialPort(port, 1200) { DtrEnable = true };
            serial.Open();
            serial.DtrEnable = false;
            try
            {
                serial.Close();
            }
            catch (IOException)
            {
                // the board may reset (and its port go) before the port is closed
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidOperationException)
        {
            return false;
        }
    }
}
