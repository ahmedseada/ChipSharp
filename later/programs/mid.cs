// structs of 128 bytes as programs pass them today: a line of text with its length, a small matrix, a page of a chip's memory
using System.Runtime.CompilerServices;
var line = Line.Of(Kept.Seed + 7); line = Upper(line); Console.WriteLine(line.Length); Console.WriteLine(Hash(line)); line = Joined(line, Line.Of(3)); Console.WriteLine(Hash(line)); Console.WriteLine(Longer(line, Line.Of(99)).Length);
for (var i = 0; i < 4; i++) { Kept.Lines[i] = Line.Of(i * 1000); if (Hash(Kept.Lines[i]) > Hash(line)) line = Kept.Lines[i]; } Console.WriteLine(Hash(line)); Kept.Lines[0] = line; Console.WriteLine(Hash(Kept.Lines[0]) - Hash(Kept.Lines[1]));
static Line Upper(Line l) { for (var i = 0; i < l.Length; i++) if (l.Text[i] >= 'a') l.Text[i] -= 32; return l; }
static Line Joined(Line a, Line b) { for (var i = 0; i < b.Length && a.Length < Line.Room; i++) a.Text[a.Length++] = b.Text[i]; return a; }
static Line Longer(Line a, Line b) => a.Length >= b.Length ? a : b;
static int Hash(Line l) { var h = l.Length; for (var i = 0; i < l.Length; i++) h = h * 31 + l.Text[i]; return h; }
struct Line { public const int Room = SIZE - 4; public int Length; public Chars Text; public static Line Of(int n) { Line l = default; "value of "u8.CopyTo(((Span<byte>)l.Text)); l.Length = 9; do { l.Text[l.Length++] = (byte)('a' + n % 10); n /= 10; } while (n > 0); return l; } }
[InlineArray(Line.Room)] struct Chars { byte e; }
static class Kept { public static readonly Line[] Lines = new Line[4]; public static volatile int Seed; }
