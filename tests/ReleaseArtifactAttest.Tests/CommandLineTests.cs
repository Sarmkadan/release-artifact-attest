namespace ReleaseArtifactAttest.Tests;

public class CommandLineTests
{
    [Fact]
    public void Parse_ShortAliasWithEquals_MapsToLongName()
    {
        var args = ParsedArgs.Parse(["-o=k"]);

        Assert.Equal("k", args.Get("--output"));
        Assert.False(args.Has("-o=k"));
        Assert.False(args.Has("-o"));
    }

    [Theory]
    [InlineData("-o", "--output")]
    [InlineData("-k", "--key")]
    [InlineData("-m", "--manifest")]
    public void Parse_ShortAliasWithSpace_MapsToLongName(string alias, string longName)
    {
        var args = ParsedArgs.Parse([alias, "value"]);

        Assert.Equal("value", args.Get(longName));
        Assert.False(args.Has(alias));
    }

    [Fact]
    public void Parse_FlagEqualsFalse_IsNotSet()
    {
        var args = ParsedArgs.Parse(["--force=false"]);

        Assert.False(args.Has("--force"));
    }

    [Theory]
    [InlineData("--force=true")]
    [InlineData("--force=TRUE")]
    [InlineData("--force")]
    public void Parse_FlagEqualsTrue_IsSet(string token)
    {
        var args = ParsedArgs.Parse([token]);

        Assert.True(args.Has("--force"));
        Assert.Equal("true", args.Get("--force"));
    }

    [Fact]
    public void Parse_FlagWithOtherValue_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--force=maybe"]));

        Assert.Equal("Option --force does not take a value.", ex.Message);
    }

    [Fact]
    public void Parse_ValueOptionFollowedByOption_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--key", "--force"]));

        Assert.Equal("Option --key requires a value.", ex.Message);
    }

    [Fact]
    public void Parse_EmptyInlineValue_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--alg="]));

        Assert.Equal("Option --alg requires a value.", ex.Message);
    }

    [Fact]
    public void Parse_DoubleDash_RestIsPositional()
    {
        var args = ParsedArgs.Parse(["--", "-publish", "--key"]);

        Assert.Equal(["-publish", "--key"], args.Positional);
        Assert.False(args.Has("--key"));
    }

    [Fact]
    public void Parse_SingleDash_IsPositional()
    {
        var args = ParsedArgs.Parse(["-"]);

        Assert.Equal(["-"], args.Positional);
    }

    [Fact]
    public void Parse_RepeatedOption_GetAllKeepsOrderAndGetReturnsLast()
    {
        var args = ParsedArgs.Parse(["--exclude", "a", "--exclude=b"]);

        Assert.Equal(["a", "b"], args.GetAll("--exclude"));
        Assert.Equal("b", args.Get("--exclude"));
    }

    [Fact]
    public void Parse_InlineValueContainingEquals_KeepsRemainder()
    {
        var args = ParsedArgs.Parse(["--source=a=b"]);

        Assert.Equal("a=b", args.Get("--source"));
    }

    [Fact]
    public void Parse_MissingValueAtEnd_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--manifest"]));

        Assert.Equal("Option --manifest requires a value.", ex.Message);
    }
}
