// Each board's pins for the programs of tools/size-tables: every one free on its board, as chipsharp check has it. A
// program uses few of them, so one pin can have two names here. The boards are those of the tables in docs/components.

/// <summary>The pins of the board a program is measured on.</summary>
static class Board
{
#if PICO
    public const int I2cBus = 1, Sda = 26, Scl = 27;
    public const int SpiBus = 0, Sck = 18, Mosi = 19, Miso = 16, Cs = 17, Dc = 20, Reset = 21, Busy = 22;
    public const int Port = 1, Tx = 4, Rx = 5, DriverEnable = 6, Pwm = 15, Led = 25;
    public const int A = 2, B = 3, C = 4, D = 5, E = 6, F = 7, G = 8, H = 9;
#elif UNO
    public const int I2cBus = 0, Sda = 18, Scl = 19;
    public const int SpiBus = 0, Sck = 13, Mosi = 11, Miso = 12, Cs = 10, Dc = 9, Reset = 8, Busy = 2;
    public const int Port = 0, Tx = 1, Rx = 0, DriverEnable = 2, Pwm = 9, Led = 15;
    public const int A = 2, B = 3, C = 4, D = 5, E = 6, F = 7, G = 8, H = 14;
#elif CH32V003_EVT
    public const int I2cBus = 0, Sda = 17, Scl = 18;
    public const int SpiBus = 0, Sck = 21, Mosi = 22, Miso = 23, Cs = 20, Dc = 19, Reset = 16, Busy = 26;
    public const int Port = 0, Tx = 29, Rx = 30, DriverEnable = 24, Pwm = 26, Led = 28;
    public const int A = 16, B = 17, C = 18, D = 19, E = 24, F = 27, G = 28, H = 20;
#elif ESP32C5_DEVKITC
    public const int I2cBus = 0, Sda = 4, Scl = 5;
    public const int SpiBus = 0, Sck = 6, Mosi = 8, Miso = 9, Cs = 10, Dc = 4, Reset = 5, Busy = 0;
    public const int Port = 0, Tx = 11, Rx = 12, DriverEnable = 2, Pwm = 7, Led = 26;
    public const int A = 0, B = 1, C = 2, D = 3, E = 4, F = 5, G = 23, H = 24;
#elif ESP32_DEVKITC
    public const int I2cBus = 0, Sda = 21, Scl = 22;
    public const int SpiBus = 1, Sck = 18, Mosi = 23, Miso = 19, Cs = 5, Dc = 16, Reset = 17, Busy = 26;
    public const int Port = 2, Tx = 17, Rx = 16, DriverEnable = 4, Pwm = 32, Led = 33;
    public const int A = 4, B = 13, C = 14, D = 21, E = 22, F = 25, G = 26, H = 27;
#elif ESP32S3_DEVKITC
    public const int I2cBus = 0, Sda = 8, Scl = 9;
    public const int SpiBus = 0, Sck = 12, Mosi = 11, Miso = 13, Cs = 10, Dc = 14, Reset = 15, Busy = 4;
    public const int Port = 1, Tx = 17, Rx = 18, DriverEnable = 4, Pwm = 14, Led = 16;
    public const int A = 1, B = 2, C = 4, D = 5, E = 6, F = 7, G = 8, H = 9;
#elif NRF52840_SUPERMINI
    public const int I2cBus = 0, Sda = 17, Scl = 20;
    public const int SpiBus = 0, Sck = 45, Mosi = 47, Miso = 43, Cs = 17, Dc = 20, Reset = 22, Busy = 24;
    public const int Port = 0, Tx = 6, Rx = 8, DriverEnable = 17, Pwm = 9, Led = 15;
    public const int A = 17, B = 20, C = 22, D = 24, E = 9, F = 10, G = 31, H = 29;
#elif STM8S103_BOARD
    public const int I2cBus = 0, Sda = 13, Scl = 12;
    public const int SpiBus = 0, Sck = 21, Mosi = 22, Miso = 23, Cs = 20, Dc = 3, Reset = 2, Busy = 1;
    public const int Port = 0, Tx = 29, Rx = 30, DriverEnable = 19, Pwm = 27, Led = 28;
    public const int A = 1, B = 2, C = 12, D = 13, E = 19, F = 26, G = 20, H = 21;
#endif
}
