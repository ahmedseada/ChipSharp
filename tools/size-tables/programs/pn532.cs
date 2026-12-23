// page: docs/components/radio-parts.md
// counts: image
// rows: Id Ndef over I2cCalls: pico uno esp32s3-devkitc nrf52840-supermini
// rows: IdOverSpi over SpiCalls: pico uno esp32s3-devkitc nrf52840-supermini
// held: Id pico: | `Pn532`, the id ... | #
// held: Id uno: | `Pn532`, the id ... | ... | #
//
// The PN532: a card's id over I2C and over SPI, and what an NDEF tag says, printed.

#if Id || Ndef || I2cCalls
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#else
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#endif
#if I2cCalls
Span<byte> bytes = stackalloc byte[2];
bytes[0] = 1;
I2c.Write(Board.I2cBus, 64, bytes);
I2c.WriteRead(Board.I2cBus, 64, bytes[..1], bytes);
I2c.Read(Board.I2cBus, 64, bytes);
Timing.DelayMilliseconds(1);
Console.WriteLine(bytes[0]);
#elif SpiCalls
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Spi.WriteByte(Board.SpiBus, 1);
Timing.DelayMilliseconds(1);
Console.WriteLine(Spi.ReadByte(Board.SpiBus));
#elif Id
var reader = new Pn532(Board.I2cBus);
Bytes16 uid = default;
Console.WriteLine(reader.Open() && reader.ReadUid(uid, out var length) ? length + uid[0] : -1);
#elif IdOverSpi
var reader = new Pn532Spi(Board.SpiBus, Board.Cs);
Bytes16 uid = default;
Console.WriteLine(reader.Open() && reader.ReadUid(uid, out var length) ? length + uid[0] : -1);
#elif Ndef
var reader = new Pn532(Board.I2cBus);
Bytes16 uid = default;
Bytes128 message = default;
if (reader.Open() && reader.ReadUid(uid, out var length) && reader.ReadNdef(message, out var size))
{
    var at = 0;
    ReadOnlySpan<byte> bytes = message;
    while (Ndef.Next(bytes[..size], ref at, out var record))
    {
        if (record.Kind == NdefKind.Uri) Console.Write(Ndef.UriPrefix(record.UriCode) ?? "?");
        for (var i = 0; i < record.Length; i++) Console.Write((char)message[record.Start + i]);
        Console.WriteLine();
    }
}
#endif
