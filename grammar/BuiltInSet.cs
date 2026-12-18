using System.Globalization;
using System.Text.RegularExpressions;

namespace SPADE.Grammar.Enums;

enum BuiltInSet { integers, numbers }

// What "number" accepts, shared by "x is number" and "S subset number" (#23).
static class NumberValue
{
    // An optional sign, then digits with an optional fractional part, or a leading-dot fraction:
    // 5, -3, +7, 2.5, -0.75, .5, -.5. No exponent, no trailing dot, no separators or whitespace.
    // [0-9] rather than \d, which also matches non-ASCII digits; \z rather than $, which allows a trailing newline.
    private static readonly Regex Pattern = new(@"^[+-]?([0-9]+(\.[0-9]+)?|\.[0-9]+)\z", RegexOptions.CultureInvariant);

    /// <summary>Whether a single value's text is a finite decimal number, read the same on every machine.</summary>
    public static bool IsNumber(string text)
    {
        return Pattern.IsMatch(text)
            && double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            && double.IsFinite(value);
    }
}

// What "int" accepts, shared by "x is int", "S subset int", int lists, matrices and tensors, UtilCollection.parseLong
// and Tensor.GetLong: a whole number that fits in 64 bits (a long), so problems with large weights can say "is int".
// Read with the invariant culture, like "number", so a machine's culture (its minus sign, say) never changes the answer.
static class IntValue
{
    public static bool TryParse(string text, out long value)
    {
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public static long Parse(string text)
    {
        return long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    // For parseInt and GetInt, which return an int: an int value, or an OverflowException that names the value and
    // points to the long-returning method, instead of a silently wrapped number.
    public static int ParseInt32(string text, string longMethod)
    {
        long value = Parse(text);
        if (value < int.MinValue || value > int.MaxValue)
            throw new OverflowException($"{text} is an int but too large for a 32-bit int; use {longMethod} to read it");
        return (int)value;
    }
}
