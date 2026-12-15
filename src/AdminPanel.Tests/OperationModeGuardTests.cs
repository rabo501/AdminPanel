using AdminPanel.Services;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Tests;

public sealed class OperationModeGuardTests
{
    [Fact]
    public void ReadOnlyMode_IsDisabledWhenSettingIsMissing()
    {
        var configuration = new ConfigurationBuilder().Build();

        Assert.False(OperationModeGuard.IsReadOnly(configuration));
        OperationModeGuard.EnsureWriteAllowed(configuration, "test");
    }

    [Fact]
    public void ReadOnlyMode_BlocksWriteOperations()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Application:ReadOnlyMode"] = "true"
            })
            .Build();

        Assert.True(OperationModeGuard.IsReadOnly(configuration));
        var exception = Assert.Throws<InvalidOperationException>(
            () => OperationModeGuard.EnsureWriteAllowed(configuration, "usuwanie konta"));

        Assert.Contains("Tylko do odczytu", exception.Message);
        Assert.Contains("usuwanie konta", exception.Message);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("0")]
    [InlineData("invalid")]
    public void ReadOnlyMode_RequiresExplicitTrue(string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Application:ReadOnlyMode"] = value
            })
            .Build();

        Assert.False(OperationModeGuard.IsReadOnly(configuration));
    }
}
