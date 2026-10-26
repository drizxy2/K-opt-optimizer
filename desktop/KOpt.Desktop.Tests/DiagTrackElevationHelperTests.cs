using System.Text;
using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class DiagTrackElevationHelperTests
{
    [Theory]
    [InlineData("pause")]
    [InlineData("restore")]
    public void AllowsOnlyTheFixedDiagTrackOperationsWithAValidSnapshot(string operation)
    {
        var snapshot = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            """{"startType":3,"wasRunning":true}"""));

        Assert.True(DiagTrackElevationHelper.IsValidOperationArguments(
            ["--kopt-diagtrack-helper", operation, snapshot]));
    }

    [Theory]
    [InlineData("shell", """{"startType":3,"wasRunning":true}""")]
    [InlineData("delete", """{"startType":3,"wasRunning":true}""")]
    [InlineData("pause", """{"startType":0,"wasRunning":true}""")]
    [InlineData("restore", """{"startType":1,"wasRunning":false}""")]
    [InlineData("pause", """{"startType":9,"wasRunning":true}""")]
    [InlineData("restore", """{"startType":3,"wasRunning":true,"service":"other"}""")]
    [InlineData("pause", """{"startType":3,"startType":4,"wasRunning":true}""")]
    public void RejectsUnsupportedOperationsAndSnapshots(string operation, string json)
    {
        var snapshot = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        Assert.False(DiagTrackElevationHelper.IsValidOperationArguments(
            ["--kopt-diagtrack-helper", operation, snapshot]));
    }

    [Fact]
    public void RejectsMalformedArgumentShapes()
    {
        Assert.False(DiagTrackElevationHelper.IsValidOperationArguments(
            ["--kopt-diagtrack-helper", "pause", "not-base64"]));
        Assert.False(DiagTrackElevationHelper.IsValidOperationArguments(
            ["--kopt-diagtrack-helper", "pause", "eyJzdGFydFR5cGUiOjN9", "extra"]));
    }
}
