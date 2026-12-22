using ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Ov2640 (C1) on .NET, over a camera in the test (<see cref="FakeCamera"/>, an
/// <see cref="ICameraModule"/> whose registers answer as an OV2640's: its product id 0x26 and maker 0x7FA2 in the sensor's
/// bank): Open powers it at a 20 MHz XCLK, finds it, resets it and writes its JPEG settings, the size and the compression
/// (clamped to 4 to 63), then waits for it to settle; a camera that is not an OV2640, or none, or one that stops answering, is
/// refused with its power off again; Capture gives a whole JPEG picture and its length, or false with the reason for each
/// result of the camera's bus, and tells a picture too big for the buffer from a damaged one. And <see cref="JpegFrame"/>,
/// which finds a picture's end in a frame.
/// </summary>
public sealed class Ov2640LogicTests
{
    // registers of the OV2640's two banks (its datasheet, tables 12 and 13), as the driver writes them
    private const byte BankSelect = 0xFF, Bypass = 0x05, Quantization = 0x44, OutWidth = 0x5A, OutHeight = 0x5B, OutHigh = 0x5C;
    private const byte PixelClock = 0xD3, ClockControl = 0x11, Control7 = 0x12;

    [Fact]
    public void Open_powers_the_camera_finds_it_resets_it_and_sets_JPEG_of_the_size_and_compression()
    {
        var camera = new CameraState();
        var ov2640 = new Ov2640Core<FakeCamera>(new FakeCamera(camera), Ov2640Size.Qvga, 12);

        Assert.True(ov2640.Open());

        Assert.Equal(Ov2640Error.None, ov2640.Error);
        Assert.Equal([20_000_000], camera.Opens);
        Assert.Equal(0, camera.Closes);
        Assert.Equal([5, 5, 300], camera.Delays);   // before the first write, after the reset, to settle
        Assert.All(camera.Addresses, address => Assert.Equal(0x30, address));   // the OV2640's SCCB address (60 / 61 as bytes)
        // the sensor's bank, its ids read, then the reset of every register
        Assert.Equal((1, BankSelect, (byte)1), camera.Writes[0]);
        Assert.Equal([(1, (byte)0x0A), (1, (byte)0x1C), (1, (byte)0x1D)], camera.Reads);
        Assert.Equal((1, Control7, (byte)0x80), camera.Writes[1]);
        // 320 x 240 in quarters, the sensor's clock undivided, the DSP's pixel clock divided by 16, out of bypass, Qs 12 last
        Assert.Equal((0, OutWidth, (byte)80), camera.Last(0, OutWidth));
        Assert.Equal((0, OutHeight, (byte)60), camera.Last(0, OutHeight));
        Assert.Equal((0, OutHigh, (byte)0), camera.Last(0, OutHigh));
        Assert.Equal((1, ClockControl, (byte)0), camera.Last(1, ClockControl));
        Assert.Equal((0, PixelClock, (byte)16), camera.Last(0, PixelClock));
        Assert.Equal((0, Bypass, (byte)0), camera.Last(0, Bypass));
        Assert.Equal((0, Quantization, (byte)12), camera.Writes[^1]);
        Assert.True(camera.Writes.Count > 100, $"{camera.Writes.Count} writes");   // Espressif's and OpenMV's tables between
    }

    [Theory]
    [InlineData(Ov2640Size.Qqvga, 4, 40, 30, 4)]
    [InlineData(Ov2640Size.Cif, 63, 100, 74, 63)]
    [InlineData(Ov2640Size.Qvga, 2, 80, 60, 4)]     // below 4: the finest it takes
    [InlineData(Ov2640Size.Qvga, 99, 80, 60, 63)]   // above 63: the coarsest
    public void Each_size_and_compression_is_written_as_the_DSP_takes_it(Ov2640Size size, int compression, byte width, byte height,
        byte qs)
    {
        var camera = new CameraState();

        Assert.True(new Ov2640Core<FakeCamera>(new FakeCamera(camera), size, compression).Open());

        Assert.Equal(width, camera.Last(0, OutWidth).Value);
        Assert.Equal(height, camera.Last(0, OutHeight).Value);
        Assert.Equal(qs, camera.Writes[^1].Value);
    }

    [Fact]
    public void A_camera_that_is_not_an_OV2640_none_or_one_that_stops_answering_is_refused_with_its_power_off()
    {
        var other = new CameraState { ProductId = 0x77 };
        var ov2640 = new Ov2640Core<FakeCamera>(new FakeCamera(other), Ov2640Size.Qvga, 12);
        Assert.False(ov2640.Open());
        Assert.Equal((Ov2640Error.OtherCamera, 1), (ov2640.Error, other.Closes));
        Assert.DoesNotContain(other.Writes, write => write.Register == Control7);   // not reset: it is not an OV2640

        var none = new CameraState { Answers = false };
        var nothing = new Ov2640Core<FakeCamera>(new FakeCamera(none), Ov2640Size.Qvga, 12);
        Assert.False(nothing.Open());
        Assert.Equal((Ov2640Error.NoCamera, 1), (nothing.Error, none.Closes));

        var silentReads = new CameraState { ReadsAnswer = false };
        var unread = new Ov2640Core<FakeCamera>(new FakeCamera(silentReads), Ov2640Size.Qvga, 12);
        Assert.False(unread.Open());
        Assert.Equal(Ov2640Error.NoCamera, unread.Error);
        Assert.Equal(1, silentReads.Closes);

        var stops = new CameraState { FailWrite = 50 };
        var stopped = new Ov2640Core<FakeCamera>(new FakeCamera(stops), Ov2640Size.Qvga, 12);
        Assert.False(stopped.Open());
        Assert.Equal((Ov2640Error.NoCamera, 1, 49), (stopped.Error, stops.Closes, stops.Writes.Count));

        // a module made with default has no pins: nothing to power, nothing to close
        var unwired = new CameraState { HasPins = false };
        var empty = new Ov2640Core<FakeCamera>(new FakeCamera(unwired), Ov2640Size.Qvga, 12);
        Assert.False(empty.Open());
        Assert.Equal((Ov2640Error.NoCamera, 0, 0), (empty.Error, unwired.Closes, unwired.Writes.Count));
        Assert.False(new Ov2640(default).Open());
    }

    [Fact]
    public void Capture_gives_a_whole_JPEG_and_its_length_or_false_with_the_reason()
    {
        var picture = Jpeg(300);
        var camera = new CameraState();
        var ov2640 = new Ov2640Core<FakeCamera>(new FakeCamera(camera), Ov2640Size.Qvga, 12);
        var buffer = new byte[1024];

        Assert.False(ov2640.Capture(buffer, out var before));
        Assert.Equal((Ov2640Error.NotOpen, 0), (ov2640.Error, before));
        Assert.Empty(camera.Captures);

        Assert.True(ov2640.Open());
        // the frame is the picture and what the camera sent after it (its padding): the picture's own length counts
        camera.Frame = [.. picture, 0, 0, 0, 0];
        Assert.True(ov2640.Capture(buffer, out var length, 250));
        Assert.Equal((Ov2640Error.None, picture.Length, 250), (ov2640.Error, length, camera.Captures[^1]));
        Assert.Equal(picture, buffer[..length]);

        foreach (var (result, error) in new (CameraBusResult, Ov2640Error)[]
                 {
                     (CameraBusResult.NoFrame, Ov2640Error.NoFrame), (CameraBusResult.NoData, Ov2640Error.NoData),
                     (CameraBusResult.Overrun, Ov2640Error.Overrun), (CameraBusResult.Controller, Ov2640Error.Bus),
                 })
        {
            camera.Result = result;
            Assert.False(ov2640.Capture(buffer, out var none));
            Assert.Equal((error, 0), (ov2640.Error, none));
        }

        // no JPEG, or one cut short in a frame that came whole: damaged, never given as good
        camera.Result = CameraBusResult.Done;
        camera.Frame = [1, 2, 3, 4];
        Assert.False(ov2640.Capture(buffer, out var damaged));
        Assert.Equal((Ov2640Error.Damaged, 0), (ov2640.Error, damaged));
        camera.Frame = picture[..200];
        Assert.False(ov2640.Capture(buffer, out _));
        Assert.Equal(Ov2640Error.Damaged, ov2640.Error);

        // a frame too big for the buffer: good when the picture ends inside it, too big when it does not
        camera.Result = CameraBusResult.TooBig;
        camera.Frame = [.. picture, .. new byte[2000]];
        Assert.True(ov2640.Capture(buffer, out var whole));
        Assert.Equal(picture.Length, whole);
        var big = Jpeg(3000);
        camera.Frame = big;
        Assert.False(ov2640.Capture(buffer, out var came));
        Assert.Equal((Ov2640Error.TooBig, big.Length), (ov2640.Error, came));

        ov2640.Close();
        Assert.Equal(1, camera.Closes);
        Assert.False(ov2640.Capture(buffer, out _));
        Assert.Equal(Ov2640Error.NotOpen, ov2640.Error);
    }

    [Fact]
    public void A_frame_is_whole_cut_or_damaged_by_its_JPEG_markers()
    {
        var picture = Jpeg(100);
        Assert.Equal(JpegState.Whole, JpegFrame.Check(picture, out var length));
        Assert.Equal(picture.Length, length);
        Assert.Equal(JpegState.Whole, JpegFrame.Check([.. picture, 0xFF, 0xFF, 1, 2], out length));
        Assert.Equal(picture.Length, length);

        Assert.Equal(JpegState.Cut, JpegFrame.Check(picture[..^2], out length));
        Assert.Equal(0, length);
        Assert.Equal(JpegState.Cut, JpegFrame.Check(picture[..10], out _));
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([0xFF, 0xD9], out _));          // no start of image
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([], out _));
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([0xFF, 0xD8, 0x12], out _));    // a segment that starts with no marker
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([0xFF, 0xD8, 0xFF, 0xD9], out _));   // an end where a segment should be
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x01], out _));   // a segment shorter than its size
        // a scan with no frame header before it
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0x11, 0xFF, 0xD9], out _));
        // a marker in the coded picture that is none of the picture's (not a stuffed 0xFF, a restart or the end)
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([.. picture[..^2][..^4], 0xFF, 0xC4, 0xFF, 0xD9], out _));
        // the end right after the scan's header: no picture
        Assert.Equal(JpegState.Damaged, JpegFrame.Check([.. Header(), 0xFF, 0xD9], out _));
    }

    // ---- helpers ----

    /// <summary>The segments of a baseline JPEG up to its scan: SOI, APP0 (JFIF), SOF0 (8 x 8, one component), SOS.</summary>
    private static byte[] Header() =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
        0xFF, 0xC0, 0x00, 0x0B, 8, 0, 8, 0, 8, 1, 1, 0x11, 0,
        0xFF, 0xDA, 0x00, 0x08, 1, 1, 0, 0, 0x3F, 0,
    ];

    /// <summary>A JPEG of <paramref name="size"/> bytes: the header, coded bytes with a stuffed 0xFF and a restart marker, EOI.</summary>
    private static byte[] Jpeg(int size)
    {
        var header = Header();
        var coded = new byte[size - header.Length - 2];
        new Random(size).NextBytes(coded);
        for (var i = 0; i < coded.Length; i++)
        {
            if (coded[i] == 0xFF)
            {
                coded[i] = 0x7F;
            }
        }

        coded[5] = 0xFF;
        coded[6] = 0x00;    // a 0xFF of the picture's own, stuffed
        coded[20] = 0xFF;
        coded[21] = 0xD3;   // a restart marker
        return [.. header, .. coded, 0xFF, 0xD9];
    }

    /// <summary>What the fake camera keeps and how it answers, shared by the copies of <see cref="FakeCamera"/> (a struct).</summary>
    private sealed class CameraState
    {
        private int _bank;

        public bool HasPins { get; init; } = true;

        public bool Answers { get; init; } = true;

        public bool ReadsAnswer { get; init; } = true;

        public int ProductId { get; init; } = 0x26;

        /// <summary>The write (counted from 1) the camera does not take; 0 for none.</summary>
        public int FailWrite { get; init; }

        public CameraBusResult Result { get; set; } = CameraBusResult.Done;

        public byte[] Frame { get; set; } = [];

        public List<int> Opens { get; } = [];

        public int Closes { get; set; }

        public List<int> Delays { get; } = [];

        /// <summary>Every write the camera took: the bank selected then, the register, the value (and the I2C address).</summary>
        public List<(int Bank, byte Register, byte Value)> Writes { get; } = [];

        public List<int> Addresses { get; } = [];

        public List<(int Bank, byte Register)> Reads { get; } = [];

        public List<int> Captures { get; } = [];

        public (int Bank, byte Register, byte Value) Last(int bank, byte register) =>
            Writes.Last(write => write.Bank == bank && write.Register == register);

        public bool Write(int address, byte register, byte value)
        {
            if (!Answers || Writes.Count + 1 == FailWrite)
            {
                return false;
            }

            Addresses.Add(address);
            if (register == BankSelect)
            {
                Writes.Add((value, register, value));
                _bank = value;
                return true;
            }

            Writes.Add((_bank, register, value));
            return true;
        }

        public int Read(int address, byte register)
        {
            if (!ReadsAnswer || address != 0x30)
            {
                return -1;
            }

            Reads.Add((_bank, register));
            return (_bank, register) switch
            {
                (1, 0x0A) => ProductId,
                (1, 0x1C) => 0x7F,
                (1, 0x1D) => 0xA2,
                _ => 0,
            };
        }
    }

    /// <summary>A camera as <see cref="Ov2640Core{TModule}"/> reaches it, every call kept by its <see cref="CameraState"/>.</summary>
    private readonly struct FakeCamera(CameraState state) : ICameraModule
    {
        public bool Open(int frequency)
        {
            state.Opens.Add(frequency);
            return state.HasPins;
        }

        public void Close() => state.Closes++;

        public bool Write(int address, byte register, byte value) => state.Write(address, register, value);

        public int Read(int address, byte register) => state.Read(address, register);

        public CameraBusResult Capture(Span<byte> frame, out int length, int timeoutMilliseconds)
        {
            state.Captures.Add(timeoutMilliseconds);
            length = 0;
            if (state.Result is not (CameraBusResult.Done or CameraBusResult.TooBig))
            {
                return state.Result;
            }

            var copied = Math.Min(frame.Length, state.Frame.Length);
            state.Frame.AsSpan(0, copied).CopyTo(frame);
            length = state.Frame.Length;
            return state.Result;
        }

        public void Delay(int milliseconds) => state.Delays.Add(milliseconds);
    }
}
