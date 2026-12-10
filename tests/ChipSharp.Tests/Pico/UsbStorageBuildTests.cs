using ChipSharp.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Storage on the boards whose console is the chip's own USB port (pico-usb, rp2350-zero-usb; not yet tried on a real
/// board): a program that reads, erases and writes the storage area builds and links through chipsharp build's pipeline
/// (<see cref="ChipSharpBuilder"/>), the storage area's file beside the USB console's, and the build reports the area,
/// the flash after the image in 4 KB sectors, as it does on the boards with UART0's console.
/// </summary>
public sealed class UsbStorageBuildTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void A_program_that_uses_Storage_builds_for_the_Pico_with_the_USB_console()
    {
        var result = Build("pico-usb");

        // the 2 MB flash's end
        Assert.Equal(("flash", 4096UL, 0x1020_0000UL), (result.Storage!.Memory, result.Storage.EraseSize, result.Storage.End));
        Assert.True(File.Exists(result.OutputPath), result.OutputPath);
    }

    [PicoFact]
    public void A_program_that_uses_Storage_builds_for_the_RP2350_Zero_with_the_USB_console()
    {
        var result = Build("rp2350-zero-usb");

        Assert.Equal(("flash", 4096UL), (result.Storage!.Memory, result.Storage.EraseSize));
        Assert.True(result.Storage.Size > 0, result.Storage.Text);
        Assert.True(File.Exists(result.OutputPath), result.OutputPath);
    }

    /// <summary>Builds, as chipsharp build does, the Storage program for <paramref name="board"/>: the build's result.</summary>
    private BuildResult Build(string board)
    {
        var dll = Path.Combine(_scratch, "UsbStorage.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using System;
            using ChipSharp.Hardware;

            Span<byte> data = stackalloc byte[4];
            if (Storage.Read(0, data) && data[0] == 0xFF)
            {
                Storage.Erase(0, Storage.EraseSize);
                data[0] = 42;
                Storage.Write(0, data);
            }

            Console.WriteLine(Storage.Size);
            """], [PicoBuild.HardwareAssembly], "UsbStorage"));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board, TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, board), UseCache = false,
        });
    }
}
