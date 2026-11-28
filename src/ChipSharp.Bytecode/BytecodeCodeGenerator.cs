using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>
/// The "bytecode" code generator: TIR in, a ChipSharp bytecode image out (<see cref="BytecodeEmitter"/>), as one C file,
/// <see cref="FileName"/>, that holds the image as <c>chipsharp_bytecode</c> (8-byte aligned) and its size as
/// <c>chipsharp_bytecode_size</c>, for a native build that links the C VM with it. <c>chipsharp build --emit bytecode</c>
/// writes the image itself, <c>&lt;program&gt;.csbc</c>.
/// </summary>
public sealed class BytecodeCodeGenerator : ICodeGenerator
{
    /// <summary>The file the code generator writes.</summary>
    public const string FileName = "chipsharp_bytecode.c";

    public string Name => "bytecode";

    public GeneratedCode Generate(TirModule module, TargetDescription target)
    {
        var program = BytecodeEmitter.Emit(module, target, new BytecodeOptions { IncludeNames = false });
        return new GeneratedCode([new GeneratedFile(FileName, CArray(program.Image))]);
    }

    /// <summary>The image as C: <c>const unsigned char chipsharp_bytecode[]</c> and <c>chipsharp_bytecode_size</c>.</summary>
    public static string CArray(byte[] image)
    {
        var text = new StringBuilder();
        text.Append("/* ChipSharp bytecode image (see chipsharp_bytecode.h), written by the bytecode code generator */\n");
        text.Append(CultureInfo.InvariantCulture,
            $"const unsigned char chipsharp_bytecode[{image.Length}] __attribute__((aligned(8))) = {{\n");
        for (var i = 0; i < image.Length; i += 16)
        {
            text.Append("   ");
            for (var j = i; j < Math.Min(i + 16, image.Length); j++)
            {
                text.Append(CultureInfo.InvariantCulture, $" 0x{image[j]:X2},");
            }

            text.Append('\n');
        }

        text.Append("};\n");
        text.Append(CultureInfo.InvariantCulture, $"const unsigned long chipsharp_bytecode_size = {image.Length}ul;\n");
        return text.ToString();
    }
}
