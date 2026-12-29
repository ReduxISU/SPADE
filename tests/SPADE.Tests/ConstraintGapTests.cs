using SPADE;
using Xunit;

namespace SPADE.Tests;

// Definitions coll.g4 accepts that StringParser.parse used to mishandle. Each is now either checked
// or rejected when the definition is read, so no definition promises a check that doesn't run.
public class ConstraintGapTests
{
    private static StringParser Parse(string grammar, string instance)
    {
        StringParser parser = new StringParser(grammar);
        parser.parse(instance);
        return parser;
    }

    // not, and, or and the other logical operators threw NullReferenceException from parse();
    // SPADE can't check them, so the StringParser constructor rejects them.
    [Theory]
    [InlineData("{N | not N is int}")]
    [InlineData("{N | N is set or N is list}")]
    [InlineData("{N | N is set and N is list}")]
    [InlineData("{N | N is set xor N is list}")]
    public void LogicalConstraintsAreRejectedWhenRead(string grammar)
    {
        FormatException e = Assert.Throws<FormatException>(() => new StringParser(grammar));
        Assert.Contains("combines constraints with", e.Message);
    }

    [Theory]
    [InlineData("{a,b}")]
    [InlineData("(a,b)")]
    public void SubsetChecksEachElementAgainstALiteral(string literal)
    {
        StringParser parser = new StringParser("{N | N subset " + literal + "}");
        Assert.Equal(PartKind.Subset, parser.Definition["N"].Kind);
        Assert.Equal(literal, parser.Definition["N"].Of);
        Assert.Equal("{a}", parser.parse("{a}")["N"].ToString());

        SpadeParseException e = Assert.Throws<SpadeParseException>(() => parser.parse("{a,c}"));
        Assert.Equal("N", e.Part);
        Assert.Equal("c", e.Element);
        Assert.Null(e.ExpectedIn);
        Assert.Null(e.MissingValue);
    }

    [Theory]
    [InlineData("{x | x in {a,b}}", "b", "c")]
    [InlineData("{x | x is (a,b)}", "a", "c")]
    [InlineData("{x | x in {a,b} cross (1,2)}", "(b,2)", "(b,3)")]
    [InlineData("{x | x subset {y | y in {a,b}}}", "{a,b}", "{c}")]
    [InlineData("{(a,x) | a is set, x in a union {a}}", "({b},a)", "({b},c)")]
    public void LiteralsWorkInSetExpressions(string grammar, string valid, string invalid)
    {
        StringParser parser = Parse(grammar, valid);
        SpadeParseException e = Assert.Throws<SpadeParseException>(() => parser.parse(invalid));
        Assert.Equal("x", e.Part);
    }

    [Fact]
    public void InChecksMembership()
    {
        Assert.Equal("1", Parse("{(A,x) | A is set, x in A}", "({1},1)")["x"].ToString());
        SpadeParseException e = Assert.Throws<SpadeParseException>(() => Parse("{(A,x) | A is set, x in A}", "({1},2)"));
        Assert.Equal("x", e.Part);
        Assert.Equal("2", e.Element);
        Assert.Equal("Constraint x in A failed: 2 is not a member", e.Message);
    }
}
