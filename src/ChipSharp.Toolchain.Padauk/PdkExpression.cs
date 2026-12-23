namespace ChipSharp.Toolchain.Padauk;

/// <summary>An expression of an operand, an assignment or a directive, as written; the assembler works out its value.</summary>
internal abstract record PdkExpression;

/// <summary>A number: decimal, 0x hex, 0b binary, or a character in single quotes.</summary>
internal sealed record PdkNumber(int Value) : PdkExpression;

/// <summary>
/// A symbol. A numeric local label (<c>12$</c>) carries the block it was written in (<see cref="PdkExpressionParser"/>),
/// as two of them with the same number in two blocks are two labels.
/// </summary>
internal sealed record PdkName(string Name, string Written) : PdkExpression;

/// <summary>A unary operator: - (negate), ~ (complement), &lt; (low byte), &gt; (high byte), + (nothing).</summary>
internal sealed record PdkUnary(char Operator, PdkExpression Operand) : PdkExpression;

/// <summary>A binary operator: * / % + - &lt;&lt; &gt;&gt; ^ &amp; |.</summary>
internal sealed record PdkBinary(string Operator, PdkExpression Left, PdkExpression Right) : PdkExpression;

/// <summary>A mistake in a line, which the assembler reports with its file and line.</summary>
internal sealed class PdkSyntaxException(string message) : Exception(message);

/// <summary>
/// Reads an expression as SDCC's assemblers (ASxxxx's, sdaspdk13/14/15) do. The binary operators bind, loosest first:
/// <c>|</c>, then <c>&amp;</c>, then <c>^</c>, then <c>&lt;&lt; &gt;&gt;</c>, then <c>+ -</c>, then <c>* / %</c>, each
/// from the left; the unary ones (<c>- ~ &lt; &gt;</c>) bind tightest, to the term after them, so <c>&lt;x + 1</c> is
/// <c>(&lt;x) + 1</c>. That order is sdaspdk14's own, as it assembles <c>6 ^ 3 &amp; 1</c> (1), <c>6 &amp; 3 ^ 1</c>
/// (2), <c>1 | 2 &amp; 0</c> (1) and <c>1 &lt;&lt; 2 + 1</c> (8); ASxxxx's manual gives the operators (asxdoc,
/// "Arithmetic Operators"). Numbers are decimal (a leading 0 does not make one octal: sdaspdk14 reads 010 as 10), 0x hex
/// or 0b binary, or a character in single quotes.
/// </summary>
internal sealed class PdkExpressionParser
{
    private readonly string _text;
    private readonly Func<string, string> _localName;
    private int _at;

    private PdkExpressionParser(string text, Func<string, string> localName)
    {
        _text = text;
        _localName = localName;
    }

    /// <summary>
    /// The expression <paramref name="text"/>, all of it; <paramref name="localName"/> gives a numeric local label
    /// (<c>12$</c>) the name of its block.
    /// </summary>
    public static PdkExpression Parse(string text, Func<string, string> localName)
    {
        var parser = new PdkExpressionParser(text, localName);
        parser.Skip();
        if (parser.AtEnd)
        {
            throw new PdkSyntaxException("an expression is missing");
        }

        var expression = parser.Binary(0);
        parser.Skip();
        return parser.AtEnd
            ? expression
            : throw new PdkSyntaxException($"'{text.Trim()}' has '{parser.Rest}' where the expression should end");
    }

    /// <summary>The characters a symbol is made of: letters, digits, _, . and $ (ASxxxx's), not a digit first.</summary>
    public static bool IsSymbolStart(char c) => char.IsAsciiLetter(c) || c is '_' or '.' or '$';

    public static bool IsSymbolPart(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '$';

    /// <summary>A numeric local label: digits and a $, e.g. 00001$ or 13001$.</summary>
    public static bool IsLocalLabel(string name) =>
        name.Length >= 2 && name[^1] == '$' && name[..^1].All(char.IsAsciiDigit);

    private bool AtEnd => _at >= _text.Length;

    private string Rest => _text[_at..].Trim();

    // the binary operators, by how tightly they bind (sdaspdk14's order, see the class)
    private static int Precedence(string op) => op switch
    {
        "|" => 1,
        "&" => 3,
        "^" => 4,
        "<<" or ">>" => 5,
        "+" or "-" => 7,
        "*" or "/" or "%" => 10,
        _ => -1,
    };

    private PdkExpression Binary(int least)
    {
        var left = Unary();
        while (true)
        {
            Skip();
            var op = Operator();
            if (op is null || Precedence(op) < least)
            {
                return left;
            }

            _at += op.Length;
            var right = Binary(Precedence(op) + 1);
            left = new PdkBinary(op, left, right);
        }
    }

    /// <summary>The binary operator at the position, or null; a lone &lt; or &gt; there is a mistake (sdaspdk's too).</summary>
    private string? Operator()
    {
        if (AtEnd)
        {
            return null;
        }

        var c = _text[_at];
        if (c is '<' or '>')
        {
            return _at + 1 < _text.Length && _text[_at + 1] == c
                ? new string(c, 2)
                : throw new PdkSyntaxException($"'{c}' between two values: write {c}{c} to shift, or put {c} before a value for its " +
                    (c == '<' ? "low" : "high") + " byte");
        }

        return c is '|' or '&' or '^' or '+' or '-' or '*' or '/' or '%' ? c.ToString() : null;
    }

    private PdkExpression Unary()
    {
        Skip();
        if (AtEnd)
        {
            throw new PdkSyntaxException("a value is missing at the end of the expression");
        }

        var c = _text[_at];
        if (c is '-' or '~' or '<' or '>' or '+')
        {
            _at++;
            return new PdkUnary(c, Unary());
        }

        return Primary();
    }

    private PdkExpression Primary()
    {
        var c = _text[_at];
        if (c == '(')
        {
            _at++;
            var inner = Binary(0);
            Skip();
            if (AtEnd || _text[_at] != ')')
            {
                throw new PdkSyntaxException("a ')' is missing");
            }

            _at++;
            return inner;
        }

        if (c == '\'')
        {
            // a character: 'A' (sdaspdk14 takes the closing quote as optional; this wants it)
            if (_at + 2 < _text.Length && _text[_at + 2] == '\'')
            {
                var value = _text[_at + 1];
                _at += 3;
                return new PdkNumber(value);
            }

            throw new PdkSyntaxException("a character is one character in single quotes, as 'A'");
        }

        var start = _at;
        while (!AtEnd && IsSymbolPart(_text[_at]))
        {
            _at++;
        }

        var word = _text[start.._at];
        if (word.Length == 0)
        {
            throw new PdkSyntaxException($"'{_text[start..].Trim()}' is not a value");
        }

        if (char.IsAsciiDigit(word[0]))
        {
            return IsLocalLabel(word) ? new PdkName(_localName(word), word) : new PdkNumber(Number(word));
        }

        if (word == ".")
        {
            throw new PdkSyntaxException("'.' (the location counter) is not in this assembler's language: use a label");
        }

        return new PdkName(word, word);
    }

    /// <summary>A number's value, kept to 32 bits as sdaspdk keeps it.</summary>
    private static int Number(string word)
    {
        var (digits, radix) = word.Length > 2 && word[0] == '0' && word[1] is 'x' or 'X' ? (word[2..], 16)
            : word.Length > 2 && word[0] == '0' && word[1] is 'b' or 'B' ? (word[2..], 2)
            : (word, 10);
        ulong value = 0;
        foreach (var digit in digits)
        {
            var d = char.IsAsciiDigit(digit) ? digit - '0'
                : char.IsAsciiHexDigit(digit) ? char.ToLowerInvariant(digit) - 'a' + 10
                : 99;
            if (d >= radix)
            {
                throw new PdkSyntaxException($"'{word}' is not a number: write decimal, 0x hex or 0b binary");
            }

            value = value * (ulong)radix + (ulong)d;
            if (value > uint.MaxValue)
            {
                throw new PdkSyntaxException($"'{word}' does not fit in 32 bits");
            }
        }

        return unchecked((int)(uint)value);
    }

    private void Skip()
    {
        while (!AtEnd && char.IsWhiteSpace(_text[_at]))
        {
            _at++;
        }
    }
}
