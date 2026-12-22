// ChipSharp runtime for Windows x64 programs: the Wi-Fi access point of the PC's stand-in (ChipSharp.Hardware's
// WifiAccessPoint, the target's "wifiAccessPoint" capability). A PC makes no network of its own for a program: nothing
// is on the air, and no Windows setting changes (docs/hardware/wifi-access-point.md, "On the PC").
//
// Freestanding: no headers, no C runtime, and no Windows function: a program that calls only this imports nothing more.
//
//   ChipSharp_Runtime_AccessPointStart     WifiAccessPoint.Start: 1 at once. The name, the password, the channel and the
//                                          stations are not used: ChipSharp.Library checked them, as on a chip
//   ChipSharp_Runtime_AccessPointStop      WifiAccessPoint.Stop: not started from then on
//   ChipSharp_Runtime_AccessPointStarted   WifiAccessPoint.IsStarted: 1 from a Start until Stop
//   ChipSharp_Runtime_AccessPointAddress   WifiAccessPoint.Address: 127.0.0.1 while started, where the program's own
//                                          servers are on the PC (chipsharp_net_windows.c); else 0
//   ChipSharp_Runtime_AccessPointStations  WifiAccessPoint.Stations: 0, as nobody can join it
//
// The station (chipsharp_wifi.c: the PC's own connection) and the access point know nothing of each other here: each
// starts, stops and says its address whatever the other does, as they run side by side on a chip.

// 127.0.0.1, the first byte in the highest 8 bits.
#define LOOPBACK 0x7F000001u

static int started;

int ChipSharp_Runtime_AccessPointStart(const unsigned char *name, int name_count, const unsigned char *password,
                                       int password_count, int channel, int max_stations)
{
    (void)name;
    (void)name_count;
    (void)password;
    (void)password_count;
    (void)channel;
    (void)max_stations;
    started = 1;
    return 1;
}

void ChipSharp_Runtime_AccessPointStop(void)
{
    started = 0;
}

int ChipSharp_Runtime_AccessPointStarted(void)
{
    return started;
}

unsigned int ChipSharp_Runtime_AccessPointAddress(void)
{
    return started ? LOOPBACK : 0;
}

int ChipSharp_Runtime_AccessPointStations(void)
{
    return 0;
}
