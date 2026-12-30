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

    [Fact]
    public void NotConstraintChecksNegationAndNamesPartOnFailure()
    {
        StringParser parser = new StringParser("{N | not N is int}");
        Assert.Equal(PartKind.Any, parser.Definition["N"].Kind);
        Assert.Equal(new[] { "not N is int" }, parser.Definition["N"].Constraints);

        Assert.Equal("a", parser.parse("a")["N"].ToString());
        Assert.Equal("{1}", parser.parse("{1}")["N"].ToString());

        SpadeParseException e = Assert.Throws<SpadeParseException>(() => parser.parse("5"));
        Assert.Equal("N", e.Part);
        Assert.Equal("5", e.Element);
        Assert.StartsWith("Constraint not N is int failed:", e.Message);
    }

    [Fact]
    public void OrAndAndConstraintsAreChecked()
    {
        StringParser either = new StringParser("{N | N is set or N is list}");
        Assert.Equal(PartKind.Any, either.Definition["N"].Kind);
        Assert.Equal("{1,2}", either.parse("{1,2}")["N"].ToString());
        Assert.Equal("(1,2)", either.parse("(1,2)")["N"].ToString());

        SpadeParseException orErr = Assert.Throws<SpadeParseException>(() => either.parse("5"));
        Assert.Equal("N", orErr.Part);
        Assert.Equal("5", orErr.Element);
        Assert.Equal("Constraint N is set or N is list failed: 5 is not a set; 5 is not a list", orErr.Message);

        StringParser both = new StringParser("{N | N is set and N subset {1,2}}");
        Assert.Equal(PartKind.Set, both.Definition["N"].Kind);
        Assert.Equal("{1,2}", both.Definition["N"].Of);
        Assert.Equal("{1}", both.parse("{1}")["N"].ToString());

        SpadeParseException incompatible = Assert.Throws<SpadeParseException>(
            () => new StringParser("{N | N is set and N is list}").parse("{1}"));
        Assert.Equal("N", incompatible.Part);
        Assert.Equal("{1}", incompatible.Element);
    }

    [Fact]
    public void XorNandNorAndXnorConstraintsAreChecked()
    {
        StringParser xorParser = new StringParser("{N | N subset {1,2} xor N subset {2,3}}");
        Assert.Equal(PartKind.Subset, xorParser.Definition["N"].Kind);
        Assert.Equal("{1}", xorParser.parse("{1}")["N"].ToString());
        Assert.Equal("{3}", xorParser.parse("{3}")["N"].ToString());

        SpadeParseException bothHeld = Assert.Throws<SpadeParseException>(() => xorParser.parse("{2}"));
        Assert.Equal("N", bothHeld.Part);
        Assert.Equal("{2}", bothHeld.Element);

        SpadeParseException neitherHeld = Assert.Throws<SpadeParseException>(() => xorParser.parse("{4}"));
        Assert.Equal("N", neitherHeld.Part);

        StringParser nandParser = new StringParser("{(A,B) | A is int nand B is int}");
        nandParser.parse("(1,a)");
        nandParser.parse("(a,1)");
        nandParser.parse("(a,b)");
        SpadeParseException nandErr = Assert.Throws<SpadeParseException>(() => nandParser.parse("(1,2)"));
        Assert.Equal("A", nandErr.Part);

        StringParser norParser = new StringParser("{N | N is int nor N is set}");
        Assert.Equal("(1,2)", norParser.parse("(1,2)")["N"].ToString());
        Assert.Equal("N", Assert.Throws<SpadeParseException>(() => norParser.parse("7")).Part);
        Assert.Equal("N", Assert.Throws<SpadeParseException>(() => norParser.parse("{7}")).Part);

        StringParser xnorParser = new StringParser("{(A,B) | A is int xnor B is int}");
        xnorParser.parse("(1,2)");
        xnorParser.parse("(a,b)");
        Assert.Equal("B", Assert.Throws<SpadeParseException>(() => xnorParser.parse("(1,b)")).Part);
        Assert.Equal("A", Assert.Throws<SpadeParseException>(() => xnorParser.parse("(a,2)")).Part);
    }

    [Fact]
    public void FailedOrNegatedBranchesDoNotLeakMultisetOrSizeSideEffects()
    {
        // A failing multiset branch inside "or" does not prevent a list from matching the right branch.
        StringParser listOrMultiset = new StringParser("{N | N is multiset and N subset {1} or N is list}");
        Assert.Equal("(1,2)", listOrMultiset.parse("(1,2)")["N"].ToString());
        Assert.Equal(2, listOrMultiset.parse("{1,1}")["N"].Count());

        // Negating "is multiset" on a set checks without leaving the value converted to a multiset.
        StringParser negatedSize = new StringParser("{(A,B) | not A is list int size 2, B is list int size m}");
        ParsedInstance parsed = negatedSize.parse("((1,2,3),(4,5,6,7))");
        Assert.False(parsed.TryGetTensor("A", out _));
        Assert.Equal(new[] { 4 }, parsed.GetTensor("B").Shape);

        // Logical constraints inside nested set comprehensions attribute errors to the outer part.
        StringParser nested = new StringParser("{(N,S) | N is set, S subset {x | x in N and not x is int}}");
        Assert.Equal("{a}", nested.parse("({a,1},{a})")["S"].ToString());
        SpadeParseException nestedErr = Assert.Throws<SpadeParseException>(() => nested.parse("({a,1},{1})"));
        Assert.Equal("S", nestedErr.Part);
        Assert.Equal("1", nestedErr.Element);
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
