using AdminPanel.Services;

namespace AdminPanel.Tests;

public sealed class InputValidationTests
{
    [Theory]
    [InlineData("PC-01")]
    [InlineData("srv01.corp.local")]
    [InlineData("ws123")]
    public void ValidateComputerName_AcceptsValidNames(string name)
    {
        Assert.Equal(name, InputValidation.ValidateComputerName(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pc;whoami")]
    [InlineData("pc name")]
    [InlineData("-bad")]
    public void ValidateComputerName_RejectsInvalidNames(string name)
    {
        Assert.Throws<ArgumentException>(() => InputValidation.ValidateComputerName(name));
    }

    [Theory]
    [InlineData("=cmd|'/C calc'!A0", "\"'=cmd|'/C calc'!A0\"")]
    [InlineData("+SUM(A1:A2)", "\"'+SUM(A1:A2)\"")]
    [InlineData("-1+1", "\"'-1+1\"")]
    [InlineData("@HYPERLINK", "\"'@HYPERLINK\"")]
    [InlineData(" =1+1", "\"' =1+1\"")]
    [InlineData("hello \"world\"", "\"hello \"\"world\"\"\"")]
    public void CsvEscape_ProtectsAgainstFormulasAndQuotesCorrectly(string input, string expected)
    {
        Assert.Equal(expected, InputValidation.CsvEscape(input));
    }

    [Fact]
    public void SplitDistinguishedName_HandlesEscapedCommas()
    {
        var dn = @"CN=Kowalski\, Jan,OU=Dział\, IT,DC=corp,DC=local";
        var parts = InputValidation.SplitDistinguishedName(dn);
        Assert.Equal(4, parts.Count);
        Assert.Equal(@"OU=Dział\, IT", InputValidation.ExtractOuPathDisplay(dn));
        Assert.Equal(@"OU=Dział\, IT,DC=corp,DC=local", InputValidation.GetParentDistinguishedName(dn));
    }
}
