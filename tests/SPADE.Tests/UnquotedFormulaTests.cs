using SPADE;
using Xunit;

namespace SPADE.Tests;

// A part declared "is formula" or "is cnf" at a position reached through lists can be written without quotes, so an
// instance can be a formula as people type it: (x1 | x2) & x3. Inside a set, or in a nested definition, a formula
// with ( ) or , in it still needs quotes.
public class UnquotedFormulaTests
{
    private const int MaxDepth = 256; // InstanceScanner.MaxDepth, which is internal

    private static ParsedInstance Parse(string definition, string instance) => new StringParser(definition).parse(instance);

    private static SpadeParseException Fails(string definition, string instance) =>
        Assert.Throws<SpadeParseException>(() => new StringParser(definition).parse(instance));

    [Fact]
    public void TheWholeInstanceCanBeAnUnquotedFormula()
    {
        // Redux's 3SAT default instance, exactly as users type it.
        const string sat3 = "(x1 | x2 | x3) & (!x1 | !x2 | !x3) & (!x1 | x2 | x3) & (x1 | !x2 | x3)";
        ParsedInstance result = Parse("{phi | phi is cnf}", sat3);
        Assert.Equal(sat3, result["phi"].ToString());
        Assert.Equal(4, Formula.ParseCnf(result["phi"]).ToClauses().Count);
    }

    [Fact]
    public void AFormulaInAListNeedsNoQuotes()
    {
        ParsedInstance result = Parse("{(phi,X) | phi is cnf, X is set}", "((x1 | !x2) & x3, {x1,x2,x3})");
        Assert.Equal("(x1 | !x2) & x3", result["phi"].ToString());
        Assert.Equal(3, result["X"].Count());
    }

    [Fact]
    public void AFormulaWrappedInItsOwnParenthesesIsReadWhole()
    {
        // Redux's Weighted Max-SAT instance puts the formula in parentheses of its own.
        ParsedInstance result = Parse("{(phi,W) | phi is formula, W is list}", "(((!x1 | x2) & (x3 | x4)),(1,2))");
        Assert.Equal("((!x1 | x2) & (x3 | x4))", result["phi"].ToString());
        Assert.Equal(Formula.Parse("(!x1 | x2) & (x3 | x4)"), Formula.Parse(result["phi"]));
        Assert.Equal(2, result["W"].Count());
    }

    [Fact]
    public void AFormulaDeeperInListsNeedsNoQuotes()
    {
        ParsedInstance result = Parse("{((phi,K),X) | phi is formula, K is int, X is set}", "((a & (b | !c), 2), {a,b,c})");
        Assert.Equal("a & (b | !c)", result["phi"].ToString());
        Assert.Equal(2, result["K"].parseInt());
    }

    [Fact]
    public void QuotedFormulasStillWork()
    {
        ParsedInstance result = Parse("{(phi,X) | phi is cnf, X is set}", "(\"(x1 | !x2) & x3\", {x1})");
        Assert.Equal("(x1 | !x2) & x3", result["phi"].ToString());
    }

    [Fact]
    public void WhitespaceInsideIsKeptAndAtTheEndsDropped()
    {
        ParsedInstance result = Parse("{(phi,X) | phi is formula, X is set}", "(  (a |\n b) & c  , {a})");
        Assert.Equal("(a |\n b) & c", result["phi"].ToString());
        Assert.Equal(Formula.Parse("(a | b) & c"), Formula.Parse(result["phi"]));
    }

    [Fact]
    public void TheOtherPartsReadAsBefore()
    {
        ParsedInstance result = Parse("{(X,phi,Y) | phi is formula, X is set, Y is list}", "({a,b}, a | b, (1,2))");
        Assert.Equal(2, result["X"].Count());
        Assert.Equal("a | b", result["phi"].ToString());
        Assert.True(result["Y"].IsOrdered());
    }

    [Fact]
    public void AFormulaThatDoesNotReadIsNamed()
    {
        SpadeParseException e = Fails("{phi | phi is cnf}", "(x1 | x2) & x3 | x4");
        Assert.Equal("phi", e.Part);
        Assert.StartsWith("Constraint phi is cnf failed: (x1 | x2) & x3 | x4 is not a CNF formula", e.Message);
    }

    [Fact]
    public void AnUnclosedParenthesisIsReported()
    {
        SpadeParseException e = Fails("{(phi,X) | phi is formula, X is set}", "((a | b, {a})");
        Assert.Contains("expected ) to close the formula's (", e.Message);
    }

    [Fact]
    public void AnEmptyFormulaIsReported()
    {
        SpadeParseException e = Fails("{(phi,X) | phi is formula, X is set}", "(, {a})");
        Assert.Contains("expected a formula", e.Message);
    }

    [Fact]
    public void AFormulaInsideASetStillNeedsQuotes()
    {
        // A set's elements have no order, so the scanner can't tell which one is the formula.
        const string definition = "{S | S subset {(phi,w) | phi is formula, w is int}}";
        Assert.Equal(1, Parse(definition, "{(\"(a | b) & c\", 3)}")["S"].Count());
        Fails(definition, "{((a | b) & c, 3)}");
    }

    [Fact]
    public void ADeepFormulaStopsAtTheNestingLimit()
    {
        string deep = new string('(', MaxDepth + 1) + "a" + new string(')', MaxDepth + 1);
        SpadeParseException e = Fails("{phi | phi is formula}", deep);
        Assert.Contains($"at most {MaxDepth} levels of nesting", e.Message);
    }
}
