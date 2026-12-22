// Takes a JPEG picture with the AI-Thinker ESP32-CAM's own camera, an OV2640, every five seconds, and prints how big it is
// and its first and last bytes on the console (115200 baud):
//
//   The camera is ready: pictures of 320 x 240
//   Picture 1: 8214 bytes. It starts 255 216 255 224 0 16 74 70 73 70 and ends 255 217: a JPEG
//
// Every JPEG file starts with 255 216 and ends with 255 217; 74 70 73 70 are the letters JFIF. The picture is in the
// board's PSRAM, where its heap is, and a program can do with it what it likes: put it on a card, or send it over a serial
// port. Nothing to wire: the camera is on the board's connector.
//
// Not yet tried on a real board. The camera's clock comes from the chip's PLL: run esp32cam-i2s-probe first, which checks
// that it starts (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32CamSnapshot.dll -t esp32-cam
// Flash:     chipsharp flash bin\Release\net10.0\Esp32CamSnapshot.dll -t esp32-cam (see README.md)

using ChipSharp.Components;
using ChipSharp.Hardware;

const int LargestPicture = 32_768;   // the most the chip takes in one frame

var camera = new Ov2640(CameraModule.Esp32Cam, Ov2640Size.Qvga);
var picture = Buffer(LargestPicture);
while (!camera.Open())
{
    Console.WriteLine($"No picture: {Reason(camera.Error)}");
    Timing.DelayMilliseconds(5000);
}

Console.WriteLine("The camera is ready: pictures of 320 x 240");
for (var number = 1; ; number++)
{
    if (Take(ref camera, picture, out var length))
    {
        Console.Write($"Picture {number}: {length} bytes. It starts");
        Print(picture.AsSpan(0, 10));
        Console.Write(" and ends");
        Print(picture.AsSpan(length - 2, 2));
        Console.WriteLine(": a JPEG");
    }
    else
    {
        Console.WriteLine($"Picture {number}: none. {Reason(camera.Error)}");
    }

    Timing.DelayMilliseconds(5000);
}

// An array on the heap. One of a fixed size made and used in one method, new byte[32_768] in the lines above, would be on
// the stack instead, which has 16 KB here.
static byte[] Buffer(int size) => new byte[size];

// Takes a picture; one that came damaged is taken again, twice at most.
static bool Take(ref Ov2640 camera, Span<byte> picture, out int length)
{
    for (var again = 0; ; again++)
    {
        if (camera.Capture(picture, out length))
        {
            return true;
        }

        if (camera.Error != Ov2640Error.Damaged || again == 2)
        {
            return false;
        }
    }
}

// The bytes as the numbers they are, 0 to 255.
static void Print(ReadOnlySpan<byte> bytes)
{
    foreach (var value in bytes)
    {
        Console.Write(' ');
        Console.Write(value);
    }
}

static string Reason(Ov2640Error error) => error switch
{
    Ov2640Error.NoCamera => "no camera answers. Is its ribbon all the way in the connector, and the latch closed?",
    Ov2640Error.OtherCamera => "a camera answers, but it is not an OV2640",
    Ov2640Error.NoFrame => "the camera answers, but sends no pictures",
    Ov2640Error.NoData => "the camera's pictures are empty",
    Ov2640Error.TooBig => "the picture is too big: more compression, or a smaller size",
    Ov2640Error.Damaged => "three pictures in a row came damaged",
    Ov2640Error.Overrun => "the camera sent faster than the chip could store",
    _ => "the chip's camera bus failed",
};
