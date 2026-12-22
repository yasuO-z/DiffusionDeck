namespace DiffusionDeck.Database.Tests;

public class CSVParserTests
{
    [Fact]
    public void Parse_EmptyString_ReturnsEmpty()
    {
        Assert.Empty(CSVParser.Parse(string.Empty));
    }

    [Fact]
    public void Parse_Null_ReturnsEmpty()
    {
        Assert.Empty(CSVParser.Parse(null!));
    }

    [Fact]
    public void Parse_SingleToken_ReturnsSingleItem()
    {
        Assert.Equal(["cat"], CSVParser.Parse("cat"));
    }

    [Fact]
    public void Parse_CommaSeparatedTokens_PreservesSpaces()
    {
        Assert.Equal(["cat", " dog", " bird"], CSVParser.Parse("cat, dog, bird"));
    }

    [Fact]
    public void Parse_QuotedTokenContainingComma_ParsesAsSingleToken()
    {
        Assert.Equal(["hello, world", "next"], CSVParser.Parse("\"hello, world\",next"));
    }

    [Fact]
    public void Parse_TrailingComma_OmitsEmptyTrailingElement()
    {
        Assert.Equal(["a", "b"], CSVParser.Parse("a,b,"));
    }

    [Fact]
    public void Parse_UnclosedQuote_ReturnsRemainingText()
    {
        Assert.Equal(["unclosed"], CSVParser.Parse("\"unclosed"));
    }

    [Fact]
    public void Parse_EscapedQuotesWithEmbeddedComma_ParsesAsSingleToken()
    {
        Assert.Equal(["say \"hello, world\" now", "next"], CSVParser.Parse("\"say \"\"hello, world\"\" now\",next"));
    }

    [Fact]
    public void Parse_EscapedQuoteAtEndOfQuotedToken_UnescapesProperly()
    {
        Assert.Equal(["say \"hi\""], CSVParser.Parse("\"say \"\"hi\"\"\""));
    }

    [Fact]
    public void Parse_SingleEscapedQuoteToken_ReturnsSingleQuote()
    {
        Assert.Equal(["\""], CSVParser.Parse("\"\"\"\""));
    }

    [Fact]
    public void Parse_EmptyQuotedTokenBeforeComma_ReturnsEmptyAndNext()
    {
        Assert.Equal(["", "a"], CSVParser.Parse("\"\",a"));
    }
}
