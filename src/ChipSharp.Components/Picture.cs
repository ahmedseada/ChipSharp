namespace ChipSharp.Components;

/// <summary>
/// Pictures drawn as text: each row of a picture written as it looks, a '#' for a pixel on and a '.' for one off, so a
/// picture for an LED matrix, a character of your own on an LCD or a small icon on an OLED needs no bits worked out by
/// hand. <see cref="Row"/> makes a row's byte, and the parts that show pictures take the rows one after another:
/// <code>
/// matrix.Show(                       // an 8x8 LED matrix (LedMatrix, Max7219): bit 7 the leftmost pixel
///     Picture.Row("........"),
///     Picture.Row(".##..##."),
///     Picture.Row("########"),
///     Picture.Row("########"),
///     Picture.Row(".######."),
///     Picture.Row("..####.."),
///     Picture.Row("...##..."),
///     Picture.Row("........"));
///
/// Lcd.Character(0,                   // an LCD's character 0, 5 pixels a row: bit 4 the leftmost
///     Picture.Row("..#.."),
///     Picture.Row(".###."),
///     Picture.Row("#####"),
///     Picture.Row("..#.."),
///     Picture.Row("..#.."),
///     Picture.Row("..#.."),
///     Picture.Row("..#.."),
///     Picture.Row("....."));
/// Lcd.WriteCharacter(15, 0, 0);      // shown at the end of row 0
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A row is read as a binary number, its first char the most significant bit: 8 chars give bit 7 for the leftmost
/// pixel (the rows of <see cref="LedMatrix"/>, <see cref="Max7219"/> and <see cref="Frame.Picture"/>), 5 chars bit 4
/// (a row of an <see cref="Lcd.Character"/>). '.', ' ' and '0' are a pixel off and any other char one on, so
/// <c>"X..X"</c> and <c>"1001"</c> read as well as <c>"#..#"</c>. A row has up to 8 chars; past 8 the first ones drop
/// off the left, as bits shifted out of a byte do. Null and "" are 0.
/// </para>
/// <para>
/// What it costs: nothing. When the row is a string literal, as above, ChipSharp works the byte out while it builds
/// the program (src/ChipSharp.Frontend/Pictures.cs): the call becomes the constant, the string is not in the image,
/// and a picture of 8 rows is 8 bytes put where they are used, the same code as the numbers written by hand. A table
/// of pictures in a static field (<c>static readonly byte[] Digits = { Picture.Row("..##.."), ... };</c>) is constant
/// data in flash, as one of numbers is. A row that is not a literal (a string variable) is read char by char when the
/// program runs, as below, with no heap.
/// </para>
/// <para>
/// Plain C# with no call into ChipSharp.Hardware: it runs on .NET as on a chip.
/// </para>
/// </remarks>
public static class Picture
{
    /// <summary>The most pixels a row has: 8, a byte's bits.</summary>
    public const int Width = 8;

    /// <summary>
    /// The byte of one row of a picture drawn as text: <c>Picture.Row(".##..##.")</c> is 102 (bits 6, 5, 2 and 1). Each
    /// char is a bit, the first the most significant: '.', ' ' and '0' are 0, any other char 1. Up to 8 chars (5 for a
    /// row of an LCD character); 0 for null.
    /// </summary>
    public static byte Row(string row)
    {
        var bits = 0;
        var length = row is null ? 0 : row.Length;
        for (var i = 0; i < length; i++)
        {
            var dot = row![i];
            bits = (bits << 1) | (dot is '.' or ' ' or '0' ? 0 : 1);
        }

        return (byte)bits;
    }
}
