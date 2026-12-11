namespace ReleaseArtifactAttest.Tests;

public class ConsoleTextTests
{
    // MemberData rather than InlineData: xUnit serialises InlineData arguments as UTF-8, which would
    // turn the lone surrogate into U+FFFD before the test runs.
    public static TheoryData<string, string> EscapeCases => new()
    {
        { "plain/path.dll", "plain/path.dll" },
        { "a\nb", "a\\u000Ab" },
        { "a\u001b[2Kb", "a\\u001B[2Kb" },
        { "a\\b", "a\\\\b" },
        { "x‮gnp.exe", "x\\u202Egnp.exe" },
        { "dé/ü.txt", "dé/ü.txt" },
        { "\uD800", "\\uD800" },
        { "😀", "😀" },
    };

    [Theory]
    [MemberData(nameof(EscapeCases))]
    public void Escape_Cases(string input, string expected)
    {
        var result = ConsoleText.Escape(input);

        Assert.Equal(expected, result);
        if (expected == input)
        {
            Assert.Same(input, result);
        }
    }
}
