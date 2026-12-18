using SPADE;
using Xunit;

namespace SPADE.Tests;

// "int" is any whole number that fits in 64 bits, so problems with large weights (Redux's weighted problems use long)
// can say "is int". parseInt and GetInt still return an int and refuse a value that needs more; parseLong and GetLong
// return every value "is int" accepts.
public class IntRangeTests
{
    private const string LongMax = "9223372036854775807";
    private const string LongMin = "-9223372036854775808";
    private const string PastLongMax = "9223372036854775808";
    private const string PastLongMin = "-9223372036854775809";

    private static ParsedInstance Parse(string grammar, string instance) => new StringParser(grammar).parse(instance);

    private static SpadeParseException Fails(string grammar, string instance) =>
        Assert.Throws<SpadeParseException>(() => new StringParser(grammar).parse(instance));

    [Theory]
    [InlineData(LongMax)]
    [InlineData(LongMin)]
    [InlineData("2147483648")]
    [InlineData("-2147483649")]
    [InlineData("9223372036854775797")]
    public void IntAcceptsEvery64BitValue(string value)
    {
        Parse("{N | N is int}", value);
        Parse("{S | S subset int}", "{" + value + ",1}");
        Parse("{W | W subset {(v,w) | w is int}}", "{(a," + value + ")}");
        Parse("{L | L is list int}", "(" + value + ",2)");
        Parse("{C | C is matrix int}", "((" + value + ",1),(2,3))");
    }

    [Theory]
    [InlineData(PastLongMax)]
    [InlineData(PastLongMin)]
    [InlineData("99999999999999999999999")]
    public void IntRejectsValuesPast64Bits(string value)
    {
        SpadeParseException e = Fails("{N | N is int}", value);
        Assert.Equal($"Constraint N is int failed: {value} is not an integer", e.Message);
        Fails("{S | S subset int}", "{" + value + "}");
        Fails("{C | C is matrix int}", "((" + value + "))");
    }

    [Fact]
    public void ParseLongReturnsTheWholeValue()
    {
        StringParser parser = new("{(A,B) | A is int, B is int}");
        parser.parse($"({LongMax},{LongMin})");
        Assert.Equal(long.MaxValue, parser["A"].parseLong());
        Assert.Equal(long.MinValue, parser["B"].parseLong());
    }

    [Fact]
    public void ParseIntStillReadsEvery32BitValue()
    {
        StringParser parser = new("{(A,B) | A is int, B is int}");
        parser.parse("(2147483647,-2147483648)");
        Assert.Equal(int.MaxValue, parser["A"].parseInt());
        Assert.Equal(int.MinValue, parser["B"].parseInt());
    }

    [Fact]
    public void ParseIntRefusesAValueThatNeedsMoreThan32Bits()
    {
        StringParser parser = new("{N | N is int}");
        parser.parse("2147483648");
        OverflowException e = Assert.Throws<OverflowException>(() => parser["N"].parseInt());
        Assert.Equal("2147483648 is an int but too large for a 32-bit int; use parseLong to read it", e.Message);
    }

    [Fact]
    public void TensorGetLongReturnsTheWholeValueAndGetIntRefusesIt()
    {
        Tensor c = Parse("{C | C is matrix int}", $"(({LongMax},1))").GetTensor("C");
        Assert.Equal(long.MaxValue, c.GetLong(0, 0));
        Assert.Equal(1, c.GetInt(0, 1));
        OverflowException e = Assert.Throws<OverflowException>(() => c.GetInt(0, 0));
        Assert.Equal($"{LongMax} is an int but too large for a 32-bit int; use GetLong to read it", e.Message);
    }

    [Fact]
    public void TensorGetLongIsOnlyForTensorsOfInt()
    {
        Tensor c = Parse("{C | C is matrix number}", "((1.5))").GetTensor("C");
        Assert.Throws<InvalidOperationException>(() => c.GetLong(0, 0));
    }

    [Fact]
    public void ASizeMustStillFitIn32Bits()
    {
        // n passes "is int", but no list has that many elements, so as a size it isn't a whole number of elements.
        SpadeParseException e = Fails("{(n,v) | n is int, v is list int size n}", "(2147483648,(5,6))");
        Assert.Contains("size n of v is the part n", e.Message);
    }
}
