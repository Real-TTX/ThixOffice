using System.Globalization;
using System.Text;

namespace ThixData.Core.Sql;

/// <summary>A query of an Access database ThixData cannot read or run; the message is German (Access's words where it has them).</summary>
public sealed class AccessSqlException(string message) : Exception(message);

internal enum TokenKind
{
    Name,
    QuotedName,
    String,
    Number,
    Date,
    Symbol,
    End,
}

/// <summary>A token of Access SQL; <see cref="Text"/> is the name without brackets, the string without quotes, the number as written.</summary>
internal sealed record Token(TokenKind Kind, string Text, int Position)
{
    public bool Is(string word) => Kind == TokenKind.Name && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);

    public bool IsSymbol(string symbol) => Kind == TokenKind.Symbol && Text == symbol;

    public override string ToString() => Kind switch
    {
        TokenKind.QuotedName => "[" + Text + "]",
        TokenKind.String => "\"" + Text + "\"",
        TokenKind.Date => "#" + Text + "#",
        _ => Text,
    };
}

/// <summary>Splits Access SQL into tokens: [names], `names`, "strings" and 'strings', #dates#, numbers (also &amp;H hex), operators.</summary>
internal static class AccessSqlTokenizer
{
    public static List<Token> Tokenize(string sql)
    {
        var tokens = new List<Token>();
        var index = 0;
        while (index < sql.Length)
        {
            var ch = sql[index];
            if (char.IsWhiteSpace(ch))
            {
                index++;
                continue;
            }

            var start = index;
            if (ch == '[')
            {
                var end = sql.IndexOf(']', index + 1);
                if (end < 0)
                {
                    throw new AccessSqlException(T("Syntaxfehler: Eine eckige Klammer wird nicht geschlossen.", "Syntax error: a bracket is not closed."));
                }

                tokens.Add(new Token(TokenKind.QuotedName, sql[(index + 1)..end], start));
                index = end + 1;
                continue;
            }

            if (ch == '`')
            {
                var end = sql.IndexOf('`', index + 1);
                if (end < 0)
                {
                    throw new AccessSqlException(T("Syntaxfehler: Ein Akzent (`) wird nicht geschlossen.", "Syntax error: an accent grave (`) is not closed."));
                }

                tokens.Add(new Token(TokenKind.QuotedName, sql[(index + 1)..end], start));
                index = end + 1;
                continue;
            }

            if (ch is '"' or '\'')
            {
                var text = new StringBuilder();
                index++;
                while (true)
                {
                    if (index >= sql.Length)
                    {
                        throw new AccessSqlException(T("Syntaxfehler: Eine Zeichenfolge wird nicht geschlossen.", "Syntax error: a string is not closed."));
                    }

                    if (sql[index] == ch)
                    {
                        if (index + 1 < sql.Length && sql[index + 1] == ch)
                        {
                            text.Append(ch);
                            index += 2;
                            continue;
                        }

                        index++;
                        break;
                    }

                    text.Append(sql[index++]);
                }

                tokens.Add(new Token(TokenKind.String, text.ToString(), start));
                continue;
            }

            if (ch == '#')
            {
                var end = sql.IndexOf('#', index + 1);
                if (end < 0)
                {
                    throw new AccessSqlException(T("Syntaxfehler im Datum: Ein # wird nicht geschlossen.", "Syntax error in date: a # is not closed."));
                }

                tokens.Add(new Token(TokenKind.Date, sql[(index + 1)..end].Trim(), start));
                index = end + 1;
                continue;
            }

            if (ch == '&' && index + 1 < sql.Length && (sql[index + 1] is 'H' or 'h') && index + 2 < sql.Length && Uri.IsHexDigit(sql[index + 2]))
            {
                index += 2;
                while (index < sql.Length && Uri.IsHexDigit(sql[index]))
                {
                    index++;
                }

                var value = long.Parse(sql[(start + 2)..index], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                tokens.Add(new Token(TokenKind.Number, value.ToString(CultureInfo.InvariantCulture), start));
                continue;
            }

            if (char.IsDigit(ch) || ch == '.' && index + 1 < sql.Length && char.IsDigit(sql[index + 1]))
            {
                while (index < sql.Length && (char.IsDigit(sql[index]) || sql[index] == '.'))
                {
                    index++;
                }

                if (index < sql.Length && sql[index] is 'e' or 'E' && index + 1 < sql.Length && (char.IsDigit(sql[index + 1]) || sql[index + 1] is '+' or '-'))
                {
                    index += 2;
                    while (index < sql.Length && char.IsDigit(sql[index]))
                    {
                        index++;
                    }
                }

                tokens.Add(new Token(TokenKind.Number, sql[start..index], start));
                continue;
            }

            if (char.IsLetter(ch) || ch == '_' || ch > 127 && !char.IsWhiteSpace(ch) && !char.IsPunctuation(ch))
            {
                while (index < sql.Length && (char.IsLetterOrDigit(sql[index]) || sql[index] == '_' || sql[index] > 127 && !char.IsWhiteSpace(sql[index]) && !char.IsPunctuation(sql[index])))
                {
                    index++;
                }

                tokens.Add(new Token(TokenKind.Name, sql[start..index], start));
                continue;
            }

            var two = index + 1 < sql.Length ? sql.Substring(index, 2) : string.Empty;
            if (two is "<>" or "<=" or ">=" or "!=")
            {
                tokens.Add(new Token(TokenKind.Symbol, two == "!=" ? "<>" : two, start));
                index += 2;
                continue;
            }

            if ("()=<>+-*/\\^&,.;!".Contains(ch, StringComparison.Ordinal))
            {
                tokens.Add(new Token(TokenKind.Symbol, ch.ToString(), start));
                index++;
                continue;
            }

            throw new AccessSqlException(T($"Syntaxfehler: Unerwartetes Zeichen „{ch}“.", $"Syntax error: unexpected character “{ch}”."));
        }

        tokens.Add(new Token(TokenKind.End, string.Empty, sql.Length));
        return tokens;
    }
}
