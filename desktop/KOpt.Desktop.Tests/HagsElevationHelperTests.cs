using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class HagsElevationHelperTests
{
    [Theory]
    [InlineData("enable")]
    [InlineData("disable")]
    public void FixedSetOperationsAcceptOnlyEmptySnapshot(string operation)
    {
        Assert.True(HagsElevationHelper.IsValidOperationArguments(
            ["--kopt-hags-helper", operation, string.Empty]));
        Assert.False(HagsElevationHelper.IsValidOperationArguments(
            ["--kopt-hags-helper", operation, "unexpected"]));
    }

    [Fact]
    public void RestoreRequiresASnapshot()
    {
        Assert.True(HagsElevationHelper.IsValidOperationArguments(
            ["--kopt-hags-helper", "restore", "eyJleGlzdHMiOmZhbHNlLCJraW5kIjowfQ=="]));
        Assert.False(HagsElevationHelper.IsValidOperationArguments(
            ["--kopt-hags-helper", "restore", string.Empty]));
    }

    [Theory]
    [InlineData("shell")]
    [InlineData("delete")]
    public void RejectsOperationsOutsideTheAllowlist(string operation)
    {
        Assert.False(HagsElevationHelper.IsValidOperationArguments(
            ["--kopt-hags-helper", operation, string.Empty]));
    }
}
