using System.Text;

namespace SPADE;

/// <summary>
/// Reads an instance string such as <c>({1,2},{(1,2)})</c> into a <see cref="UtilCollection"/>
/// in one pass, so the time taken grows in proportion to the input's length.
/// </summary>
/// <remarks>
/// Whitespace rules (#2):
/// <list type="bullet">
/// <item>Whitespace before or after <c>{ } ( ) ,</c> and at either end of the input is skipped.</item>
/// <item>Inside a value, whitespace next to <c>[ ] ; : =</c> is dropped, so <c>x1 : True</c> reads as <c>x1:True</c>.</item>
/// <item>Any other whitespace inside a value is kept. A run of plain spaces stays exactly as typed
/// (<c>New York</c>); a run containing a tab or line break becomes one space, since a line break
/// inside a value is a wrap (<c>New\nYork</c> reads as <c>New York</c>).</item>
/// </list>
/// These match the rules Redux applied before parsing, so that layer can be removed.
/// <para>
/// Quoted values (#22): a value written in double quotes, <c>"hello, world"</c>, is kept exactly as
/// written and may contain <c>{ } ( ) ,</c> and any whitespace. Inside quotes, <c>\"</c> is a quote and
/// <c>\\</c> a backslash; no other escape exists. A quote can't appear inside an unquoted value.
/// </para>
/// <para>
/// Unquoted formulas: at a position the definition declares a formula (see <see cref="FormulaPositions"/>), the text
/// up to the next <c>,</c> or closing bracket outside parentheses is one value, parentheses included, so
/// <c>(x1 | !x2) & x3</c> needs no quotes there. A quoted formula is still read as a quoted value.
/// </para>
/// </remarks>
internal class InstanceScanner
{
    /// <summary>
    /// Deepest nesting of sets and lists accepted. Far beyond any real instance; it stops
    /// deeply nested input from overflowing the stack and crashing the process (#7).
    /// </summary>
    public const int MaxDepth = 256;

    // Characters that end a value.
    private const string Structural = "{}(),";

    // Characters that end an unquoted value: the structural ones, and a quote, which may only
    // start a value (#22).
    private const string ValueEnd = "{}(),\"";

    // Characters inside a value that whitespace never belongs next to.
    private const string ValueDelimiters = "[];:=";

    private static readonly IReadOnlySet<string> NoFormulas = new HashSet<string>();

    private readonly string text;
    private readonly IReadOnlySet<string> formulaPositions;
    private int pos;

    private InstanceScanner(string text, IReadOnlySet<string> formulaPositions)
    {
        this.text = text;
        this.formulaPositions = formulaPositions;
    }

    public static UtilCollection Parse(string text) => Parse(text, NoFormulas);

    /// <summary>Reads an instance whose formula parts, at <paramref name="formulaPositions"/>, need no quotes.</summary>
    public static UtilCollection Parse(string text, IReadOnlySet<string> formulaPositions)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        return new InstanceScanner(text, formulaPositions).ParseInstance();
    }

    private UtilCollection ParseInstance()
    {
        SkipWhitespace();
        if (AtEnd()) throw Error("a value, { or (");
        UtilCollection result = ParseElement(0, "");
        SkipWhitespace();
        if (!AtEnd()) throw Error("end of input");
        return result;
    }

    // Expects pos at the first character of an element, after any whitespace. position is where the element sits
    // (see FormulaPositions), or null inside a set, where nothing has a position.
    private UtilCollection ParseElement(int depth, string? position)
    {
        char c = text[pos];
        // A formula never starts with { or ", so a set or a quoted value there is read as one, and the "is formula"
        // check says what is wrong with it.
        if (position != null && c != '"' && c != '{' && formulaPositions.Contains(position)) return ParseFormula(depth);
        if (c == '{' || c == '(') return ParseCollection(depth + 1, position);
        if (Structural.IndexOf(c) >= 0) throw Error("a value, { or (");
        if (c == '"') return ParseQuotedValue();
        return ParseValue();
    }

    private UtilCollection ParseCollection(int depth, string? position)
    {
        if (depth > MaxDepth) throw Error($"at most {MaxDepth} levels of nesting");

        char open = text[pos];
        char close = open == '{' ? '}' : ')';
        pos++;

        List<UtilCollection> items = new();
        SkipWhitespace();
        if (!AtEnd() && text[pos] == close)
        {
            pos++;
        }
        else
        {
            while (true)
            {
                SkipWhitespace();
                if (AtEnd()) throw Error("a value, { or (");
                string? itemPosition = open == '(' && position != null
                    ? (position.Length == 0 ? items.Count.ToString() : $"{position}.{items.Count}")
                    : null;
                items.Add(ParseElement(depth, itemPosition));

                SkipWhitespace();
                if (AtEnd() || (text[pos] != ',' && text[pos] != close)) throw Error($", or {close}");
                if (text[pos++] == close) break;
            }
        }

        if (open == '(') return UtilCollection.FromListItems(items);
        return UtilCollection.FromSetItems(items);
    }

    private UtilCollection ParseValue()
    {
        int start = pos;
        while (!AtEnd() && ValueEnd.IndexOf(text[pos]) < 0) pos++;
        return UtilCollection.FromValue(NormalizeValue(text, start, pos));
    }

    // Expects pos at the first character of an unquoted formula. The formula is the text up to the next , or
    // closing bracket outside its own parentheses; the "is formula" or "is cnf" check reads it afterwards.
    private UtilCollection ParseFormula(int depth)
    {
        int start = pos;
        int open = 0;
        while (!AtEnd())
        {
            char c = text[pos];
            if (c == '(')
            {
                if (depth + ++open > MaxDepth) throw Error($"at most {MaxDepth} levels of nesting");
            }
            else if (c == ')')
            {
                if (open == 0) break;
                open--;
            }
            else if (c == ',' || c == '{' || c == '}' || c == '"')
            {
                // None of these is part of a formula: outside its parentheses , and } end it, and inside them the
                // formula is missing a ).
                if (open > 0) throw Error(") to close the formula's (");
                if (c == ',' || c == '}') break;
            }
            pos++;
        }
        if (open > 0) throw Error(") to close the formula's (");

        string formula = text[start..pos].TrimEnd();
        if (formula.Length == 0) throw Error("a formula");
        return UtilCollection.FromValue(formula);
    }

    // Expects pos at the opening quote. The value is the text up to the closing quote, unescaped.
    private UtilCollection ParseQuotedValue()
    {
        pos++;
        StringBuilder sb = new();
        while (true)
        {
            if (AtEnd()) throw Error("closing \"");
            char c = text[pos++];
            if (c == '"') break;
            if (c == '\\')
            {
                if (AtEnd() || (text[pos] != '"' && text[pos] != '\\')) throw Error("\\\" or \\\\ after \\");
                c = text[pos++];
            }
            sb.Append(c);
        }
        return UtilCollection.FromValue(sb.ToString());
    }

    /// <summary>
    /// Whether a value must be written in quotes to be read back as itself: it is empty, contains
    /// <c>{ } ( ) , "</c>, or has whitespace the unquoted rules would change.
    /// </summary>
    internal static bool NeedsQuotes(string value)
    {
        if (value.Length == 0) return true;
        if (value.IndexOfAny(ValueEnd.ToCharArray()) >= 0) return true;
        if (char.IsWhiteSpace(value[0])) return true;
        return NormalizeValue(value, 0, value.Length) != value;
    }

    /// <summary>The value in quotes, with <c>"</c> and <c>\</c> escaped as <c>\"</c> and <c>\\</c>.</summary>
    internal static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    // Applies the whitespace rules to text[start..end). text[start] is never whitespace.
    private static string NormalizeValue(string text, int start, int end)
    {
        StringBuilder sb = new(end - start);
        int i = start;
        while (i < end)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                sb.Append(text[i++]);
                continue;
            }

            int j = i;
            bool plainSpaces = true;
            while (j < end && char.IsWhiteSpace(text[j]))
            {
                if (text[j] != ' ') plainSpaces = false;
                j++;
            }

            bool trailing = j == end;
            bool besideDelimiter = ValueDelimiters.IndexOf(sb[sb.Length - 1]) >= 0
                || (!trailing && ValueDelimiters.IndexOf(text[j]) >= 0);
            if (!trailing && !besideDelimiter)
            {
                if (plainSpaces) sb.Append(text, i, j - i);
                else sb.Append(' ');
            }
            i = j;
        }
        return sb.ToString();
    }

    private void SkipWhitespace()
    {
        while (!AtEnd() && char.IsWhiteSpace(text[pos])) pos++;
    }

    private bool AtEnd() => pos >= text.Length;

    private SpadeParseException Error(string expected)
    {
        string found = AtEnd() ? "end of input" : text[pos].ToString();
        return new SpadeParseException(pos + 1, expected, found);
    }
}
